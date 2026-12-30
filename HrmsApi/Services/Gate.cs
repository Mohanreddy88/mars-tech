using System.Security.Claims;
using System.Text.RegularExpressions;
using HrmsApi.Data;
using HrmsApi.Hubs;
using HrmsApi.Models;
using Microsoft.EntityFrameworkCore;

namespace HrmsApi.Services;

/// <summary>Visitors &amp; Gate (India): who works at the gate, who is asked, who may collect a child and what a scanned pass stands for.</summary>
public static class Gate
{
    /// <summary>Visitors' photos are deleted after this many days; the entry in the register stays.</summary>
    public const int PhotoDays = 90;
    public static readonly TimeOnly DefaultClose = new(17, 0);

    public static async Task<bool> MayRunAsync(HrmsDbContext db, SchoolViewer me) =>
        me.IsAdmin || (!me.IsParent && await db.GateStaff.AnyAsync(s => s.UserId == me.UserId && s.User.IsActive && s.User.Role != SchoolViewer.ParentRole));

    /// <summary>The signed-in user when they work at the gate, else null. Gate staff of a branch are limited to it for the request.</summary>
    public static async Task<SchoolViewer?> LoadUserAsync(HrmsDbContext db, ClaimsPrincipal principal)
    {
        var me = await SchoolViewer.LoadAsync(db, principal);
        if (me == null || !await MayRunAsync(db, me)) return null;
        if (!me.IsAdmin && me.BranchId != null) db.BranchFilter = me.BranchId;
        return me;
    }

    /// <summary>The logins of a staff member.</summary>
    public static async Task<List<int>> LoginsOfAsync(HrmsDbContext db, int? employeeId)
    {
        if (employeeId == null) return new();
        var email = await db.Employees.Where(e => e.Id == employeeId && e.IsActive).Select(e => e.Email.ToLower()).FirstOrDefaultAsync();
        return string.IsNullOrEmpty(email) ? new()
            : await db.Users.Where(u => u.IsActive && u.Role != SchoolViewer.ParentRole && u.Email.ToLower() == email).Select(u => u.Id).ToListAsync();
    }

    /// <summary>The logins at the gate of a branch (staff without a branch work at every gate).</summary>
    public static async Task<List<int>> GateLoginsAsync(HrmsDbContext db, int? branchId)
    {
        var staff = await db.GateStaff.Where(g => g.User.IsActive && g.User.Role != SchoolViewer.ParentRole).Select(g => new { g.UserId, Email = g.User.Email.ToLower() }).ToListAsync();
        if (branchId == null) return staff.Select(s => s.UserId).ToList();
        var emails = staff.Select(s => s.Email).ToList();
        var elsewhere = await db.Employees.Where(e => e.BranchId != null && e.BranchId != branchId && emails.Contains(e.Email.ToLower())).Select(e => e.Email.ToLower()).ToListAsync();
        return staff.Where(s => !elsewhere.Contains(s.Email)).Select(s => s.UserId).ToList();
    }

    public static async Task<List<int>> AdminsAsync(HrmsDbContext db, int? branchId) =>
        (await Transport.OfficeAsync(db)).Where(a => a.BranchId == null || a.BranchId == branchId).Select(a => a.Id).ToList();

    /// <summary>The block on this number that counts at this branch, or null.</summary>
    public static Task<GateBlock?> BlockAsync(HrmsDbContext db, string? phone, int? branchId) =>
        string.IsNullOrEmpty(phone) ? Task.FromResult<GateBlock?>(null)
            : db.GateBlocks.IgnoreQueryFilters().AsNoTracking().Where(b => b.LiftedAt == null && b.Phone == phone && (b.BranchId == null || branchId == null || b.BranchId == branchId)).FirstOrDefaultAsync();

    // ── Who may collect a child ──

    /// <summary>Someone the school knows for this child. <paramref name="Key"/>: "parent:3", "pickup:5" or "note:7".</summary>
    public sealed record Collector(string Key, string Name, string As, string? Phone);

    /// <summary>The parents, the approved pick-up people and whoever a parent named for today.</summary>
    public static async Task<List<Collector>> CollectorsAsync(HrmsDbContext db, int studentId)
    {
        var today = SchoolClock.Today;
        var parents = await db.StudentParents.AsNoTracking().Where(p => p.StudentId == studentId && p.Parent.IsActive).OrderBy(p => p.ParentId)
            .Select(p => new { p.ParentId, p.Parent.FullName, p.Parent.Relationship, p.Parent.Phone }).ToListAsync();
        var people = await db.PickupPeople.AsNoTracking().Where(p => p.StudentId == studentId && p.Status == PickupPerson.Approved).OrderBy(p => p.Id).ToListAsync();
        var notes = await db.ParentNotes.AsNoTracking().Where(n => n.StudentId == studentId && n.Kind == ParentNote.Pickup && n.CancelledAt == null && n.FromDate == today && n.PickupName != null).OrderBy(n => n.Id).ToListAsync();
        return parents.Select(p => new Collector($"parent:{p.ParentId}", p.FullName, string.IsNullOrWhiteSpace(p.Relationship) ? "Parent" : p.Relationship!, p.Phone))
            .Concat(people.Select(p => new Collector($"pickup:{p.Id}", p.FullName, p.Relationship, p.Phone)))
            .Concat(notes.Select(n => new Collector($"note:{n.Id}", n.PickupName!, "Today's pick-up note", n.PickupPhone))).ToList();
    }

