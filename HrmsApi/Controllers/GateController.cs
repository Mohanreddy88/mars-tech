using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Security.Claims;
using HrmsApi.Data;
using HrmsApi.Hubs;
using HrmsApi.Models;
using HrmsApi.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace HrmsApi.Controllers;

/// <summary>
/// Visitors &amp; Gate (India, off until switched on). Admins and the gate staff the school chose (<see cref="Gate.LoadUserAsync"/>) let visitors in
/// and out; every staff member answers for their own visitors and announces them. This file: visitors. Children and staff going out:
/// GateController.Passes.cs. Blocked people, reports and settings: GateController.Office.cs.
/// </summary>
[ApiController]
[Route("api/school/gate")]
[Authorize]
[RequiresSchoolFeatures]
[RequiresIndia]
[BranchAdminAllowed]   // school groups: every branch has its own gate
public partial class GateController : ControllerBase
{
    private readonly HrmsDbContext _db;
    private readonly ICompanySettingsService _settings;
    private readonly IAuditService _audit;
    private readonly IPushService _push;
    private readonly IChatNotifier _live;
    private readonly IMediaStore _media;

    public GateController(HrmsDbContext db, ICompanySettingsService settings, IAuditService audit, IPushService push, IChatNotifier live, IMediaStore media)
    {
        _db = db; _settings = settings; _audit = audit; _push = push; _live = live; _media = media;
    }

    // ── The gate's page ──

    /// <summary>GET overview — who is at the gate, inside and expected today, and today's passes.</summary>
    [HttpGet("overview")]
    public async Task<IActionResult> Overview()
    {
        var (me, no) = await RunnerAsync();
        if (me == null) return no!;
        var today = SchoolClock.Today;
        var s = await _settings.GetAsync();
        var visits = await _db.GateVisits.AsNoTracking().Where(v => v.Date == today && v.Status != GateVisit.Cancelled).OrderBy(v => v.Id).ToListAsync();
        var passes = await _db.GatePasses.AsNoTracking().Where(p => p.Date == today && (GatePass.Open.Contains(p.Status) || p.Status == GatePass.Out)).OrderBy(p => p.Id).ToListAsync();
        return Ok(new
        {
            today = Ymd(today), isAdmin = me.IsAdmin, approval = s.GateApproval, photoRequired = s.GatePhotoRequired, purposes = GateVisit.Purposes,
            hosts = await HostsAsync(), branches = await BranchChoicesAsync(),
            atGate = visits.Where(v => GateVisit.AtGate.Contains(v.Status) && v.OutAt == null).Select(v => VisitDto(v, true)),
            inside = visits.Where(v => v.Status == GateVisit.Inside).OrderBy(v => v.InAt).Select(v => VisitDto(v, true)),
            expected = visits.Where(v => v.Status == GateVisit.Expected).OrderBy(v => v.ExpectedAt ?? "99").Select(v => VisitDto(v, true)),
            visitorsToday = visits.Count(v => v.InAt != null),
            passes = passes.Where(p => GatePass.Open.Contains(p.Status)).Select(PassDto),
            outNow = passes.Where(p => p.Status == GatePass.Out && p.WillReturn).Select(PassDto)
        });
    }

    /// <summary>GET person?phone= — what the school knows about a mobile number: the last visit, a parent's children, today's appointment, a block.</summary>
    [HttpGet("person")]
    public async Task<IActionResult> Person([FromQuery] string? phone = null)
    {
        var (me, no) = await RunnerAsync();
        if (me == null) return no!;
        var (number, problem) = PhoneNumbers.Normalize(phone);
        if (number == null) return Bad(problem ?? "Enter the mobile number.");
        var today = SchoolClock.Today;
        var last = await _db.GateVisits.AsNoTracking().Where(v => v.Phone == number && v.InAt != null).OrderByDescending(v => v.Id).FirstOrDefaultAsync();
        var parent = await _db.Parents.AsNoTracking().Where(p => p.Phone == number && p.IsActive).Select(p => new { p.Id, p.FullName }).FirstOrDefaultAsync();
        var children = parent == null ? new() : await _db.StudentParents.AsNoTracking().Where(p => p.ParentId == parent.Id && p.Student.IsActive).OrderBy(p => p.Student.FullName)
            .Select(p => new ChildName(p.StudentId, p.Student.FullName, p.Student.Class != null ? p.Student.Class.Name : null)).ToListAsync();
        var pickup = parent != null ? null : await _db.PickupPeople.AsNoTracking().Where(p => p.Phone == number && p.Status == PickupPerson.Approved && p.Student.IsActive)
            .Select(p => new { p.FullName, p.StudentId, child = p.Student.FullName, cls = p.Student.Class != null ? p.Student.Class.Name : null }).FirstOrDefaultAsync();
        if (pickup != null && children.Count == 0) children.Add(new(pickup.StudentId, pickup.child, pickup.cls));
        var expected = await _db.GateVisits.AsNoTracking().Where(v => v.Phone == number && v.Date == today && v.Status == GateVisit.Expected).OrderBy(v => v.Id).FirstOrDefaultAsync();
        var block = await Gate.BlockAsync(_db, number, _db.BranchFilter);
        return Ok(new
        {
            phone = number, name = expected?.Name ?? parent?.FullName ?? pickup?.FullName ?? last?.Name, isParent = parent != null, children,
            from = last?.From, vehicleNo = last?.VehicleNo, lastVisit = last == null ? null : Ymd(last.Date), photoOf = last?.PhotoPath != null ? last.Id : (int?)null,
            inside = await _db.GateVisits.AnyAsync(v => v.Phone == number && v.Date == today && v.Status == GateVisit.Inside),
            expected = expected == null ? null : VisitDto(expected, true), blocked = block?.Reason
        });
    }

