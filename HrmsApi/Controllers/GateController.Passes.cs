using System.Globalization;
using HrmsApi.Models;
using HrmsApi.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace HrmsApi.Controllers;

/// <summary>Gate passes: children leaving during school (made by the office or a class teacher) and staff going out (written down at the gate).</summary>
public partial class GateController
{
    /// <summary>GET passes?from=&amp;to=&amp;kind= — the office and the gate: all; class teachers: their classes' children. Newest first (at most 300).</summary>
    [HttpGet("passes")]
    public async Task<IActionResult> Passes([FromQuery] DateTime? from = null, [FromQuery] DateTime? to = null, [FromQuery] string? kind = null)
    {
        var (me, runs, no) = await PassUserAsync();
        if (me == null) return no!;
        var today = SchoolClock.Today;
        var (first, last) = ((from ?? today).Date, (to ?? today).Date);
        var rows = _db.GatePasses.AsNoTracking().Where(p => p.Date >= first && p.Date <= last);
        if (kind is GatePass.Child or GatePass.Staff) rows = rows.Where(p => p.Kind == kind);
        if (!runs) rows = rows.Where(p => p.Kind == GatePass.Child && p.Student!.ClassId != null && me.TeacherClassIds.Contains(p.Student.ClassId.Value));
        return Ok((await rows.OrderByDescending(p => p.Id).Take(300).ToListAsync()).Select(PassDto));
    }

    /// <summary>GET children?q= — whom this login may make a pass for: the office every child, a teacher their classes.</summary>
    [HttpGet("children")]
    public async Task<IActionResult> Children([FromQuery] string? q = null)
    {
        var (me, _, no) = await PassUserAsync();
        if (me == null) return no!;
        if (!me.IsStaff) return Forbid();
        var term = q?.Trim().ToLower() ?? "";
        if (term.Length < 2) return Ok(Array.Empty<Library.Person>());
        var rows = await Own(me).AsNoTracking().Where(s => s.FullName.ToLower().Contains(term) || (s.AdmissionNo != null && s.AdmissionNo.ToLower().Contains(term))).OrderBy(s => s.FullName).Take(15)
            .Select(s => new { s.Id, s.FullName, cls = s.Class != null ? s.Class.Name : null, s.AdmissionNo }).ToListAsync();
        return Ok(rows.Select(s => new Library.Person(LibraryController.Child, s.Id, s.FullName, (s.cls ?? "No class") + (s.AdmissionNo != null ? " · " + s.AdmissionNo : ""))));
    }

    /// <summary>GET collectors/{studentId} — who may collect the child without asking. The gate only for a child with a pass today.</summary>
    [HttpGet("collectors/{studentId:int}")]
    public async Task<IActionResult> Collectors(int studentId)
    {
        var (me, runs, no) = await PassUserAsync();
        if (me == null) return no!;
        var today = SchoolClock.Today;
        var allowed = await Own(me).AnyAsync(s => s.Id == studentId) && me.IsStaff
                      || runs && await _db.GatePasses.AnyAsync(p => p.StudentId == studentId && p.Date == today && GatePass.Open.Contains(p.Status));
        return allowed ? Ok(await Gate.CollectorsAsync(_db, studentId)) : Forbid();
    }

