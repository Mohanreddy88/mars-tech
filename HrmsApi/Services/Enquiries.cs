using System.Security.Claims;
using HrmsApi.Data;
using HrmsApi.Hubs;
using HrmsApi.Models;
using Microsoft.EntityFrameworkCore;

namespace HrmsApi.Services;

/// <summary>A login that works on enquiries; <c>BranchId</c> null = every branch.</summary>
public sealed record EnquiryPerson(int UserId, string Name, int? BranchId)
{
    public bool Covers(int? branchId) => BranchId == null || BranchId == branchId;
}

/// <summary>
/// Admission enquiries (India): who may use them (admins, and staff logins the school chose), the choices on the
/// form, and the morning notice "5 parents to call today".
/// </summary>
public static class Enquiries
{
    public static readonly string[] Sources =
        { "Friend or family", "Walk-in", "Banner or pamphlet", "Facebook or Instagram", "Google", "Newspaper", "Other" };
    public const string OnlineForm = "Online form";

    public static readonly string[] Reasons =
        { "Fees too high", "Too far", "Joined another school", "Changed their mind", "Can't be reached", "Other" };

    // ── Who ──

    /// <summary>May this login use enquiries? Read from the database, never from what the client sends.</summary>
    public static async Task<bool> MayUseAsync(HrmsDbContext db, SchoolViewer me) =>
        me.IsAdmin || (!me.IsParent && await db.EnquiryStaff.AnyAsync(s => s.UserId == me.UserId && s.User.IsActive && s.User.Role != SchoolViewer.ParentRole));

    /// <summary>
    /// The signed-in user when they may use enquiries, else null. Chosen staff who work in a branch are limited to it
    /// for the rest of the request (admins already are, by BranchScopeMiddleware).
    /// </summary>
    public static async Task<SchoolViewer?> LoadUserAsync(HrmsDbContext db, ClaimsPrincipal principal)
    {
        var me = await SchoolViewer.LoadAsync(db, principal);
        if (me == null || !await MayUseAsync(db, me)) return null;
        if (!me.IsAdmin && me.BranchId != null) db.BranchFilter = me.BranchId;
        return me;
    }

    /// <summary>Everyone who can handle an enquiry: active admins and the chosen staff.</summary>
    public static async Task<List<EnquiryPerson>> PeopleAsync(HrmsDbContext db)
    {
        var chosen = db.EnquiryStaff.Select(s => s.UserId);
        var users = await db.Users.AsNoTracking()
            .Where(u => u.IsActive && (u.Role == UserAccess.Admin || (u.Role != SchoolViewer.ParentRole && chosen.Contains(u.Id))))
            .Select(u => new { u.Id, u.Username, u.Email, u.Role, u.BranchId }).ToListAsync();
        var emails = users.Select(u => (u.Email ?? "").ToLower()).Where(e => e != "").ToList();
        var staff = (await db.Employees.AsNoTracking().Where(e => e.IsActive && emails.Contains(e.Email.ToLower()))
            .Select(e => new { e.Email, e.Name, e.BranchId }).ToListAsync())
            .GroupBy(e => e.Email.ToLower()).ToDictionary(g => g.Key, g => g.First());
        return users.Select(u =>
        {
            var e = staff.GetValueOrDefault((u.Email ?? "").ToLower());
            return new EnquiryPerson(u.Id, e?.Name ?? u.Username, u.Role == UserAccess.Admin ? u.BranchId : e?.BranchId);
        }).OrderBy(p => p.Name).ToList();
    }

    // ── Choices ──

    /// <summary>The standard of a class ("6th-B" → "6th"), or its own name when it has none.</summary>
    public static string StandardOf(SchoolClass c) => ClassOrder.StandardName(c) ?? c.Name.Trim();

    /// <summary>The standards the school has, in class order, with the branch each is in.</summary>
    public static async Task<List<(int? BranchId, string Name)>> StandardsAsync(HrmsDbContext db) =>
        (await db.SchoolClasses.AsNoTracking().Where(c => c.IsActive).OrderBy(c => c.SortOrder).ThenBy(c => c.Name).ToListAsync())
            .Select(c => (c.BranchId, StandardOf(c))).Distinct().ToList();

    /// <summary>The year most parents ask about: from November it is the next one.</summary>
    public static string UsualYear(DateTime day)
    {
        var start = IndiaSchool.StartYearOf(day, SchoolClock.Country.AcademicYearStartMonth);
        return IndiaSchool.YearName(day.Month is >= 11 or <= 3 ? start + 1 : start);
    }

