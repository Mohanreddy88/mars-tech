using HrmsApi.Data;
using HrmsApi.Hubs;
using HrmsApi.Models;
using Microsoft.EntityFrameworkCore;

namespace HrmsApi.Services;

/// <summary>A paper that ends on a date: a bus's insurance, or a driver's licence.</summary>
public sealed record TransportPaper(string Owner, string Paper, DateTime? Until, int? BranchId)
{
    public string Status(DateTime today) =>
        Until == null ? "Missing" : Until < today ? "Expired" : Until <= today.AddDays(30) ? "Soon" : "Ok";
}

/// <summary>A child on a route's list, one direction.</summary>
public sealed record TransportRider(int StudentId, string FullName, string? AdmissionNo, string? ClassName, int StopId, string StopName,
    string? Time, int StopOrder);

/// <summary>School transport (India): shared by the office pages, the bus trips and the parents' page.</summary>
public static class Transport
{
    /// <summary>Routes this employee drives or goes with (their login opens these trips).</summary>
    public static IQueryable<TransportRoute> RoutesOf(HrmsDbContext db, int employeeId) =>
        db.TransportRoutes.Where(r => r.IsActive && ((r.Driver != null && r.Driver.IsActive && r.Driver.EmployeeId == employeeId)
                                                     || (r.Attendant != null && r.Attendant.IsActive && r.Attendant.EmployeeId == employeeId)));

    /// <summary>What to call the route's bus: "Bus 3", or the route's name while it has none.</summary>
    public static string BusText(TransportRoute r) => r.Bus?.Name ?? r.Name;

    /// <summary>The children of a route in one direction, in the order the bus reaches them.</summary>
    public static async Task<List<TransportRider>> RidersAsync(HrmsDbContext db, int routeId, string direction)
    {
        var morning = direction == TransportTrip.Morning;
        var all = db.StudentTransports.AsNoTracking().Where(t => t.Student.IsActive);
        var rows = await (morning
            ? all.Where(t => t.MorningStop != null && t.MorningStop.RouteId == routeId)
                .Select(t => new TransportRider(t.StudentId, t.Student.FullName, t.Student.AdmissionNo, t.Student.Class != null ? t.Student.Class.Name : null,
                    t.MorningStop!.Id, t.MorningStop.Name, t.MorningStop.PickupTime, t.MorningStop.SortOrder))
            : all.Where(t => t.EveningStop != null && t.EveningStop.RouteId == routeId)
                .Select(t => new TransportRider(t.StudentId, t.Student.FullName, t.Student.AdmissionNo, t.Student.Class != null ? t.Student.Class.Name : null,
                    t.EveningStop!.Id, t.EveningStop.Name, t.EveningStop.DropTime, t.EveningStop.SortOrder))).ToListAsync();
        return Ordered(rows, r => r.Time, r => r.StopOrder).ThenBy(r => r.FullName).ToList();
    }

    /// <summary>By time when every stop has one (the way home often runs the other way round), else in the route's order.</summary>
    public static IOrderedEnumerable<T> Ordered<T>(IReadOnlyCollection<T> rows, Func<T, string?> time, Func<T, int> order) =>
        rows.All(r => time(r) != null) ? rows.OrderBy(time, StringComparer.Ordinal).ThenBy(order) : rows.OrderBy(order);

    /// <summary>The most children on the bus at once: the fuller of its two directions.</summary>
    public static async Task<Dictionary<int, (int Morning, int Evening)>> CountsAsync(HrmsDbContext db)
    {
        var rows = await db.StudentTransports.AsNoTracking().Where(t => t.Student.IsActive)
            .Select(t => new
            {
                m = t.MorningStop != null ? (int?)t.MorningStop.RouteId : null, e = t.EveningStop != null ? (int?)t.EveningStop.RouteId : null
            }).ToListAsync();
        var result = new Dictionary<int, (int Morning, int Evening)>();
        foreach (var r in rows)
        {
            if (r.m is { } m) { var c = result.GetValueOrDefault(m); result[m] = (c.Morning + 1, c.Evening); }
            if (r.e is { } e) { var c = result.GetValueOrDefault(e); result[e] = (c.Morning, c.Evening + 1); }
        }
        return result;
    }

    /// <summary>Children not coming on this day: a parent's absence note, or marked absent at school.</summary>
    public static async Task<HashSet<int>> AbsentAsync(HrmsDbContext db, DateTime day, IReadOnlyCollection<int> studentIds)
    {
        var notes = await db.ParentNotes.AsNoTracking()
            .Where(n => studentIds.Contains(n.StudentId) && n.Kind == ParentNote.Absence && n.CancelledAt == null && n.FromDate <= day && n.ToDate >= day)
            .Select(n => n.StudentId).ToListAsync();
        var marked = await db.StudentAttendance.AsNoTracking()
            .Where(a => studentIds.Contains(a.StudentId) && a.Date == day && a.Status == StudentAttendance.Absent && !a.AutoAbsent)
            .Select(a => a.StudentId).ToListAsync();
        return notes.Concat(marked).ToHashSet();
    }

