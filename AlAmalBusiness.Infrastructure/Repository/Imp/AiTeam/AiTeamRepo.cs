using AlAmalBusiness.DbContext.Infrastructure;
using AlAmalBusiness.Domain.Constants;
using AlAmalBusiness.Domain.IRepositories.AiTeam;
using AlAmalBusiness.Domain.Models.AiTeam;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace AlAmalBusiness.Infrastructure.Repository.Imp.AiTeam
{
    public class AiTeamRepo : IAiTeamRepo
    {
        private readonly AppDbContext _context;

        public AiTeamRepo(AppDbContext context)
        {
            _context = context;
        }

        // The single settings row, created with defaults on first read.
        public async Task<AiTeamSettings> GetSettingsAsync()
        {
            var settings = await _context.AiTeamSettings.FirstOrDefaultAsync(s => s.Id == 1);
            if (settings != null) return settings;
            settings = new AiTeamSettings { Id = 1, ClinicBrief = DefaultBrief };
            _context.AiTeamSettings.Add(settings);
            await _context.SaveChangesAsync();
            return settings;
        }

        public async Task SaveSettingsAsync(AiTeamSettings settings)
        {
            settings.UpdatedAt = AppClock.Now;
            await _context.SaveChangesAsync();
        }

        public Task<List<AiPost>> ListPostsAsync(AiPostStatus? status, int take)
        {
            var q = _context.AiPosts.AsNoTracking();
            if (status != null) q = q.Where(p => p.Status == status);
            return q.OrderByDescending(p => p.UpdatedAt).Take(take).ToListAsync();
        }

        public Task<AiPost?> GetPostAsync(int id) =>
            _context.AiPosts.AsNoTracking()
                .Include(p => p.Events.OrderBy(e => e.Id)).ThenInclude(e => e.Actor)
                .FirstOrDefaultAsync(p => p.Id == id);

        public Task<AiPost?> GetPostForUpdateAsync(int id) =>
            _context.AiPosts.FirstOrDefaultAsync(p => p.Id == id);

        public async Task<Dictionary<AiPostStatus, int>> CountPostsByStatusAsync()
        {
            var rows = await _context.AiPosts.AsNoTracking()
                .GroupBy(p => p.Status)
                .Select(g => new { g.Key, Count = g.Count() })
                .ToListAsync();
            return rows.ToDictionary(r => r.Key, r => r.Count);
        }

        public async Task<List<string>> RecentPostTitlesAsync(int take) =>
            (await _context.AiPosts.AsNoTracking()
                .Where(p => p.Status != AiPostStatus.Rejected)
                .OrderByDescending(p => p.Id).Take(take)
                .Select(p => new { p.Title, p.Procedure }).ToListAsync())
            .Select(p => string.IsNullOrEmpty(p.Procedure) ? p.Title : $"{p.Title} ({p.Procedure})")
            .ToList();

        public Task<List<AiPost>> ListPostsOfRunAsync(int runId) =>
            _context.AiPosts.AsNoTracking().Where(p => p.RunId == runId).OrderBy(p => p.Id).ToListAsync();

        public async Task AddPostAsync(AiPost post)
        {
            _context.AiPosts.Add(post);
            await _context.SaveChangesAsync();
        }

        public async Task AddEventAsync(AiPostEvent evt)
        {
            _context.AiPostEvents.Add(evt);
            await _context.SaveChangesAsync();
        }

        public Task SaveChangesAsync() => _context.SaveChangesAsync();

        public Task<AiAnalysis?> GetLatestAnalysisAsync(AiAnalysisKind kind) =>
            _context.AiAnalyses.AsNoTracking().Where(a => a.Kind == kind).OrderByDescending(a => a.Id).FirstOrDefaultAsync();

        public Task<AiAnalysis?> GetAnalysisAsync(int id) =>
            _context.AiAnalyses.AsNoTracking().FirstOrDefaultAsync(a => a.Id == id);

        // ---------- competitors ----------

        public Task<List<AiCompetitor>> ListCompetitorsAsync(bool activeOnly)
        {
            var q = _context.AiCompetitors.AsNoTracking();
            if (activeOnly) q = q.Where(c => c.IsActive);
            return q.OrderByDescending(c => c.IsActive).ThenBy(c => c.Name).ToListAsync();
        }

        public Task<AiCompetitor?> GetCompetitorForUpdateAsync(int id) =>
            _context.AiCompetitors.FirstOrDefaultAsync(c => c.Id == id);

        public Task<bool> CompetitorNameExistsAsync(string name, int? exceptId) =>
            _context.AiCompetitors.AnyAsync(c => c.Name == name && c.Id != exceptId);

        public async Task AddCompetitorAsync(AiCompetitor competitor)
        {
            _context.AiCompetitors.Add(competitor);
            await _context.SaveChangesAsync();
        }

        // ---------- background runs ----------

        public Task<AiRun?> GetLatestImageRunAsync(int postId) =>
            _context.AiRuns.AsNoTracking().Include(r => r.TriggeredBy)
                .Where(r => r.Kind == AiRunKind.Image && r.PostId == postId)
                .OrderByDescending(r => r.Id).FirstOrDefaultAsync();

        public async Task<bool> TryAddRunAsync(AiRun run)
        {
            _context.AiRuns.Add(run);
            try
            {
                await _context.SaveChangesAsync();
                return true;
            }
            catch (DbUpdateException) when (run.IsScheduled)
            {
                // The filtered unique index on (Kind, Day): already claimed.
                _context.Entry(run).State = EntityState.Detached;
                return false;
            }
        }

        public Task<AiRun?> GetRunAsync(int id) =>
            _context.AiRuns.AsNoTracking().Include(r => r.TriggeredBy).FirstOrDefaultAsync(r => r.Id == id);

        public Task<AiRun?> GetRunForUpdateAsync(int id) =>
            _context.AiRuns.FirstOrDefaultAsync(r => r.Id == id);

        public Task<List<AiRun>> ListRunsAsync(AiRunKind kind, int take) =>
            _context.AiRuns.AsNoTracking().Include(r => r.TriggeredBy)
                .Where(r => r.Kind == kind)
                .OrderByDescending(r => r.Id).Take(take).ToListAsync();

        public Task<bool> HasActiveRunAsync(AiRunKind kind, DateTime startedAfter) =>
            _context.AiRuns.AnyAsync(r => r.Kind == kind
                && (r.Status == AiRunStatus.Queued || r.Status == AiRunStatus.Running)
                && r.CreatedAt >= startedAfter);

        public Task<bool> ScheduledRunExistsAsync(AiRunKind kind, DateTime day) =>
            _context.AiRuns.AnyAsync(r => r.Kind == kind && r.IsScheduled && r.Day == day);

        // ---------- publishing ----------

        public async Task<bool> TryMovePostStatusAsync(int id, AiPostStatus from, AiPostStatus to)
        {
            var now = AppClock.Now;
            var n = await _context.AiPosts
                .Where(p => p.Id == id && p.Status == from)
                .ExecuteUpdateAsync(u => u
                    .SetProperty(p => p.Status, to)
                    .SetProperty(p => p.UpdatedAt, now));
            return n == 1;
        }

        public Task<List<int>> DuePostIdsAsync(DateTime now, int take) =>
            _context.AiPosts.AsNoTracking()
                .Where(p => p.Status == AiPostStatus.Scheduled && p.ScheduledFor != null && p.ScheduledFor <= now)
                .OrderBy(p => p.ScheduledFor)
                .Select(p => p.Id)
                .Take(take)
                .ToListAsync();

        public Task<int> ResetStalePublishingAsync(DateTime updatedBefore) =>
            _context.AiPosts
                .Where(p => p.Status == AiPostStatus.Publishing && p.UpdatedAt < updatedBefore)
                .ExecuteUpdateAsync(u => u
                    .SetProperty(p => p.Status, AiPostStatus.Ready)
                    .SetProperty(p => p.ScheduledFor, (DateTime?)null)
                    .SetProperty(p => p.PublishError, "Publishing was interrupted (the server restarted). Check Instagram and Facebook before posting again: it may already be live.")
                    .SetProperty(p => p.UpdatedAt, AppClock.Now));

        public async Task SavePostImageAsync(AiPostImage image)
        {
            await _context.AiPostImages.Where(i => i.PostId == image.PostId).ExecuteDeleteAsync();
            _context.AiPostImages.Add(image);
            await _context.SaveChangesAsync();
        }

        public Task<AiPostImage?> GetPostImageAsync(Guid key) =>
            _context.AiPostImages.AsNoTracking().FirstOrDefaultAsync(i => i.Key == key);

        public Task<List<AiTemplateRow>> GetTemplatesAsync() =>
            _context.AiTemplates.AsNoTracking()
                .OrderByDescending(t => t.IsDefault).ThenByDescending(t => t.IsActive).ThenByDescending(t => t.Id)
                .Select(t => new AiTemplateRow
                {
                    Id = t.Id,
                    Name = t.Name,
                    Notes = t.Notes,
                    Key = t.Key,
                    HasLogo = t.HasLogo,
                    IsDefault = t.IsDefault,
                    IsActive = t.IsActive,
                    Source = t.Source,
                    ParentId = t.ParentId,
                    CreatedByName = t.CreatedBy == null ? null : (t.CreatedBy.FullName != "" ? t.CreatedBy.FullName : t.CreatedBy.UserName),
                    CreatedAt = t.CreatedAt,
                    PostCount = _context.AiPosts.Count(p => p.TemplateId == t.Id),
                })
                .ToListAsync();

        public Task<AiTemplate?> GetTemplateAsync(int id) =>
            _context.AiTemplates.FirstOrDefaultAsync(t => t.Id == id);

        public Task<AiTemplate?> GetDefaultTemplateAsync() =>
            _context.AiTemplates.AsNoTracking().FirstOrDefaultAsync(t => t.IsDefault && t.IsActive);

        public async Task AddTemplateAsync(AiTemplate template)
        {
            _context.AiTemplates.Add(template);
            await _context.SaveChangesAsync();
            if (template.IsDefault) await ClearDefaultTemplateAsync(template.Id);
        }

        public Task ClearDefaultTemplateAsync(int exceptId) =>
            _context.AiTemplates.Where(t => t.IsDefault && t.Id != exceptId)
                .ExecuteUpdateAsync(u => u.SetProperty(t => t.IsDefault, false));

        public async Task DeleteTemplateAsync(AiTemplate template)
        {
            _context.AiTemplates.Remove(template);
            await _context.SaveChangesAsync();
        }

        public Task<int> FailStaleRunsAsync(DateTime createdBefore) =>
            _context.AiRuns
                .Where(r => (r.Status == AiRunStatus.Queued || r.Status == AiRunStatus.Running) && r.CreatedAt < createdBefore)
                .ExecuteUpdateAsync(u => u
                    .SetProperty(r => r.Status, AiRunStatus.Failed)
                    .SetProperty(r => r.Error, "Stopped: the server restarted before it finished. Run it again.")
                    .SetProperty(r => r.FinishedAt, AppClock.Now));

        public async Task AddAnalysisAsync(AiAnalysis analysis)
        {
            _context.AiAnalyses.Add(analysis);
            await _context.SaveChangesAsync();
        }

        // ---------- talking with Reem, decisions ----------

        public Task<List<AiAnalysisMessageRow>> GetAnalysisMessagesAsync(int analysisId) =>
            _context.AiAnalysisMessages.AsNoTracking()
                .Where(m => m.AnalysisId == analysisId)
                .OrderBy(m => m.Id)
                .Select(m => new AiAnalysisMessageRow
                {
                    Id = m.Id,
                    FromOwner = m.FromOwner,
                    ActorName = m.Actor == null ? null : m.Actor.FullName ?? m.Actor.UserName,
                    Text = m.Text,
                    ProposalsJson = m.ProposalsJson,
                    CreatedAt = m.CreatedAt,
                })
                .ToListAsync();

        public async Task AddAnalysisMessageAsync(AiAnalysisMessage message)
        {
            _context.AiAnalysisMessages.Add(message);
            await _context.SaveChangesAsync();
        }

        public Task<AiRun?> GetRunOfAnalysisAsync(int analysisId) =>
            _context.AiRuns.AsNoTracking().Where(r => r.AnalysisId == analysisId).OrderByDescending(r => r.Id).FirstOrDefaultAsync();

        public Task<List<AiDecisionRow>> ListActiveDecisionsAsync() =>
            _context.AiDecisions.AsNoTracking()
                .Where(d => d.IsActive)
                .OrderBy(d => d.Id)
                .Select(d => new AiDecisionRow
                {
                    Id = d.Id,
                    Member = d.Member,
                    Text = d.Text,
                    AnalysisId = d.AnalysisId,
                    MessageId = d.MessageId,
                    ProposalIndex = d.ProposalIndex,
                    CreatedByName = d.CreatedBy == null ? null : d.CreatedBy.FullName ?? d.CreatedBy.UserName,
                    CreatedAt = d.CreatedAt,
                })
                .ToListAsync();

        public Task<AiDecision?> GetDecisionForUpdateAsync(int id) =>
            _context.AiDecisions.FirstOrDefaultAsync(d => d.Id == id);

        public async Task AddDecisionAsync(AiDecision decision)
        {
            _context.AiDecisions.Add(decision);
            await _context.SaveChangesAsync();
        }

        public async Task AddUsageAsync(AiUsage usage)
        {
            _context.AiUsages.Add(usage);
            await _context.SaveChangesAsync();
        }

        public async Task<decimal> SpentSinceAsync(DateTime from) =>
            await _context.AiUsages.Where(u => u.CreatedAt >= from).SumAsync(u => (decimal?)u.CostUsd) ?? 0m;

        public async Task<List<AiMemberUsageRow>> UsageByMemberSinceAsync(DateTime from)
        {
            var rows = await _context.AiUsages.AsNoTracking()
                .Where(u => u.CreatedAt >= from)
                .GroupBy(u => u.Member)
                .Select(g => new { g.Key, Calls = g.Count(), Cost = g.Sum(u => u.CostUsd) })
                .ToListAsync();
            return rows.Select(r => new AiMemberUsageRow(r.Key, r.Calls, r.Cost)).ToList();
        }

        public Task<List<AiUsage>> RecentUsageAsync(int take) =>
            _context.AiUsages.AsNoTracking().OrderByDescending(u => u.Id).Take(take).ToListAsync();

        // Leads created in [from, toExclusive), plus the same length of time
        // before it for comparison. Deleted leads are already hidden by the
        // Leads query filter.
        public async Task<AiLeadStats> GetLeadStatsAsync(DateTime from, DateTime toExclusive)
        {
            var span = toExclusive - from;
            var prevFrom = from - span;

            var period = _context.Leads.AsNoTracking()
                .Where(l => l.CreatedDate >= from && l.CreatedDate < toExclusive);

            var stats = new AiLeadStats();

            var byStatus = await period.GroupBy(l => l.Status)
                .Select(g => new { g.Key, Count = g.Count() }).ToListAsync();
            stats.Total = byStatus.Sum(s => s.Count);
            stats.Successes = byStatus.Where(s => s.Key == LeadStatus.Success).Sum(s => s.Count);
            stats.Closed = byStatus.Where(s => s.Key == LeadStatus.Closed).Sum(s => s.Count);
            stats.StillOpen = stats.Total - stats.Successes - stats.Closed;

            var prev = await _context.Leads.AsNoTracking()
                .Where(l => l.CreatedDate >= prevFrom && l.CreatedDate < from)
                .GroupBy(l => 1)
                .Select(g => new { Total = g.Count(), Success = g.Count(l => l.Status == LeadStatus.Success) })
                .FirstOrDefaultAsync();
            stats.PreviousPeriodTotal = prev?.Total ?? 0;
            stats.PreviousPeriodSuccesses = prev?.Success ?? 0;

            stats.ByProcedure = (await period
                .GroupBy(l => l.Procedure!.Name)
                .Select(g => new { g.Key, Count = g.Count(), Success = g.Count(l => l.Status == LeadStatus.Success) })
                .OrderByDescending(g => g.Count).Take(15).ToListAsync())
                .Select(g => new AiLeadBucket(g.Key ?? "?", g.Count, g.Success)).ToList();

            stats.BySource = (await period
                .GroupBy(l => l.Referal!.Name)
                .Select(g => new { g.Key, Count = g.Count(), Success = g.Count(l => l.Status == LeadStatus.Success) })
                .OrderByDescending(g => g.Count).Take(15).ToListAsync())
                .Select(g => new AiLeadBucket(g.Key ?? "?", g.Count, g.Success)).ToList();

            stats.ClosedReasons = (await period
                .Where(l => l.Status == LeadStatus.Closed && l.ClosedReasonId != null)
                .GroupBy(l => l.ClosedReason!.Name)
                .Select(g => new { g.Key, Count = g.Count() })
                .OrderByDescending(g => g.Count).Take(10).ToListAsync())
                .Select(g => new AiLeadBucket(g.Key ?? "?", g.Count, 0)).ToList();

            // Weekday in memory: only the dates and statuses come back.
            var days = await period.Select(l => new { l.CreatedDate, l.Status }).ToListAsync();
            stats.ByWeekday = days
                .Where(d => d.CreatedDate != null)
                .GroupBy(d => (int)d.CreatedDate!.Value.DayOfWeek)
                .OrderBy(g => g.Key)
                .Select(g => new AiLeadBucket(g.Key.ToString(), g.Count(), g.Count(x => x.Status == LeadStatus.Success)))
                .ToList();

            return stats;
        }

        public async Task<AiChatbotLeadCounts> GetChatbotLeadCountsAsync(string userName, DateTime today, DateTime monthStart)
        {
            var userId = await _context.Users.AsNoTracking()
                .Where(u => u.UserName == userName)
                .Select(u => u.Id).FirstOrDefaultAsync();
            if (userId == null) return new AiChatbotLeadCounts(false, 0, 0, 0);

            var counts = await _context.Leads.AsNoTracking()
                .Where(l => l.CreatedById == userId && l.CreatedDate >= monthStart)
                .GroupBy(l => 1)
                .Select(g => new
                {
                    Month = g.Count(),
                    Today = g.Count(l => l.CreatedDate >= today),
                    Success = g.Count(l => l.Status == LeadStatus.Success),
                })
                .FirstOrDefaultAsync();
            return new AiChatbotLeadCounts(true, counts?.Today ?? 0, counts?.Month ?? 0, counts?.Success ?? 0);
        }

        // What the team knows about the hospital until an Admin edits it.
        // Taken from the hospital's website (the chatbot's knowledge base,
        // collected 2026-12-01).
        private const string DefaultBrief =
            "مستشفى الأمل للتوليد والجراحة النسائية — عمّان، جبل الحسين. مستشفى نسائي متخصص تأسس عام 1982، " +
            "حاصل على اعتماد مجلس اعتماد المؤسسات الصحية (HCAC). الشعار: \"من الأمل تبدأ الحياة\".\n" +
            "الأقسام والخدمات (وزّعي المنشورات عليها ولا تحصريها بالولادة):\n" +
            "- الولادة: ولادة طبيعية وقيصرية، متابعة الحمل عالي الخطورة، تخدير لتخفيف آلام الولادة، حضور الزوج للولادة.\n" +
            "- وحدة الإخصاب وأطفال الأنابيب (منذ 1994): IVF، الحقن المجهري ICSI و IMSI، التلقيح داخل الرحم IUI، " +
            "تجميد البويضات والأجنة والحيوانات المنوية، علاج عقم الرجال.\n" +
            "- الوراثة: الفحص الجيني للأجنة والاستشارة الوراثية.\n" +
            "- المختبر: مختبر شامل لكل الأعمار تابع لـ MedLabs، معتمد من CAP وحاصل على شهادات ISO.\n" +
            "- الأشعة التشخيصية: الماموغرام والكشف المبكر عن سرطان الثدي، ووحدة ترميم وتجميل الثدي.\n" +
            "- العناية الحثيثة لحديثي الولادة والخدّج (NICU) وقسم الأطفال.\n" +
            "- العمليات والجراحة النسائية، عيادات الاختصاص وطب الأسرة، التغذية، والطوارئ على مدار الساعة.\n" +
            "- الإقامة: درجة أولى، درجة أولى ممتاز، والإقامة الملكية.\n" +
            "النبرة: دافئة، مطمئنة، محترمة، بلهجة أردنية خفيفة أو عربية فصحى بسيطة. الجمهور نساء وعائلات في الأردن.\n" +
            "ممنوع: ذكر الأسعار، الوعود بنتائج طبية أو نسب نجاح، ذكر أسماء الأطباء، صور أو تفاصيل لمرضى حقيقيين، أي تشخيص.\n" +
            "كل منشور ينتهي بدعوة للتواصل عبر واتساب أو الاتصال بالمستشفى (06 500 5060، على مدار الساعة).";
    }
}