    /// <summary>GET scan?code= — a scanned visitor pass or gate pass, a typed pass number, or the ID card of a child or staff member with a pass today.</summary>
    [HttpGet("scan")]
    public async Task<IActionResult> Scan([FromQuery] string? code = null)
    {
        var (me, no) = await RunnerAsync();
        if (me == null) return no!;
        code = code?.Trim() ?? "";
        if (code.Length == 0) return Bad("Scan a pass or type its number.");
        var (kind, id) = Gate.Read(code) ?? ("", 0);
        var number = code.ToUpperInvariant();
        var visit = kind == "OUT" ? null : await _db.GateVisits.AsNoTracking().FirstOrDefaultAsync(v => kind == "VIS" ? v.Id == id : v.PassNo == number);
        if (visit != null) return visit.Date == SchoolClock.Today ? Ok(new { visit = VisitDto(visit, true) }) : Bad($"This pass was for {visit.Date:d MMM yyyy}.");
        var pass = kind == "VIS" ? null : await _db.GatePasses.AsNoTracking().FirstOrDefaultAsync(p => kind == "OUT" ? p.Id == id : p.PassNo == number);
        if (pass == null && kind == "")
        {
            var (child, staff) = await Library.FindPersonAsync(_db, code);
            if (child == null && staff == null) return NotFound(new { message = "No pass has this number." });
            var today = SchoolClock.Today;
            var (sid, eid) = (child?.Id, staff?.Id);
            pass = await _db.GatePasses.AsNoTracking().Where(p => p.Date == today && p.StudentId == sid && p.EmployeeId == eid && (GatePass.Open.Contains(p.Status) || p.Status == GatePass.Out)).OrderByDescending(p => p.Id).FirstOrDefaultAsync();
            if (pass == null) return NotFound(new { message = $"{child?.FullName ?? staff!.Name} has no gate pass today." });
        }
        if (pass == null) return NotFound(new { message = "No pass has this number." });
        return pass.Date == SchoolClock.Today ? Ok(new { pass = PassDto(pass) }) : Bad($"This pass was for {pass.Date:d MMM yyyy}.");
    }

    // ── A visitor comes ──

