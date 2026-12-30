using HrmsApi.Data;
using HrmsApi.Hubs;
using HrmsApi.Models;
using HrmsApi.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace HrmsApi.Controllers;

/// <summary>
/// The school bus day by day (India). The driver or attendant marks who gets on and off (only their own routes, today's
/// trips, while the school has bus attendance on) and the parents are told; parents see their child's bus, stop and the
/// numbers to call; class teachers see which bus each child takes. Set-up: <see cref="TransportController"/>.
/// </summary>
[ApiController]
[Route("api/school/bus")]
[Authorize]
[RequiresSchoolFeatures]
[RequiresIndia]
[BranchAdminAllowed]
public class BusController : ControllerBase
{
    private readonly HrmsDbContext _db;
    private readonly ICompanySettingsService _settings;
    private readonly IPushService _push;
    private readonly IChatNotifier _live;

    public BusController(HrmsDbContext db, ICompanySettingsService settings, IPushService push, IChatNotifier live)
    {
        _db = db; _settings = settings; _push = push; _live = live;
    }

    // ── Trips (driver / attendant; admins can open any) ──

    /// <summary>GET trips — my routes with this morning's and this evening's trip.</summary>
    [HttpGet("trips")]
    public async Task<IActionResult> MyTrips()
    {
        var me = await SchoolViewer.LoadAsync(_db, User);
        if (me == null || me.IsParent || !(await _settings.GetAsync()).BusAttendanceEnabled) return Forbid();
        var q = me.EmployeeId is { } eid ? Transport.RoutesOf(_db, eid) : _db.TransportRoutes.Where(r => false);
        var routes = await q.AsNoTracking().Include(r => r.Bus).OrderBy(r => r.Name).ToListAsync();
        var today = SchoolClock.Today;
        var ids = routes.Select(r => r.Id).ToList();
        var trips = await _db.TransportTrips.AsNoTracking().Include(t => t.Children).Where(t => t.Date == today && ids.Contains(t.RouteId)).ToListAsync();
        var result = new List<object>();
        foreach (var r in routes)
            foreach (var d in TransportTrip.Directions)
            {
                var children = (await Transport.RidersAsync(_db, r.Id, d)).Count;
                var trip = trips.FirstOrDefault(t => t.RouteId == r.Id && t.Direction == d);
                if (children == 0 && trip == null) continue;
                result.Add(new
                {
                    routeId = r.Id, routeName = r.Name, busName = r.Bus?.Name, busNumber = r.Bus?.Number, direction = d, children,
                    on = trip?.Children.Count ?? 0, stillOn = trip?.Children.Count(c => c.OffAt == null) ?? 0, ended = trip?.EndedAt != null
                });
            }
        return Ok(new { date = Ymd(today), trips = result });
    }

    /// <summary>GET trips/{routeId}/{direction} — today's trip: the children stop by stop, who is absent, and the parents' numbers.</summary>
    [HttpGet("trips/{routeId:int}/{direction}")]
    public async Task<IActionResult> Trip(int routeId, string direction)
    {
        var (_, route, no) = await RouteAsync(routeId, direction);
        return no ?? Ok(await TripDtoAsync(route!, direction));
    }

    /// <summary>
    /// POST trips/{routeId}/{direction}/mark — action: On | Off, or NotOn | NotOff to put a wrong tap right (the parents
    /// are told of the correction too). Marking twice changes nothing and tells nobody.
    /// </summary>
    [HttpPost("trips/{routeId:int}/{direction}/mark")]
    public async Task<IActionResult> Mark(int routeId, string direction, [FromBody] BusMarkRequest req)
    {
        var (me, route, no) = await RouteAsync(routeId, direction);
        if (no != null) return no;
        if (req.Action is not ("On" or "Off" or "NotOn" or "NotOff")) return BadRequest(new { message = "Unknown action." });
        var ids = (req.StudentIds ?? new()).Distinct().ToList();
        if (req.Action == "On")
        {
            var riders = (await Transport.RidersAsync(_db, routeId, direction)).Select(r => r.StudentId).ToHashSet();
            if (ids.Any(id => !riders.Contains(id))) return BadRequest(new { message = "This child is not on this route any more. Refresh the list." });
        }

        List<int> changed;
        // The driver and the attendant can tap at the same moment: the second one starts again from what was saved
        for (var attempt = 1; ; attempt++)
            try { changed = await ApplyAsync(me!, routeId, direction, req.Action, ids); break; }
            catch (DbUpdateException) when (attempt < 3) { _db.ChangeTracker.Clear(); }
        await TellParentsAsync(route!, direction, req.Action, changed);
        return Ok(await TripDtoAsync(route!, direction));
    }

