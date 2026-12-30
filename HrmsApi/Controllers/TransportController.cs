using System.ComponentModel.DataAnnotations;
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
/// School transport for the office (India): buses and their papers, drivers and attendants, routes with stops, each
/// child's stops, the fee that goes with them (changed only when the office confirms), messages to a route, lists.
/// The day's trips in the app and the parents' page: <see cref="BusController"/>.
/// </summary>
[ApiController]
[Route("api/school/transport")]
[Authorize(Roles = UserAccess.Admin)]
[RequiresSchoolFeatures]
[RequiresIndia]
[BranchAdminAllowed]   // school groups: every branch has its own buses and routes
public class TransportController : ControllerBase
{
    private const int MaxStops = 60;

    private readonly HrmsDbContext _db;
    private readonly ICompanySettingsService _settings;
    private readonly IAuditService _audit;
    private readonly IPushService _push;
    private readonly IChatNotifier _live;

    public TransportController(HrmsDbContext db, ICompanySettingsService settings, IAuditService audit, IPushService push, IChatNotifier live)
    {
        _db = db; _settings = settings; _audit = audit; _push = push; _live = live;
    }

    // ── Everything on the page except the children ──

    [HttpGet]
    public async Task<IActionResult> Get()
    {
        var company = await _settings.GetAsync();
        var today = SchoolClock.Today;
        var counts = await Transport.CountsAsync(_db);
        var stopCounts = await StopCountsAsync();
        var routes = await _db.TransportRoutes.AsNoTracking().Include(r => r.Bus).Include(r => r.Driver).Include(r => r.Attendant).Include(r => r.Stops)
            .ToListAsync();
        var buses = await _db.TransportBuses.AsNoTracking().ToListAsync();
        var people = await _db.TransportPeople.AsNoTracking().ToListAsync();
        var logins = (await _db.Users.AsNoTracking().Where(u => u.IsActive && u.Role != SchoolViewer.ParentRole && u.Email != null)
            .Select(u => u.Email!.ToLower()).ToListAsync()).ToHashSet();
        var staff = await _db.Employees.AsNoTracking().Where(e => e.IsActive && (_db.BranchFilter == null || e.BranchId == _db.BranchFilter))
            .OrderBy(e => e.Name).Select(e => new { e.Id, e.Name, e.Email, e.Phone, e.PhoneCountryCode, e.Designation, e.BranchId }).ToListAsync();
        var year = await _db.AcademicYears.AsNoTracking().FirstOrDefaultAsync(y => y.IsCurrent);
        var slabs = year == null ? new() : await _db.FeeStructureItems.AsNoTracking()
            .Where(i => i.Kind == FeeStructureItem.Transport && i.FeeStructure.AcademicYearId == year.Id
                        && (_db.BranchFilter == null || i.FeeStructure.BranchId == null || i.FeeStructure.BranchId == _db.BranchFilter))
            .OrderBy(i => i.SortOrder).Select(i => new { i.Name, i.Amount, i.FeeStructure.BranchId }).ToListAsync();
        var branches = _db.BranchFilter != null ? new() : await _db.Branches.AsNoTracking().Where(b => b.IsActive)
            .OrderBy(b => b.SortOrder).ThenBy(b => b.Name).Select(b => new { b.Id, b.Name }).ToListAsync();
        return Ok(new
        {
            today = Ymd(today), year = year?.Name,
            settings = new { busAttendance = company.BusAttendanceEnabled, showDriverPhone = company.BusShowDriverPhone },
            branches, slabs,
            staff = staff.Select(e => new
            {
                e.Id, e.Name, e.Designation, e.BranchId, hasLogin = logins.Contains((e.Email ?? "").ToLower()),
                mobile = PhoneNumbers.Normalize($"{e.PhoneCountryCode}{e.Phone}").Value
            }),
            buses = buses.OrderBy(b => !b.IsActive).ThenBy(b => b.Name, NaturalOrder).Select(b => new
            {
                b.Id, b.BranchId, b.Name, b.Number, b.Seats, insuranceUntil = Ymd(b.InsuranceUntil), fitnessUntil = Ymd(b.FitnessUntil),
                permitUntil = Ymd(b.PermitUntil), pollutionUntil = Ymd(b.PollutionUntil), b.Notes, b.IsActive,
                routes = routes.Where(r => r.BusId == b.Id && r.IsActive).Select(r => r.Name)
            }),
            people = people.OrderBy(p => !p.IsActive).ThenBy(p => p.Name).Select(p => new
            {
                p.Id, p.BranchId, p.Role, p.EmployeeId, p.Name, p.Mobile, p.LicenceNo, licenceUntil = Ymd(p.LicenceUntil), p.IsActive,
                hasLogin = p.EmployeeId != null && staff.FirstOrDefault(e => e.Id == p.EmployeeId) is { } e && logins.Contains((e.Email ?? "").ToLower()),
                routes = routes.Where(r => r.IsActive && (r.DriverId == p.Id || r.AttendantId == p.Id)).Select(r => r.Name)
            }),
            routes = routes.OrderBy(r => !r.IsActive).ThenBy(r => r.Name, NaturalOrder).Select(r => new
            {
                r.Id, r.BranchId, r.Name, r.BusId, busName = r.Bus?.Name, busNumber = r.Bus?.Number, seats = r.Bus?.Seats,
                r.DriverId, driverName = r.Driver?.Name, r.AttendantId, attendantName = r.Attendant?.Name, r.Notes, r.IsActive,
                morning = counts.GetValueOrDefault(r.Id).Morning, evening = counts.GetValueOrDefault(r.Id).Evening,
                stops = r.Stops.OrderBy(s => s.SortOrder).Select(s => new
                {
                    s.Id, s.Name, s.PickupTime, s.DropTime, s.SlabName, children = stopCounts.GetValueOrDefault(s.Id)
                })
            }),
            papers = (await Transport.PapersAsync(_db)).Select(p => new { p.Owner, p.Paper, until = Ymd(p.Until), status = p.Status(today) })
        });
    }