    /// <summary>
    /// POST visits — someone is at the gate. The person they meet is asked when the school wants that and they have a login; otherwise the
    /// visitor goes straight in. A blocked person is written down but never let in. Sent twice with the same key = one visit.
    /// </summary>
    [HttpPost("visits")]
    [RequestSizeLimit(6 * 1024 * 1024)]
    public async Task<IActionResult> Arrive([FromBody] VisitRequest req)
    {
        var (me, no) = await RunnerAsync();
        if (me == null) return no!;
        var s = await _settings.GetAsync();
        var key = Clean(req.Key, 40);
        if (key != null && await _db.GateVisits.AsNoTracking().FirstOrDefaultAsync(v => v.ClientKey == key) is { } same) return Ok(VisitDto(same, true));
        var (visit, wrong) = await NewVisitAsync(me, req, me.BranchId);
        if (visit == null) return Bad(wrong!);
        var (photo, ext, bad) = Gate.Photo(req.Photo);
        if (bad != null) return Bad(bad);
        var block = await Gate.BlockAsync(_db, visit.Phone, visit.BranchId);
        if (photo == null && s.GatePhotoRequired && block == null) return Bad("Take a photo of the visitor first.");
        if (await _db.GateVisits.AnyAsync(v => v.Phone == visit.Phone && v.Date == visit.Date && (v.Status == GateVisit.Inside || (v.OutAt == null && GateVisit.AtGate.Contains(v.Status)))))
            return Bad($"{visit.Name} is on today's list already. Mark the earlier visit as left first.");

        var host = await Gate.LoginsOfAsync(_db, visit.HostEmployeeId);
        visit.ClientKey = key;
        visit.Asked = block == null && s.GateApproval && host.Count > 0;
        visit.Status = block != null ? GateVisit.Blocked : visit.Asked ? GateVisit.Waiting : GateVisit.Inside;
        if (block != null) visit.Answer = block.Reason;
        if (visit.Status == GateVisit.Inside) (visit.InAt, visit.InByName) = (DateTime.UtcNow, me.Name);
        if (photo != null) visit.PhotoPath = await SavePhotoAsync(photo, ext!);
        try { visit = await AddAsync(visit); }
        catch when (visit.PhotoPath != null) { _media.Delete(visit.PhotoPath); throw; }

        if (block != null)
            await SchoolAlerts.SendAsync(_db, _push, _live, await Gate.AdminsAsync(_db, visit.BranchId), $"Blocked person at the gate: {visit.Name}",
                $"{visit.Phone}. Blocked because: {block.Reason}. {me.Name} was told not to let them in.", "school_gate", "/school/gate", "gate", new { visit.Id });
        else if (host.Count > 0)
            await SchoolAlerts.SendAsync(_db, _push, _live, host, visit.Asked ? $"{visit.Name} is at the gate to meet you" : $"{visit.Name} is coming to meet you",
                About(visit) + (visit.Asked ? " Answer in the app: send in, please wait, or can't meet." : ""), "school_gate", "/school/my-visitors", "gate", new { visit.Id });
        await TellGateAsync(visit.BranchId, visit.Id);
        return Ok(VisitDto(visit, true));
    }