    private async Task<List<int>> ApplyAsync(SchoolViewer me, int routeId, string direction, string action, List<int> ids)
    {
        var today = SchoolClock.Today;
        var now = DateTime.UtcNow;
        var trip = await _db.TransportTrips.Include(t => t.Children).FirstOrDefaultAsync(t => t.RouteId == routeId && t.Date == today && t.Direction == direction);
        if (trip == null)
        {
            if (action != "On") return new();
            _db.TransportTrips.Add(trip = new TransportTrip { RouteId = routeId, Date = today, Direction = direction, StartedAt = now });
        }
        var changed = new List<int>();
        foreach (var id in ids)
        {
            var c = trip.Children.FirstOrDefault(x => x.StudentId == id);
            switch (action)
            {
                case "On" when c == null: trip.Children.Add(new TransportTripChild { StudentId = id, OnAt = now, OnByName = me.Name }); break;
                case "Off" when c is { OffAt: null }: c.OffAt = now; c.OffByName = me.Name; break;
                case "NotOn" when c != null: trip.Children.Remove(c); _db.TransportTripChildren.Remove(c); break;
                case "NotOff" when c is { OffAt: not null }: c.OffAt = null; c.OffByName = null; break;
                default: continue;
            }
            changed.Add(id);
        }
        // Someone is on the bus again: the trip isn't over
        if (changed.Count > 0 && action is "On" or "NotOff") { trip.EndedAt = null; trip.EndedByName = null; }
        await _db.SaveChangesAsync();
        return changed;
    }

    private async Task TellParentsAsync(TransportRoute route, string direction, string action, List<int> ids)
    {
        if (ids.Count == 0) return;
        var at = Clock12(DateTime.UtcNow);
        var bus = Transport.BusText(route);
        var stops = (await Transport.RidersAsync(_db, route.Id, direction)).ToDictionary(r => r.StudentId, r => r.StopName);
        var names = await _db.Students.AsNoTracking().Where(s => ids.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => s.FullName);
        foreach (var id in ids)
        {
            var name = names.GetValueOrDefault(id) ?? "Your child";
            var text = action switch
            {
                "On" => $"{name} got on {bus} at {at}.",
                "Off" when direction == TransportTrip.Morning => $"{name} got off {bus} at school at {at}.",
                "Off" => $"{name} got off {bus}{(stops.TryGetValue(id, out var stop) ? $" at {stop}" : "")} at {at}.",
                "NotOn" => $"Correction: {name} did not get on {bus}. It was marked by mistake.",
                _ => $"Correction: {name} is still on {bus}. Getting off was marked by mistake."
            };
            await SchoolAlerts.SendAsync(_db, _push, _live, await SchoolParticipants.ParentUserIdsAsync(_db, id), "School bus", text,
                "school_bus", $"/parent/child/{id}?view=bus", "transport", new { studentId = id });
        }
    }

    /// <summary>
    /// POST trips/{routeId}/{direction}/end — ends the trip. Children still marked as on the bus come back in
    /// <c>stillOn</c> and it doesn't end, unless <c>Checked</c> (someone looked through the bus): then the office is told.
    /// </summary>
    [HttpPost("trips/{routeId:int}/{direction}/end")]
    public async Task<IActionResult> End(int routeId, string direction, [FromBody] BusEndRequest req)
    {
        var (me, route, no) = await RouteAsync(routeId, direction);
        if (no != null) return no;
        var today = SchoolClock.Today;
        var trip = await _db.TransportTrips.Include(t => t.Children).ThenInclude(c => c.Student)
            .FirstOrDefaultAsync(t => t.RouteId == routeId && t.Date == today && t.Direction == direction);
        if (trip == null || trip.Children.Count == 0) return BadRequest(new { message = "Nobody has been marked on this trip yet." });
        if (trip.EndedAt != null) return Ok(new { ended = true, stillOn = Array.Empty<string>() });
        var stillOn = trip.Children.Where(c => c.OffAt == null).Select(c => c.Student.FullName).OrderBy(n => n).ToList();
        if (stillOn.Count > 0 && !req.Checked) return Ok(new { ended = false, stillOn });
        trip.EndedAt = DateTime.UtcNow;
        trip.EndedByName = me!.Name;
        await _db.SaveChangesAsync();
        if (stillOn.Count > 0)
        {
            var office = (await Transport.OfficeAsync(_db)).Where(u => u.BranchId == null || u.BranchId == route!.BranchId).Select(u => u.Id).ToList();
            await SchoolAlerts.SendAsync(_db, _push, _live, office, $"{Transport.BusText(route!)}: please check",
                $"{me.Name} ended the {direction.ToLower()} trip of {route!.Name} with {(stillOn.Count == 1 ? "1 child" : $"{stillOn.Count} children")} not marked as off the bus: {string.Join(", ", stillOn)}.",
                "school_transport", "/school/transport?tab=trips", "transport", new { routeId });
        }
        return Ok(new { ended = true, stillOn });
    }

