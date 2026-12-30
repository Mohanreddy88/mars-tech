using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using ClosedXML.Excel;
using HrmsApi.Data;
using HrmsApi.Models;
using HrmsApi.Platform;
using HrmsApi.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using QRCoder;

namespace HrmsApi.Controllers;

/// <summary>
/// Admission enquiries (India): the parents to call today, one line per call or visit, and admission from an
/// enquiry (SchoolController.CreateStudent closes it). Admins and the staff the school chose
/// (<see cref="Enquiries.LoadUserAsync"/>); report and settings: admins. Public form: EnquiryFormController.
/// </summary>
[ApiController]
[Route("api/school/enquiries")]
[Authorize]
[RequiresSchoolFeatures]
[RequiresIndia]
[BranchAdminAllowed]   // school groups: branch admins use this (data limited to their branch)
public class EnquiriesController : ControllerBase
{
    private const int MaxRows = 300;

    private readonly HrmsDbContext _db;
    private readonly ICompanySettingsService _settings;
    private readonly IAuditService _audit;
    private readonly ITenantContext _tenant;

    public EnquiriesController(HrmsDbContext db, ICompanySettingsService settings, IAuditService audit, ITenantContext tenant)
    {
        _db = db; _settings = settings; _audit = audit; _tenant = tenant;
    }

    // ── List ──

    /// <summary>
    /// GET /api/school/enquiries — view: today (to call, late ones first) | open | admitted | notjoining | all.
    /// The last three are for one academic year; a search looks through every enquiry.
    /// handler: a login's id, "me" or "none".
    /// </summary>
    [HttpGet]
    public async Task<IActionResult> List([FromQuery] string view = "today", [FromQuery] string? year = null,
        [FromQuery] string? q = null, [FromQuery] string? handler = null)
    {
        var me = await Enquiries.LoadUserAsync(_db, User);
        if (me == null) return Forbid();
        var today = SchoolClock.Today;
        year = string.IsNullOrWhiteSpace(year) ? Enquiries.UsualYear(today) : year;

        var all = _db.Enquiries.AsNoTracking().AsQueryable();
        if (handler == "none") all = all.Where(e => e.HandledByUserId == null);
        else if (handler == "me") all = all.Where(e => e.HandledByUserId == me.UserId);
        else if (int.TryParse(handler, out var h)) all = all.Where(e => e.HandledByUserId == h);

        var open = all.Where(e => Enquiry.OpenStatuses.Contains(e.Status));
        var toCall = open.Where(e => e.NextDate != null && e.NextDate <= today);
        var ofYear = all.Where(e => e.ForYear == year);
        var counts = new
        {
            today = await toCall.CountAsync(), late = await toCall.CountAsync(e => e.NextDate < today), open = await open.CountAsync(),
            admitted = await ofYear.CountAsync(e => e.Status == Enquiry.Admitted),
            notJoining = await ofYear.CountAsync(e => e.Status == Enquiry.NotJoining),
            all = await ofYear.CountAsync()
        };

        IQueryable<Enquiry> shown;
        var text = q?.Trim().ToLower();
        if (!string.IsNullOrEmpty(text))
        {
            var digits = new string(text.Where(char.IsDigit).ToArray());
            shown = all.Where(e => e.ParentName.ToLower().Contains(text) || (e.ChildName != null && e.ChildName.ToLower().Contains(text))
                                   || (digits.Length >= 4 && e.Mobile.Contains(digits)));
        }
        else shown = view switch
        {
            "today" => toCall,
            "open" => open,
            "admitted" => ofYear.Where(e => e.Status == Enquiry.Admitted),
            "notjoining" => ofYear.Where(e => e.Status == Enquiry.NotJoining),
            _ => ofYear
        };
        // Calls in the order they are due; everything else newest first
        shown = string.IsNullOrEmpty(text) && view is "today" or "open"
            ? shown.OrderBy(e => e.NextDate).ThenBy(e => e.Id) : shown.OrderByDescending(e => e.Id);
        var rows = await shown.Take(MaxRows + 1)
            .Select(e => new { e, last = e.FollowUps.OrderByDescending(f => f.Id).Select(f => f.Note).FirstOrDefault() }).ToListAsync();
        var school = (await _settings.GetAsync()).NameForDisplay;
        var branches = await BranchNamesAsync();
        return Ok(new
        {
            today = Ymd(today), year, counts, more = rows.Count > MaxRows,
            rows = rows.Take(MaxRows).Select(r => Dto(r.e, r.last, school, today, branches))
        });
    }

