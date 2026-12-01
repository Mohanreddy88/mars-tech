using HrmsApi.Data;
using HrmsApi.Models;
using Microsoft.EntityFrameworkCore;

namespace HrmsApi.Services;

/// <summary>
/// School groups: document numbers and headers per branch.
///   • A child of a branch with a short code gets that branch's numbers — "HYD-INV-202606-0001",
///     "HYD-RCT-202606-0001", "HYD-FAM-…" — each branch counting on its own. Without branches (or
///     a code) the numbers are as before.
///   • "The next number" always looks at every branch (IgnoreQueryFilters): a branch-limited
///     request must never hand out a number another branch already used.
///   • Invoices and receipts show the child's branch (CompanySettings.ForBranch).
/// </summary>
public static class BranchNumbers
{
    /// <summary>"HYD-" for a branch with a code; "" otherwise.</summary>
    public static string Code(Branch? b) => string.IsNullOrWhiteSpace(b?.Code) ? "" : b!.Code!.Trim().ToUpperInvariant() + "-";

    /// <summary>The child's branch (whatever branch the request is limited to), or null.</summary>
    public static async Task<Branch?> OfStudentAsync(HrmsDbContext db, int studentId)
    {
        var id = await db.Students.IgnoreQueryFilters().Where(s => s.Id == studentId).Select(s => s.BranchId).FirstOrDefaultAsync();
        return id == null ? null : await db.Branches.AsNoTracking().FirstOrDefaultAsync(b => b.Id == id);
    }

    /// <summary>Number prefix per child ("HYD-" / ""), for many children at once.</summary>
    public static async Task<Dictionary<int, string>> CodesAsync(HrmsDbContext db, IEnumerable<int> studentIds)
    {
        var ids = studentIds.Distinct().ToList();
        var rows = await db.Students.IgnoreQueryFilters().Where(s => ids.Contains(s.Id))
            .Select(s => new { s.Id, Code = db.Branches.Where(b => b.Id == s.BranchId).Select(b => b.Code).FirstOrDefault() })
            .ToListAsync();
        return ids.ToDictionary(id => id, id =>
        {
            var code = rows.FirstOrDefault(r => r.Id == id)?.Code;
            return string.IsNullOrWhiteSpace(code) ? "" : code.Trim().ToUpperInvariant() + "-";
        });
    }

    /// <summary>
    /// The next number after the highest one starting with <paramref name="prefix"/>.
    /// <paramref name="numbers"/> must not be branch-filtered (use IgnoreQueryFilters).
    /// </summary>
    public static async Task<int> NextAsync(IQueryable<string> numbers, string prefix)
    {
        var last = await numbers.Where(n => n.StartsWith(prefix)).OrderByDescending(n => n).FirstOrDefaultAsync();
        return last != null && int.TryParse(last[prefix.Length..], out var n) ? n + 1 : 1;
    }

    /// <summary>
    /// Hands out numbers for a batch (several children, possibly several branches): one counter per
    /// prefix, started from what the database already has.
    /// </summary>
    public sealed class Counter(IQueryable<string> numbers)
    {
        private readonly Dictionary<string, int> _next = new();

        public async Task<string> TakeAsync(string prefix)
        {
            if (!_next.TryGetValue(prefix, out var n)) n = await NextAsync(numbers, prefix);
            _next[prefix] = n + 1;
            return prefix + n.ToString("0000");
        }
    }

    /// <summary>The company details as the child's branch prints them on invoices and receipts.</summary>
    public static async Task<CompanySettings> DocumentHeaderAsync(HrmsDbContext db, CompanySettings company, int studentId) =>
        company.ForBranch(await OfStudentAsync(db, studentId));
}