    /// <summary>The route when this login may run it now, or the answer to send back.</summary>
    private async Task<(SchoolViewer? me, TransportRoute? route, IActionResult? no)> RouteAsync(int routeId, string direction)
    {
        var me = await SchoolViewer.LoadAsync(_db, User);
        if (me == null || me.IsParent) return (null, null, Forbid());
        if (!TransportTrip.Directions.Contains(direction)) return (null, null, NotFound());
        if (!(await _settings.GetAsync()).BusAttendanceEnabled) return (null, null, BadRequest(new { message = "Bus attendance is switched off. Ask the school office." }));
        var q = me.IsAdmin ? _db.TransportRoutes : me.EmployeeId is { } eid ? Transport.RoutesOf(_db, eid) : _db.TransportRoutes.Where(r => false);
        var route = await q.AsNoTracking().Include(r => r.Bus).FirstOrDefaultAsync(r => r.Id == routeId);
        return route == null ? (null, null, Forbid()) : (me, route, null);
    }

    private async Task<object> TripDtoAsync(TransportRoute route, string direction)
    {
        var today = SchoolClock.Today;
        var riders = await Transport.RidersAsync(_db, route.Id, direction);
        var trip = await _db.TransportTrips.AsNoTracking().Include(t => t.Children).ThenInclude(c => c.Student).ThenInclude(s => s.Class)
            .FirstOrDefaultAsync(t => t.RouteId == route.Id && t.Date == today && t.Direction == direction);
        var marks = trip?.Children.ToDictionary(c => c.StudentId) ?? new();
        // Marked this morning, then moved to another route: still on this trip's list
        riders.AddRange(marks.Values.Where(c => riders.All(r => r.StudentId != c.StudentId))
            .Select(c => new TransportRider(c.StudentId, c.Student.FullName, c.Student.AdmissionNo, c.Student.Class?.Name, 0, "No stop on this route now", null, int.MaxValue)));
        var ids = riders.Select(r => r.StudentId).ToList();
        var absent = await Transport.AbsentAsync(_db, today, ids);
        var parents = (await _db.StudentParents.AsNoTracking().Where(sp => ids.Contains(sp.StudentId) && sp.Parent.IsActive && sp.Parent.Phone != null)
            .Select(sp => new { sp.StudentId, sp.Parent.FullName, sp.Parent.Relationship, sp.Parent.Phone }).ToListAsync()).ToLookup(p => p.StudentId);
        return new
        {
            routeId = route.Id, routeName = route.Name, busName = route.Bus?.Name, busNumber = route.Bus?.Number, direction, date = Ymd(today),
            ended = trip?.EndedAt != null, endedAt = Clock(trip?.EndedAt),
            stops = riders.GroupBy(r => (r.StopId, r.StopName, r.Time)).Select(g => new
            {
                name = g.Key.StopName, time = g.Key.Time,
                children = g.Select(r => new
                {
                    r.StudentId, r.FullName, r.ClassName, absent = absent.Contains(r.StudentId),
                    onAt = Clock(marks.GetValueOrDefault(r.StudentId)?.OnAt), offAt = Clock(marks.GetValueOrDefault(r.StudentId)?.OffAt),
                    parents = parents[r.StudentId].OrderBy(p => p.Relationship).Select(p => new { name = p.FullName, relation = p.Relationship, phone = p.Phone })
                })
            })
        };
    }

    // ── Parents and class teachers ──

