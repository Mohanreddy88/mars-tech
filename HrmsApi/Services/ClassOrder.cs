using System.Text.RegularExpressions;
using HrmsApi.Data;
using HrmsApi.Models;
using Microsoft.EntityFrameworkCore;

namespace HrmsApi.Services;

/// <summary>
/// The order classes are listed in everywhere (<see cref="SchoolClass.SortOrder"/>, 1, 2, 3 …).
/// Automatic (default): Indian schools by standard — Play, Nursery, LKG … 12th — and then by name, so a new
/// "Nursery-B" comes right after "Nursery-A"; other schools by name. Once the school arranges its classes by
/// hand (<see cref="CompanySettings.ClassOrderManual"/>) that order is kept, and only a new class is
/// placed: after the classes of the same standard.
/// </summary>
public static partial class ClassOrder
{
    [GeneratedRegex(@"\d+|\D+")]
    private static partial Regex Chunks();

    /// <summary>Compares class names: digit runs by value ("2nd-A" before "10th-A"), the rest alphabetically.</summary>
    public static readonly Comparer<string> ByName = Comparer<string>.Create((a, b) =>
    {
        var x = Chunks().Matches(a ?? "");
        var y = Chunks().Matches(b ?? "");
        for (var i = 0; i < Math.Min(x.Count, y.Count); i++)
        {
            var p = x[i].Value; var q = y[i].Value;
            int c;
            if (char.IsDigit(p[0]) && char.IsDigit(q[0]))
            {
                var pt = p.TrimStart('0'); var qt = q.TrimStart('0');
                c = pt.Length != qt.Length ? pt.Length.CompareTo(qt.Length) : string.CompareOrdinal(pt, qt);
            }
            else c = string.Compare(p.Replace('-', ' ').Trim(), q.Replace('-', ' ').Trim(), StringComparison.OrdinalIgnoreCase);   // "Nursery B" = "Nursery-B"
            if (c != 0) return c;
        }
        return x.Count.CompareTo(y.Count);
    });

    /// <summary>
    /// Place in the school: Play 0, Nursery 1 … 12th; a class without a known standard comes after them.
    /// "Nursery B" (a space instead of a dash) counts as Nursery too.
    /// </summary>
    public static int Rank(SchoolClass c) =>
        StandardName(c) is { } standard ? Array.IndexOf(StandardClasses.India, standard) : int.MaxValue;

    /// <summary>The standard a class (section) belongs to: "Nursery-A", "Nursery B" → "Nursery"; null when it has none.</summary>
    public static string? StandardName(SchoolClass c) => IndiaSchool.KnownStandard(c)
        ?? (c.Standard == null ? StandardClasses.India.FirstOrDefault(s =>
            c.Name.Trim().Split(' ', '-')[0].Equals(s, StringComparison.OrdinalIgnoreCase)) : null);

    /// <summary>Gives every class (all branches) its number; saves only when something moved.</summary>
    public static async Task RenumberAsync(HrmsDbContext db)
    {
        var settings = await db.CompanySettings.AsNoTracking()
            .Select(s => new { s.ClassOrderManual, s.Country }).FirstOrDefaultAsync();
        var india = settings?.Country == Countries.IndiaCode;
        var classes = await db.SchoolClasses.IgnoreQueryFilters().ToListAsync();
        int RankOf(SchoolClass c) => india ? Rank(c) : int.MaxValue;
        var automatic = classes.OrderBy(RankOf).ThenBy(c => c.Name, ByName).ThenBy(c => c.Id).ToList();
        if (settings?.ClassOrderManual != true) { await NumberAsync(db, automatic); return; }

        // Arranged by hand: kept as it is; new classes (no number yet) go in beside their standard
        var order = classes.Where(c => c.SortOrder > 0).OrderBy(c => c.SortOrder).ThenBy(c => c.Id).ToList();
        foreach (var c in automatic.Where(c => c.SortOrder <= 0))
        {
            var rank = RankOf(c);
            var at = order.Count;
            if (rank != int.MaxValue)
            {
                var same = order.FindLastIndex(o => RankOf(o) == rank && ByName.Compare(o.Name, c.Name) <= 0);
                var before = order.FindIndex(o => RankOf(o) == rank);
                var lower = order.FindLastIndex(o => RankOf(o) < rank);
                at = same >= 0 ? same + 1 : before >= 0 ? before : lower + 1;
            }
            order.Insert(at, c);
        }
        await NumberAsync(db, order);
    }

    /// <summary>
    /// The school's own order: <paramref name="ids"/> are the classes the admin sees (one branch, or all).
    /// They swap places among themselves; other branches' classes stay where they are. False when the list
    /// isn't exactly those classes.
    /// </summary>
    public static async Task<bool> ArrangeAsync(HrmsDbContext db, IReadOnlyList<int> ids)
    {
        await RenumberAsync(db);
        var visible = await db.SchoolClasses.OrderBy(c => c.SortOrder).ToListAsync();
        if (ids.Count != visible.Count || !ids.ToHashSet().SetEquals(visible.Select(c => c.Id))) return false;

        var places = visible.Select(c => c.SortOrder).ToList();
        var byId = visible.ToDictionary(c => c.Id);
        for (var i = 0; i < ids.Count; i++) byId[ids[i]].SortOrder = places[i];
        await SetManualAsync(db, true);
        await db.SaveChangesAsync();
        return true;
    }

    /// <summary>Puts one class right after another (0 = first).</summary>
    public static async Task PlaceAsync(HrmsDbContext db, int classId, int afterId)
    {
        var ids = await db.SchoolClasses.OrderBy(c => c.SortOrder).Select(c => c.Id).ToListAsync();
        if (afterId == classId || (afterId != 0 && !ids.Contains(afterId)) || !ids.Remove(classId)) return;
        ids.Insert(afterId == 0 ? 0 : ids.IndexOf(afterId) + 1, classId);
        await ArrangeAsync(db, ids);
    }

    /// <summary>Back to the automatic order.</summary>
    public static async Task ResetAsync(HrmsDbContext db)
    {
        await SetManualAsync(db, false);
        await db.SaveChangesAsync();
        await RenumberAsync(db);
    }

    private static async Task SetManualAsync(HrmsDbContext db, bool manual)
    {
        var settings = await db.CompanySettings.FirstOrDefaultAsync(s => s.Id == CompanySettings.SingletonId);
        if (settings != null) settings.ClassOrderManual = manual;
    }

    private static async Task NumberAsync(HrmsDbContext db, List<SchoolClass> order)
    {
        var changed = false;
        for (var i = 0; i < order.Count; i++)
        {
            if (order[i].SortOrder == i + 1) continue;
            order[i].SortOrder = i + 1;
            changed = true;
        }
        if (changed) await db.SaveChangesAsync();
    }
}