    /// <summary>
    /// POST passes/child — a child leaves early. With a parent, an approved pick-up person or someone on today's note the pass is ready at once;
    /// anyone else waits for an admin (an admin who makes the pass decides with it).
    /// </summary>
    [HttpPost("passes/child")]
    public async Task<IActionResult> NewChildPass([FromBody] ChildPassRequest req)
    {
        var (me, _, no) = await PassUserAsync();
        if (me == null) return no!;
        if (!me.IsStaff) return Forbid();
        var key = Clean(req.Key, 40);
        if (key != null && await _db.GatePasses.AsNoTracking().FirstOrDefaultAsync(p => p.ClientKey == key) is { } same) return Ok(PassDto(same));
        var child = await Own(me).AsNoTracking().Where(s => s.Id == req.StudentId).Select(s => new { s.Id, s.FullName, s.BranchId, s.ClassId, cls = s.Class != null ? s.Class.Name : null }).FirstOrDefaultAsync();
        if (child == null) return Bad("Choose the child.");
        var reason = Clean(req.Reason, 300);
        if (reason == null) return Bad("Enter why the child leaves early.");
        if (ReturnProblem(req) is { } time) return Bad(time);
        var today = SchoolClock.Today;
        if (await _db.GatePasses.AnyAsync(p => p.StudentId == child.Id && p.Date == today && (GatePass.Open.Contains(p.Status) || (p.Status == GatePass.Out && p.WillReturn)))) return Bad($"{child.FullName} has a gate pass today already.");
        var day = await _db.StudentAttendance.AsNoTracking().FirstOrDefaultAsync(a => a.StudentId == child.Id && a.Date == today);
        if (day?.Status == StudentAttendance.Absent) return Bad($"{child.FullName} is marked absent today.");
        if (day?.CheckOutAt != null) return Bad($"{child.FullName} has gone home already ({SchoolClock.LocalTime(day.CheckOutAt.Value)}).");

        var pass = new GatePass
        {
            BranchId = child.BranchId, Date = today, Kind = GatePass.Child, StudentId = child.Id, PersonName = child.FullName, ClassName = child.cls, Reason = reason,
            WillReturn = req.WillReturn, ReturnBy = req.WillReturn ? Clean(req.ReturnBy, 5) : null, ClientKey = key, CreatedByUserId = me.UserId, CreatedByName = me.Name
        };
        if (!string.IsNullOrWhiteSpace(req.Collector))
        {
            // Name and number always come from the school's own records
            if ((await Gate.CollectorsAsync(_db, child.Id)).FirstOrDefault(c => c.Key == req.Collector) is not { } known) return Bad("Choose who collects the child.");
            Collected(pass, known);
        }
        else
        {
            var name = Clean(req.OtherName, 100);
            if (name == null) return Bad("Enter who collects the child.");
            var (phone, problem) = PhoneNumbers.Normalize(req.OtherPhone);
            if (phone == null) return Bad(problem ?? "Enter the mobile number of the person who collects the child.");
            (pass.CollectorName, pass.CollectorPhone, pass.CollectorAs, pass.CollectorOther) = (name, phone, Clean(req.OtherAs, 60) ?? "Not on the school's list", true);
            if (me.IsAdmin) pass.AllowedByName = me.Name; else pass.Status = GatePass.Pending;
        }
        if (await Gate.BlockAsync(_db, pass.CollectorPhone, pass.BranchId) != null) return Bad($"{pass.CollectorName} is blocked by the school and can't collect a child.");
        pass = await AddAsync(pass);
        await Audit("Created", "GatePass", pass.Id, $"Gate pass {pass.PassNo} for {pass.PersonName}, with {pass.CollectorName} ({pass.CollectorAs}): {reason}");
        if (pass.Status == GatePass.Pending)
            await SchoolAlerts.SendAsync(_db, _push, _live, await Gate.AdminsAsync(_db, pass.BranchId), $"May {pass.CollectorName} collect {pass.PersonName}?",
                $"{pass.CollectorAs}, {pass.CollectorPhone}. Reason: {reason}. Asked by {me.Name}.", "school_gate", "/school/gate?tab=passes", "gate", new { pass.Id });
        await TellGateAsync(pass.BranchId, pass.Id);
        return Ok(PassDto(pass));
    }

    /// <summary>POST passes/{id}/decide — an admin allows or refuses someone the school doesn't know.</summary>
    [HttpPost("passes/{id:int}/decide")]
    [Authorize(Roles = UserAccess.Admin)]
    public async Task<IActionResult> Decide(int id, [FromBody] DecideRequest req)
    {
        var (me, no) = await RunnerAsync();
        if (me == null) return no!;
        var p = await PassAsync(id);
        if (p.Status != GatePass.Pending || p.Date != SchoolClock.Today) return Bad("This pass isn't waiting for a decision any more.");
        var note = Clean(req.Note, 200);
        if (!req.Allow && note == null) return Bad("Enter why it isn't allowed.");
        (p.Status, p.AllowedByName, p.DecisionNote) = (req.Allow ? GatePass.Approved : GatePass.Refused, me.Name, note);
        if (await SaveAsync() is { } changed) return changed;
        await Audit("Updated", "GatePass", p.Id, $"{(req.Allow ? "Allowed" : "Refused")} {p.CollectorName} ({p.CollectorPhone}) to collect {p.PersonName}{(note != null ? $": {note}" : "")}");
        await SchoolAlerts.SendAsync(_db, _push, _live, new[] { p.CreatedByUserId }, req.Allow ? $"{p.CollectorName} may collect {p.PersonName}" : $"{p.CollectorName} may not collect {p.PersonName}",
            (note ?? "The gate pass is ready.") + $" From {me.Name}.", "school_gate", "/school/my-visitors?tab=passes", "gate", new { p.Id });
        await TellGateAsync(p.BranchId, p.Id);
        return Ok(PassDto(p));
    }

