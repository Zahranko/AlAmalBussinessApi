using AlAmalBusiness.Application.DTOs.Attendance;
using AlAmalBusiness.Application.Services.Interface.Attendance;
using AlAmalBusiness.Domain.Constants;
using AlAmalBusiness.Domain.IRepositories;
using AlAmalBusiness.Domain.IRepositories.Attendance;
using AlAmalBusiness.Domain.Models.Attendance;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace AlAmalBusiness.Application.Services.Imp.Attendance
{
    // Monthly attendance sheets: one per department per month, a row per
    // employee, a code per day. Each row's total is the sum of its codes'
    // hours and its shortage is that total minus the sheet's RequiredHours
    // (208 unless the sheet says otherwise).
    //
    // Scoping is the feedback rule: Admin reads every department, everyone
    // else the departments on their own token, and a sheet outside that set
    // answers 404, not 403.
    //
    // Two kinds of sheet, picked when the month is opened (NamesOnly): rows
    // that are AttendEmp users, or typed employee number + name. Only an
    // Admin may open a users sheet; a manager's month is always names.
    //
    // An AttendanceManager may do everything but delete, change the codes,
    // reopen a closed month or edit one — those are Admin's alone. Deletes
    // and reopen are gated on the controller; the closed-month rule lives
    // here because it depends on the sheet. (CanViewAll is Admin alone.)
    public class AttendanceService : IAttendanceService
    {
        private const decimal DefaultRequiredHours = 208;

        // A department is tens of people; this bounds one request.
        private const int MaxRowsPerSave = 1000;

        private readonly IAttendanceSheetRepo _sheets;
        private readonly IAttendanceRowRepo _rows;
        private readonly IAttendanceCodeRepo _codes;
        private readonly IDepartmentRepo _departments;

        public AttendanceService(
            IAttendanceSheetRepo sheets,
            IAttendanceRowRepo rows,
            IAttendanceCodeRepo codes,
            IDepartmentRepo departments)
        {
            _sheets = sheets;
            _rows = rows;
            _codes = codes;
            _departments = departments;
        }

        // ---------- sheets ----------

        public async Task<List<AttendanceSheetResponse>> GetSheetsAsync(int? year, int? month, int? departmentId, AttendanceActor actor)
        {
            var rows = await _sheets.GetAllAsync(new AttendanceSheetQuery
            {
                Year = year,
                Month = month,
                DepartmentId = departmentId,
                RestrictToDepartmentIds = VisibleDepartments(actor)
            });
            return rows.Select(ToResponse).ToList();
        }

        public async Task<AttendanceResult<OpenAttendanceSheetsResponse>> OpenSheetsAsync(OpenAttendanceSheetsDTO dto, AttendanceActor actor)
        {
            if (dto.Month is < 1 or > 12) return Failed<OpenAttendanceSheetsResponse>("Month must be between 1 and 12.");
            if (dto.Year is < 2000 or > 2100) return Failed<OpenAttendanceSheetsResponse>("Year isn't valid.");

            var required = dto.RequiredHours ?? DefaultRequiredHours;
            if (required is <= 0 or > 744) return Failed<OpenAttendanceSheetsResponse>("Required hours must be between 1 and 744.");

            var ids = (dto.DepartmentIds ?? new()).Distinct().ToList();
            if (ids.Count == 0) return Failed<OpenAttendanceSheetsResponse>("Pick at least one department.");

            // A department outside the caller's reach reads the same as one
            // that doesn't exist — the 404 rule, in words.
            var departments = (await _departments.GetActiveDepartmentsAsync()).ToDictionary(d => d.Id);
            foreach (var id in ids)
                if (!departments.ContainsKey(id) || !CanSee(id, actor))
                    return Failed<OpenAttendanceSheetsResponse>($"Department {id} doesn't exist or isn't one of yours.");

            // Only an Admin may open a sheet of AttendEmp users; a manager's
            // month is always typed names.
            var namesOnly = !actor.CanViewAll || (dto.NamesOnly ?? false);

            var open = await _sheets.GetOpenDepartmentIdsAsync(dto.Year, dto.Month, ids);
            var toOpen = ids.Where(id => !open.Contains(id)).ToList();

            if (toOpen.Count == 0)
                return Conflicted<OpenAttendanceSheetsResponse>($"{Title(dto.Year, dto.Month)} is already open for every department picked.");

            var created = new List<AttendanceSheet>();
            foreach (var departmentId in toOpen)
            {
                var sheet = new AttendanceSheet
                {
                    Year = dto.Year,
                    Month = dto.Month,
                    DepartmentId = departmentId,
                    RequiredHours = required,
                    NamesOnly = namesOnly,
                    CreatedById = actor.UserId,
                    CreatedAt = AppClock.Now
                };

                // The department's staff carry over from its previous sheet,
                // so a month starts with its names and only the days to fill.
                // Into a names sheet everyone comes as typed number + name;
                // into a users sheet only the rows that were users (a typed
                // name can't be matched to an account).
                var roster = await _sheets.GetLatestRosterAsync(departmentId, dto.Year, dto.Month);
                var order = 0;
                foreach (var (number, name, userId) in roster)
                {
                    if (!namesOnly && userId == null) continue;
                    sheet.Rows.Add(new AttendanceRow
                    {
                        UserId = namesOnly ? null : userId,
                        EmployeeNumber = number,
                        EmployeeName = name,
                        DisplayOrder = ++order,
                        CreatedAt = AppClock.Now
                    });
                }

                _sheets.Add(sheet);
                created.Add(sheet);
            }
            await _sheets.SaveChangesAsync();

            var opened = new List<AttendanceSheetResponse>();
            foreach (var sheet in created)
                opened.Add(ToResponse((await _sheets.GetRowAsync(sheet.Id))!));

            return Ok(new OpenAttendanceSheetsResponse
            {
                Opened = opened,
                AlreadyOpen = open.Select(id => departments[id].Name ?? id.ToString()).ToList()
            });
        }

        public async Task<AttendanceResult<AttendanceSheetResponse>> UpdateSheetAsync(int id, UpdateAttendanceSheetDTO dto, AttendanceActor actor)
        {
            var sheet = await _sheets.GetByIdAsync(id);
            if (sheet == null || !CanSee(sheet.DepartmentId, actor)) return Missing<AttendanceSheetResponse>();
            if (Locked(sheet, actor)) return Conflicted<AttendanceSheetResponse>(ClosedMessage);
            if (dto.RequiredHours is <= 0 or > 744) return Failed<AttendanceSheetResponse>("Required hours must be between 1 and 744.");

            sheet.RequiredHours = dto.RequiredHours;
            await _sheets.SaveChangesAsync();
            return Ok(ToResponse((await _sheets.GetRowAsync(id))!));
        }

        // A sheet opened for the wrong month or department by mistake. Once a
        // day is filled it is the record and stays.
        public async Task<AttendanceResult<bool>> DeleteSheetAsync(int id, AttendanceActor actor)
        {
            var sheet = await _sheets.GetByIdAsync(id);
            if (sheet == null || !CanSee(sheet.DepartmentId, actor)) return Missing<bool>();
            if (await _sheets.HasEntriesAsync(id))
                return Conflicted<bool>("Only a sheet with no days filled can be deleted — clear its days first.");

            _sheets.Remove(sheet);
            await _sheets.SaveChangesAsync();
            return Ok(true);
        }

        // Ends the month: read-only from here for everyone but an Admin.
        public async Task<AttendanceResult<AttendanceSheetResponse>> CloseSheetAsync(int id, AttendanceActor actor)
        {
            var sheet = await _sheets.GetByIdAsync(id);
            if (sheet == null || !CanSee(sheet.DepartmentId, actor)) return Missing<AttendanceSheetResponse>();
            if (sheet.IsClosed) return Conflicted<AttendanceSheetResponse>("This month is already closed.");

            sheet.IsClosed = true;
            sheet.ClosedAt = AppClock.Now;
            sheet.ClosedById = actor.UserId;
            await _sheets.SaveChangesAsync();
            return Ok(ToResponse((await _sheets.GetRowAsync(id))!));
        }

        // Admin only (the controller's gate).
        public async Task<AttendanceResult<AttendanceSheetResponse>> ReopenSheetAsync(int id, AttendanceActor actor)
        {
            var sheet = await _sheets.GetByIdAsync(id);
            if (sheet == null || !CanSee(sheet.DepartmentId, actor)) return Missing<AttendanceSheetResponse>();
            if (!sheet.IsClosed) return Conflicted<AttendanceSheetResponse>("This month isn't closed.");

            sheet.IsClosed = false;
            sheet.ClosedAt = null;
            sheet.ClosedById = null;
            await _sheets.SaveChangesAsync();
            return Ok(ToResponse((await _sheets.GetRowAsync(id))!));
        }

        // ---------- grid ----------

        public async Task<AttendanceGridResponse?> GetGridAsync(int id, AttendanceActor actor)
        {
            var sheet = await _sheets.GetRowAsync(id);
            if (sheet == null || !CanSee(sheet.DepartmentId, actor)) return null;

            var codes = (await _codes.GetAllAsync()).ToDictionary(c => c.Id);
            var rows = await _rows.GetGridAsync(id);
            var days = DateTime.DaysInMonth(sheet.Year, sheet.Month);

            var used = rows.SelectMany(r => r.Cells).Select(c => c.CodeId).ToHashSet();

            return new AttendanceGridResponse
            {
                Sheet = ToResponse(sheet),
                Codes = codes.Values
                    .Where(c => c.IsActive || used.Contains(c.Id))
                    .Select(AttendanceCodeService.ToDto)
                    .ToList(),
                Rows = rows.Select(r => ToRow(r.Id, r.UserId, r.EmployeeNumber, r.EmployeeName, r.DisplayOrder,
                    r.Cells.Select(c => (c.Day, c.CodeId)), days, sheet.RequiredHours, codes)).ToList()
            };
        }

        public async Task<AttendanceResult<List<AttendanceRowResult>>> SaveRowsAsync(int sheetId, List<SaveAttendanceRowDTO> rows, AttendanceActor actor)
        {
            var sheet = await _sheets.GetByIdAsync(sheetId);
            if (sheet == null || !CanSee(sheet.DepartmentId, actor)) return Missing<List<AttendanceRowResult>>();
            if (Locked(sheet, actor)) return Conflicted<List<AttendanceRowResult>>(ClosedMessage);
            if (rows.Count == 0) return Ok(new List<AttendanceRowResult>());
            if (rows.Count > MaxRowsPerSave)
                return Failed<List<AttendanceRowResult>>($"At most {MaxRowsPerSave} rows can be saved at once.");

            var days = DateTime.DaysInMonth(sheet.Year, sheet.Month);
            var codes = (await _codes.GetAllAsync()).ToDictionary(c => c.Id);

            var existing = (await _rows.GetForEditAsync(sheetId)).ToDictionary(r => r.Id);
            var employees = sheet.NamesOnly
                ? new Dictionary<string, AttendanceEmployeeRow>()
                : (await _rows.GetEmployeesAsync(sheet.DepartmentId)).ToDictionary(e => e.UserId);

            // A names sheet's employee numbers are its identity, so one number
            // appears once per sheet — tracked the same way as people.
            var numbers = sheet.NamesOnly
                ? existing.Values.Where(r => r.EmployeeNumber.Length > 0)
                    .GroupBy(r => r.EmployeeNumber, StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase)
                : new Dictionary<string, AttendanceRow>(StringComparer.OrdinalIgnoreCase);

            // Which row each person is right now, updated as the batch
            // applies, so two rows of one save can't end up the same person.
            var people = existing.Values.Where(r => r.UserId != null).ToDictionary(r => r.UserId!, r => r);
            var nextOrder = existing.Values.Select(r => r.DisplayOrder).DefaultIfEmpty(0).Max();

            var results = new List<(AttendanceRowResult Result, AttendanceRow? Row)>();
            foreach (var dto in rows)
            {
                var result = new AttendanceRowResult { ClientKey = dto.ClientKey, Id = dto.Id };

                AttendanceRow? row = null;
                if (dto.Id is { } id && !existing.TryGetValue(id, out row))
                {
                    result.Error = "This row no longer exists — it may have been deleted.";
                    results.Add((result, null));
                    continue;
                }

                var error = Check(dto, row, sheet.NamesOnly, days, codes, employees, people, numbers,
                    out var userId, out var number, out var name, out var cells);
                if (error != null)
                {
                    result.Error = error;
                    results.Add((result, null));
                    continue;
                }

                if (row == null)
                {
                    row = new AttendanceRow
                    {
                        SheetId = sheet.Id,
                        DisplayOrder = dto.DisplayOrder ?? ++nextOrder,
                        CreatedAt = AppClock.Now
                    };
                    _rows.Add(row);
                }
                else
                {
                    if (row.UserId != null) people.Remove(row.UserId);
                    if (dto.DisplayOrder.HasValue) row.DisplayOrder = dto.DisplayOrder.Value;
                    row.UpdatedAt = AppClock.Now;
                }

                row.UserId = userId;
                row.EmployeeNumber = number;
                row.EmployeeName = name;
                if (userId != null) people[userId] = row;
                if (sheet.NamesOnly)
                {
                    foreach (var key in numbers.Where(n => n.Value == row).Select(n => n.Key).ToList())
                        numbers.Remove(key);
                    if (number.Length > 0) numbers[number] = row;
                }
                ApplyCells(row, cells);

                results.Add((result, row));
            }

            // A row that failed was never touched (Check runs before any
            // copy), so this commits only the good ones.
            await _rows.SaveChangesAsync();

            return Ok(results.Select(x =>
            {
                if (x.Row != null)
                {
                    x.Result.Id = x.Row.Id;
                    x.Result.Row = ToRow(x.Row.Id, x.Row.UserId, x.Row.EmployeeNumber, x.Row.EmployeeName, x.Row.DisplayOrder,
                        x.Row.Entries.Select(e => (e.Day, e.CodeId)), days, sheet.RequiredHours, codes);
                }
                return x.Result;
            }).ToList());
        }

        public async Task<AttendanceResult<bool>> DeleteRowAsync(int id, AttendanceActor actor)
        {
            var row = await _rows.GetByIdAsync(id);
            if (row == null) return Missing<bool>();

            var sheet = await _sheets.GetByIdAsync(row.SheetId);
            if (sheet == null || !CanSee(sheet.DepartmentId, actor)) return Missing<bool>();
            if (Locked(sheet, actor)) return Conflicted<bool>(ClosedMessage);

            _rows.Remove(row);
            await _rows.SaveChangesAsync();
            return Ok(true);
        }

        // ---------- people ----------

        public async Task<List<AttendanceEmployeeResponse>?> GetEmployeesAsync(int sheetId, AttendanceActor actor)
        {
            var sheet = await _sheets.GetByIdAsync(sheetId);
            if (sheet == null || !CanSee(sheet.DepartmentId, actor)) return null;
            if (sheet.NamesOnly) return new();

            var onSheet = (await _rows.GetGridAsync(sheetId)).Select(r => r.UserId).Where(id => id != null).ToHashSet();
            return (await _rows.GetEmployeesAsync(sheet.DepartmentId)).Select(e => new AttendanceEmployeeResponse
            {
                UserId = e.UserId,
                UserName = e.UserName,
                FullName = e.FullName,
                EmployeeNumber = e.EmployeeNumber,
                OnSheet = onSheet.Contains(e.UserId)
            }).ToList();
        }

        // An AttendEmp reads their own rows and nothing else: no department
        // check, the user id is the whole filter.
        public async Task<List<MyAttendanceMonthResponse>> GetMineAsync(string userId)
        {
            var rows = await _rows.GetMineAsync(userId, 24);
            if (rows.Count == 0) return new();

            var codes = (await _codes.GetAllAsync()).ToDictionary(c => c.Id);
            var result = new List<MyAttendanceMonthResponse>();
            foreach (var r in rows)
            {
                var sheet = await _sheets.GetRowAsync(r.SheetId);
                if (sheet == null) continue;
                var days = DateTime.DaysInMonth(sheet.Year, sheet.Month);
                var used = r.Cells.Select(c => c.CodeId).ToHashSet();
                result.Add(new MyAttendanceMonthResponse
                {
                    Sheet = ToResponse(sheet),
                    Codes = codes.Values.Where(c => used.Contains(c.Id)).Select(AttendanceCodeService.ToDto).ToList(),
                    Row = ToRow(r.Id, r.UserId, r.EmployeeNumber, r.EmployeeName, r.DisplayOrder,
                        r.Cells.Select(c => (c.Day, c.CodeId)), days, sheet.RequiredHours, codes)
                });
            }
            return result;
        }

        // ---------- validation + mapping ----------

        // Checks the whole row first and only then lets the caller copy it,
        // returning the first rule it breaks.
        private static string? Check(
            SaveAttendanceRowDTO dto,
            AttendanceRow? row,
            bool namesOnly,
            int days,
            Dictionary<int, AttendanceCode> codes,
            Dictionary<string, AttendanceEmployeeRow> employees,
            Dictionary<string, AttendanceRow> people,
            Dictionary<string, AttendanceRow> numbers,
            out string? userId,
            out string number,
            out string name,
            out Dictionary<int, int> cells)
        {
            userId = Clean(dto.UserId) ?? row?.UserId;
            number = row?.EmployeeNumber ?? "";
            name = row?.EmployeeName ?? "";
            cells = new Dictionary<int, int>();

            if (namesOnly)
            {
                // Typed number + name, never a user. A field left out keeps
                // the row's value; a blank number clears it.
                if (Clean(dto.UserId) != null)
                    return "This sheet takes typed names and numbers, not users.";
                userId = null;
                number = dto.EmployeeNumber?.Trim() ?? row?.EmployeeNumber ?? "";
                name = Clean(dto.EmployeeName) ?? (dto.EmployeeName == null ? row?.EmployeeName : null) ?? "";
                if (name.Length == 0) return "Employee name is required.";
                if (name.Length > 200) return "Employee name is longer than 200 characters.";
                if (number.Length > 20) return "Employee number is longer than 20 characters.";
                if (number.Length > 0 && numbers.TryGetValue(number, out var owner) && owner != row)
                    return $"Employee number {number} is already on this sheet ({owner.EmployeeName}).";
            }
            else if (userId == null)
            {
                // Only an old typed row may stay without a user.
                if (row == null) return "Pick the employee from the department's employees.";
                number = Clean(dto.EmployeeNumber) ?? row.EmployeeNumber;
                name = Clean(dto.EmployeeName) ?? row.EmployeeName;
                if (number.Length > 20) return "Employee number is longer than 20 characters.";
                if (name.Length == 0) return "Employee name is required.";
                if (name.Length > 200) return "Employee name is longer than 200 characters.";
            }
            else if (employees.TryGetValue(userId, out var employee))
            {
                number = employee.EmployeeNumber ?? "";
                name = employee.FullName ?? employee.UserName ?? "";
            }
            else if (userId != row?.UserId)
            {
                // Someone who left the department or lost the role may stay
                // on the rows they already had, but can't be added anew.
                return "That person isn't an attendance employee (AttendEmp) of this department.";
            }

            if (userId != null && people.TryGetValue(userId, out var holder) && holder != row)
                return $"{name} is already on this sheet.";

            var sent = dto.Days ?? new List<int?>();
            if (sent.Count > days) return $"This month has {days} days, but {sent.Count} were sent.";

            for (var i = 0; i < sent.Count; i++)
            {
                if (sent[i] is not { } codeId) continue;
                var day = i + 1;

                if (!codes.TryGetValue(codeId, out var code))
                    return $"Day {day}: that code doesn't exist.";

                // A retired code may stay where it already was, but can't be
                // picked anew.
                var already = row?.Entries.Any(e => e.Day == day && e.CodeId == codeId) == true;
                if (!code.IsActive && !already)
                    return $"Day {day}: code {code.Code} is no longer in use.";

                cells[day] = codeId;
            }

            return null;
        }

        // Full replace of the row's cells, touching only the days that change.
        private static void ApplyCells(AttendanceRow row, Dictionary<int, int> cells)
        {
            foreach (var entry in row.Entries.ToList())
            {
                if (!cells.TryGetValue(entry.Day, out var codeId)) row.Entries.Remove(entry);
                else if (entry.CodeId != codeId) entry.CodeId = codeId;
            }

            foreach (var (day, codeId) in cells)
                if (!row.Entries.Any(e => e.Day == day))
                    row.Entries.Add(new AttendanceEntry { Day = day, CodeId = codeId });
        }

        private static AttendanceRowResponse ToRow(
            int id,
            string? userId,
            string number,
            string name,
            int displayOrder,
            IEnumerable<(int Day, int CodeId)> cells,
            int days,
            decimal required,
            Dictionary<int, AttendanceCode> codes)
        {
            var grid = new List<int?>(new int?[days]);
            decimal total = 0;

            foreach (var (day, codeId) in cells)
            {
                if (day < 1 || day > days) continue;
                grid[day - 1] = codeId;
                if (codes.TryGetValue(codeId, out var code)) total += code.Hours;
            }

            return new AttendanceRowResponse
            {
                Id = id,
                UserId = userId,
                EmployeeNumber = number,
                EmployeeName = name,
                DisplayOrder = displayOrder,
                Days = grid,
                TotalHours = total,
                Shortage = total - required
            };
        }

        private static AttendanceSheetResponse ToResponse(AttendanceSheetRow s) => new()
        {
            Id = s.Id,
            Year = s.Year,
            Month = s.Month,
            Title = Title(s.Year, s.Month),
            DepartmentId = s.DepartmentId,
            DepartmentName = s.DepartmentName,
            DaysInMonth = DateTime.DaysInMonth(s.Year, s.Month),
            RequiredHours = s.RequiredHours,
            NamesOnly = s.NamesOnly,
            EmployeeCount = s.EmployeeCount,
            CreatedByName = s.CreatedByName,
            CreatedAt = s.CreatedAt,
            IsClosed = s.IsClosed,
            ClosedAt = s.ClosedAt,
            ClosedByName = s.ClosedByName
        };

        private const string ClosedMessage = "This month is closed — only an admin can change it.";

        // A closed sheet refuses every edit but an Admin's.
        private static bool Locked(AttendanceSheet sheet, AttendanceActor actor) =>
            sheet.IsClosed && !actor.CanViewAll;

        internal static string Title(int year, int month) => $"{month}-{year}";

        private static List<int>? VisibleDepartments(AttendanceActor actor) =>
            actor.CanViewAll ? null : actor.DepartmentIds.ToList();

        private static bool CanSee(int departmentId, AttendanceActor actor) =>
            actor.CanViewAll || actor.DepartmentIds.Contains(departmentId);

        private static string? Clean(string? value) =>
            string.IsNullOrWhiteSpace(value) ? null : value.Trim();

        private static AttendanceResult<T> Ok<T>(T item) => new() { Success = true, Item = item };
        private static AttendanceResult<T> Failed<T>(string error) => new() { Error = error };
        private static AttendanceResult<T> Conflicted<T>(string error) => new() { Conflict = true, Error = error };
        private static AttendanceResult<T> Missing<T>() => new() { NotFound = true };
    }
}