    // ── Scanned codes ──

    public static string VisitCode(int id) => $"VIS:{id}";
    public static string PassCode(int id) => $"OUT:{id}";

    /// <summary>("VIS", 12) of a scanned pass, or null.</summary>
    public static (string kind, int id)? Read(string? code) =>
        Regex.Match(code?.Trim() ?? "", @"^(VIS|OUT):(\d{1,9})$", RegexOptions.IgnoreCase) is { Success: true } m ? (m.Groups[1].Value.ToUpperInvariant(), int.Parse(m.Groups[2].Value)) : null;

    // ── Photos ──

    /// <summary>The bytes of a "data:image/jpeg;base64,…" picture (JPG or PNG, at most 3 MB), or what is wrong with it.</summary>
    public static (byte[]? bytes, string? ext, string? problem) Photo(string? data)
    {
        if (string.IsNullOrWhiteSpace(data)) return (null, null, null);
        var at = data.IndexOf("base64,", StringComparison.Ordinal);
        var text = at < 0 ? data : data[(at + 7)..];
        if (text.Length > 4 * 1024 * 1024) return (null, null, "The photo is too large.");
        var bytes = new byte[text.Length * 3 / 4 + 3];
        if (!Convert.TryFromBase64String(text, bytes, out var n) || n < 8) return (null, null, "The photo can't be read. Take it again.");
        Array.Resize(ref bytes, n);
        // From the first bytes, never from what the client says
        var (type, ext) = Controllers.HomeworkController.Detect(bytes);
        return type is "image/jpeg" or "image/png" ? (bytes, ext, null) : (null, null, "The photo must be a JPG or PNG picture.");
    }
}

/// <summary>Every 2 minutes: once at closing time the gate hears who is still inside; photos older than <see cref="Gate.PhotoDays"/> days are deleted.</summary>
public static class GateNotices
{
    public static async Task RunAsync(HrmsDbContext db, IPushService push, IChatNotifier live, IMediaStore media, DateTime nowUtc)
    {
        var s = await db.CompanySettings.FirstOrDefaultAsync();
        if (s == null || Countries.For(s.Country).Code != Countries.IndiaCode) return;
        SchoolClock.UseCountry(s.Country);   // background work: the company's own clock
        var local = DateTime.SpecifyKind(nowUtc, DateTimeKind.Utc) + SchoolClock.Offset;
        var today = local.Date;

        // Also when the gate is switched off by now
        var limit = today.AddDays(-Gate.PhotoDays);
        var old = await db.GateVisits.Where(v => v.PhotoPath != null && v.Date < limit).OrderBy(v => v.Id).Take(200).ToListAsync();
        if (old.Count > 0)
        {
            foreach (var v in old) { media.Delete(v.PhotoPath!); v.PhotoPath = null; }
            await db.SaveChangesAsync();
        }

        var now = TimeOnly.FromDateTime(local);
        if (!s.SchoolFeaturesEnabled || !s.GateEnabled || s.GateNoticeOn >= today || now < SchoolTimes.Parse(s.GateCloseAt, Gate.DefaultClose)) return;
        s.GateNoticeOn = today;
        await db.SaveChangesAsync();   // first, so a restart never tells them twice
        var inside = await db.GateVisits.AsNoTracking().Where(v => v.Date == today && v.Status == GateVisit.Inside).OrderBy(v => v.InAt).Select(v => new { v.BranchId, v.Name, v.HostName }).ToListAsync();
        foreach (var g in inside.GroupBy(v => v.BranchId))
        {
            var to = await Gate.GateLoginsAsync(db, g.Key);
            if (to.Count == 0) to = await Gate.AdminsAsync(db, g.Key);   // the office does the gate itself
            await SchoolAlerts.SendAsync(db, push, live, to, g.Count() == 1 ? "1 visitor is still inside" : $"{g.Count()} visitors are still inside",
                string.Join(", ", g.Take(5).Select(v => $"{v.Name} (to meet {v.HostName})")) + (g.Count() > 5 ? $" and {g.Count() - 5} more" : "") + ". Mark them as left when they go.",
                "school_gate", "/school/gate", "gate", new { });
        }
    }
}