    /// <summary>POST passes/staff — a staff member goes out now. Written down at the gate; attendance and pay don't change.</summary>
    [HttpPost("passes/staff")]
    public async Task<IActionResult> NewStaffPass([FromBody] StaffPassRequest req)
    {
        var (me, no) = await RunnerAsync();
        if (me == null) return no!;
        var key = Clean(req.Key, 40);
        if (key != null && await _db.GatePasses.AsNoTracking().FirstOrDefaultAsync(p => p.ClientKey == key) is { } same) return Ok(PassDto(same));
        var who = await Library.Staff(_db).AsNoTracking().Where(e => e.Id == req.EmployeeId).Select(e => new { e.Id, e.Name, e.BranchId }).FirstOrDefaultAsync();
        if (who == null) return Bad("Choose the staff member.");
        var (reason, allowed) = (Clean(req.Reason, 300), Clean(req.AllowedBy, 100));
        if (reason == null) return Bad("Enter why they go out.");
        if (allowed == null) return Bad("Enter who allowed it.");
        if (ReturnProblem(req) is { } time) return Bad(time);
        var today = SchoolClock.Today;
        if (await _db.GatePasses.AnyAsync(p => p.EmployeeId == who.Id && p.Date == today && p.Status == GatePass.Out && p.WillReturn)) return Bad($"{who.Name} is out already. Mark them as back first.");
        var (branch, choose) = await BranchAsync(who.BranchId ?? req.BranchId ?? me.BranchId);
        if (choose != null) return Bad(choose);
        var pass = await AddAsync(new GatePass
        {
            BranchId = branch, Date = today, Kind = GatePass.Staff, Status = GatePass.Out, EmployeeId = who.Id, PersonName = who.Name, Reason = reason, AllowedByName = allowed, WillReturn = req.WillReturn,
            ReturnBy = req.WillReturn ? Clean(req.ReturnBy, 5) : null, OutAt = DateTime.UtcNow, OutByName = me.Name, ClientKey = key, CreatedByUserId = me.UserId, CreatedByName = me.Name
        });
        await TellGateAsync(pass.BranchId, pass.Id);
        return Ok(PassDto(pass));
    }

    /// <summary>
    /// POST passes/{id}/out — the child leaves now. When another person the school knows came instead, their key changes who collects.
    /// A child who was checked in is checked out, and the parents are told.
    /// </summary>
    [HttpPost("passes/{id:int}/out")]
    public async Task<IActionResult> GoOut(int id, [FromBody] GoOutRequest req)
    {
        var (me, no) = await RunnerAsync();
        if (me == null) return no!;
        var p = await PassAsync(id);
        if (p.Status == GatePass.Out) return Ok(PassDto(p));   // pressed twice
        if (p.Date != SchoolClock.Today) return Bad($"This pass was for {p.Date:d MMM yyyy}.");
        if (!GatePass.Open.Contains(p.Status) || p.StudentId == null) return Bad(p.Status == GatePass.Refused ? "The office didn't allow this." : "This pass can't be used any more.");
        if (!string.IsNullOrWhiteSpace(req.Collector))
        {
            if ((await Gate.CollectorsAsync(_db, p.StudentId.Value)).FirstOrDefault(c => c.Key == req.Collector) is not { } known) return Bad("This person isn't on the child's list. Ask the office.");
            Collected(p, known);
            p.Status = GatePass.Approved;
        }
        if (p.Status == GatePass.Pending) return Bad("The office hasn't allowed this yet. Please wait.");
        if (await Gate.BlockAsync(_db, p.CollectorPhone, p.BranchId) != null) return Bad($"{p.CollectorName} is blocked by the school. Don't let the child go; ask the office.");

        var now = DateTime.UtcNow;
        (p.Status, p.OutAt, p.OutByName) = (GatePass.Out, now, me.Name);
        var by = $"{p.CollectorName} ({p.CollectorAs})";
        var day = await _db.StudentAttendance.FirstOrDefaultAsync(a => a.StudentId == p.StudentId && a.Date == p.Date);
        if (day is { Status: StudentAttendance.Present, CheckInAt: not null, CheckOutAt: null })
        {
            (day.CheckOutAt, day.CheckOutBy, day.PickedUpBy, day.AutoCheckOut, day.UpdatedAt) = (now, me.Name, by.Length > 150 ? by[..150] : by, false, now);
            p.CheckedOut = true;
        }
        if (await SaveAsync() is { } changed) return changed;
        await TellParentsAsync(p, $"{p.PersonName} left school early", $"With {by} at {SchoolClock.LocalTime(now)}. Reason: {p.Reason}." + (p.WillReturn ? $" Coming back{(p.ReturnBy != null ? $" by {p.ReturnBy}" : "")}." : ""));
        await TellGateAsync(p.BranchId, p.Id);
        return Ok(PassDto(p));
    }