    /// <summary>
    /// GET child/{studentId} — the child's bus, stops, times and who to call. The attendant's number comes first;
    /// parents get the driver's only when the school allows it.
    /// </summary>
    [HttpGet("child/{studentId:int}")]
    public async Task<IActionResult> Child(int studentId)
    {
        var me = await SchoolViewer.LoadAsync(_db, User);
        var student = await _db.Students.AsNoTracking().Where(s => s.Id == studentId).Select(s => new { s.Id, s.ClassId }).FirstOrDefaultAsync();
        if (me == null || student == null || !me.CanSeeStudent(student.Id, student.ClassId)) return Forbid();
        var company = await _settings.GetAsync();
        var t = await _db.StudentTransports.AsNoTracking()
            .Include(x => x.MorningStop!.Route.Bus).Include(x => x.MorningStop!.Route.Driver).Include(x => x.MorningStop!.Route.Attendant)
            .Include(x => x.EveningStop!.Route.Bus).Include(x => x.EveningStop!.Route.Driver).Include(x => x.EveningStop!.Route.Attendant)
            .FirstOrDefaultAsync(x => x.StudentId == studentId);
        var today = SchoolClock.Today;
        var marks = !company.BusAttendanceEnabled ? new() : await _db.TransportTripChildren.AsNoTracking()
            .Where(c => c.StudentId == studentId && c.Trip.Date == today).Select(c => new { c.Trip.Direction, c.OnAt, c.OffAt }).ToListAsync();

        object? Way(TransportStop? s, string direction)
        {
            if (s == null) return null;
            var r = s.Route;
            var mark = marks.FirstOrDefault(m => m.Direction == direction);
            var people = new List<object>();
            if (r.Attendant != null) people.Add(new { role = TransportPerson.Attendant, name = r.Attendant.Name, phone = (string?)r.Attendant.Mobile });
            if (r.Driver != null) people.Add(new { role = TransportPerson.Driver, name = r.Driver.Name, phone = !me.IsParent || company.BusShowDriverPhone ? r.Driver.Mobile : null });
            return new
            {
                stopId = s.Id, stop = s.Name, time = direction == TransportTrip.Morning ? s.PickupTime : s.DropTime, routeId = r.Id, route = r.Name,
                busName = r.Bus?.Name, busNumber = r.Bus?.Number, people, onAt = Clock(mark?.OnAt), offAt = Clock(mark?.OffAt)
            };
        }
        return Ok(new
        {
            morning = Way(t?.MorningStop, TransportTrip.Morning), evening = Way(t?.EveningStop, TransportTrip.Evening),
            attendance = company.BusAttendanceEnabled, officePhone = company.Phone
        });
    }

    /// <summary>GET children?classId= — which bus and stop each child takes (admins; class teachers for their own classes).</summary>
    [HttpGet("children")]
    public async Task<IActionResult> Children([FromQuery] int? classId)
    {
        var me = await SchoolViewer.LoadAsync(_db, User);
        if (me == null || !me.IsStaff) return Forbid();
        var q = _db.StudentTransports.AsNoTracking().Where(t => t.Student.IsActive);
        if (!me.IsAdmin) q = q.Where(t => t.Student.ClassId != null && me.TeacherClassIds.Contains(t.Student.ClassId.Value));
        if (classId != null) q = q.Where(t => t.Student.ClassId == classId);
        var rows = await q.Include(t => t.MorningStop!.Route.Bus).Include(t => t.EveningStop!.Route.Bus).ToListAsync();
        static string? Text(TransportStop? s) => s == null ? null : $"{Transport.BusText(s.Route)}, {s.Name}";
        return Ok(rows.Select(t => new { t.StudentId, morning = Text(t.MorningStop), evening = Text(t.EveningStop) }));
    }

    private static string Ymd(DateTime d) => d.ToString("yyyy-MM-dd");
    /// <summary>A saved time as the school's clock, "HH:mm".</summary>
    internal static string? Clock(DateTime? utc) => utc == null ? null : (utc.Value + SchoolClock.Offset).ToString("HH:mm");
    private static string Clock12(DateTime utc) => (utc + SchoolClock.Offset).ToString("h:mm tt", System.Globalization.CultureInfo.InvariantCulture).ToLowerInvariant();
}

public class BusMarkRequest
{
    public string Action { get; set; } = "On";
    public List<int>? StudentIds { get; set; }
}

public class BusEndRequest
{
    /// <summary>Someone walked through the bus: end the trip although children are still marked as on it.</summary>
    public bool Checked { get; set; }
}
