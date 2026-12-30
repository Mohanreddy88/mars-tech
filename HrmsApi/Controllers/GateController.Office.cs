using HrmsApi.Models;
using HrmsApi.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace HrmsApi.Controllers;

/// <summary>For admins: blocked people, reports (on the page, PDF, Excel) and settings.</summary>
public partial class GateController
{
    // ── Blocked people ──

    [HttpGet("blocks")]
    [Authorize(Roles = UserAccess.Admin)]
    public async Task<IActionResult> Blocks()
    {
        var (me, no) = await RunnerAsync();
        if (me == null) return no!;
        var names = await _db.Branches.AsNoTracking().ToDictionaryAsync(b => b.Id, b => b.Name);
        var rows = await _db.GateBlocks.AsNoTracking().Where(b => b.LiftedAt == null).OrderByDescending(b => b.Id).ToListAsync();
        return Ok(rows.Select(b => new { b.Id, b.Name, b.Phone, b.Reason, by = b.CreatedByName, date = Ymd(b.CreatedAt + SchoolClock.Offset), branch = b.BranchId is { } id ? names.GetValueOrDefault(id) : null }));
    }

    /// <summary>POST blocks — must not come in or collect a child. For the branch this request is limited to, else the whole school.</summary>
    [HttpPost("blocks")]
    [Authorize(Roles = UserAccess.Admin)]
    public async Task<IActionResult> Block([FromBody] BlockRequest req)
    {
        var (me, no) = await RunnerAsync();
        if (me == null) return no!;
        var (name, reason) = (Clean(req.Name, 100), Clean(req.Reason, 300));
        if (name == null) return Bad("Enter the name.");
        var (phone, problem) = PhoneNumbers.Normalize(req.Phone);
        if (phone == null) return Bad(problem ?? "Enter the mobile number: the gate finds a blocked person by it.");
        if (reason == null) return Bad("Enter the reason.");
        if (await _db.GateBlocks.AnyAsync(b => b.LiftedAt == null && b.Phone == phone)) return Bad("This mobile number is blocked already.");
        var b = new GateBlock { BranchId = _db.BranchFilter, Name = name, Phone = phone, Reason = reason, CreatedByName = me.Name };
        _db.GateBlocks.Add(b);
        await _db.SaveChangesAsync();
        await Audit("Created", "GateBlock", b.Id, $"Blocked {name} ({phone}) at the gate: {reason}");
        return await Blocks();
    }

    /// <summary>POST blocks/{id}/lift — may come again.</summary>
    [HttpPost("blocks/{id:int}/lift")]
    [Authorize(Roles = UserAccess.Admin)]
    public async Task<IActionResult> Lift(int id)
    {
        var (me, no) = await RunnerAsync();
        if (me == null) return no!;
        var b = await _db.GateBlocks.FirstOrDefaultAsync(x => x.Id == id && x.LiftedAt == null);
        if (b == null) return await Blocks();
        if (b.BranchId == null && _db.BranchFilter != null) return Bad("This person is blocked for the whole school. Only the head office, with all branches chosen, can remove the block.");
        (b.LiftedAt, b.LiftedByName) = (DateTime.UtcNow, me.Name);
        await _db.SaveChangesAsync();
        await Audit("Updated", "GateBlock", b.Id, $"Removed the block of {b.Name} ({b.Phone})");
        return await Blocks();
    }

    // ── Reports ──