    /// <summary>POST passes/{id}/back — the child or staff member is back at school.</summary>
    [HttpPost("passes/{id:int}/back")]
    public async Task<IActionResult> ComeBack(int id)
    {
        var (me, no) = await RunnerAsync();
        if (me == null) return no!;
        var p = await PassAsync(id);
        if (p.Status == GatePass.Back) return Ok(PassDto(p));
        if (p.Status != GatePass.Out) return Bad($"{p.PersonName} isn't out.");
        if (p.Date != SchoolClock.Today) return Bad($"This pass was for {p.Date:d MMM yyyy}.");
        var now = DateTime.UtcNow;
        (p.Status, p.BackAt, p.BackByName) = (GatePass.Back, now, me.Name);
        if (p.CheckedOut && p.StudentId != null)
        {
            // Back in class: the check-out this pass made is undone, one made by somebody since stays
            var day = await _db.StudentAttendance.FirstOrDefaultAsync(a => a.StudentId == p.StudentId && a.Date == p.Date);
            if (day != null && day.CheckOutAt == p.OutAt) (day.CheckOutAt, day.CheckOutBy, day.PickedUpBy, day.UpdatedAt) = (null, null, null, now);
        }
        if (await SaveAsync() is { } changed) return changed;
        if (p.Kind == GatePass.Child) await TellParentsAsync(p, $"{p.PersonName} is back at school", $"At {SchoolClock.LocalTime(now)}.");
        await TellGateAsync(p.BranchId, p.Id);
        return Ok(PassDto(p));
    }

    /// <summary>POST passes/{id}/cancel — not needed any more, before the child left: the office or who made it.</summary>
    [HttpPost("passes/{id:int}/cancel")]
    public async Task<IActionResult> CancelPass(int id)
    {
        var (me, _, no) = await PassUserAsync();
        if (me == null) return no!;
        var p = await PassAsync(id);
        if (!me.IsAdmin && p.CreatedByUserId != me.UserId) return Forbid();
        if (p.Status == GatePass.Cancelled) return Ok(PassDto(p));
        if (!GatePass.Open.Contains(p.Status)) return Bad("This pass is used or closed already.");
        p.Status = GatePass.Cancelled;
        if (await SaveAsync() is { } changed) return changed;
        await Audit("Updated", "GatePass", p.Id, $"Cancelled gate pass {p.PassNo} of {p.PersonName}");
        await TellGateAsync(p.BranchId, p.Id);
        return Ok(PassDto(p));
    }

    /// <summary>GET passes/{id}/paper?format=a6|thermal — the pass to print.</summary>
    [HttpGet("passes/{id:int}/paper")]
    public async Task<IActionResult> PassPaper(int id, [FromQuery] string format = "a6")
    {
        var (me, runs, no) = await PassUserAsync();
        if (me == null) return no!;
        var p = await _db.GatePasses.AsNoTracking().Include(x => x.Student).FirstOrDefaultAsync(x => x.Id == id) ?? throw new KeyNotFoundException("Pass not found.");
        if (!runs && (p.Student?.ClassId == null || !me.TeacherClassIds.Contains(p.Student.ClassId.Value))) return Forbid();
        if (p.Status is GatePass.Pending or GatePass.Refused or GatePass.Cancelled) return Bad("This pass isn't allowed yet.");
        return File(GatePdf.Pass(await ExpensesController.HeaderAsync(_db, _settings, p.BranchId), p, format), "application/pdf", $"Gate-pass-{p.PassNo}.pdf");
    }