    /// <summary>GET /api/school/enquiries/options — the choices on the form and who can handle an enquiry.</summary>
    [HttpGet("options")]
    public async Task<IActionResult> Options()
    {
        var me = await Enquiries.LoadUserAsync(_db, User);
        if (me == null) return Forbid();
        var today = SchoolClock.Today;
        var usual = Enquiries.Years(today);
        var used = await _db.Enquiries.Select(e => e.ForYear).Distinct().ToListAsync();
        // Branch to choose only when this login works across branches
        var branches = _db.BranchFilter != null ? new() : await _db.Branches.AsNoTracking().Where(b => b.IsActive)
            .OrderBy(b => b.SortOrder).ThenBy(b => b.Name).Select(b => new { b.Id, b.Name }).ToListAsync();
        return Ok(new
        {
            me = me.UserId, isAdmin = me.IsAdmin, today = Ymd(today),
            nextCall = Ymd(await Enquiries.SchoolDayFromAsync(_db, today.AddDays(1))),
            years = usual, usualYear = Enquiries.UsualYear(today),
            allYears = used.Concat(usual).Distinct().OrderByDescending(y => y),
            classes = (await Enquiries.StandardsAsync(_db)).Select(c => new { branchId = c.BranchId, name = c.Name }),
            branches, sources = Enquiries.Sources, reasons = Enquiries.Reasons, relations = Enquiry.Relations,
            people = (await Enquiries.PeopleAsync(_db)).Where(p => _db.BranchFilter == null || p.Covers(_db.BranchFilter))
                .Select(p => new { userId = p.UserId, name = p.Name, branchId = p.BranchId })
        });
    }

    /// <summary>GET /api/school/enquiries/check?mobile= — who already has this mobile: earlier enquiries and children in the school.</summary>
    [HttpGet("check")]
    public async Task<IActionResult> Check([FromQuery] string? mobile, [FromQuery] int? exceptId = null)
    {
        if (await Enquiries.LoadUserAsync(_db, User) == null) return Forbid();
        var (value, _) = Enquiries.Mobile(mobile);
        if (value == null) return Ok(new { enquiries = Array.Empty<object>(), children = Array.Empty<object>() });
        var enquiries = await _db.Enquiries.AsNoTracking().Where(e => e.Mobile == value && e.Id != exceptId).OrderByDescending(e => e.Id).Take(5)
            .Select(e => new { e.Id, e.ParentName, e.ChildName, e.ClassWanted, e.Status, e.EnquiredOn }).ToListAsync();
        return Ok(new
        {
            enquiries = enquiries.Select(e => new { e.Id, e.ParentName, e.ChildName, e.ClassWanted, e.Status, enquiredOn = Ymd(e.EnquiredOn) }),
            children = (await ChildrenOfAsync(value)).Select(c => new { c.Id, c.FullName, c.ClassName })
        });
    }

    /// <summary>GET /api/school/enquiries/{id} — with its whole history.</summary>
    [HttpGet("{id:int}")]
    public async Task<IActionResult> Get(int id)
    {
        if (await Enquiries.LoadUserAsync(_db, User) == null) return Forbid();
        var e = await _db.Enquiries.AsNoTracking().Include(x => x.FollowUps).Include(x => x.Student).FirstOrDefaultAsync(x => x.Id == id);
        if (e == null) return NotFound(new { message = "Enquiry not found." });
        var history = e.FollowUps.OrderByDescending(f => f.Id).ToList();
        return Ok(new
        {
            enquiry = Dto(e, history.FirstOrDefault()?.Note, (await _settings.GetAsync()).NameForDisplay, SchoolClock.Today, await BranchNamesAsync()),
            student = e.Student == null ? null : new { e.Student.Id, e.Student.FullName, e.Student.AdmissionNo },
            history = history.Select(f => new { f.Id, f.Note, f.Status, nextDate = Ymd(f.NextDate), f.ByName,
                at = (DateTime.SpecifyKind(f.CreatedAt, DateTimeKind.Utc) + SchoolClock.Offset).ToString("yyyy-MM-dd HH:mm") }),   // school time
            children = (await ChildrenOfAsync(e.Mobile)).Select(c => new { c.Id, c.FullName, c.ClassName })
        });
    }