    /// <summary>
    /// Bus and fee against each other for the current year: NoFee = on the bus without a transport fee,
    /// NoBus = pays but has no stop, OtherSlab = pays another slab than the stop's. Null = nothing to check.
    /// </summary>
    public static string? Check(bool onBus, string? morningSlab, string? eveningSlab, decimal fee, string? feeSlab)
    {
        if (onBus && fee <= 0) return "NoFee";
        if (!onBus) return fee > 0 ? "NoBus" : null;
        var slabs = new[] { morningSlab, eveningSlab }.Where(s => s != null).ToList();
        return slabs.Count == 0 || feeSlab == null || slabs.Any(s => Same(s, feeSlab)) ? null : "OtherSlab";
    }

    public static bool Same(string? a, string? b) => string.Equals(a?.Trim(), b?.Trim(), StringComparison.OrdinalIgnoreCase);

    /// <summary>Every paper of the buses and drivers in use, the most urgent first.</summary>
    public static async Task<List<TransportPaper>> PapersAsync(HrmsDbContext db)
    {
        var buses = await db.TransportBuses.AsNoTracking().Where(b => b.IsActive).ToListAsync();
        var drivers = await db.TransportPeople.AsNoTracking().Where(p => p.IsActive && p.Role == TransportPerson.Driver).ToListAsync();
        return buses.SelectMany(b =>
            {
                var owner = $"{b.Name} ({b.Number})";
                return new[]
                {
                    new TransportPaper(owner, "Insurance", b.InsuranceUntil, b.BranchId), new TransportPaper(owner, "Fitness certificate", b.FitnessUntil, b.BranchId),
                    new TransportPaper(owner, "Permit", b.PermitUntil, b.BranchId), new TransportPaper(owner, "Pollution certificate", b.PollutionUntil, b.BranchId)
                };
            })
            .Concat(drivers.Select(d => new TransportPaper(d.Name, "Driving licence", d.LicenceUntil, d.BranchId)))
            .OrderBy(p => p.Until ?? DateTime.MaxValue).ThenBy(p => p.Owner).ToList();
    }

    /// <summary>Active admins for a branch's matters: the head office and that branch's own admins.</summary>
    public static async Task<List<(int Id, int? BranchId)>> OfficeAsync(HrmsDbContext db) =>
        (await db.Users.AsNoTracking().Where(u => u.IsActive && u.Role == UserAccess.Admin).Select(u => new { u.Id, u.BranchId }).ToListAsync())
            .Select(u => (u.Id, u.BranchId)).ToList();
}

/// <summary>From 9:00 the office hears about bus papers and driving licences 30 days and 7 days before they end, and on the day.</summary>
public static class TransportNotices
{
    private static readonly int[] DaysBefore = { 30, 7, 0 };
    public static readonly TimeOnly From = new(9, 0), Until = new(18, 0);

    public static async Task RunAsync(HrmsDbContext db, IPushService push, IChatNotifier live, DateTime nowUtc)
    {
        var s = await db.CompanySettings.FirstOrDefaultAsync();
        if (s == null || !s.SchoolFeaturesEnabled || Countries.For(s.Country).Code != Countries.IndiaCode) return;
        SchoolClock.UseCountry(s.Country);   // background work: the company's own clock
        var local = DateTime.SpecifyKind(nowUtc, DateTimeKind.Utc) + SchoolClock.Offset;
        var today = local.Date;
        var now = TimeOnly.FromDateTime(local);
        if (s.TransportNoticeOn >= today || now < From || now >= Until) return;
        // Days the server wasn't running are caught up (a week at most), so a reminder isn't lost
        var last = s.TransportNoticeOn is { } d && d > today.AddDays(-7) ? d : today.AddDays(s.TransportNoticeOn == null ? -1 : -7);
        s.TransportNoticeOn = today;
        await db.SaveChangesAsync();   // first, so a restart never tells them twice

        var due = (await Transport.PapersAsync(db))
            .Where(p => p.Until is { } until && DaysBefore.Any(n => until.AddDays(-n) > last && until.AddDays(-n) <= today)).ToList();
        if (due.Count == 0) return;
        foreach (var (id, branchId) in await Transport.OfficeAsync(db))
        {
            var mine = due.Where(p => branchId == null || p.BranchId == branchId).ToList();
            if (mine.Count == 0) continue;
            await SchoolAlerts.SendAsync(db, push, live, new[] { id }, mine.Count == 1 ? "Bus paper ending" : $"{mine.Count} bus papers ending",
                string.Join("; ", mine.Take(5).Select(p => Text(p, today))) + (mine.Count > 5 ? "…" : ""),
                "school_transport", "/school/transport?tab=papers", "transport", new { count = mine.Count });
        }
    }

    private static string Text(TransportPaper p, DateTime today)
    {
        var days = (p.Until!.Value - today).Days;
        return $"{p.Owner}: {p.Paper.ToLowerInvariant()} " +
               (days < 0 ? $"ended on {p.Until:d MMM}" : days == 0 ? "ends today" : days == 1 ? "ends tomorrow" : $"ends on {p.Until:d MMM} ({days} days)");
    }
}