    /// <summary>GET child/{id} — a parent's own child: the times they left early.</summary>
    [HttpGet("child/{studentId:int}")]
    public async Task<IActionResult> ChildPasses(int studentId)
    {
        if (await OffAsync() is { } off) return off;
        var me = await SchoolViewer.LoadAsync(_db, User);
        if (me == null) return Unauthorized();
        if (!me.ChildIds.Contains(studentId) && !me.IsAdmin) return Forbid();
        var rows = await _db.GatePasses.AsNoTracking().Where(p => p.StudentId == studentId && p.OutAt != null).OrderByDescending(p => p.Id).Take(100).ToListAsync();
        return Ok(rows.Select(p => new { p.Id, p.PassNo, date = Ymd(p.Date), p.Status, p.Reason, collector = p.CollectorName, collectorAs = p.CollectorAs, allowedBy = p.AllowedByName, p.WillReturn, p.ReturnBy, outAt = Time(p.OutAt), backAt = Time(p.BackAt) }));
    }

    /// <summary>The children this login may make a pass for.</summary>
    private IQueryable<Student> Own(SchoolViewer me)
    {
        var all = _db.Students.Where(s => s.IsActive);
        return me.IsAdmin ? all : all.Where(s => s.ClassId != null && me.TeacherClassIds.Contains(s.ClassId.Value));
    }

    private static void Collected(GatePass p, Gate.Collector c) =>
        (p.CollectorName, p.CollectorPhone, p.CollectorAs, p.CollectorOther) = (Clean(c.Name, 100), c.Phone, Clean(c.As, 60), false);

    private static string? ReturnProblem(PassRequest req) =>
        req.WillReturn && !string.IsNullOrWhiteSpace(req.ReturnBy) && !TimeOnly.TryParseExact(req.ReturnBy.Trim(), "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out _) ? "Enter the time like 13:30." : null;

    private async Task TellParentsAsync(GatePass p, string title, string text) =>
        await SchoolAlerts.SendAsync(_db, _push, _live, await SchoolParticipants.ParentUserIdsAsync(_db, p.StudentId!.Value), title, text, "school_attendance",
            $"/parent/child/{p.StudentId}?date={Ymd(p.Date)}", "day", new { studentId = p.StudentId, date = Ymd(p.Date) });

    private async Task<GatePass> PassAsync(int id) => await _db.GatePasses.FirstOrDefaultAsync(p => p.Id == id) ?? throw new KeyNotFoundException("Pass not found.");

    /// <summary>The gate and the office (runs = true), or a class teacher; else the answer to send back.</summary>
    private async Task<(SchoolViewer? me, bool runs, IActionResult? no)> PassUserAsync()
    {
        var (me, no) = await StaffAsync();
        if (me == null) return (null, false, no);
        var runs = await Gate.LoadUserAsync(_db, User) != null;
        return runs || me.IsTeacher ? (me, runs, null) : (null, false, Forbid());
    }

    private static object PassDto(GatePass p) => new
    {
        p.Id, p.PassNo, p.BranchId, date = Ymd(p.Date), p.Kind, p.Status, p.StudentId, p.EmployeeId, person = p.PersonName, p.ClassName, p.Reason, collector = p.CollectorName, p.CollectorPhone, p.CollectorAs, p.CollectorOther,
        allowedBy = p.AllowedByName, p.DecisionNote, p.WillReturn, p.ReturnBy, outAt = Time(p.OutAt), outBy = p.OutByName, backAt = Time(p.BackAt), backBy = p.BackByName, by = p.CreatedByName, byId = p.CreatedByUserId
    };
}

public class PassRequest
{
    public string? Key { get; set; }
    public string? Reason { get; set; }
    public bool WillReturn { get; set; }
    /// <summary>"13:30".</summary>
    public string? ReturnBy { get; set; }
}

public class ChildPassRequest : PassRequest
{
    public int StudentId { get; set; }
    /// <summary>Someone on the child's list ("parent:3"); empty = the person typed below.</summary>
    public string? Collector { get; set; }
    public string? OtherName { get; set; }
    public string? OtherPhone { get; set; }
    public string? OtherAs { get; set; }
}

public class StaffPassRequest : PassRequest
{
    public int EmployeeId { get; set; }
    public int? BranchId { get; set; }
    public string? AllowedBy { get; set; }
}

public class DecideRequest { public bool Allow { get; set; } public string? Note { get; set; } }
public class GoOutRequest { public string? Collector { get; set; } }
