using AlAmalBusiness.Application.DTOs;
using AlAmalBusiness.Application.DTOs.CRM.Lead;
using AlAmalBusiness.Application.DTOs.CRM.Lead.Response;
using AlAmalBusiness.Application.DTOs.CRM.Stats;
using AlAmalBusiness.Application.Services.Interface.CRM;
using AlAmalBusiness.Domain.Constants;
using AlAmalBusiness.Domain.IRepositories;
using AlAmalBusiness.Domain.IRepositories.CRM;
using AlAmalBusiness.Domain.Models.CRM;
using Microsoft.Extensions.Caching.Memory;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace AlAmalBusiness.Application.Services.Imp.CRM
{
    public class LeadService : ILeadService
    {
        private readonly ILeadRepo _leadRepo;
        private readonly ILeadHistoryRepo _historyRepo;
        private readonly ILeadCallRepo _callRepo;
        private readonly IReferalSourceRepo _referalSourceRepo;
        private readonly IProcedureRepo _procedureRepo;
        private readonly IDoctorRepo _doctorRepo;
        private readonly IClosedReasonRepo _closedReasonRepo;
        private readonly IUserRepo _userRepo;
        private readonly ILeadNotifier _notifier;
        private readonly IMemoryCache _cache;
        private readonly ILeadEditRequestRepo _editRequestRepo;

        private const int MaxCallsPerLead = 6;

        // Admin-dashboard aggregates are cached in-process (no Redis on the
        // shared host) and invalidated exactly on every lead write, so a
        // dashboard opened by several people in a row costs one set of
        // queries, not one per viewer. Per-user data (queue counts, paged
        // lists) is never cached.
        private static readonly TimeSpan StatsCacheTtl = TimeSpan.FromSeconds(60);
        private static readonly string[] StatsCacheKeys =
        {
            "stats:kpis", "stats:status-band", "stats:sources", "stats:admin",
            "stats:employee-cases:all", "stats:employee-cases:today", "stats:employee-cases:month"
        };

        public LeadService(
            ILeadRepo leadRepo,
            ILeadHistoryRepo historyRepo,
            ILeadCallRepo callRepo,
            IReferalSourceRepo referalSourceRepo,
            IProcedureRepo procedureRepo,
            IDoctorRepo doctorRepo,
            IClosedReasonRepo closedReasonRepo,
            IUserRepo userRepo,
            ILeadNotifier notifier,
            IMemoryCache cache,
            ILeadEditRequestRepo editRequestRepo)
        {
            _leadRepo = leadRepo;
            _historyRepo = historyRepo;
            _callRepo = callRepo;
            _referalSourceRepo = referalSourceRepo;
            _procedureRepo = procedureRepo;
            _doctorRepo = doctorRepo;
            _closedReasonRepo = closedReasonRepo;
            _userRepo = userRepo;
            _notifier = notifier;
            _cache = cache;
            _editRequestRepo = editRequestRepo;
        }

        // What a case with no patient name is saved as (create and every edit).
        internal const string NoName = "No name";

        internal static string LeadName(string? name) =>
            string.IsNullOrWhiteSpace(name) ? NoName : name.Trim();

        internal static string? StripSpaces(string? value)
        {
            if (value is null) return null;
            var compact = string.Concat(value.Where(c => !char.IsWhiteSpace(c)));
            return compact.Length == 0 ? null : compact;
        }

        private Task<T> CachedAsync<T>(string key, Func<Task<T>> factory) =>
            _cache.GetOrCreateAsync(key, entry =>
            {
                entry.AbsoluteExpirationRelativeToNow = StatsCacheTtl;
                return factory();
            })!;

        private void InvalidateStats()
        {
            foreach (var key in StatsCacheKeys)
                _cache.Remove(key);
        }

        public async Task<CreateLeadResponse> CreateLeadAsync(CreateLeadDTO lead, string currentUserId)
        {
            var referalSource = await _referalSourceRepo.GetByIdAsync(lead.ReferalId);
            if (referalSource == null || !referalSource.IsActive)
                return new CreateLeadResponse { Success = false, Error = "Please select a valid referral source." };

            var procedure = await _procedureRepo.GetByIdAsync(lead.ProcedureId);
            if (procedure == null || !procedure.IsActive)
                return new CreateLeadResponse { Success = false, Error = "Please select a valid procedure." };

            int? doctorId = null;
            if (lead.DoctorId.HasValue)
            {
                var doctor = await _doctorRepo.GetByIdAsync(lead.DoctorId.Value);
                if (doctor == null || !doctor.IsActive)
                    return new CreateLeadResponse { Success = false, Error = "Please select a valid doctor." };
                doctorId = doctor.Id;
            }

            var newLead = new Lead
            {
                Name = LeadName(lead.Name),
                CountryKey = lead.CountryKey,
                // Spaces inside a typed or pasted number ("79 123 4567") are dropped.
                PhoneNum = StripSpaces(lead.PhoneNum),
                NickName = lead.NickName,
                Description = lead.Description,
                PaymentWay = lead.PaymentWay,
                HasDoctor = lead.HasDoctor,
                DoctorId = doctorId,
                ReferalId = referalSource.Id,
                ProcedureId = procedure.Id,
                Status = LeadStatus.New,
                CreatedById = currentUserId
            };

            // One save for the lead and its Created entry: the entry points at
            // the new entity, so EF inserts the lead first and fills LeadId.
            _leadRepo.AddLead(newLead);
            _historyRepo.Add(new LeadHistory
            {
                Lead = newLead,
                ActorId = currentUserId,
                Type = LeadActions.Created,
                ResultingStatus = LeadStatus.New,
                ActionDate = newLead.CreatedDate
            });
            await _leadRepo.SaveChangesAsync();
            InvalidateStats();

            var row = await _leadRepo.GetListRowAsync(newLead.Id);
            var item = ToListItem(row!);

            await TryNotifyAsync(() => _notifier.LeadCreatedAsync(item));

            return new CreateLeadResponse { Success = true, Lead = item };
        }

        // Admin-only soft delete. The row stays (same id, timeline, calls) so a
        // restore is exact; the global query filter hides it everywhere else.
        public async Task<DeletedLeadDetailResponse> DeleteLeadAsync(int id, string adminUserId, string? reason)
        {
            var lead = await GetLeadOrThrow(id);
            var trimmedReason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
            var now = AppClock.Now;

            lead.IsDeleted = true;
            _leadRepo.AddDeletedRecord(new DeletedLead
            {
                LeadId = lead.Id,
                DeletedById = adminUserId,
                DeletedAt = now,
                Reason = trimmedReason
            });
            _historyRepo.Add(new LeadHistory
            {
                LeadId = lead.Id,
                ActorId = adminUserId,
                Type = LeadActions.Deleted,
                Note = trimmedReason,
                ActionDate = now
            });
            await _leadRepo.SaveChangesAsync();
            InvalidateStats();

            return (await GetDeletedLeadDetailAsync(lead.Id))!;
        }

        public async Task<PagedResultDTO<DeletedLeadListItemResponse>> GetDeletedPagedAsync(string? search, int page, int pageSize)
        {
            page = Math.Max(page, 1);
            pageSize = Math.Clamp(pageSize <= 0 ? 12 : pageSize, 1, 100);

            var (rows, total) = await _leadRepo.GetDeletedPagedAsync(search, page, pageSize);
            return new PagedResultDTO<DeletedLeadListItemResponse>
            {
                Items = rows.Select(r => new DeletedLeadListItemResponse
                {
                    Id = r.LeadId,
                    Name = r.Name,
                    CountryKey = r.CountryKey,
                    PhoneNum = r.PhoneNum,
                    NickName = r.NickName,
                    Status = r.Status,
                    CreatedDate = r.CreatedDate,
                    CreatedByName = r.CreatedByName,
                    ClaimedByName = r.ClaimedByName,
                    ProcedureName = r.ProcedureName,
                    ReferalName = r.ReferalName,
                    DeletedById = r.DeletedById,
                    DeletedByName = r.DeletedByName,
                    DeletedAt = r.DeletedAt,
                    Reason = r.Reason
                }).ToList(),
                TotalCount = total,
                Page = page,
                PageSize = pageSize
            };
        }

        public async Task<DeletedLeadDetailResponse?> GetDeletedLeadDetailAsync(int id)
        {
            var lead = await _leadRepo.GetDeletedLeadDetailAsync(id);
            if (lead == null)
                return null;

            var record = await _leadRepo.GetDeletedRecordAsync(id);
            return new DeletedLeadDetailResponse
            {
                Lead = await ToDetailAsync(lead),
                DeletedById = record?.DeletedById,
                DeletedByName = record?.DeletedBy?.UserName,
                DeletedAt = record?.DeletedAt,
                Reason = record?.Reason
            };
        }

        // The restore note snapshots who deleted it and why, because the
        // DeletedLeads row itself is removed once the lead is back.
        public async Task<LeadActionResponse> RestoreLeadAsync(int id, string adminUserId)
        {
            var lead = await _leadRepo.GetDeletedLeadAsync(id)
                ?? throw new InvalidOperationException("This lead is not in the deleted leads list.");

            var record = await _leadRepo.GetDeletedRecordAsync(id);
            string? note = null;
            if (record != null)
            {
                note = $"Deleted by {record.DeletedBy?.UserName ?? "?"} on {record.DeletedAt:yyyy-MM-dd HH:mm}"
                    + (string.IsNullOrWhiteSpace(record.Reason) ? "" : $": {record.Reason}");
                _leadRepo.RemoveDeletedRecord(record);
            }

            lead.IsDeleted = false;
            _historyRepo.Add(new LeadHistory
            {
                LeadId = lead.Id,
                ActorId = adminUserId,
                Type = LeadActions.Restored,
                ResultingStatus = lead.Status,
                Note = note,
                ActionDate = AppClock.Now
            });
            await _leadRepo.SaveChangesAsync();

            return await ReloadActionResponse(lead.Id);
        }

        public async Task<LeadDetailResponse?> GetLeadDetailAsync(int id)
        {
            var lead = await _leadRepo.GetLeadDetailAsync(id);
            return lead == null ? null : await ToDetailAsync(lead);
        }

        // The calendar feed (GET /api/Lead): only leads with at least one
        // logged call, each carrying its latest call's date/note — the repo
        // projects that in the same query, so this is one round trip.
        public async Task<List<LeadListItemResponse>> GetAllLeadsAsync(bool excludeCompleted = false, DateTime? from = null, DateTime? to = null) =>
            (await _leadRepo.GetAllLeadsAsync(excludeCompleted, from, to)).Select(ToListItem).ToList();

        public async Task<List<LeadListItemResponse>> GetMineAsync(string userId, bool excludeCompleted = false) =>
            (await _leadRepo.GetMineAsync(userId, excludeCompleted)).Select(ToListItem).ToList();

        public async Task<List<LeadListItemResponse>> GetCreatedByMeAsync(string userId, bool excludeCompleted = false) =>
            (await _leadRepo.GetCreatedByMeAsync(userId, excludeCompleted)).Select(ToListItem).ToList();

        public async Task<PagedResultDTO<LeadListItemResponse>> GetPagedAsync(LeadListQuery query)
        {
            ClampPaging(query);
            var (items, total) = await _leadRepo.GetPagedAsync(query);
            return new PagedResultDTO<LeadListItemResponse> { Items = items.Select(ToListItem).ToList(), TotalCount = total, Page = query.Page, PageSize = query.PageSize };
        }

        public async Task<PagedResultDTO<LeadListItemResponse>> GetCreatedByMePagedAsync(string userId, LeadListQuery query)
        {
            ClampPaging(query);
            var (items, total) = await _leadRepo.GetCreatedByMePagedAsync(userId, query);
            return new PagedResultDTO<LeadListItemResponse> { Items = items.Select(ToListItem).ToList(), TotalCount = total, Page = query.Page, PageSize = query.PageSize };
        }

        private static void ClampPaging(LeadListQuery query)
        {
            query.Page = Math.Max(query.Page, 1);
            query.PageSize = Math.Clamp(query.PageSize <= 0 ? 12 : query.PageSize, 1, 100);
        }

        public async Task<LeadActionResponse> ClaimLeadAsync(int id, string userId)
        {
            var lead = await GetLeadOrThrow(id);
            EnsureNotClosed(lead);

            if (lead.ClaimedById == userId)
                throw new InvalidOperationException("This lead is already assigned to you.");

            lead.ClaimedById = userId;

            _historyRepo.Add(new LeadHistory
            {
                LeadId = lead.Id,
                ActorId = userId,
                Type = LeadActions.Claimed,
                ActionDate = AppClock.Now
            });
            await _leadRepo.SaveChangesAsync();

            return await ReloadActionResponse(lead.Id);
        }

        public async Task<LeadActionResponse> FollowUpAsync(int id, string userId, FollowUpLeadDTO request)
        {
            if (request.Status == LeadStatus.New)
                throw new InvalidOperationException("New is not a valid follow-up outcome.");

            var lead = await GetLeadOrThrow(id);
            EnsureNotClosed(lead);

            var history = new LeadHistory
            {
                LeadId = lead.Id,
                ActorId = userId,
                Type = LeadActions.FollowUp,
                ResultingStatus = request.Status,
                ActionDate = request.Date ?? AppClock.Now,
                Note = string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim()
            };

            if (request.Status == LeadStatus.Waiting)
            {
                lead.AppointmentDate = request.Date;
                lead.HasDoctor = request.HasDoctor ?? false;

                if (request.DoctorId.HasValue)
                {
                    var doctor = await _doctorRepo.GetByIdAsync(request.DoctorId.Value);
                    if (doctor == null || !doctor.IsActive)
                        throw new InvalidOperationException("Please select a valid doctor.");
                    lead.DoctorId = doctor.Id;
                    history.DoctorId = doctor.Id;
                }
                else
                {
                    lead.DoctorId = null;
                }

                if (request.PaymentWay.HasValue)
                    lead.PaymentWay = request.PaymentWay.Value;
            }
            else if (request.Status == LeadStatus.Success)
            {
                // A successful case always names its doctor (2026-11-18): the
                // old "has a doctor" checkbox and clinic-signature upload are
                // gone, so the doctor is required and HasDoctor follows from it.
                // HasDoctor/SignatureData in the body are ignored here.
                var doctor = request.DoctorId.HasValue
                    ? await _doctorRepo.GetByIdAsync(request.DoctorId.Value)
                    : null;
                if (doctor == null || !doctor.IsActive)
                    throw new InvalidOperationException("Please select a valid doctor.");

                lead.HasDoctor = true;
                lead.DoctorId = doctor.Id;
                history.DoctorId = doctor.Id;
            }
            else if (request.Status == LeadStatus.Closed)
            {
                var closedReason = request.ClosedReasonId.HasValue
                    ? await _closedReasonRepo.GetByIdAsync(request.ClosedReasonId.Value)
                    : null;
                if (closedReason == null || !closedReason.IsActive)
                    throw new InvalidOperationException("Please select a valid closed reason.");

                lead.ClosedReasonId = closedReason.Id;
                history.ClosedReasonId = closedReason.Id;
            }
            else if (request.Status == LeadStatus.Pending)
            {
                if (string.IsNullOrWhiteSpace(request.Notes))
                    throw new InvalidOperationException("Please add notes for this update.");

                ApplyPendingContactInfoUpdate(lead, request, userId);
            }

            lead.Status = request.Status;
            _historyRepo.Add(history);
            await _leadRepo.SaveChangesAsync();

            await TryNotifyAsync(() => _notifier.LeadStatusChangedAsync(lead.Id, lead.Status.ToString()));

            return await ReloadActionResponse(lead.Id);
        }

        // Optional Name/CountryKey/PhoneNum/NickName/PaymentWay correction offered
        // alongside a Pending follow-up. Each field is null ("don't touch") unless
        // the caller explicitly supplies it. Logged as its own Edited entry
        // (separate from the follow-up's own note) only when something changed.
        private void ApplyPendingContactInfoUpdate(Lead lead, FollowUpLeadDTO request, string userId)
        {
            var newName = request.Name is not null ? LeadName(request.Name) : lead.Name;
            var newCountryKey = request.CountryKey is not null ? request.CountryKey.Trim() : lead.CountryKey;
            var newPhoneNum = request.PhoneNum is not null ? StripSpaces(request.PhoneNum) : lead.PhoneNum;
            var newNickName = request.NickName is not null
                ? (string.IsNullOrWhiteSpace(request.NickName) ? null : request.NickName.Trim())
                : lead.NickName;
            var newPaymentWay = request.PaymentWay ?? lead.PaymentWay;

            var changes = DescribeChanges(
                ("Name", lead.Name, newName),
                ("Country key", lead.CountryKey, newCountryKey),
                ("Phone", lead.PhoneNum, newPhoneNum),
                ("Nickname", lead.NickName, newNickName),
                ("Payment way", lead.PaymentWay?.ToString(), newPaymentWay?.ToString()));

            lead.Name = newName;
            lead.CountryKey = newCountryKey;
            lead.PhoneNum = newPhoneNum;
            lead.NickName = newNickName;
            lead.PaymentWay = newPaymentWay;

            if (changes.Count > 0)
            {
                _historyRepo.Add(new LeadHistory
                {
                    LeadId = lead.Id,
                    ActorId = userId,
                    Type = LeadActions.Edited,
                    Note = string.Join("; ", changes),
                    ActionDate = AppClock.Now
                });
            }
        }

        public async Task<LeadActionResponse> ReopenAsync(int id, string adminUserId)
        {
            var lead = await GetLeadOrThrow(id);

            if (lead.Status != LeadStatus.Success && lead.Status != LeadStatus.Closed)
                throw new InvalidOperationException("Only completed leads (Success or Closed) can be reopened.");

            lead.Status = LeadStatus.New;
            _historyRepo.Add(new LeadHistory
            {
                LeadId = lead.Id,
                ActorId = adminUserId,
                Type = LeadActions.ReOpened,
                ResultingStatus = LeadStatus.New,
                ActionDate = AppClock.Now
            });
            await _leadRepo.SaveChangesAsync();

            return await ReloadActionResponse(lead.Id);
        }

        // Up to 6 calls per lead. Logging the first call on a New lead moves it
        // to Pending; any other status (including an already-Pending lead) is
        // left untouched.
        public async Task<LeadActionResponse> LogCallAsync(int id, string userId, LeadCallDTO request)
        {
            var lead = await GetLeadOrThrow(id);
            EnsureNotClosed(lead);

            var existingCount = await _callRepo.CountByLeadAsync(id);
            if (existingCount >= MaxCallsPerLead)
                throw new InvalidOperationException($"This lead already has the maximum of {MaxCallsPerLead} calls.");

            _callRepo.Add(new LeadCall
            {
                LeadId = lead.Id,
                ActorId = userId,
                Date = request.Date,
                Note = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim()
            });

            if (lead.Status == LeadStatus.New)
                lead.Status = LeadStatus.Pending;

            await _leadRepo.SaveChangesAsync();

            await TryNotifyAsync(() => _notifier.LeadStatusChangedAsync(lead.Id, lead.Status.ToString()));

            return await ReloadActionResponse(lead.Id);
        }

        public async Task<LeadActionResponse> MarkCallDoneAsync(int id, int callId, string userId)
        {
            await GetLeadOrThrow(id);

            var call = await _callRepo.GetByIdAsync(callId);
            if (call == null || call.LeadId != id)
                throw new InvalidOperationException("This call no longer exists.");
            if (call.IsDone)
                throw new InvalidOperationException("This call is already marked done.");

            call.IsDone = true;
            await _leadRepo.SaveChangesAsync();

            return await ReloadActionResponse(id);
        }

        // Admin-only: edits every base field of an existing lead, regardless of
        // status — a data-correction tool, deliberately bypasses EnsureNotClosed.
        public Task<LeadActionResponse> AdminUpdateLeadAsync(int id, string adminUserId, AdminUpdateLeadDTO request) =>
            UpdateLeadCoreAsync(id, adminUserId, request, notePrefix: null);

        // An Admin approving an employee's edit request (LeadEditRequestService):
        // the same edit, with the timeline entry naming the request. Recorded
        // even when nothing is left to change, so the approval is never silent.
        public Task<LeadActionResponse> ApplyApprovedEditAsync(int id, string adminUserId, AdminUpdateLeadDTO request, string notePrefix) =>
            UpdateLeadCoreAsync(id, adminUserId, request, notePrefix);

        private async Task<LeadActionResponse> UpdateLeadCoreAsync(int id, string adminUserId, AdminUpdateLeadDTO request, string? notePrefix)
        {
            // The lookup navigations feed the "old value" side of the change note.
            var lead = await GetLeadOrThrow(id, includeLookups: true);

            // Same rules as create: blank name = "No name", no spaces in the phone.
            request.Name = LeadName(request.Name);
            request.PhoneNum = StripSpaces(request.PhoneNum);

            var referalSource = await _referalSourceRepo.GetByIdAsync(request.ReferalId);
            if (referalSource == null || !referalSource.IsActive)
                throw new InvalidOperationException("Please select a valid referral source.");

            var procedure = await _procedureRepo.GetByIdAsync(request.ProcedureId);
            if (procedure == null || !procedure.IsActive)
                throw new InvalidOperationException("Please select a valid procedure.");

            int? doctorId = null;
            string? doctorName = null;
            if (request.DoctorId.HasValue)
            {
                var doctor = await _doctorRepo.GetByIdAsync(request.DoctorId.Value);
                if (doctor == null || !doctor.IsActive)
                    throw new InvalidOperationException("Please select a valid doctor.");
                doctorId = doctor.Id;
                doctorName = doctor.Name;
            }

            var changes = DescribeChanges(
                ("Name", lead.Name, request.Name),
                ("Country key", lead.CountryKey, request.CountryKey),
                ("Phone", lead.PhoneNum, request.PhoneNum),
                ("Nickname", lead.NickName, request.NickName),
                ("Referral source", lead.Referal?.Name, referalSource.Name),
                ("Procedure", lead.Procedure?.Name, procedure.Name),
                ("Payment way", lead.PaymentWay.ToString(), request.PaymentWay.ToString()),
                ("Doctor", lead.Doctor?.Name, doctorName),
                ("Description", lead.Description, request.Description));

            lead.Name = request.Name;
            lead.CountryKey = request.CountryKey;
            lead.PhoneNum = request.PhoneNum;
            lead.NickName = request.NickName;
            lead.ReferalId = referalSource.Id;
            lead.ProcedureId = procedure.Id;
            lead.PaymentWay = request.PaymentWay;
            lead.HasDoctor = request.HasDoctor;
            lead.DoctorId = doctorId;
            lead.Description = request.Description;

            if (changes.Count > 0 || notePrefix != null)
            {
                var note = string.Join("; ", changes);
                if (notePrefix != null)
                    note = changes.Count > 0 ? $"{notePrefix}: {note}" : $"{notePrefix} (nothing left to change)";
                _historyRepo.Add(new LeadHistory
                {
                    LeadId = lead.Id,
                    ActorId = adminUserId,
                    Type = LeadActions.Edited,
                    Note = note,
                    ActionDate = AppClock.Now
                });
            }

            await _leadRepo.SaveChangesAsync();
            return await ReloadActionResponse(lead.Id);
        }

        private static List<string> DescribeChanges(params (string Label, string? Old, string? New)[] fields)
        {
            var changes = new List<string>();
            foreach (var (label, oldValue, newValue) in fields)
            {
                var o = oldValue ?? "-";
                var n = newValue ?? "-";
                if (o != n) changes.Add($"{label}: \"{o}\" -> \"{n}\"");
            }
            return changes;
        }

        public async Task<List<AssignableUserResponse>> GetActiveUsersAsync()
        {
            var users = await _userRepo.GetActiveUserNamesAsync();
            return users
                .Select(u => new AssignableUserResponse { Id = u.Id, Username = u.UserName })
                .ToList();
        }

        public async Task<QueueCountsResponse> GetQueueCountsAsync(string userId)
        {
            var (all, today, mine, unassigned, closed) = await _leadRepo.GetQueueCountsAsync(userId);
            return new QueueCountsResponse { All = all, Today = today, Mine = mine, Unassigned = unassigned, Closed = closed };
        }

        public Task<DashboardKpiDTO> GetDashboardKpisAsync() => CachedAsync("stats:kpis", async () =>
        {
            var now = AppClock.Now;
            var todayStart = now.Date;
            var tomorrowStart = todayStart.AddDays(1);
            var yesterdayStart = todayStart.AddDays(-1);
            var monthStart = new DateTime(now.Year, now.Month, 1);
            var nextMonthStart = monthStart.AddMonths(1);
            var priorMonthStart = monthStart.AddMonths(-1);
            var trendFrom = todayStart.AddDays(-6);

            // Two queries in total — one per source — covering the widest
            // window any tile needs (prior month start → next month start),
            // bucketed per day; every count, delta and trend below is summed
            // from those buckets in memory. Previously 3 queries per tile.
            var rangeFrom = priorMonthStart < trendFrom ? priorMonthStart : trendFrom;
            var leadsDaily = await _leadRepo.GetCreatedDailyCountsAsync(rangeFrom, nextMonthStart);
            var successDaily = await _historyRepo.GetSucceededDailyCountsAsync(rangeFrom, nextMonthStart);

            return new DashboardKpiDTO
            {
                LeadsMonth = BuildKpi(leadsDaily, monthStart, nextMonthStart, priorMonthStart, monthStart, trendFrom, tomorrowStart),
                LeadsToday = BuildKpi(leadsDaily, todayStart, tomorrowStart, yesterdayStart, todayStart, trendFrom, tomorrowStart),
                SuccessMonth = BuildKpi(successDaily, monthStart, nextMonthStart, priorMonthStart, monthStart, trendFrom, tomorrowStart),
                SuccessToday = BuildKpi(successDaily, todayStart, tomorrowStart, yesterdayStart, todayStart, trendFrom, tomorrowStart)
            };
        });

        private static int SumRange(Dictionary<DateTime, int> daily, DateTime from, DateTime toExclusive)
        {
            var sum = 0;
            foreach (var (day, count) in daily)
                if (day >= from && day < toExclusive) sum += count;
            return sum;
        }

        private static KpiMetricDTO BuildKpi(
            Dictionary<DateTime, int> daily,
            DateTime currentFrom, DateTime currentTo,
            DateTime priorFrom, DateTime priorTo,
            DateTime trendFrom, DateTime trendTo)
        {
            var current = SumRange(daily, currentFrom, currentTo);
            var prior = SumRange(daily, priorFrom, priorTo);

            var trend = new List<int>();
            for (var day = trendFrom; day < trendTo; day = day.AddDays(1))
                trend.Add(daily.GetValueOrDefault(day, 0));

            var deltaPercent = prior == 0 ? (current == 0 ? 0 : 100) : Math.Round((double)(current - prior) / prior * 100, 1);
            var direction = current == prior ? "flat" : (current > prior ? "up" : "down");

            return new KpiMetricDTO { Value = current, DeltaPercent = deltaPercent, Direction = direction, Trend = trend };
        }

        // "all" (the default), "month" or "today" — anything unrecognised is
        // treated as all-time rather than silently falling into a date window
        // the caller never asked for.
        public Task<List<EmployeeCaseCountDTO>> GetEmployeeCaseCountsAsync(string period)
        {
            var normalized = period == "today" ? "today" : period == "month" ? "month" : "all";
            return CachedAsync($"stats:employee-cases:{normalized}", () => LoadEmployeeCaseCountsAsync(normalized));
        }

        private async Task<List<EmployeeCaseCountDTO>> LoadEmployeeCaseCountsAsync(string period)
        {
            List<(string UserId, string? Username, int Total, int Success, int Closed)> counts;

            if (period == "all")
            {
                // Reuse the all-time per-creator grouping the admin stats
                // already run, rather than inventing a date range wide enough
                // to mean "everything".
                counts = await _leadRepo.GetLeadCountsByCreatorAsync();
            }
            else
            {
                var now = AppClock.Now;
                var from = period == "today" ? now.Date : new DateTime(now.Year, now.Month, 1);
                var to = period == "today" ? from.AddDays(1) : from.AddMonths(1);
                counts = await _leadRepo.GetCreatedCountsByUserInRangeAsync(from, to);
            }

            return counts
                .Select(c => new EmployeeCaseCountDTO
                {
                    UserId = c.UserId,
                    Username = c.Username ?? "Unknown",
                    Count = c.Total,
                    Success = c.Success,
                    Closed = c.Closed
                })
                .OrderByDescending(c => c.Count)
                .ToList();
        }

        public Task<LeadStatusBandDTO> GetStatusBandAsync() => CachedAsync("stats:status-band", async () =>
        {
            var statusCounts = await _leadRepo.GetStatusCountsAsync();
            return new LeadStatusBandDTO
            {
                Total = statusCounts.Values.Sum(),
                Statuses = statusCounts.Select(kv => new LeadStatusCountDTO { Status = kv.Key.ToString(), Count = kv.Value }).ToList()
            };
        });

        public Task<List<ReferralSourceStatDTO>> GetLeadSourcesAsync() => CachedAsync("stats:sources", async () =>
        {
            var total = await _leadRepo.CountAllAsync();
            var refCounts = await _leadRepo.GetReferralSourceCountsAsync();
            var allSources = await _referalSourceRepo.GetAllAsync();

            return allSources
                .Where(r => refCounts.ContainsKey(r.Id))
                .Select(r => new ReferralSourceStatDTO
                {
                    Name = r.Name!,
                    Count = refCounts[r.Id],
                    Percent = total > 0 ? Math.Round((double)refCounts[r.Id] / total * 100, 1) : 0
                })
                .OrderByDescending(r => r.Count)
                .ToList();
        });

        public Task<AdminStatsDTO> GetStatsAsync() => CachedAsync("stats:admin", async () =>
        {
            var total = await _leadRepo.CountAllAsync();
            var statusCounts = await _leadRepo.GetStatusCountsAsync();
            var refCounts = await _leadRepo.GetReferralSourceCountsAsync();
            var allSources = await _referalSourceRepo.GetAllAsync();
            var creatorCounts = await _leadRepo.GetLeadCountsByCreatorAsync();

            var successCount = statusCounts.GetValueOrDefault(LeadStatus.Success);
            var closedCount = statusCounts.GetValueOrDefault(LeadStatus.Closed);

            var refStats = allSources
                .Where(r => refCounts.ContainsKey(r.Id))
                .Select(r => new ReferralSourceStatDTO
                {
                    Name = r.Name!,
                    Count = refCounts[r.Id],
                    Percent = total > 0 ? Math.Round((double)refCounts[r.Id] / total * 100, 1) : 0
                })
                .OrderByDescending(r => r.Count)
                .ToList();

            var empStats = creatorCounts
                .Select(c => new EmployeeStatDTO
                {
                    UserId = c.UserId,
                    Username = c.Username ?? "Unknown",
                    TotalCreated = c.Total,
                    SuccessCount = c.Success,
                    ClosedCount = c.Closed,
                    Percent = total > 0 ? Math.Round((double)c.Total / total * 100, 1) : 0
                })
                .OrderByDescending(e => e.TotalCreated)
                .ToList();

            return new AdminStatsDTO
            {
                TotalLeads = total,
                SuccessCount = successCount,
                ClosedCount = closedCount,
                SuccessPercent = total > 0 ? Math.Round((double)successCount / total * 100, 1) : 0,
                ClosedPercent = total > 0 ? Math.Round((double)closedCount / total * 100, 1) : 0,
                ReferralSources = refStats,
                Employees = empStats
            };
        });

        public async Task<HospitalManagerStatsDTO> GetHospitalManagerStatsAsync(DateTime? from, DateTime? to)
        {
            var statusCounts = await _leadRepo.GetStatusCountsAsync(from, to);
            var procedureCounts = await _leadRepo.GetLeadCountsByProcedureAsync(from, to);
            var doctorStatsRaw = await _leadRepo.GetDoctorStatsWithProceduresAsync(from, to);

            var allDoctors = await _doctorRepo.GetAllAsync();
            var allProcedures = await _procedureRepo.GetAllAsync();
            var allProceduresDict = allProcedures.ToDictionary(p => p.Id, p => p.Name ?? "Unknown");

            var total = statusCounts.Values.Sum();
            var pendingCount = statusCounts.GetValueOrDefault(LeadStatus.Pending);
            var waitingCount = statusCounts.GetValueOrDefault(LeadStatus.Waiting);
            var successCount = statusCounts.GetValueOrDefault(LeadStatus.Success);
            var closedCount = statusCounts.GetValueOrDefault(LeadStatus.Closed);

            var doctorStats = doctorStatsRaw.Select(d => new GroupStatDTO
            {
                Id = d.DoctorId,
                Name = allDoctors.FirstOrDefault(x => x.Id == d.DoctorId)?.Name ?? "Unknown",
                TotalLeads = d.Total,
                PendingCount = d.Pending,
                WaitingCount = d.Waiting,
                SuccessCount = d.Success,
                ClosedCount = d.Closed,
                SuccessRate = d.Total > 0 ? Math.Round((double)d.Success / d.Total * 100, 1) : 0,
                Procedures = d.Procedures.Select(p => new DoctorProcedureStatDTO
                {
                    ProcedureId = p.ProcedureId,
                    ProcedureName = allProceduresDict.GetValueOrDefault(p.ProcedureId, "Unknown"),
                    Count = p.Count,
                    Percent = d.Total > 0 ? Math.Round((double)p.Count / d.Total * 100, 1) : 0
                }).ToList()
            }).OrderByDescending(d => d.TotalLeads).ToList();

            var procedureStats = procedureCounts
                .Select(p => new GroupStatDTO
                {
                    Id = p.ProcedureId,
                    Name = allProceduresDict.GetValueOrDefault(p.ProcedureId, "Unknown"),
                    TotalLeads = p.Total,
                    PendingCount = p.Pending,
                    WaitingCount = p.Waiting,
                    SuccessCount = p.Success,
                    ClosedCount = p.Closed,
                    SuccessRate = p.Total > 0 ? Math.Round((double)p.Success / p.Total * 100, 1) : 0
                })
                .OrderByDescending(p => p.TotalLeads)
                .ToList();

            return new HospitalManagerStatsDTO
            {
                From = from,
                To = to,
                TotalLeads = total,
                PendingCount = pendingCount,
                WaitingCount = waitingCount,
                SuccessCount = successCount,
                ClosedCount = closedCount,
                PendingPercent = total > 0 ? Math.Round((double)pendingCount / total * 100, 1) : 0,
                WaitingPercent = total > 0 ? Math.Round((double)waitingCount / total * 100, 1) : 0,
                SuccessPercent = total > 0 ? Math.Round((double)successCount / total * 100, 1) : 0,
                ClosedPercent = total > 0 ? Math.Round((double)closedCount / total * 100, 1) : 0,
                Doctors = doctorStats,
                Procedures = procedureStats
            };
        }

        public async Task<DoctorLeadExportDTO?> GetDoctorLeadExportAsync(int doctorId, DateTime? from, DateTime? to)
        {
            var doctor = await _doctorRepo.GetByIdAsync(doctorId);
            if (doctor == null)
                return null;

            var leads = await _leadRepo.GetByDoctorAsync(doctorId, from, to);
            var followUpsByLead = (await _historyRepo.GetFollowUpsForDoctorAsync(doctorId, from, to))
                .GroupBy(h => h.LeadId)
                .ToDictionary(g => g.Key, g => g.Select(FormatFollowUpLine).ToList());

            return new DoctorLeadExportDTO
            {
                DoctorName = doctor.Name ?? "Unknown",
                Leads = leads.Select(l => new DoctorLeadExportRowDTO
                {
                    PatientName = l.Name,
                    Status = l.Status.ToString(),
                    Procedure = l.ProcedureName,
                    ReferralSource = l.ReferalName,
                    CreatedByName = l.CreatedByName,
                    ClaimedByName = l.ClaimedByName,
                    CreatedDate = l.CreatedDate,
                    FollowUpNotes = followUpsByLead.GetValueOrDefault(l.Id, new List<string>())
                }).ToList()
            };
        }

        private static string FormatFollowUpLine(LeadFollowUpRow history)
        {
            var date = (history.ActionDate ?? history.CreatedAt).ToString("yyyy-MM-dd");
            var actor = history.ActorName ?? "?";
            var status = history.ResultingStatus?.ToString() ?? "?";
            var note = string.IsNullOrWhiteSpace(history.Note) ? "" : $": {history.Note}";
            return $"[{date}] {actor} -> {status}{note}";
        }

        private async Task<Lead> GetLeadOrThrow(int id, bool includeLookups = false)
        {
            var lead = await _leadRepo.GetLeadByIdAsync(id, includeLookups);
            if (lead == null)
                throw new InvalidOperationException("This lead no longer exists.");
            return lead;
        }

        // A completed lead (Success/Closed) is locked — only an admin Reopen can act on it.
        private static void EnsureNotClosed(Lead lead)
        {
            if (lead.Status == LeadStatus.Success || lead.Status == LeadStatus.Closed)
                throw new InvalidOperationException("This lead is closed. An admin must re-open it before any further action.");
        }

        // Every mutation flow (claim / follow-up / reopen / admin update / log
        // call / mark done) ends here after its SaveChangesAsync, so this is
        // also where the dashboard aggregate cache is dropped.
        private async Task<LeadActionResponse> ReloadActionResponse(int id)
        {
            InvalidateStats();
            var lead = await _leadRepo.GetLeadDetailAsync(id);
            return new LeadActionResponse { Success = true, Lead = await ToDetailAsync(lead!) };
        }

        // Real-time push is best-effort — a hub failure must not surface as an
        // error on an already-committed write.
        private static async Task TryNotifyAsync(Func<Task> notify)
        {
            try { await notify(); }
            catch { /* best-effort only */ }
        }

        private static LeadListItemResponse ToListItem(LeadListRow row) => new()
        {
            Id = row.Id,
            Name = row.Name,
            CountryKey = row.CountryKey,
            PhoneNum = row.PhoneNum,
            NickName = row.NickName,
            Status = row.Status,
            CreatedByName = row.CreatedByName,
            ClaimedByName = row.ClaimedByName,
            CreatedDate = row.CreatedDate,
            ReferalName = row.ReferalName,
            ProcedureName = row.ProcedureName,
            DoctorName = row.DoctorName,
            PaymentWay = row.PaymentWay,
            ClosedReason = row.ClosedReasonName,
            LastCallDate = row.LastCallDate,
            LastCallNote = row.LastCallNote
        };

        private async Task<LeadDetailResponse> ToDetailAsync(LeadDetailRow lead)
        {
            var history = await _historyRepo.GetByLeadAsync(lead.Id);
            var calls = await _callRepo.GetByLeadAsync(lead.Id);
            var pendingEdit = await _editRequestRepo.GetPendingIdForLeadAsync(lead.Id);

            return new LeadDetailResponse
            {
                Id = lead.Id,
                Name = lead.Name,
                CountryKey = lead.CountryKey,
                PhoneNum = lead.PhoneNum,
                NickName = lead.NickName,
                Description = lead.Description,
                Status = lead.Status,
                PaymentWay = lead.PaymentWay,
                HasDoctor = lead.HasDoctor,
                DoctorId = lead.DoctorId,
                DoctorName = lead.DoctorName,
                AppointmentDate = lead.AppointmentDate,
                ClinicSignature = lead.ClinicSignature,
                ReferalId = lead.ReferalId,
                ReferalName = lead.ReferalName,
                ProcedureId = lead.ProcedureId,
                ProcedureName = lead.ProcedureName,
                CreatedByName = lead.CreatedByName,
                ClaimedByName = lead.ClaimedByName,
                CreatedDate = lead.CreatedDate,
                ClosedReason = lead.ClosedReasonName,
                PendingEditRequestId = pendingEdit,
                History = history.Select(h => new LeadHistoryResponse
                {
                    Id = h.Id,
                    Type = h.Type.ToString(),
                    ResultingStatus = h.ResultingStatus?.ToString(),
                    ActorName = h.ActorName,
                    ActionDate = h.ActionDate,
                    DoctorName = h.DoctorName,
                    ClosedReasonName = h.ClosedReasonName,
                    Note = h.Note,
                    CreatedAt = h.CreatedAt
                }).ToList(),
                Calls = calls.Select(c => new LeadCallResponse
                {
                    Id = c.Id,
                    Date = c.Date,
                    Note = c.Note,
                    IsDone = c.IsDone,
                    ActorName = c.ActorName,
                    CreatedAt = c.CreatedAt
                }).ToList()
            };
        }
    }
}