    [HttpPut("settings")]
    [HeadOfficeOnly]   // shared by every branch
    public async Task<IActionResult> SaveSettings([FromBody] TransportSettingsRequest req)
    {
        var s = await _settings.GetAsync();
        s.BusAttendanceEnabled = req.BusAttendance;
        s.BusShowDriverPhone = req.ShowDriverPhone;
        await _db.SaveChangesAsync();
        await Audit("Updated", "TransportSettings", 1, $"Bus attendance {(req.BusAttendance ? "on" : "off")}, driver's number to parents {(req.ShowDriverPhone ? "shown" : "hidden")}");
        return Ok(new { req.BusAttendance, req.ShowDriverPhone });
    }

    // ── Buses ──

    [HttpPost("buses")]
    public Task<IActionResult> AddBus([FromBody] TransportBusRequest req) => SaveBus(new TransportBus(), req);

    [HttpPut("buses/{id:int}")]
    public async Task<IActionResult> UpdateBus(int id, [FromBody] TransportBusRequest req) =>
        await SaveBus(await _db.TransportBuses.FirstOrDefaultAsync(b => b.Id == id) ?? throw new KeyNotFoundException("Bus not found."), req);

    private async Task<IActionResult> SaveBus(TransportBus b, TransportBusRequest req)
    {
        var name = req.Name?.Trim() ?? "";
        var number = string.Join(' ', (req.Number ?? "").ToUpperInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries));
        if (name.Length == 0) return Bad("Enter the bus name, e.g. Bus 3.");
        if (number.Length == 0) return Bad("Enter the bus registration number.");
        if (req.Seats is < 1 or > 100) return Bad("Enter the number of seats (1 to 100).");
        if (b.Id == 0 && await BranchProblemAsync(req.BranchId) is { } problem) return Bad(problem);
        var branch = b.Id == 0 ? _db.BranchFilter ?? req.BranchId : b.BranchId;
        var lower = name.ToLower();
        if (await _db.TransportBuses.AnyAsync(x => x.Id != b.Id && x.BranchId == branch && x.Name.ToLower() == lower)) return Bad($"There is already a bus called {name}.");
        if (await _db.TransportBuses.AnyAsync(x => x.Id != b.Id && x.Number == number)) return Bad($"{number} is already on the list.");
        if (b.Id != 0 && b.IsActive && !req.IsActive && await _db.TransportRoutes.Where(r => r.BusId == b.Id && r.IsActive).Select(r => r.Name).FirstOrDefaultAsync() is { } route)
            return Bad($"{b.Name} runs on {route}. Give that route another bus first.");
        b.Name = name; b.Number = number; b.Seats = req.Seats; b.Notes = Clean(req.Notes); b.IsActive = req.IsActive;
        b.InsuranceUntil = req.InsuranceUntil?.Date; b.FitnessUntil = req.FitnessUntil?.Date;
        b.PermitUntil = req.PermitUntil?.Date; b.PollutionUntil = req.PollutionUntil?.Date;
        var isNew = b.Id == 0;
        if (isNew) { b.BranchId = branch; _db.TransportBuses.Add(b); }
        await _db.SaveChangesAsync();
        await Audit(isNew ? "Created" : "Updated", "TransportBus", b.Id, $"Bus {b.Name} ({b.Number}), {b.Seats} seats");
        return Ok(new { b.Id });
    }

    [HttpDelete("buses/{id:int}")]
    public async Task<IActionResult> DeleteBus(int id)
    {
        var b = await _db.TransportBuses.FirstOrDefaultAsync(x => x.Id == id) ?? throw new KeyNotFoundException("Bus not found.");
        if (await _db.TransportRoutes.Where(r => r.BusId == id).Select(r => r.Name).FirstOrDefaultAsync() is { } route)
            return Bad($"{b.Name} is the bus of {route}. Give that route another bus first.");
        if (await _db.MoneyEntries.AnyAsync(m => m.BusId == id)) return Bad($"{b.Name} has expenses, so it can't be deleted. Mark it as not in use instead.");
        _db.TransportBuses.Remove(b);
        await _db.SaveChangesAsync();
        await Audit("Deleted", "TransportBus", id, $"Deleted bus {b.Name} ({b.Number})");
        return NoContent();
    }

    // ── Drivers and attendants ──

    [HttpPost("people")]
    public Task<IActionResult> AddPerson([FromBody] TransportPersonRequest req) => SavePerson(new TransportPerson(), req);

    [HttpPut("people/{id:int}")]
    public async Task<IActionResult> UpdatePerson(int id, [FromBody] TransportPersonRequest req) =>
        await SavePerson(await _db.TransportPeople.FirstOrDefaultAsync(p => p.Id == id) ?? throw new KeyNotFoundException("Person not found."), req);

    private async Task<IActionResult> SavePerson(TransportPerson p, TransportPersonRequest req)
    {
        if (!TransportPerson.Roles.Contains(req.Role)) return Bad("Choose driver or attendant.");
        if (p.Id == 0 && await BranchProblemAsync(req.BranchId) is { } problem) return Bad(problem);
        var branch = p.Id == 0 ? _db.BranchFilter ?? req.BranchId : p.BranchId;
        var name = req.Name?.Trim() ?? "";
        if (req.EmployeeId is { } eid)
        {
            var e = await _db.Employees.AsNoTracking().Where(x => x.Id == eid && x.IsActive).Select(x => new { x.Name, x.BranchId }).FirstOrDefaultAsync();
            if (e == null || (_db.BranchFilter != null && e.BranchId != _db.BranchFilter)) return Bad("That staff member is not on the list any more. Reload the page.");
            if (await _db.TransportPeople.AnyAsync(x => x.Id != p.Id && x.EmployeeId == eid && x.Role == req.Role))
                return Bad($"{e.Name} is already on the list of {(req.Role == TransportPerson.Driver ? "drivers" : "attendants")}.");
            name = e.Name;
        }
        if (name.Length == 0) return Bad("Enter the name, or choose a staff member.");
        var (mobile, phoneError) = Enquiries.Mobile(req.Mobile);
        if (phoneError != null) return Bad(phoneError);
        if (p.Id != 0 && (p.Role != req.Role || (p.IsActive && !req.IsActive))
            && await _db.TransportRoutes.Where(r => r.IsActive && (r.DriverId == p.Id || r.AttendantId == p.Id)).Select(r => r.Name).FirstOrDefaultAsync() is { } route)
            return Bad($"{p.Name} is on {route}. Put someone else on that route first.");
        var driver = req.Role == TransportPerson.Driver;
        p.Role = req.Role; p.EmployeeId = req.EmployeeId; p.Name = name; p.Mobile = mobile!; p.IsActive = req.IsActive;
        p.LicenceNo = driver ? Clean(req.LicenceNo)?.ToUpperInvariant() : null;
        p.LicenceUntil = driver ? req.LicenceUntil?.Date : null;
        var isNew = p.Id == 0;
        if (isNew) { p.BranchId = branch; _db.TransportPeople.Add(p); }
        await _db.SaveChangesAsync();
        await Audit(isNew ? "Created" : "Updated", "TransportPerson", p.Id, $"{p.Role} {p.Name}");
        return Ok(new { p.Id });
    }

    [HttpDelete("people/{id:int}")]
    public async Task<IActionResult> DeletePerson(int id)
    {
        var p = await _db.TransportPeople.FirstOrDefaultAsync(x => x.Id == id) ?? throw new KeyNotFoundException("Person not found.");
        if (await _db.TransportRoutes.Where(r => r.DriverId == id || r.AttendantId == id).Select(r => r.Name).FirstOrDefaultAsync() is { } route)
            return Bad($"{p.Name} is on {route}. Put someone else on that route first.");
        _db.TransportPeople.Remove(p);
        await _db.SaveChangesAsync();
        await Audit("Deleted", "TransportPerson", id, $"Deleted {p.Role.ToLower()} {p.Name}");
        return NoContent();
    }

    // ── Routes and stops ──

    [HttpPost("routes")]
    public Task<IActionResult> AddRoute([FromBody] TransportRouteRequest req) => SaveRoute(new TransportRoute(), req);

    [HttpPut("routes/{id:int}")]
    public async Task<IActionResult> UpdateRoute(int id, [FromBody] TransportRouteRequest req) =>
        await SaveRoute(await _db.TransportRoutes.Include(r => r.Stops).FirstOrDefaultAsync(r => r.Id == id) ?? throw new KeyNotFoundException("Route not found."), req);

    private async Task<IActionResult> SaveRoute(TransportRoute r, TransportRouteRequest req)
    {
        var name = req.Name?.Trim() ?? "";
        if (name.Length == 0) return Bad("Enter the route name, e.g. Route 1 - Kukatpally.");
        if (r.Id == 0 && await BranchProblemAsync(req.BranchId) is { } problem) return Bad(problem);
        var branch = r.Id == 0 ? _db.BranchFilter ?? req.BranchId : r.BranchId;
        var lower = name.ToLower();
        if (await _db.TransportRoutes.AnyAsync(x => x.Id != r.Id && x.BranchId == branch && x.Name.ToLower() == lower)) return Bad($"There is already a route called {name}.");
        if (req.BusId != null && req.BusId != r.BusId && !await _db.TransportBuses.AnyAsync(b => b.Id == req.BusId && b.IsActive && b.BranchId == branch))
            return Bad("Choose a bus of this branch that is in use.");
        if (req.DriverId != null && req.DriverId != r.DriverId && !await PersonFits(req.DriverId, TransportPerson.Driver, branch)) return Bad("Choose a driver from the list.");
        if (req.AttendantId != null && req.AttendantId != r.AttendantId && !await PersonFits(req.AttendantId, TransportPerson.Attendant, branch)) return Bad("Choose an attendant from the list.");

        var stops = req.Stops ?? new();
        if (stops.Count == 0) return Bad("Add at least one stop.");
        if (stops.Count > MaxStops) return Bad($"A route can have at most {MaxStops} stops.");
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var s in stops)
        {
            var stop = s.Name?.Trim() ?? "";
            if (stop.Length == 0) return Bad("Every stop needs a name.");
            if (!names.Add(stop)) return Bad($"The stop {stop} is on this route twice.");
            if (!TimeOk(s.PickupTime) || !TimeOk(s.DropTime)) return Bad($"{stop}: enter the times as hours and minutes, e.g. 07:40.");
            if (s.Id != null && r.Stops.All(x => x.Id != s.Id)) return Bad("The stops changed meanwhile. Reload the page.");
        }
        var counts = await StopCountsAsync();
        foreach (var gone in r.Stops.Where(x => stops.All(s => s.Id != x.Id)))
            if (counts.GetValueOrDefault(gone.Id) is > 0 and var n)
                return Bad($"{Children(n)} {(n == 1 ? "uses" : "use")} the stop {gone.Name}. Move {(n == 1 ? "that child" : "them")} to another stop first.");
        if (r.Id != 0 && r.IsActive && !req.IsActive && r.Stops.Sum(x => counts.GetValueOrDefault(x.Id)) > 0)
            return Bad("Children still use this route. Move them to other stops first.");

        r.Name = name; r.BusId = req.BusId; r.DriverId = req.DriverId; r.AttendantId = req.AttendantId; r.Notes = Clean(req.Notes); r.IsActive = req.IsActive;
        r.Stops.RemoveAll(x => stops.All(s => s.Id != x.Id));
        for (var i = 0; i < stops.Count; i++)
        {
            var s = stops[i];
            var stop = s.Id != null ? r.Stops.First(x => x.Id == s.Id) : new TransportStop();
            if (s.Id == null) r.Stops.Add(stop);
            stop.Name = s.Name!.Trim(); stop.PickupTime = Clean(s.PickupTime); stop.DropTime = Clean(s.DropTime); stop.SlabName = Clean(s.SlabName); stop.SortOrder = i + 1;
        }
        var isNew = r.Id == 0;
        if (isNew) { r.BranchId = branch; _db.TransportRoutes.Add(r); }
        await _db.SaveChangesAsync();
        await Audit(isNew ? "Created" : "Updated", "TransportRoute", r.Id, $"Route {r.Name} with {r.Stops.Count} stops");
        return Ok(new { r.Id });
    }

    [HttpDelete("routes/{id:int}")]
    public async Task<IActionResult> DeleteRoute(int id)
    {
        var r = await _db.TransportRoutes.Include(x => x.Stops).FirstOrDefaultAsync(x => x.Id == id) ?? throw new KeyNotFoundException("Route not found.");
        var ids = r.Stops.Select(s => s.Id).ToList();
        // Children who left keep their old stop until the route goes; those at school must be moved first
        var users = await _db.StudentTransports.IgnoreQueryFilters().Include(t => t.Student)
            .Where(t => ids.Contains(t.MorningStopId ?? 0) || ids.Contains(t.EveningStopId ?? 0)).ToListAsync();
        if (users.Any(t => t.Student.IsActive)) return Bad("Children still use this route. Move them to other stops first.");
        if (await _db.TransportTrips.AnyAsync(t => t.RouteId == id)) return Bad("This route has bus attendance records. Untick \"In use\" instead, so they are kept.");
        _db.StudentTransports.RemoveRange(users);
        _db.TransportRoutes.Remove(r);
        await _db.SaveChangesAsync();
        await Audit("Deleted", "TransportRoute", id, $"Deleted route {r.Name}");
        return NoContent();
    }

    // ── Children on the bus ──

    /// <summary>GET children — every child in the school with their stops, transport fee and what to check.</summary>
    [HttpGet("children")]
    public async Task<IActionResult> GetChildren()
    {
        var rows = await ChildRowsAsync(null);
        return Ok(rows.Select(r => new
        {
            r.Id, r.FullName, r.AdmissionNo, r.ClassId, r.ClassName, r.BranchId, morningStopId = r.Morning?.Id, eveningStopId = r.Evening?.Id,
            r.HasPlan, r.Fee, r.FeeSlab, r.Check
        }));
    }

    private sealed record ChildRow(int Id, string FullName, string? AdmissionNo, int? ClassId, string? ClassName, int? BranchId,
        TransportStop? Morning, TransportStop? Evening, int? PlanId, decimal Fee, string? FeeSlab)
    {
        public bool HasPlan => PlanId != null;
        public string? Check => Transport.Check(Morning != null || Evening != null, Morning?.SlabName, Evening?.SlabName, Fee, FeeSlab);
    }

    private async Task<List<ChildRow>> ChildRowsAsync(IReadOnlyCollection<int>? ids)
    {
        var students = await _db.Students.AsNoTracking().Where(s => s.IsActive && (ids == null || ids.Contains(s.Id)))
            .OrderBy(s => s.Class != null ? s.Class.SortOrder : int.MaxValue).ThenBy(s => s.FullName)
            .Select(s => new { s.Id, s.FullName, s.AdmissionNo, s.ClassId, ClassName = s.Class != null ? s.Class.Name : null, s.BranchId }).ToListAsync();
        var stops = await _db.StudentTransports.AsNoTracking().Where(t => ids == null || ids.Contains(t.StudentId))
            .Include(t => t.MorningStop).Include(t => t.EveningStop).ToDictionaryAsync(t => t.StudentId);
        var plans = await _db.StudentFeePlans.AsNoTracking().Where(p => p.AcademicYear.IsCurrent && (ids == null || ids.Contains(p.StudentId)))
            .Select(p => new { p.StudentId, p.Id, p.TransportFee, p.TransportName }).ToDictionaryAsync(p => p.StudentId);
        return students.Select(s =>
        {
            var t = stops.GetValueOrDefault(s.Id);
            var p = plans.GetValueOrDefault(s.Id);
            return new ChildRow(s.Id, s.FullName, s.AdmissionNo, s.ClassId, s.ClassName, s.BranchId, t?.MorningStop, t?.EveningStop,
                p?.Id, p?.TransportFee ?? 0, p?.TransportName);
        }).ToList();
    }

    /// <summary>PUT children — the stops of one or many children (both empty = no bus). The fee isn't touched: see <see cref="FeePreview"/>.</summary>
    [HttpPut("children")]
    public async Task<IActionResult> Assign([FromBody] TransportAssignRequest req)
    {
        var ids = (req.StudentIds ?? new()).Distinct().ToList();
        if (ids.Count == 0) return Bad("Choose at least one child.");
        var students = await _db.Students.Where(s => ids.Contains(s.Id) && s.IsActive).Select(s => new { s.Id, s.FullName, s.BranchId }).ToListAsync();
        if (students.Count != ids.Count) return Bad("Some of these children are not on the list any more. Reload the page.");
        var stopIds = new[] { req.MorningStopId, req.EveningStopId }.OfType<int>().Distinct().ToList();
        var stops = await _db.TransportStops.AsNoTracking().Include(s => s.Route).ThenInclude(r => r.Bus).Where(s => stopIds.Contains(s.Id) && s.Route.IsActive).ToListAsync();
        if (stops.Count != stopIds.Count) return Bad("That stop is not on a route any more. Reload the page.");
        if (stops.Count > 0 && students.FirstOrDefault(s => stops.Any(x => x.Route.BranchId != s.BranchId)) is { } other)
            return Bad($"{other.FullName} is in another branch than this bus route.");

        var rows = await _db.StudentTransports.Where(t => ids.Contains(t.StudentId)).ToListAsync();
        var by = await ByNameAsync();
        foreach (var id in ids)
        {
            var t = rows.FirstOrDefault(x => x.StudentId == id);
            if (stops.Count == 0) { if (t != null) _db.StudentTransports.Remove(t); continue; }
            if (t == null) _db.StudentTransports.Add(t = new StudentTransport { StudentId = id });
            t.MorningStopId = req.MorningStopId; t.EveningStopId = req.EveningStopId;
            t.UpdatedByName = by; t.UpdatedAt = DateTime.UtcNow;
        }
        await _db.SaveChangesAsync();
        var who = students.Count == 1 ? students[0].FullName : Children(students.Count);
        await Audit("Updated", "StudentTransport", students[0].Id, stops.Count == 0 ? $"{who}: no school bus"
            : $"{who}: school bus " + string.Join(", ", stops.Select(s => $"{s.Route.Name}, {s.Name}")));

        // Too many for the bus: told, but saved (the office knows who travels)
        var counts = await Transport.CountsAsync(_db);
        var full = stops.Select(s => s.Route).DistinctBy(r => r.Id).Where(r => r.Bus != null)
            .Select(r => (r, n: Math.Max(counts.GetValueOrDefault(r.Id).Morning, counts.GetValueOrDefault(r.Id).Evening)))
            .Where(x => x.n > x.r.Bus!.Seats).Select(x => $"{x.r.Name} now has {x.n} children, but {x.r.Bus!.Name} has {x.r.Bus.Seats} seats.").ToList();
        return Ok(new { saved = ids.Count, warning = full.Count > 0 ? string.Join(" ", full) : null });
    }

    // ── The fee that goes with the stop ──

    /// <summary>
    /// POST fees/preview — for each child: the transport fee now, and the one their stop suggests. Nothing is changed.
    /// </summary>
    [HttpPost("fees/preview")]
    public async Task<IActionResult> FeePreview([FromBody] TransportFeePreviewRequest req)
    {
        var rows = await ChildRowsAsync((req.StudentIds ?? new()).Distinct().ToList());
        var year = await _db.AcademicYears.AsNoTracking().FirstOrDefaultAsync(y => y.IsCurrent);
        var structureOf = await _db.StudentFeePlans.AsNoTracking().Where(p => p.AcademicYear.IsCurrent && p.FeeStructureId != null)
            .Where(p => rows.Select(r => r.Id).Contains(p.StudentId)).ToDictionaryAsync(p => p.StudentId, p => p.FeeStructureId!.Value);
        var structures = year == null ? new() : await _db.FeeStructures.AsNoTracking().Include(s => s.Items).Where(s => s.AcademicYearId == year.Id).ToListAsync();
        return Ok(new
        {
            year = year?.Name,
            rows = rows.Select(r =>
            {
                var structure = structures.FirstOrDefault(s => structureOf.TryGetValue(r.Id, out var sid) && s.Id == sid)
                    ?? structures.FirstOrDefault(s => s.BranchId != null && s.BranchId == r.BranchId) ?? structures.FirstOrDefault(s => s.BranchId == null);
                var slabs = structure?.Items.Where(i => i.Kind == FeeStructureItem.Transport).OrderBy(i => i.SortOrder).ToList() ?? new();
                var onBus = r.Morning != null || r.Evening != null;
                // Two different stops: the dearer slab
                var suggested = !onBus ? null : slabs.Where(i => Transport.Same(i.Name, r.Morning?.SlabName) || Transport.Same(i.Name, r.Evening?.SlabName)).MaxBy(i => i.Amount);
                return new
                {
                    studentId = r.Id, r.FullName, r.ClassName, r.HasPlan, onBus, feeNow = r.Fee, slabNow = r.FeeSlab,
                    slabs = slabs.Select(i => new { i.Id, i.Name, i.Amount }),
                    suggestedId = suggested?.Id, suggestedAmount = suggested?.Amount ?? 0,
                    oneWay = onBus && (r.Morning == null || r.Evening == null),
                    // The fee agrees with the stop already (also a specially agreed amount of the same slab)
                    change = r.HasPlan && (onBus ? suggested != null && (r.Fee <= 0 || !Transport.Same(r.FeeSlab, suggested.Name)) : r.Fee > 0)
                };
            })
        });
    }

    /// <summary>POST fees — the office confirmed: changes the transport fee of these children's plans (unpaid terms are spread again).</summary>
    [HttpPost("fees")]
    public async Task<IActionResult> SaveFees([FromBody] TransportFeesRequest req)
    {
        var by = await ByNameAsync();
        var changed = 0;
        var invoiceIds = new List<int>();
        var problems = new List<string>();
        foreach (var item in (req.Items ?? new()).DistinctBy(i => i.StudentId))
        {
            var name = await _db.Students.Where(s => s.Id == item.StudentId).Select(s => s.FullName).FirstOrDefaultAsync();
            if (name == null) continue;
            var plan = await _db.StudentFeePlans.AsNoTracking().FirstOrDefaultAsync(p => p.StudentId == item.StudentId && p.AcademicYear.IsCurrent);
            if (plan == null) { problems.Add($"{name}: no fees set for this year yet."); continue; }
            var (result, error) = await FeePlans.UpdateAsync(_db, plan.Id, new FeePlanInput(plan.StudentId, plan.AcademicYearId, plan.ClassId, plan.TuitionFee,
                plan.Discount, plan.DiscountReason, item.SlabId, item.SlabId != null ? item.Amount : null, plan.Notes), SchoolClock.Today, by);
            if (error != null)
            {
                _db.ChangeTracker.Clear();   // nothing half-changed is saved with the next child
                problems.Add($"{name}: {error}");
                continue;
            }
            changed++;
            invoiceIds.AddRange(result!.Invoices.Where(i => i.Status != FeeInvoice.Void && i.Total > i.AmountPaid).Select(i => i.Id));
            var money = SchoolClock.Country;
            await Audit("Updated", "StudentFeePlan", plan.Id, $"Transport fee for {name}: {money.Money(plan.TransportFee)} → {money.Money(result.Plan.TransportFee)}" +
                                                              (result.Plan.TransportName != null ? $" ({result.Plan.TransportName})" : ""));
        }
        return Ok(new { changed, invoiceIds, problems });
    }

    // ── A message to one route ──

    [HttpPost("routes/{id:int}/message")]
    public async Task<IActionResult> Message(int id, [FromBody] TransportMessageRequest req)
    {
        var r = await _db.TransportRoutes.AsNoTracking().Include(x => x.Bus).FirstOrDefaultAsync(x => x.Id == id) ?? throw new KeyNotFoundException("Route not found.");
        var text = req.Text?.Trim() ?? "";
        if (text.Length == 0) return Bad("Type the message.");
        if (text.Length > 300) return Bad("The message can be at most 300 characters.");
        var children = new HashSet<int>();
        foreach (var d in TransportTrip.Directions.Where(d => req.Direction == null || req.Direction == d))
            children.UnionWith((await Transport.RidersAsync(_db, id, d)).Select(x => x.StudentId));
        if (children.Count == 0) return Bad("No children use this route yet.");
        var links = await _db.StudentParents.AsNoTracking()
            .Where(sp => children.Contains(sp.StudentId) && sp.Parent.IsActive && sp.Parent.UserId != null && sp.Parent.User!.IsActive)
            .Select(sp => new { sp.StudentId, UserId = sp.Parent.UserId!.Value }).ToListAsync();
        var parents = links.Select(l => l.UserId).Distinct().ToList();
        await SchoolAlerts.SendAsync(_db, _push, _live, parents, $"School bus: {Transport.BusText(r)}", text, "school_transport", "/parent", "transport", new { routeId = id });
        await Audit("Sent", "TransportRoute", id, $"Message to {r.Name} ({parents.Count} parents): {text}");
        return Ok(new { parents = parents.Count, withoutApp = children.Count - links.Select(l => l.StudentId).Distinct().Count() });
    }

    // ── The day's trips ──

    [HttpGet("trips")]
    public async Task<IActionResult> Trips([FromQuery] DateTime? date)
    {
        var day = (date ?? SchoolClock.Today).Date;
        var trips = await _db.TransportTrips.AsNoTracking().Include(t => t.Route).ThenInclude(r => r.Bus)
            .Include(t => t.Children).ThenInclude(c => c.Student).ThenInclude(s => s.Class).Where(t => t.Date == day).ToListAsync();
        return Ok(new
        {
            date = Ymd(day),
            trips = trips.OrderBy(t => t.Direction == TransportTrip.Evening).ThenBy(t => t.Route.Name, NaturalOrder).Select(t => new
            {
                t.Id, routeName = t.Route.Name, busName = t.Route.Bus?.Name, t.Direction, startedAt = BusController.Clock(t.StartedAt),
                endedAt = BusController.Clock(t.EndedAt), t.EndedByName,
                children = t.Children.OrderBy(c => c.OnAt).Select(c => new
                {
                    c.StudentId, c.Student.FullName, className = c.Student.Class?.Name, onAt = BusController.Clock(c.OnAt), c.OnByName,
                    offAt = BusController.Clock(c.OffAt), c.OffByName
                })
            })
        });
    }

    // ── Lists to print ──

    /// <summary>GET export/{list}?format=pdf|xlsx&amp;routeId= — list: children (by route and stop) | routes (summary) | papers.</summary>
    [HttpGet("export/{list}")]
    public async Task<IActionResult> Export(string list, [FromQuery] string? format = "pdf", [FromQuery] int? routeId = null)
    {
        string heading;
        float[] widths;
        var tables = new List<TransportTable>();
        var landscape = false;
        var routes = (await _db.TransportRoutes.AsNoTracking().Include(r => r.Bus).Include(r => r.Driver).Include(r => r.Attendant).Include(r => r.Stops)
            .Where(r => r.IsActive && (routeId == null || r.Id == routeId)).ToListAsync()).OrderBy(r => r.Name, NaturalOrder).ToList();
        switch (list)
        {
            case "children":
                heading = "Children on the school bus";
                landscape = true;
                widths = new[] { 0.5f, 2.4f, 1f, 1f, 2.2f, 0.8f, 2.2f, 0.8f, 2.6f, 1.5f };
                var riders = await _db.StudentTransports.AsNoTracking().Where(t => t.Student.IsActive)
                    .Include(t => t.Student).ThenInclude(s => s.Class).Include(t => t.MorningStop).Include(t => t.EveningStop).ToListAsync();
                var ids = riders.Select(t => t.StudentId).ToList();
                var parents = (await _db.StudentParents.AsNoTracking().Where(sp => ids.Contains(sp.StudentId) && sp.Parent.IsActive)
                    .Select(sp => new { sp.StudentId, sp.Parent.FullName, sp.Parent.Relationship, sp.Parent.Phone }).ToListAsync()).ToLookup(p => p.StudentId);
                foreach (var r in routes)
                {
                    TransportStop? Here(TransportStop? s) => s?.RouteId == r.Id ? s : null;
                    var mine = riders.Where(t => Here(t.MorningStop) != null || Here(t.EveningStop) != null)
                        .OrderBy(t => (Here(t.MorningStop) ?? Here(t.EveningStop))!.SortOrder).ThenBy(t => t.Student.FullName).ToList();
                    var n = 0;
                    tables.Add(new TransportTable(r.Name, RouteLine(r),
                        new[] { "No.", "Child", "Adm. no.", "Class", "Morning stop", "Time", "Evening stop", "Time", "Parents", "Mobile" },
                        mine.Select(t =>
                        {
                            var p = parents[t.StudentId].OrderBy(x => x.Relationship).ToList();
                            return new[]
                            {
                                $"{++n}", t.Student.FullName, t.Student.AdmissionNo ?? "", t.Student.Class?.Name ?? "",
                                Here(t.MorningStop)?.Name ?? "—", Here(t.MorningStop)?.PickupTime ?? "", Here(t.EveningStop)?.Name ?? "—", Here(t.EveningStop)?.DropTime ?? "",
                                string.Join("\n", p.Select(x => $"{x.FullName} ({x.Relationship})")), string.Join("\n", p.Select(x => x.Phone ?? "—"))
                            };
                        }).ToList()));
                }
                break;
            case "routes":
                heading = "School bus routes";
                landscape = true;
                widths = new[] { 2.2f, 1.8f, 2f, 2f, 0.8f, 1f, 1f, 1f };
                var counts = await Transport.CountsAsync(_db);
                tables.Add(new TransportTable("", null, new[] { "Route", "Bus", "Driver", "Attendant", "Stops", "Morning", "Evening", "Seats" },
                    routes.Select(r => new[]
                    {
                        r.Name, r.Bus != null ? $"{r.Bus.Name}\n{r.Bus.Number}" : "—", Person(r.Driver), Person(r.Attendant), $"{r.Stops.Count}",
                        $"{counts.GetValueOrDefault(r.Id).Morning}", $"{counts.GetValueOrDefault(r.Id).Evening}", r.Bus != null ? $"{r.Bus.Seats}" : "—"
                    }).ToList()));
                break;
            case "papers":
                heading = "Bus papers and licences";
                widths = new[] { 2.4f, 2f, 1.2f, 1.2f };
                var today = SchoolClock.Today;
                tables.Add(new TransportTable("", null, new[] { "Bus / driver", "Paper", "Ends on", "" },
                    (await Transport.PapersAsync(_db)).Select(p => new[]
                    {
                        p.Owner, p.Paper, p.Until?.ToString("dd-MM-yyyy") ?? "—",
                        p.Status(today) switch { "Expired" => "Ended", "Soon" => "Ends soon", "Missing" => "Date not entered", _ => "" }
                    }).ToList()));
                break;
            default: return NotFound();
        }
        if (tables.Count == 0) return Bad("There are no routes in use yet.");
        if (format == "xlsx")
            return File(TransportPdf.Excel(heading, tables), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", $"Transport-{list}.xlsx");
        return File(TransportPdf.Pdf(await _settings.GetAsync(), heading, tables, widths, landscape), "application/pdf", $"Transport-{list}.pdf");
    }

    private static string Person(TransportPerson? p) => p == null ? "—" : $"{p.Name}\n{p.Mobile}";
    private static string RouteLine(TransportRoute r) => string.Join("     ", new[]
    {
        r.Bus != null ? $"Bus: {r.Bus.Name} ({r.Bus.Number})" : null,
        r.Driver != null ? $"Driver: {r.Driver.Name} {r.Driver.Mobile}" : null,
        r.Attendant != null ? $"Attendant: {r.Attendant.Name} {r.Attendant.Mobile}" : null
    }.OfType<string>());

    // ── Helpers ──

    /// <summary>Children at school per stop, each counted once.</summary>
    private async Task<Dictionary<int, int>> StopCountsAsync() =>
        (await _db.StudentTransports.AsNoTracking().Where(t => t.Student.IsActive).Select(t => new { t.MorningStopId, t.EveningStopId }).ToListAsync())
            .SelectMany(t => new[] { t.MorningStopId, t.EveningStopId }.OfType<int>().Distinct()).GroupBy(id => id).ToDictionary(g => g.Key, g => g.Count());

    private Task<bool> PersonFits(int? id, string role, int? branch) =>
        _db.TransportPeople.AnyAsync(p => p.Id == id && p.Role == role && p.IsActive && p.BranchId == branch);

    /// <summary>A school with branches: something new belongs to one of them.</summary>
    private async Task<string?> BranchProblemAsync(int? branchId)
    {
        if (_db.BranchFilter != null) return null;
        if (branchId == null) return await _db.Branches.AnyAsync() ? "Choose the branch." : null;
        return await _db.Branches.AnyAsync(b => b.Id == branchId) ? null : "Choose the branch.";
    }

    /// <summary>"Bus 2" before "Bus 10".</summary>
    private static readonly IComparer<string> NaturalOrder = Comparer<string>.Create((a, b) =>
        string.Compare(Pad(a), Pad(b), StringComparison.OrdinalIgnoreCase));
    private static string Pad(string s) => System.Text.RegularExpressions.Regex.Replace(s, @"\d+", m => m.Value.PadLeft(8, '0'));

    private static bool TimeOk(string? t) => string.IsNullOrWhiteSpace(t) || TimeOnly.TryParseExact(t.Trim(), "HH:mm", out _);
    private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
    private static string Children(int n) => n == 1 ? "1 child" : $"{n} children";
    private static string Ymd(DateTime d) => d.ToString("yyyy-MM-dd");
    private static string? Ymd(DateTime? d) => d?.ToString("yyyy-MM-dd");
    private BadRequestObjectResult Bad(string message) => BadRequest(new { message });

    private async Task<string> ByNameAsync() => (await SchoolViewer.LoadAsync(_db, User))?.Name ?? User.Identity?.Name ?? "Office";

    private Task Audit(string action, string entity, int id, string text) =>
        _audit.LogAsync(action, entity, id.ToString(), text, User.Identity?.Name ?? "unknown",
            int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var uid) ? uid : null, null, null, HttpContext.Connection.RemoteIpAddress?.ToString());
}