    /// <summary>GET report/{kind}?from=&amp;to=&amp;purpose=&amp;q=&amp;format=json|pdf|xlsx — visitors, purposes, hosts, open (never signed out), children, staff.</summary>
    [HttpGet("report/{kind}")]
    [Authorize(Roles = UserAccess.Admin)]
    public async Task<IActionResult> Report(string kind, [FromQuery] DateTime? from = null, [FromQuery] DateTime? to = null, [FromQuery] string? purpose = null, [FromQuery] string? q = null, [FromQuery] string format = "json")
    {
        var (me, no) = await RunnerAsync();
        if (me == null) return no!;
        var today = SchoolClock.Today;
        var last = (to ?? today).Date;
        var first = (from ?? new DateTime(today.Year, today.Month, 1)).Date;
        if (first > last) return Bad("The first date is after the last date.");
        var dates = $"{first:dd-MM-yyyy} to {last:dd-MM-yyyy}";
        const string nobody = "No visitors in these dates.";
        switch (kind)
        {
            case "visitors":
            {
                var rows = await Register(first, last, q, purpose, false).OrderBy(v => v.Id).ToListAsync();
                return await TableAsync(new("", new[] { "Date", "Pass", "Visitor", "Mobile", "Purpose", "To meet", "Child", "People", "In", "Out", "Note" }, new[] { 1.1f, 1.7f, 1.8f, 1.5f, 1.4f, 1.6f, 1.4f, 0.8f, 0.7f, 0.8f, 1.8f },
                    rows.Select(v => new object?[] { $"{v.Date:dd-MM-yyyy}", v.PassNo, v.Name, v.Phone, v.Purpose, v.HostName, v.StudentName, $"{v.People}", Time(v.InAt), Time(v.OutAt), What(v) }).ToList(), false, nobody), "Visitors", purpose == null ? dates : $"{purpose}, {dates}", format);
            }
            case "open":
            {
                var rows = await Register(first, last, q, purpose, true).OrderBy(v => v.Id).ToListAsync();
                return await TableAsync(new("", new[] { "Date", "Pass", "Visitor", "Mobile", "To meet", "In", "Let in by" }, new[] { 1.1f, 1.7f, 2f, 1.5f, 1.8f, 0.7f, 1.6f },
                    rows.Select(v => new object?[] { $"{v.Date:dd-MM-yyyy}", v.PassNo, v.Name, v.Phone, v.HostName, Time(v.InAt), v.InByName }).ToList(), false, "Everyone signed out."), "Visitors who never signed out", dates, format);
            }
            case "purposes" or "hosts":
            {
                var rows = await Register(first, last, q, purpose, false).Where(v => v.InAt != null).Select(v => new { Key = kind == "purposes" ? v.Purpose : v.HostName, v.People }).ToListAsync();
                var groups = rows.GroupBy(r => r.Key).Select(g => (g.Key, Visits: g.Count(), People: g.Sum(r => r.People))).OrderByDescending(g => g.Visits).ThenBy(g => g.Key).ToList();
                var body = groups.Select(g => new object?[] { g.Key, $"{g.Visits}", $"{g.People}" }).ToList();
                if (body.Count > 0) body.Add(new object?[] { "Total", $"{groups.Sum(g => g.Visits)}", $"{groups.Sum(g => g.People)}" });
                return await TableAsync(new("", new[] { kind == "purposes" ? "Purpose" : "Person met", "Visits", "People" }, new[] { 3f, 1f, 1f }, body, body.Count > 0, nobody), kind == "purposes" ? "Visitors by purpose" : "Visitors by person met", dates, format);
            }
            case "children":
            {
                var rows = await _db.GatePasses.AsNoTracking().Where(p => p.Kind == GatePass.Child && p.Date >= first && p.Date <= last && p.Status != GatePass.Cancelled).OrderBy(p => p.Id).ToListAsync();
                return await TableAsync(new("", new[] { "Date", "Child", "Class", "Reason", "Collected by", "Mobile", "Allowed by", "Out", "Back" }, new[] { 1.1f, 1.8f, 1f, 2f, 2f, 1.5f, 1.5f, 0.8f, 0.8f },
                    rows.Select(p => new object?[] { $"{p.Date:dd-MM-yyyy}", p.PersonName, p.ClassName, p.Reason, $"{p.CollectorName} ({p.CollectorAs})", p.CollectorPhone, p.Status == GatePass.Refused ? $"Refused by {p.AllowedByName}" : p.AllowedByName ?? p.CreatedByName, p.OutAt == null ? "Not used" : Time(p.OutAt), Returned(p) }).ToList(), false, "No child left early in these dates."),
                    "Children who left early", dates, format);
            }
            case "staff":
            {
                var rows = await _db.GatePasses.AsNoTracking().Where(p => p.Kind == GatePass.Staff && p.Date >= first && p.Date <= last).OrderBy(p => p.Id).ToListAsync();
                return await TableAsync(new("", new[] { "Date", "Name", "Reason", "Allowed by", "Out", "Back", "Written by" }, new[] { 1.1f, 2f, 2.4f, 1.6f, 0.8f, 0.9f, 1.5f },
                    rows.Select(p => new object?[] { $"{p.Date:dd-MM-yyyy}", p.PersonName, p.Reason, p.AllowedByName, Time(p.OutAt), Returned(p), p.CreatedByName }).ToList(), false, "No staff went out in these dates."), "Staff who went out", dates, format);
            }
            default: return NotFound();
        }
    }

    private static string? Returned(GatePass p) => p.OutAt == null || !p.WillReturn ? null : p.BackAt != null ? Time(p.BackAt) : "Not back";

    private static string? What(GateVisit v) => v.Status switch
    {
        GateVisit.Blocked => "Blocked, not let in",
        GateVisit.Refused => $"{v.AnsweredByName} couldn't meet",
        GateVisit.Inside when v.Date < SchoolClock.Today => "Never signed out",
        GateVisit.Inside => "Inside",
        GateVisit.Left => v.NoAnswer ? $"No answer, let in by {v.InByName}" : v.Note,
        _ => "At the gate"
    };