    // ── Add, change, follow up ──

    [HttpPost]
    public async Task<IActionResult> Create([FromBody] EnquiryRequest req)
    {
        var me = await Enquiries.LoadUserAsync(_db, User);
        if (me == null) return Forbid();
        var today = SchoolClock.Today;
        var e = new Enquiry { EnquiredOn = today, CreatedByName = me.Name };
        var next = req.NextDate?.Date ?? await Enquiries.SchoolDayFromAsync(_db, today.AddDays(1));
        var error = NextDateError(next) ?? await ApplyAsync(e, req);
        if (error != null) return BadRequest(new { message = error });
        e.NextDate = next;
        _db.Enquiries.Add(e);
        await _db.SaveChangesAsync();
        return Ok(new { e.Id });
    }

    [HttpPut("{id:int}")]
    public async Task<IActionResult> Update(int id, [FromBody] EnquiryRequest req)
    {
        if (await Enquiries.LoadUserAsync(_db, User) == null) return Forbid();
        var e = await _db.Enquiries.FirstOrDefaultAsync(x => x.Id == id);
        if (e == null) return NotFound(new { message = "Enquiry not found." });
        var error = await ApplyAsync(e, req);
        if (error != null) return BadRequest(new { message = error });
        e.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();
        return Ok(new { e.Id });
    }

    /// <summary>
    /// POST /api/school/enquiries/{id}/follow-ups — one line after a call or visit. Still open: the next date is
    /// needed. Not joining: a reason. A follow-up on a "Not joining" enquiry opens it again.
    /// </summary>
    [HttpPost("{id:int}/follow-ups")]
    public async Task<IActionResult> FollowUp(int id, [FromBody] EnquiryFollowUpRequest req)
    {
        var me = await Enquiries.LoadUserAsync(_db, User);
        if (me == null) return Forbid();
        var e = await _db.Enquiries.FirstOrDefaultAsync(x => x.Id == id);
        if (e == null) return NotFound(new { message = "Enquiry not found." });
        if (e.Status == Enquiry.Admitted) return BadRequest(new { message = "This child is already admitted." });
        var note = req.Note?.Trim() ?? "";
        var next = req.NextDate?.Date;
        string? reason = null;
        if (req.Status == Enquiry.NotJoining)
        {
            reason = Enquiries.Reasons.FirstOrDefault(r => r == req.Reason);
            if (reason == null) return BadRequest(new { message = "Choose why they are not joining." });
            if (reason == "Other" && note.Length == 0) return BadRequest(new { message = "Write the reason." });
            next = null;
        }
        else if (req.Status is not (Enquiry.FollowingUp or Enquiry.Visited)) return BadRequest(new { message = "Choose the status." });
        else if (note.Length == 0) return BadRequest(new { message = "Write what was said, in one line." });
        else if (next == null) return BadRequest(new { message = "Choose when to call next." });
        else if (NextDateError(next.Value) is { } dateError) return BadRequest(new { message = dateError });

        e.Status = req.Status!;
        e.Reason = reason;
        e.NextDate = next;
        e.UpdatedAt = DateTime.UtcNow;
        // Nobody handled it yet: whoever made the call does
        if (e.HandledByUserId == null) { e.HandledByUserId = me.UserId; e.HandledByName = me.Name; }
        _db.EnquiryFollowUps.Add(new EnquiryFollowUp
        {
            EnquiryId = e.Id, Status = e.Status, NextDate = next, ByName = me.Name,
            Note = reason == null ? note : note.Length == 0 ? $"Not joining: {reason}" : $"Not joining: {reason}. {note}"
        });
        await _db.SaveChangesAsync();
        return Ok(new { e.Id, e.Status });
    }