public class TransportSettingsRequest { public bool BusAttendance { get; set; } public bool ShowDriverPhone { get; set; } }

public class TransportBusRequest
{
    public int? BranchId { get; set; }
    [StringLength(50)] public string? Name { get; set; }
    [StringLength(20)] public string? Number { get; set; }
    public int Seats { get; set; }
    public DateTime? InsuranceUntil { get; set; }
    public DateTime? FitnessUntil { get; set; }
    public DateTime? PermitUntil { get; set; }
    public DateTime? PollutionUntil { get; set; }
    [StringLength(500)] public string? Notes { get; set; }
    public bool IsActive { get; set; } = true;
}

public class TransportPersonRequest
{
    public int? BranchId { get; set; }
    public string Role { get; set; } = TransportPerson.Driver;
    public int? EmployeeId { get; set; }
    [StringLength(150)] public string? Name { get; set; }
    [StringLength(30)] public string? Mobile { get; set; }
    [StringLength(30)] public string? LicenceNo { get; set; }
    public DateTime? LicenceUntil { get; set; }
    public bool IsActive { get; set; } = true;
}

public class TransportRouteRequest
{
    public int? BranchId { get; set; }
    [StringLength(100)] public string? Name { get; set; }
    public int? BusId { get; set; }
    public int? DriverId { get; set; }
    public int? AttendantId { get; set; }
    [StringLength(500)] public string? Notes { get; set; }
    public bool IsActive { get; set; } = true;
    public List<TransportStopRequest>? Stops { get; set; }
}

public class TransportStopRequest
{
    public int? Id { get; set; }
    [StringLength(100)] public string? Name { get; set; }
    public string? PickupTime { get; set; }
    public string? DropTime { get; set; }
    [StringLength(100)] public string? SlabName { get; set; }
}

public class TransportAssignRequest
{
    public List<int>? StudentIds { get; set; }
    public int? MorningStopId { get; set; }
    public int? EveningStopId { get; set; }
}

public class TransportFeePreviewRequest { public List<int>? StudentIds { get; set; } }
public class TransportFeesRequest { public List<TransportFeeItem>? Items { get; set; } }
public class TransportFeeItem
{
    public int StudentId { get; set; }
    /// <summary>The slab in the fee structure; null = no transport fee.</summary>
    public int? SlabId { get; set; }
    public decimal? Amount { get; set; }
}

public class TransportMessageRequest
{
    public string? Text { get; set; }
    /// <summary>Morning | Evening; null = everyone on the route.</summary>
    public string? Direction { get; set; }
}
