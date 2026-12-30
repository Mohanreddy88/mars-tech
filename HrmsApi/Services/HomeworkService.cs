using HrmsApi.Data;
using HrmsApi.Hubs;
using HrmsApi.Models;
using Microsoft.EntityFrameworkCore;

namespace HrmsApi.Services;

/// <summary>
/// The day's homework notice: at the school's time (Company Settings, 16:30 by default) the parents of each class
/// get one notice naming the subjects. Homework added after that is told on the next run (within two minutes).
/// </summary>
public static class HomeworkNotices
{
    public static readonly TimeOnly DefaultAt = new(16, 30);

    public static async Task RunAsync(HrmsDbContext db, IPushService push, IChatNotifier live, DateTime nowUtc)
    {
        var s = await db.CompanySettings.AsNoTracking().FirstOrDefaultAsync();
        if (s == null || !s.SchoolFeaturesEnabled || !s.HomeworkEnabled) return;
        SchoolClock.UseCountry(s.Country);   // background work: the company's own clock (no request sets it)
        var local = DateTime.SpecifyKind(nowUtc, DateTimeKind.Utc) + SchoolClock.Offset;
        if (TimeOnly.FromDateTime(local) < SchoolTimes.Parse(s.HomeworkNoticeAt, DefaultAt)) return;

        var today = local.Date;
        var rows = await db.Homework.Include(h => h.Class)
            .Where(h => h.Date == today && h.NotifiedAt == null).OrderBy(h => h.Id).ToListAsync();
        if (rows.Count == 0) return;
        foreach (var h in rows) h.NotifiedAt = nowUtc;
        await db.SaveChangesAsync();   // first, so a restart never tells parents twice

        foreach (var cls in rows.GroupBy(h => h.ClassId))
        {
            var name = cls.First().Class.Name;
            var subjects = string.Join(", ", cls.Select(h => h.Subject).Distinct(StringComparer.OrdinalIgnoreCase));
            var logins = await db.StudentParents.AsNoTracking()
                .Where(sp => sp.Student.ClassId == cls.Key && sp.Student.IsActive && sp.Parent.IsActive
                             && sp.Parent.UserId != null && sp.Parent.User!.IsActive)
                .Select(sp => new { sp.StudentId, UserId = sp.Parent.UserId!.Value }).ToListAsync();
            // Once per parent (twins in one class: the link opens the first child)
            var perParent = logins.GroupBy(l => l.UserId).Select(g => new { UserId = g.Key, StudentId = g.Min(x => x.StudentId) });
            foreach (var child in perParent.GroupBy(p => p.StudentId))
                await SchoolAlerts.SendAsync(db, push, live, child.Select(p => p.UserId).ToList(), $"Homework for {name}", subjects,
                    "school_homework", $"/parent/child/{child.Key}?view=homework", "homework", new { studentId = child.Key });
        }
    }
}