    private async Task<IActionResult> TableAsync(MoneyTable table, string heading, string subtitle, string format)
    {
        var name = heading.Replace(' ', '-');
        return format switch
        {
            "xlsx" => File(MoneyPdf.Excel(heading, subtitle, new[] { table }), ExpensesController.Xlsx, $"{name}.xlsx"),
            "pdf" => File(MoneyPdf.Pdf(await ExpensesController.HeaderAsync(_db, _settings, _db.BranchFilter), heading, subtitle, new[] { table }, table.Columns.Length > 6), "application/pdf", $"{name}.pdf"),
            _ => Ok(new { heading, subtitle, columns = table.Columns, rows = table.Rows, empty = table.Empty, total = table.Total })
        };
    }

    // ── Settings (head office) ──

    /// <summary>GET switch — Company Settings → School features.</summary>
    [HttpGet("switch")]
    [Authorize(Roles = UserAccess.Admin)]
    public async Task<IActionResult> GetSwitch() => Ok(new { enabled = (await _settings.GetAsync()).GateEnabled });

    [HttpPut("switch")]
    [HeadOfficeOnly]   // shared by every branch
    [Authorize(Roles = UserAccess.Admin)]
    public async Task<IActionResult> SaveSwitch([FromBody] LibrarySwitchRequest req)
    {
        var s = await _settings.GetAsync();
        (s.GateEnabled, s.UpdatedAt) = (req.Enabled, DateTime.UtcNow);
        await _db.SaveChangesAsync();
        await Audit("Updated", "Gate", 0, $"Visitors & Gate {(req.Enabled ? "on" : "off")}");
        return await GetSwitch();
    }

    [HttpGet("settings")]
    [HeadOfficeOnly]
    [Authorize(Roles = UserAccess.Admin)]
    public async Task<IActionResult> GetSettings()
    {
        var s = await _settings.GetAsync();
        var chosen = await _db.GateStaff.Select(x => x.UserId).ToListAsync();
        var logins = await StaffLogins().Select(u => new { u.Id, u.Username, u.Email }).ToListAsync();
        var names = (await _db.Employees.AsNoTracking().Where(e => e.IsActive).Select(e => new { e.Email, e.Name }).ToListAsync())
            .Where(e => !string.IsNullOrEmpty(e.Email)).GroupBy(e => e.Email.ToLower()).ToDictionary(g => g.Key, g => g.First().Name);
        return Ok(new
        {
            approval = s.GateApproval, photoRequired = s.GatePhotoRequired, closeAt = SchoolTimes.Parse(s.GateCloseAt, Gate.DefaultClose).ToString("HH:mm"), photoDays = Gate.PhotoDays,
            staff = logins.Select(u => new { userId = u.Id, name = names.GetValueOrDefault((u.Email ?? "").ToLower()) ?? u.Username, chosen = chosen.Contains(u.Id) }).OrderBy(u => u.name)
        });
    }

    [HttpPut("settings")]
    [HeadOfficeOnly]
    [Authorize(Roles = UserAccess.Admin)]
    public async Task<IActionResult> SaveSettings([FromBody] GateSettingsRequest req)
    {
        if (!TimeOnly.TryParseExact(req.CloseAt?.Trim(), "HH:mm", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var close)) return Bad("Enter the closing time like 17:00.");
        var s = await _settings.GetAsync();
        (s.GateApproval, s.GatePhotoRequired, s.GateCloseAt, s.UpdatedAt) = (req.Approval, req.PhotoRequired, close.ToString("HH:mm"), DateTime.UtcNow);
        var wanted = (req.StaffUserIds ?? new()).Distinct().ToList();
        var valid = await StaffLogins().Where(u => wanted.Contains(u.Id)).Select(u => u.Id).ToListAsync();
        var now = await _db.GateStaff.ToListAsync();
        _db.GateStaff.RemoveRange(now.Where(x => !valid.Contains(x.UserId)));
        _db.GateStaff.AddRange(valid.Where(id => now.All(x => x.UserId != id)).Select(id => new GateStaff { UserId = id }));
        await _db.SaveChangesAsync();
        await Audit("Updated", "Gate", 0, $"Gate settings: {valid.Count} gate staff, asking first {(req.Approval ? "on" : "off")}, photo {(req.PhotoRequired ? "needed" : "optional")}, closing at {s.GateCloseAt}");
        return await GetSettings();
    }

    private IQueryable<User> StaffLogins() => _db.Users.Where(u => u.IsActive && u.Role != UserAccess.Admin && u.Role != SchoolViewer.ParentRole);
}

public class BlockRequest { public string? Name { get; set; } public string? Phone { get; set; } public string? Reason { get; set; } }

public class GateSettingsRequest
{
    public bool Approval { get; set; }
    public bool PhotoRequired { get; set; }
    public string? CloseAt { get; set; }
    public List<int>? StaffUserIds { get; set; }
}