    /// <summary>This academic year and the next.</summary>
    public static string[] Years(DateTime day)
    {
        var start = IndiaSchool.StartYearOf(day, SchoolClock.Country.AcademicYearStartMonth);
        return new[] { IndiaSchool.YearName(start), IndiaSchool.YearName(start + 1) };
    }

    /// <summary>The first school day on or after <paramref name="from"/>.</summary>
    public static async Task<DateTime> SchoolDayFromAsync(HrmsDbContext db, DateTime from)
    {
        var until = from.AddDays(30);
        var holidays = (await db.PublicHolidays.AsNoTracking().Where(h => h.Date >= from && h.Date <= until).Select(h => h.Date).ToListAsync())
            .Select(d => d.Date).ToHashSet();
        for (var d = from; d <= until; d = d.AddDays(1))
            if (SchoolClock.IsSchoolWeekday(d) && !holidays.Contains(d)) return d;
        return from;
    }

    /// <summary>A mobile number (calls and WhatsApp): Indian ones start with 6 to 9.</summary>
    public static (string? Value, string? Error) Mobile(string? typed)
    {
        var (value, error) = PhoneNumbers.Normalize(typed);
        if (error != null) return (null, error);
        if (value == null) return (null, "Enter the mobile number.");
        return value.StartsWith("+91") && value[3] < '6' ? (null, "Enter a mobile number: 10 digits starting with 6, 7, 8 or 9.") : (value, null);
    }

    /// <summary>"6th" → "6th class"; "LKG" stays.</summary>
    public static string ClassText(string standard) => char.IsDigit(standard.FirstOrDefault()) ? standard + " class" : standard;

    /// <summary>The message typed into the parent's WhatsApp chat; the office changes it as it likes.</summary>
    public static string WhatsAppText(Enquiry e, string school) =>
        $"Dear {e.ParentName}, thank you for asking about admission to {ClassText(e.ClassWanted)}"
        + (e.ChildName != null ? $" for {e.ChildName}" : "") + $" at {school}. When can you visit the school? We will be happy to help you.";
}

/// <summary>
/// On school mornings (from 9:00) each person who handles enquiries hears how many parents to call today, late ones
/// included. Enquiries nobody handles (or whose person can't use enquiries any more) count for everyone.
/// </summary>
public static class EnquiryNotices
{
    public static readonly TimeOnly From = new(9, 0), Until = new(17, 0);

    public static async Task RunAsync(HrmsDbContext db, IPushService push, IChatNotifier live, DateTime nowUtc)
    {
        var s = await db.CompanySettings.FirstOrDefaultAsync();
        if (s == null || !s.SchoolFeaturesEnabled || Countries.For(s.Country).Code != Countries.IndiaCode) return;
        SchoolClock.UseCountry(s.Country);   // background work: the company's own clock (no request sets it)
        var local = DateTime.SpecifyKind(nowUtc, DateTimeKind.Utc) + SchoolClock.Offset;
        var today = local.Date;
        var now = TimeOnly.FromDateTime(local);
        if (s.EnquiryNoticeOn == today || now < From || now >= Until) return;
        if (await Enquiries.SchoolDayFromAsync(db, today) != today) return;
        s.EnquiryNoticeOn = today;
        await db.SaveChangesAsync();   // first, so a restart never tells them twice

        var due = await db.Enquiries.AsNoTracking()
            .Where(e => Enquiry.OpenStatuses.Contains(e.Status) && e.NextDate != null && e.NextDate <= today)
            .Select(e => new { e.BranchId, e.HandledByUserId, e.NextDate }).ToListAsync();
        if (due.Count == 0) return;
        var people = await Enquiries.PeopleAsync(db);
        var ids = people.Select(p => p.UserId).ToHashSet();
        foreach (var p in people)
        {
            var mine = due.Where(e => e.HandledByUserId is { } h && ids.Contains(h) ? h == p.UserId : p.Covers(e.BranchId)).ToList();
            if (mine.Count == 0) continue;
            var late = mine.Count(e => e.NextDate < today);
            await SchoolAlerts.SendAsync(db, push, live, new[] { p.UserId },
                mine.Count == 1 ? "1 parent to call today" : $"{mine.Count} parents to call today",
                "Admission enquiries" + (late > 0 ? $" ({late} from earlier days)" : ""),
                "school_enquiry", "/school/enquiries", "enquiries", new { count = mine.Count });
        }
    }
}