    /// <summary>DELETE /api/school/enquiries/{id} — entered by mistake, or spam (admins).</summary>
    [HttpDelete("{id:int}")]
    [Authorize(Roles = UserAccess.Admin)]
    public async Task<IActionResult> Delete(int id)
    {
        var e = await _db.Enquiries.FirstOrDefaultAsync(x => x.Id == id);
        if (e == null) return NotFound(new { message = "Enquiry not found." });
        if (e.StudentId != null) return BadRequest(new { message = "This child is admitted. The enquiry stays in the report." });
        _db.Enquiries.Remove(e);
        await _db.SaveChangesAsync();
        await AuditAsync("Deleted", id.ToString(), $"Deleted the enquiry of {e.ParentName}");
        return NoContent();
    }

    // ── Admission (admins) ──

    /// <summary>
    /// GET /api/school/enquiries/{id}/admission — what fills the New admission form: the class when the standard has
    /// only one section, and the parent already on record with this mobile (a brother or sister is in the school).
    /// </summary>
    [HttpGet("{id:int}/admission")]
    [Authorize(Roles = UserAccess.Admin)]
    public async Task<IActionResult> ForAdmission(int id)
    {
        var e = await _db.Enquiries.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
        if (e == null) return NotFound(new { message = "Enquiry not found." });
        if (e.Status == Enquiry.Admitted) return BadRequest(new { message = "This child is already admitted." });
        var sections = (await _db.SchoolClasses.AsNoTracking().Where(c => c.IsActive && c.BranchId == e.BranchId).ToListAsync())
            .Where(c => Enquiries.StandardOf(c) == e.ClassWanted).ToList();
        var parentId = await _db.Parents.Where(p => p.IsActive && p.Phone == e.Mobile && p.Relationship == e.Relation)
            .OrderBy(p => p.Id).Select(p => (int?)p.Id).FirstOrDefaultAsync();
        return Ok(new
        {
            e.Id, e.ChildName, dateOfBirth = Ymd(e.DateOfBirth), e.PresentSchool, e.ParentName, e.Relation, e.Mobile,
            classWanted = Enquiries.ClassText(e.ClassWanted), e.ForYear,
            classId = sections.Count == 1 ? sections[0].Id : (int?)null, sections = sections.Count, parentId
        });
    }

    /// <summary>PUT /api/school/enquiries/{id}/student — the child was admitted without the Admit button: link them.</summary>
    [HttpPut("{id:int}/student")]
    [Authorize(Roles = UserAccess.Admin)]
    public async Task<IActionResult> LinkStudent(int id, [FromBody] EnquiryStudentRequest req)
    {
        var me = await Enquiries.LoadUserAsync(_db, User);
        if (me == null) return Forbid();
        var e = await _db.Enquiries.FirstOrDefaultAsync(x => x.Id == id);
        if (e == null) return NotFound(new { message = "Enquiry not found." });
        if (e.Status == Enquiry.Admitted) return BadRequest(new { message = "This child is already admitted." });
        if ((await ChildrenOfAsync(e.Mobile)).All(c => c.Id != req.StudentId))
            return BadRequest(new { message = "Choose a child whose parent has this mobile number." });
        var s = await _db.Students.FirstAsync(x => x.Id == req.StudentId);
        Admitted(_db, e, s, me.Name);
        await _db.SaveChangesAsync();
        return Ok(new { e.Id });
    }

    /// <summary>Closes the enquiry as Admitted (saved by the caller, together with the child).</summary>
    public static void Admitted(HrmsDbContext db, Enquiry e, Student s, string by)
    {
        e.Status = Enquiry.Admitted;
        e.Student = s;
        e.NextDate = null;
        e.Reason = null;
        e.UpdatedAt = DateTime.UtcNow;
        db.EnquiryFollowUps.Add(new EnquiryFollowUp
        {
            Enquiry = e, Status = Enquiry.Admitted, ByName = by,
            Note = $"Admitted: {s.FullName}{(s.AdmissionNo != null ? $" (admission no. {s.AdmissionNo})" : "")}"
        });
    }

    // ── Report (admins) ──

