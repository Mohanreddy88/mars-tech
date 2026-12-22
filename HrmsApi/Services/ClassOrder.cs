using System.Text.RegularExpressions;
using HrmsApi.Data;
using Microsoft.EntityFrameworkCore;

namespace HrmsApi.Services;

/// <summary>
/// Classes are listed by name (no hand-typed order): <see cref="Models.SchoolClass.SortOrder"/> is
/// kept as the class's place in name order, so every list that sorts by it follows the names.
/// Numbers count as numbers ("2nd-A" before "10th-A"), letters A–Z, case ignored.
/// </summary>
public static partial class ClassOrder
{
    [GeneratedRegex(@"\d+|\D+")]
    private static partial Regex Chunks();

    /// <summary>Compares class names: digit runs by value, the rest alphabetically.</summary>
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
            else c = string.Compare(p.Trim(), q.Trim(), StringComparison.OrdinalIgnoreCase);
            if (c != 0) return c;
        }
        return x.Count.CompareTo(y.Count);
    });

    /// <summary>Numbers every class (all branches) 1, 2, 3 … in name order; saves only when something moved.</summary>
    public static async Task RenumberAsync(HrmsDbContext db)
    {
        var classes = await db.SchoolClasses.IgnoreQueryFilters().ToListAsync();
        var order = 0;
        var changed = false;
        foreach (var c in classes.OrderBy(c => c.Name, ByName).ThenBy(c => c.Id))
        {
            order++;
            if (c.SortOrder == order) continue;
            c.SortOrder = order;
            changed = true;
        }
        if (changed) await db.SaveChangesAsync();
    }
}