    /// <summary>POST visits/{id}/let-in — goes in now: answered, expected today, or nobody answered (that is noted). A refused or blocked person only by an admin.</summary>
    [HttpPost("visits/{id:int}/let-in")]
    [RequestSizeLimit(6 * 1024 * 1024)]
    public async Task<IActionResult> LetIn(int id, [FromBody] LetInRequest req)
    {
        var (me, no) = await RunnerAsync();
        if (me == null) return no!;
        var v = await VisitAsync(id);
        if (v.Status == GateVisit.Inside) return Ok(VisitDto(v, true));   // pressed twice
        if (v.Date != SchoolClock.Today) return Bad($"This visit is for {v.Date:d MMM yyyy}.");
        if (v.OutAt != null || v.Status is GateVisit.Left or GateVisit.Cancelled) return Bad("This visit is over. Write the visitor down again.");
        var block = await Gate.BlockAsync(_db, v.Phone, v.BranchId);
        if (block != null && !me.IsAdmin) return Bad($"{v.Name} is blocked by the school. Don't let them in; ask the office.");
        if (v.Status == GateVisit.Refused && !me.IsAdmin) return Bad($"{v.HostName} can't meet {v.Name}. Only the office can let them in.");
        var (photo, ext, bad) = Gate.Photo(req.Photo);
        if (bad != null) return Bad(bad);
        if (photo == null && v.PhotoPath == null && (await _settings.GetAsync()).GatePhotoRequired) return Bad("Take a photo of the visitor first.");
        if (req.People is < 1 or > 50) return Bad("Check the number of people.");
        if (CardProblem(req.CardNo) is { } card) return Bad(card);
        var before = v.Status;
        v.NoAnswer = v.Status == GateVisit.Waiting;
        (v.Status, v.InAt, v.InByName) = (GateVisit.Inside, DateTime.UtcNow, me.Name);
        if (req.People != null) v.People = req.People.Value;
        v.VehicleNo = Clean(req.VehicleNo, 20)?.ToUpperInvariant() ?? v.VehicleNo;
        v.CardNo = Clean(req.CardNo, 20) ?? v.CardNo;
        var old = v.PhotoPath;
        if (photo != null) v.PhotoPath = await SavePhotoAsync(photo, ext!);
        if (await SaveAsync() is { } changed)
        {
            if (photo != null) _media.Delete(v.PhotoPath!);
            return changed;
        }
        if (photo != null && old != null) _media.Delete(old);
        // The person who sent them in knows already
        if (before != GateVisit.Approved)
            await SchoolAlerts.SendAsync(_db, _push, _live, await Gate.LoginsOfAsync(_db, v.HostEmployeeId), $"{v.Name} is coming to meet you", About(v), "school_gate", "/school/my-visitors", "gate", new { v.Id });
        if (before is GateVisit.Blocked or GateVisit.Refused) await Audit("Updated", "GateVisit", v.Id, $"Let in {v.Name} ({v.Phone}) though {(before == GateVisit.Blocked ? "blocked" : $"{v.HostName} couldn't meet")}");
        await TellGateAsync(v.BranchId, v.Id);
        return Ok(VisitDto(v, true));
    }

    /// <summary>POST visits/{id}/left — the visitor went out.</summary>
    [HttpPost("visits/{id:int}/left")]
    public async Task<IActionResult> Leave(int id)
    {
        var (me, no) = await RunnerAsync();
        if (me == null) return no!;
        var v = await VisitAsync(id);
        if (v.Status == GateVisit.Left) return Ok(VisitDto(v, true));
        if (v.Status != GateVisit.Inside) return Bad($"{v.Name} isn't inside.");
        if (v.Date != SchoolClock.Today) return Bad($"This visit was on {v.Date:d MMM yyyy}. It stays in the list of visitors who never signed out.");
        (v.Status, v.OutAt, v.OutByName) = (GateVisit.Left, DateTime.UtcNow, me.Name);
        if (await SaveAsync() is { } changed) return changed;
        await TellGateAsync(v.BranchId, v.Id);
        return Ok(VisitDto(v, true));
    }

    /// <summary>POST visits/{id}/close — not coming in: went away again, or sent away after "can't meet" or a block.</summary>
    [HttpPost("visits/{id:int}/close")]
    public async Task<IActionResult> Close(int id)
    {
        var (me, no) = await RunnerAsync();
        if (me == null) return no!;
        var v = await VisitAsync(id);
        if (v.Status is GateVisit.Refused or GateVisit.Blocked) (v.OutAt, v.OutByName) = (v.OutAt ?? DateTime.UtcNow, v.OutByName ?? me.Name);
        else if (v.Status is GateVisit.Waiting or GateVisit.Wait or GateVisit.Approved or GateVisit.Expected) (v.Status, v.OutByName) = (GateVisit.Cancelled, me.Name);
        else return Bad("This visit can't be closed any more.");
        if (await SaveAsync() is { } changed) return changed;
        await TellGateAsync(v.BranchId, v.Id);
        return Ok(VisitDto(v, true));
    }

    // ── The register ──

    /// <summary>GET visits?from=&amp;to=&amp;q=&amp;purpose=&amp;open= — the register, newest first (at most 300). open=1: never signed out.</summary>
    [HttpGet("visits")]
    public async Task<IActionResult> Visits([FromQuery] DateTime? from = null, [FromQuery] DateTime? to = null, [FromQuery] string? q = null, [FromQuery] string? purpose = null, [FromQuery] bool open = false)
    {
        var (me, no) = await RunnerAsync();
        if (me == null) return no!;
        var rows = Register(from, to, q, purpose, open);
        return Ok(new { count = await rows.CountAsync(), rows = (await rows.OrderByDescending(v => v.Id).Take(300).ToListAsync()).Select(v => VisitDto(v, true)) });
    }

    private IQueryable<GateVisit> Register(DateTime? from, DateTime? to, string? q, string? purpose, bool open)
    {
        var today = SchoolClock.Today;
        var (first, last) = ((from ?? today).Date, (to ?? today).Date);
        var rows = _db.GateVisits.AsNoTracking().Where(v => v.Date >= first && v.Date <= last && v.Status != GateVisit.Cancelled && v.Status != GateVisit.Expected);
        if (!string.IsNullOrWhiteSpace(purpose)) rows = rows.Where(v => v.Purpose == purpose);
        if (open) rows = rows.Where(v => v.Status == GateVisit.Inside && v.Date < today);
        var term = q?.Trim().ToLower() ?? "";
        if (term.Length > 0)
        {
            var digits = new string(term.Where(char.IsDigit).ToArray());
            rows = rows.Where(v => v.Name.ToLower().Contains(term) || v.HostName.ToLower().Contains(term) || v.PassNo.ToLower().Contains(term) || (v.StudentName != null && v.StudentName.ToLower().Contains(term))
                                   || (v.VehicleNo != null && v.VehicleNo.ToLower().Contains(term)) || (digits.Length >= 4 && v.Phone.Contains(digits)));
        }
        return rows;
    }

    /// <summary>GET visits/{id}/photo — for the gate, the office and the person visited.</summary>
    [HttpGet("visits/{id:int}/photo")]
    public async Task<IActionResult> VisitPhoto(int id)
    {
        if (await OffAsync() is { } off) return off;
        var me = await SchoolViewer.LoadAsync(_db, User);
        if (me == null) return Unauthorized();
        var runs = await Gate.LoadUserAsync(_db, User) != null;
        var v = await _db.GateVisits.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
        if (v == null) return NotFound();
        if (!runs && (me.EmployeeId == null || v.HostEmployeeId != me.EmployeeId)) return Forbid();
        var full = v.PhotoPath == null ? null : _media.FullPath(v.PhotoPath);
        if (full == null) return NotFound(new { message = "There is no photo." });
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        return PhysicalFile(full, full.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ? "image/png" : "image/jpeg");
    }

    /// <summary>GET visits/{id}/pass?format=a6|thermal — the pass to print.</summary>
    [HttpGet("visits/{id:int}/pass")]
    public async Task<IActionResult> VisitPass(int id, [FromQuery] string format = "a6")
    {
        var (me, no) = await RunnerAsync();
        if (me == null) return no!;
        var v = await VisitAsync(id);
        if (v.InAt == null) return Bad("The pass is printed when the visitor goes in.");
        var full = v.PhotoPath == null ? null : _media.FullPath(v.PhotoPath);
        return File(GatePdf.Visitor(await ExpensesController.HeaderAsync(_db, _settings, v.BranchId), v, full == null ? null : await System.IO.File.ReadAllBytesAsync(full), format), "application/pdf", $"Visitor-{v.PassNo}.pdf");
    }

    // ── The person visited ──

    /// <summary>GET mine — a staff member's own visitors: waiting for an answer, today, announced and the last 30 days.</summary>
    [HttpGet("mine")]
    public async Task<IActionResult> Mine()
    {
        var (me, no) = await StaffAsync();
        if (me == null) return no!;
        var today = SchoolClock.Today;
        var since = today.AddDays(-30);
        var rows = me.EmployeeId == null ? new() : await _db.GateVisits.AsNoTracking().Where(v => v.HostEmployeeId == me.EmployeeId && v.Date >= since && v.Status != GateVisit.Cancelled).ToListAsync();
        return Ok(new
        {
            today = Ymd(today), linked = me.EmployeeId != null, purposes = GateVisit.Purposes, passes = me.IsStaff,
            branches = me.BranchId != null ? new() : await BranchChoicesAsync(),
            now = rows.Where(v => v.Date == today && v.OutAt == null && (v.Status is GateVisit.Waiting or GateVisit.Wait or GateVisit.Approved or GateVisit.Refused or GateVisit.Inside)).OrderBy(v => v.Id).Select(v => VisitDto(v, false)),
            expected = rows.Where(v => v.Status == GateVisit.Expected && v.Date >= today).OrderBy(v => v.Date).ThenBy(v => v.ExpectedAt ?? "99").Select(v => VisitDto(v, false)),
            before = rows.Where(v => v.InAt != null && (v.Date < today || v.OutAt != null)).OrderByDescending(v => v.Id).Take(50).Select(v => VisitDto(v, false))
        });
    }

    /// <summary>POST visits/{id}/answer — "in", "wait" or "no", by the person visited or an admin.</summary>
    [HttpPost("visits/{id:int}/answer")]
    public async Task<IActionResult> AnswerVisit(int id, [FromBody] AnswerRequest req)
    {
        var (me, no) = await StaffAsync();
        if (me == null) return no!;
        var v = await VisitAsync(id);
        if (!me.IsAdmin && (me.EmployeeId == null || v.HostEmployeeId != me.EmployeeId)) return Forbid();
        if (v.Date != SchoolClock.Today || v.OutAt != null || v.Status is not (GateVisit.Waiting or GateVisit.Wait or GateVisit.Approved or GateVisit.Refused))
            return Bad(v.Status == GateVisit.Inside ? $"{v.Name} is inside already." : "This visitor isn't waiting any more.");
        var status = req.Answer switch { "in" => GateVisit.Approved, "wait" => GateVisit.Wait, "no" => GateVisit.Refused, _ => null };
        if (status == null) return Bad("Choose an answer.");
        (v.Status, v.Answer, v.AnsweredByName, v.AnsweredAt) = (status, Clean(req.Note, 200), me.Name, DateTime.UtcNow);
        if (await SaveAsync() is { } changed) return changed;
        var says = status == GateVisit.Approved ? $"Send {v.Name} in" : status == GateVisit.Wait ? $"{v.Name}: please wait" : $"{v.Name}: can't meet";
        var to = (await Gate.GateLoginsAsync(_db, v.BranchId)).Append(v.CreatedByUserId).Where(u => u != me.UserId).ToList();
        await SchoolAlerts.SendAsync(_db, _push, _live, to, says, $"From {me.Name}." + (v.Answer != null ? $" {v.Answer}" : ""), "school_gate", "/school/gate", "gate", new { v.Id });
        return Ok(VisitDto(v, false));
    }

    /// <summary>POST expected — a visitor announced for today or the next 60 days: staff for themselves, the gate and the office for anyone.</summary>
    [HttpPost("expected")]
    public async Task<IActionResult> Announce([FromBody] VisitRequest req)
    {
        var (me, no) = await StaffAsync();
        if (me == null) return no!;
        var runs = await Gate.LoadUserAsync(_db, User) != null;
        if (!runs || req.HostId == null) req.HostId = me.EmployeeId ?? (runs ? null : -1);
        if (req.HostId == -1) return Bad("Your login isn't linked to a staff record. Ask the office.");
        var today = SchoolClock.Today;
        var day = (req.Date ?? today).Date;
        if (day < today || day > today.AddDays(60)) return Bad("Choose today or a day in the next 60 days.");
        var time = Clean(req.Time, 5);
        if (time != null && !TimeOnly.TryParseExact(time, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out _)) return Bad("Enter the time like 15:30.");
        var (visit, wrong) = await NewVisitAsync(me, req, me.BranchId);
        if (visit == null) return Bad(wrong!);
        if (await Gate.BlockAsync(_db, visit.Phone, visit.BranchId) != null) return Bad($"{visit.Name} is not allowed in the school. Please ask the office.");
        if (await _db.GateVisits.AnyAsync(v => v.Phone == visit.Phone && v.Date == day && v.Status == GateVisit.Expected && v.HostEmployeeId == visit.HostEmployeeId)) return Bad($"{visit.Name} is on the list for this day already.");
        (visit.Date, visit.ExpectedAt, visit.Status) = (day, time, GateVisit.Expected);
        visit = await AddAsync(visit);
        await TellGateAsync(visit.BranchId, visit.Id);
        return Ok(VisitDto(visit, runs));
    }

    /// <summary>POST expected/{id}/cancel — the announced visitor isn't coming.</summary>
    [HttpPost("expected/{id:int}/cancel")]
    public async Task<IActionResult> CancelExpected(int id)
    {
        var (me, no) = await StaffAsync();
        if (me == null) return no!;
        var runs = await Gate.LoadUserAsync(_db, User) != null;
        var v = await VisitAsync(id);
        if (!runs && (me.EmployeeId == null || v.HostEmployeeId != me.EmployeeId)) return Forbid();
        if (v.Status == GateVisit.Cancelled) return Ok(VisitDto(v, runs));
        if (v.Status != GateVisit.Expected) return Bad($"{v.Name} has come already.");
        (v.Status, v.OutByName) = (GateVisit.Cancelled, me.Name);
        if (await SaveAsync() is { } changed) return changed;
        await TellGateAsync(v.BranchId, v.Id);
        return Ok(VisitDto(v, runs));
    }

    // ── Shared ──

    /// <summary>The visit as asked for, checked; not saved yet.</summary>
    private async Task<(GateVisit? visit, string? problem)> NewVisitAsync(SchoolViewer me, VisitRequest req, int? ownBranch)
    {
        var name = Clean(req.Name, 100);
        if (name == null) return (null, "Enter the visitor's name.");
        var (phone, problem) = PhoneNumbers.Normalize(req.Phone);
        if (phone == null) return (null, problem ?? "Enter the visitor's mobile number.");
        if (!GateVisit.Purposes.Contains(req.Purpose)) return (null, "Choose why they come.");
        if (req.People is < 1 or > 50) return (null, "Check the number of people.");
        if (CardProblem(req.CardNo) is { } card) return (null, card);
        var host = req.HostId == null ? null : await Library.Staff(_db).AsNoTracking().Where(e => e.Id == req.HostId).Select(e => new { e.Id, e.Name, e.BranchId }).FirstOrDefaultAsync();
        if (req.HostId != null && host == null) return (null, "Choose whom they meet.");
        var child = req.StudentId == null ? null : await _db.Students.AsNoTracking().Where(s => s.Id == req.StudentId && s.IsActive).Select(s => new { s.Id, s.FullName, s.BranchId }).FirstOrDefaultAsync();
        if (req.StudentId != null && child == null) return (null, "Child not found.");
        var (branch, choose) = await BranchAsync(req.BranchId ?? ownBranch ?? host?.BranchId ?? child?.BranchId);
        if (choose != null) return (null, choose);
        return (new GateVisit
        {
            BranchId = branch, Date = SchoolClock.Today, Name = name, Phone = phone, From = Clean(req.From, 100), Purpose = req.Purpose!, HostEmployeeId = host?.Id, HostName = host?.Name ?? GateVisit.Office,
            StudentId = child?.Id, StudentName = child?.FullName, People = req.People ?? 1, VehicleNo = Clean(req.VehicleNo, 20)?.ToUpperInvariant(), CardNo = Clean(req.CardNo, 20), Note = Clean(req.Note, 300),
            CreatedByUserId = me.UserId, CreatedByName = me.Name
        }, null);
    }

    /// <summary>The visitor card is the school's own badge: a 12-digit number is somebody's Aadhaar, which isn't kept.</summary>
    private static string? CardProblem(string? card) => card != null && card.Count(char.IsDigit) == 12 ? "Don't write an Aadhaar number. Enter the number of the school's visitor card." : null;

    private static string About(GateVisit v) => $"{v.Purpose}{(v.StudentName != null ? $", about {v.StudentName}" : "")}{(v.From != null ? $", from {v.From}" : "")}{(v.People > 1 ? $", {v.People} people" : "")}.";

    /// <summary>Saves a new visit or pass with the next number of the day; again with a fresh one when two gates took it at the same moment.</summary>
    private async Task<T> AddAsync<T>(T row) where T : class
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                if (row is GateVisit v) v.PassNo = await NextAsync("VIS", v.BranchId, v.Date, _db.GateVisits.IgnoreQueryFilters().Select(x => x.PassNo));
                else if (row is GatePass p) p.PassNo = await NextAsync("OUT", p.BranchId, p.Date, _db.GatePasses.IgnoreQueryFilters().Select(x => x.PassNo));
                _db.Add(row);
                await _db.SaveChangesAsync();
                return row;
            }
            catch (DbUpdateException) when (attempt < 8)
            {
                _db.ChangeTracker.Clear();
                // The same press sent twice: the first one counts
                if (row is GateVisit { ClientKey: { } k } && await _db.GateVisits.AsNoTracking().FirstOrDefaultAsync(x => x.ClientKey == k) is T sameVisit) return sameVisit;
                if (row is GatePass { ClientKey: { } c } && await _db.GatePasses.AsNoTracking().FirstOrDefaultAsync(x => x.ClientKey == c) is T samePass) return samePass;
                await Task.Delay(Random.Shared.Next(10, 40 * attempt));
            }
        }
    }

    private async Task<string> NextAsync(string kind, int? branchId, DateTime day, IQueryable<string> numbers)
    {
        var branch = branchId == null ? null : await _db.Branches.AsNoTracking().FirstOrDefaultAsync(b => b.Id == branchId);
        return await new BranchNumbers.Counter(numbers).TakeAsync($"{BranchNumbers.Code(branch)}{kind}-{day:yyMMdd}-");
    }

    /// <summary>Saves a change; the answer to send when someone else changed the same thing a moment before.</summary>
    private async Task<IActionResult?> SaveAsync()
    {
        try { await _db.SaveChangesAsync(); return null; }
        catch (DbUpdateConcurrencyException) { _db.ChangeTracker.Clear(); return Conflict(new { message = "Someone else changed this a moment ago. Look at the list again." }); }
    }

    private async Task<string> SavePhotoAsync(byte[] photo, string ext)
    {
        using var stream = new MemoryStream(photo);
        return (await _media.SaveAsync($"{_media.CompanyFolder}/gate/{SchoolClock.Today:yyyyMM}", ext, stream, photo.Length)).relativePath;
    }

    /// <summary>Open gate pages load again.</summary>
    private async Task TellGateAsync(int? branchId, int id) =>
        await _live.SendAsync((await Gate.GateLoginsAsync(_db, branchId)).Concat(await Gate.AdminsAsync(_db, branchId)).Distinct().ToList(), "gate", new { id });

    private async Task<GateVisit> VisitAsync(int id) => await _db.GateVisits.FirstOrDefaultAsync(v => v.Id == id) ?? throw new KeyNotFoundException("Visit not found.");

    private async Task<IActionResult?> OffAsync() =>
        (await _settings.GetAsync()).GateEnabled ? null : BadRequest(new { message = "Visitors & Gate is switched off (Company Settings → School features)." });

    /// <summary>An admin or the gate staff, or the answer to send back.</summary>
    private async Task<(SchoolViewer? me, IActionResult? no)> RunnerAsync()
    {
        if (await OffAsync() is { } off) return (null, off);
        var me = await Gate.LoadUserAsync(_db, User);
        return me == null ? (null, Forbid()) : (me, null);
    }

    /// <summary>Any staff login (never a parent), or the answer to send back.</summary>
    private async Task<(SchoolViewer? me, IActionResult? no)> StaffAsync()
    {
        if (await OffAsync() is { } off) return (null, off);
        var me = await SchoolViewer.LoadAsync(_db, User);
        return me == null || me.IsParent || User.IsInRole(SchoolViewer.ParentRole) ? (null, Forbid()) : (me, null);
    }

    private async Task<List<HostName>> HostsAsync() =>
        await Library.Staff(_db).AsNoTracking().OrderBy(e => e.Name).Select(e => new HostName(e.Id, e.Name, e.Designation, e.BranchId)).ToListAsync();

    private async Task<List<BranchName>> BranchChoicesAsync() => _db.BranchFilter != null ? new()
        : await _db.Branches.AsNoTracking().OrderBy(b => b.SortOrder).ThenBy(b => b.Name).Select(b => new BranchName(b.Id, b.Name)).ToListAsync();

    /// <summary>The branch it belongs to: the one this request is limited to, else the one given (needed when the school has branches).</summary>
    private async Task<(int? branch, string? problem)> BranchAsync(int? asked)
    {
        if (_db.BranchFilter != null) return (_db.BranchFilter, null);
        var ids = await _db.Branches.Select(b => b.Id).ToListAsync();
        if (ids.Count == 0) return (null, null);
        return asked is { } id && ids.Contains(id) ? (id, null) : (null, "Choose the branch.");
    }

    /// <summary>The reason of a block is only for the gate and the office.</summary>
    private static object VisitDto(GateVisit v, bool gate) => new
    {
        v.Id, v.PassNo, v.BranchId, date = Ymd(v.Date), v.Status, v.Name, v.Phone, v.From, v.Purpose, hostId = v.HostEmployeeId, host = v.HostName, v.StudentId, child = v.StudentName, v.People, v.VehicleNo, v.CardNo, v.Note,
        hasPhoto = v.PhotoPath != null, expectedAt = v.ExpectedAt, v.Asked, answer = v.Status == GateVisit.Blocked && !gate ? null : v.Answer, answeredBy = v.AnsweredByName, v.NoAnswer,
        arrivedAt = Time(v.Status == GateVisit.Expected || v.ExpectedAt != null ? v.InAt : v.CreatedAt), inAt = Time(v.InAt), inBy = v.InByName, outAt = Time(v.OutAt), outBy = v.OutByName, by = v.CreatedByName,
        neverLeft = v.Status == GateVisit.Inside && v.Date < SchoolClock.Today
    };

    private static string? Time(DateTime? utc) => utc == null ? null : SchoolClock.LocalTime(utc.Value);
    private static string Ymd(DateTime d) => d.ToString("yyyy-MM-dd");
    private static string? Clean(string? s, int max) => string.IsNullOrWhiteSpace(s) ? null : s.Trim() is var t && t.Length > max ? t[..max] : s.Trim();
    private BadRequestObjectResult Bad(string message) => BadRequest(new { message });
    private sealed record BranchName(int Id, string Name);
    private sealed record HostName(int Id, string Name, string Detail, int? BranchId);
    private sealed record ChildName(int Id, string Name, string? ClassName);

    private Task Audit(string action, string type, int id, string text) =>
        _audit.LogAsync(action, type, id.ToString(), text, User.Identity?.Name ?? "unknown",
            int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var uid) ? uid : null, null, null, HttpContext.Connection.RemoteIpAddress?.ToString());
}

public class LetInRequest
{
    public int? People { get; set; }
    public string? VehicleNo { get; set; }
    public string? CardNo { get; set; }
    /// <summary>"data:image/jpeg;base64,…".</summary>
    public string? Photo { get; set; }
}

public class VisitRequest : LetInRequest
{
    public string? Key { get; set; }
    public int? BranchId { get; set; }
    public string? Name { get; set; }
    public string? Phone { get; set; }
    public string? From { get; set; }
    public string? Purpose { get; set; }
    /// <summary>The staff member they meet; null = the office.</summary>
    public int? HostId { get; set; }
    public int? StudentId { get; set; }
    public string? Note { get; set; }
    /// <summary>For a visitor announced before: the day and "HH:mm".</summary>
    public DateTime? Date { get; set; }
    public string? Time { get; set; }
}

public class AnswerRequest
{
    /// <summary>"in", "wait" or "no".</summary>
    public string? Answer { get; set; }
    public string? Note { get; set; }
}