    /// <summary>GET /api/school/enquiries/report?year= — one academic year by class, source and person, and why parents don't join.</summary>
    [HttpGet("report")]
    [Authorize(Roles = UserAccess.Admin)]
    public async Task<IActionResult> Report([FromQuery] string? year)
    {
        year = string.IsNullOrWhiteSpace(year) ? Enquiries.UsualYear(SchoolClock.Today) : year;
        return Ok(await ReportAsync(year));
    }

    [HttpGet("report/export")]
    [Authorize(Roles = UserAccess.Admin)]
    public async Task<IActionResult> ExportReport([FromQuery] string? year)
    {
        year = string.IsNullOrWhiteSpace(year) ? Enquiries.UsualYear(SchoolClock.Today) : year;
        var r = await ReportAsync(year);
        var rows = await _db.Enquiries.AsNoTracking().Where(e => e.ForYear == year).OrderBy(e => e.Id)
            .Select(e => new { e, last = e.FollowUps.OrderByDescending(f => f.Id).Select(f => f.Note).FirstOrDefault() }).ToListAsync();
        var branches = await BranchNamesAsync();

        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add("Summary");
        ws.Cell(1, 1).Value = $"Admission enquiries {year}: {(await _settings.GetAsync()).NameForDisplay}";
        ws.Cell(1, 1).Style.Font.SetBold().Font.SetFontSize(14);
        var row = 3;
        void Table(string title, IEnumerable<EnquiryReportRow> list)
        {
            var headers = new[] { title, "Enquiries", "Admitted", "Not joining", "Still open" };
            for (var i = 0; i < headers.Length; i++) ws.Cell(row, i + 1).Value = headers[i];
            ws.Range(row, 1, row, headers.Length).Style.Font.SetBold().Fill.SetBackgroundColor(XLColor.FromHtml("#E8EFFD"));
            row++;
            foreach (var x in list)
            {
                ws.Cell(row, 1).Value = x.Name; ws.Cell(row, 2).Value = x.Total; ws.Cell(row, 3).Value = x.Admitted;
                ws.Cell(row, 4).Value = x.NotJoining; ws.Cell(row, 5).Value = x.Open;
                row++;
            }
            row++;
        }
        Table("Class", r.ByClass.Append(r.Total));
        Table("How they heard", r.BySource);
        Table("Handled by", r.ByPerson);
        ws.Cell(row, 1).Value = "Why not joining"; ws.Cell(row, 2).Value = "Enquiries";
        ws.Range(row, 1, row, 2).Style.Font.SetBold().Fill.SetBackgroundColor(XLColor.FromHtml("#E8EFFD"));
        foreach (var x in r.Reasons) { row++; ws.Cell(row, 1).Value = x.Name; ws.Cell(row, 2).Value = x.Count; }
        ws.Columns().AdjustToContents(3, row, 10, 45);

        var list = wb.Worksheets.Add("Enquiries");
        var columns = new List<string> { "Date", "Parent", "Relation", "Mobile", "Child", "Date of birth", "Class", "Present school", "How they heard",
            "Handled by", "Status", "Reason", "Next call", "Last note", "Notes" };
        if (branches.Count > 0) columns.Add("Branch");
        for (var i = 0; i < columns.Count; i++) list.Cell(1, i + 1).Value = columns[i];
        list.Range(1, 1, 1, columns.Count).Style.Font.SetBold().Fill.SetBackgroundColor(XLColor.FromHtml("#E8EFFD"));
        var n = 1;
        foreach (var (e, last) in rows.Select(x => (x.e, x.last)))
        {
            n++;
            var values = new List<string?> { e.EnquiredOn.ToString("dd-MM-yyyy"), e.ParentName, e.Relation, e.Mobile, e.ChildName, e.DateOfBirth?.ToString("dd-MM-yyyy"),
                e.ClassWanted, e.PresentSchool, SourceOf(e.Source, e.Online), e.HandledByName, StatusText(e.Status), e.Reason, e.NextDate?.ToString("dd-MM-yyyy"), last, e.Notes };
            if (branches.Count > 0) values.Add(e.BranchId is { } b ? branches.GetValueOrDefault(b) : null);
            for (var i = 0; i < values.Count; i++)
            {
                list.Cell(n, i + 1).Style.NumberFormat.Format = "@";   // text: phone numbers keep their digits, typed "=…" is never a formula
                list.Cell(n, i + 1).Value = values[i] ?? "";
            }
        }
        list.SheetView.FreezeRows(1);
        list.Range(1, 1, n, columns.Count).SetAutoFilter();
        list.Columns().AdjustToContents(1, n, 8, 45);

        using var stream = new MemoryStream();
        wb.SaveAs(stream);
        await AuditAsync("Exported", "0", $"Downloaded the enquiries of {year} ({rows.Count})");
        return File(stream.ToArray(), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", $"Enquiries-{year}.xlsx");
    }

    private async Task<EnquiryReport> ReportAsync(string year)
    {
        var rows = await _db.Enquiries.AsNoTracking().Where(e => e.ForYear == year)
            .Select(e => new { e.ClassWanted, e.Source, e.Online, e.HandledByName, e.Status, e.Reason }).ToListAsync();
        EnquiryReportRow Row(string name, IEnumerable<string> statuses)
        {
            var s = statuses.ToList();
            int admitted = s.Count(x => x == Enquiry.Admitted), not = s.Count(x => x == Enquiry.NotJoining);
            return new EnquiryReportRow(name, s.Count, admitted, not, s.Count - admitted - not);
        }
        var order = (await Enquiries.StandardsAsync(_db)).Select(c => c.Name).Distinct().ToList();
        int Place(string c) => order.IndexOf(c) is >= 0 and var i ? i : int.MaxValue;
        return new EnquiryReport(year, Row("Total", rows.Select(r => r.Status)),
            rows.GroupBy(r => r.ClassWanted).OrderBy(g => Place(g.Key)).ThenBy(g => g.Key).Select(g => Row(g.Key, g.Select(r => r.Status))).ToList(),
            rows.GroupBy(r => SourceOf(r.Source, r.Online) ?? "Not asked").OrderByDescending(g => g.Count()).Select(g => Row(g.Key, g.Select(r => r.Status))).ToList(),
            rows.GroupBy(r => r.HandledByName ?? "Nobody yet").OrderByDescending(g => g.Count()).Select(g => Row(g.Key, g.Select(r => r.Status))).ToList(),
            rows.Where(r => r.Status == Enquiry.NotJoining).GroupBy(r => r.Reason ?? "Other").OrderByDescending(g => g.Count())
                .Select(g => new EnquiryReasonRow(g.Key, g.Count())).ToList());
    }

    // ── Settings (head office): who may use enquiries, and the public form ──

    [HttpGet("settings")]
    [HeadOfficeOnly]
    [Authorize(Roles = UserAccess.Admin)]
    public async Task<IActionResult> GetSettings() => Ok(await SettingsDtoAsync());

    [HttpPut("settings")]
    [HeadOfficeOnly]
    [Authorize(Roles = UserAccess.Admin)]
    public async Task<IActionResult> SaveSettings([FromBody] EnquirySettingsRequest req)
    {
        var s = await _settings.GetAsync();
        s.EnquiryFormEnabled = req.FormEnabled;
        var wanted = (req.StaffUserIds ?? new()).Distinct().ToList();
        var valid = await StaffLogins().Where(u => wanted.Contains(u.Id)).Select(u => u.Id).ToListAsync();
        var now = await _db.EnquiryStaff.ToListAsync();
        _db.EnquiryStaff.RemoveRange(now.Where(x => !valid.Contains(x.UserId)));
        _db.EnquiryStaff.AddRange(valid.Where(id => now.All(x => x.UserId != id)).Select(id => new EnquiryStaff { UserId = id }));
        await _db.SaveChangesAsync();
        await AuditAsync("Updated", "settings", $"Enquiries: online form {(req.FormEnabled ? "on" : "off")}, {valid.Count} staff allowed");
        return Ok(await SettingsDtoAsync());
    }

    private IQueryable<User> StaffLogins() =>
        _db.Users.Where(u => u.IsActive && u.Role != UserAccess.Admin && u.Role != SchoolViewer.ParentRole);

    private async Task<object> SettingsDtoAsync()
    {
        var chosen = await _db.EnquiryStaff.Select(x => x.UserId).ToListAsync();
        var logins = await StaffLogins().Select(u => new { u.Id, u.Username, u.Email }).ToListAsync();
        var names = (await _db.Employees.AsNoTracking().Where(e => e.IsActive).Select(e => new { e.Email, e.Name }).ToListAsync())
            .Where(e => !string.IsNullOrEmpty(e.Email)).GroupBy(e => e.Email.ToLower()).ToDictionary(g => g.Key, g => g.First().Name);
        var url = _tenant.FrontendUrl.TrimEnd('/') + "/enquiry";
        using var gen = new QRCodeGenerator();
        using var data = gen.CreateQrCode(url, QRCodeGenerator.ECCLevel.M);
        return new
        {
            formEnabled = (await _settings.GetAsync()).EnquiryFormEnabled, formUrl = url,
            formQr = "data:image/png;base64," + Convert.ToBase64String(new PngByteQRCode(data).GetGraphic(12)),
            staff = logins.Select(u => new { userId = u.Id, name = names.GetValueOrDefault((u.Email ?? "").ToLower()) ?? u.Username, chosen = chosen.Contains(u.Id) })
                .OrderBy(u => u.name)
        };
    }

    // ── Shared ──

    /// <summary>Checks the form and fills the enquiry; returns the message for the user, or null.</summary>
    private async Task<string?> ApplyAsync(Enquiry e, EnquiryRequest req)
    {
        var parent = req.ParentName?.Trim() ?? "";
        if (parent.Length < 2) return "Enter the parent's name.";
        var (mobile, mobileError) = Enquiries.Mobile(req.Mobile);
        if (mobileError != null) return mobileError;
        var today = SchoolClock.Today;
        if (req.DateOfBirth != null && req.DateOfBirth.Value.Date > today) return "Date of birth can't be in the future.";

        var isNew = e.Id == 0;
        var branchId = _db.BranchFilter ?? req.BranchId ?? e.BranchId;
        if (branchId != null && !await _db.Branches.AnyAsync(b => b.Id == branchId)) return "Choose the branch.";
        if (branchId == null && await _db.Branches.AnyAsync(b => b.IsActive)) return "Choose the branch.";
        var wanted = req.ClassWanted?.Trim() ?? "";
        if (wanted.Length == 0) return "Choose the class.";
        if (wanted != e.ClassWanted && !StandardClasses.India.Contains(wanted)
            && !(await Enquiries.StandardsAsync(_db)).Any(c => c.Name == wanted)) return "Choose the class from the list.";
        var year = string.IsNullOrWhiteSpace(req.ForYear) ? (isNew ? Enquiries.UsualYear(today) : e.ForYear) : req.ForYear.Trim();
        if (year != e.ForYear && !Enquiries.Years(today).Contains(year)) return "Choose the academic year from the list.";

        if (req.HandledByUserId != e.HandledByUserId)
        {
            var person = req.HandledByUserId == null ? null : (await Enquiries.PeopleAsync(_db)).FirstOrDefault(p => p.UserId == req.HandledByUserId && p.Covers(branchId));
            if (req.HandledByUserId != null && person == null) return "Choose who handles it from the list.";
            e.HandledByUserId = person?.UserId;
            e.HandledByName = person?.Name;
        }
        e.ParentName = parent;
        e.Relation = Enquiry.Relations.Contains(req.Relation) ? req.Relation! : Enquiry.Father;
        e.Mobile = mobile!;
        e.BranchId = branchId;
        e.ClassWanted = wanted;
        e.ForYear = year;
        e.ChildName = Text(req.ChildName);
        e.DateOfBirth = req.DateOfBirth?.Date;
        e.PresentSchool = Text(req.PresentSchool);
        e.Source = Enquiries.Sources.FirstOrDefault(s => s == req.Source);
        e.Notes = Text(req.Notes);
        return null;
    }

    private static string? NextDateError(DateTime next) =>
        next < SchoolClock.Today ? "The next call can't be in the past."
        : next > SchoolClock.Today.AddYears(1) ? "The next call must be within a year." : null;

    private Task<List<ChildMatch>> ChildrenOfAsync(string mobile) =>
        _db.StudentParents.AsNoTracking().Where(sp => sp.Student.IsActive && sp.Parent.Phone == mobile)
            .Select(sp => new ChildMatch(sp.StudentId, sp.Student.FullName, sp.Student.Class == null ? null : sp.Student.Class.Name)).Distinct().ToListAsync();

    private sealed record ChildMatch(int Id, string FullName, string? ClassName);

    /// <summary>Branch names, shown when the school has branches and the login isn't limited to one.</summary>
    private async Task<Dictionary<int, string>> BranchNamesAsync() =>
        _db.BranchFilter != null ? new() : await _db.Branches.AsNoTracking().ToDictionaryAsync(b => b.Id, b => b.Name);

    private static object Dto(Enquiry e, string? last, string school, DateTime today, Dictionary<int, string> branches) => new
    {
        e.Id, e.BranchId, branchName = e.BranchId is { } b ? branches.GetValueOrDefault(b) : null,
        e.ParentName, e.Relation, e.Mobile, e.ClassWanted, e.ForYear, e.ChildName, dateOfBirth = Ymd(e.DateOfBirth), e.PresentSchool,
        e.Source, e.Notes, e.Online, e.Status, e.Reason, nextDate = Ymd(e.NextDate), late = e.IsOpen && e.NextDate < today,
        e.HandledByUserId, e.HandledByName, e.StudentId, enquiredOn = Ymd(e.EnquiredOn), e.CreatedByName, lastNote = last,
        whatsAppText = Enquiries.WhatsAppText(e, school)
    };

    private static string? SourceOf(string? source, bool online) => source ?? (online ? Enquiries.OnlineForm : null);
    private static string StatusText(string s) => s switch { Enquiry.FollowingUp => "Following up", Enquiry.NotJoining => "Not joining", _ => s };
    private static string? Text(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
    private static string Ymd(DateTime d) => d.ToString("yyyy-MM-dd");
    private static string? Ymd(DateTime? d) => d?.ToString("yyyy-MM-dd");

    private Task AuditAsync(string action, string id, string description) =>
        _audit.LogAsync(action, "Enquiry", id, description, User.Identity?.Name ?? "unknown",
            int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var uid) ? uid : null,
            null, null, HttpContext.Connection.RemoteIpAddress?.ToString());
}

public sealed record EnquiryReportRow(string Name, int Total, int Admitted, int NotJoining, int Open);
public sealed record EnquiryReasonRow(string Name, int Count);
public sealed record EnquiryReport(string Year, EnquiryReportRow Total, List<EnquiryReportRow> ByClass, List<EnquiryReportRow> BySource,
    List<EnquiryReportRow> ByPerson, List<EnquiryReasonRow> Reasons);

public class EnquiryRequest
{
    [StringLength(150)]  public string? ParentName { get; set; }
    [StringLength(10)]   public string? Relation { get; set; }
    [StringLength(30)]   public string? Mobile { get; set; }
    [StringLength(50)]   public string? ClassWanted { get; set; }
    [StringLength(10)]   public string? ForYear { get; set; }
    [StringLength(150)]  public string? ChildName { get; set; }
    public DateTime? DateOfBirth { get; set; }
    [StringLength(200)]  public string? PresentSchool { get; set; }
    [StringLength(40)]   public string? Source { get; set; }
    [StringLength(1000)] public string? Notes { get; set; }
    public int? HandledByUserId { get; set; }
    public int? BranchId { get; set; }
    /// <summary>New enquiry: when to call; null = the next school day. Later on follow-ups set it.</summary>
    public DateTime? NextDate { get; set; }
}

public class EnquiryFollowUpRequest
{
    [StringLength(500)] public string? Note { get; set; }
    /// <summary>FollowingUp, Visited or NotJoining.</summary>
    public string? Status { get; set; }
    public DateTime? NextDate { get; set; }
    public string? Reason { get; set; }
}

public class EnquiryStudentRequest { public int StudentId { get; set; } }

public class EnquirySettingsRequest
{
    public bool FormEnabled { get; set; }
    public List<int>? StaffUserIds { get; set; }
}
