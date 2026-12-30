using System.Globalization;
using HrmsApi.Data;
using HrmsApi.Models;
using Microsoft.EntityFrameworkCore;

namespace HrmsApi.Services;

/// <summary>What generating one month did.</summary>
public sealed record FeeMonthResult(int Year, int Month, int InvoicesCreated, int LinesAdded, decimal AmountAdded);

/// <summary>
/// Fees Master (India): turns fee heads into invoice lines. For a month, every active head that falls
/// due then is added to the invoice of each active child it applies to (their class's amount); the
/// child's invoice for the month is created when they have none. A head already on the child's
/// invoice for that month is skipped, so a month can be generated any number of times. Children
/// who joined later than the month (Student.JoinedOn) are skipped for it.
/// </summary>
public static class FeeHeadGenerator
{
    private static readonly CultureInfo En = CultureInfo.InvariantCulture;

    /// <summary>The months of the academic session containing <paramref name="today"/> (India: April–March).</summary>
    public static List<(int Year, int Month)> SessionMonths(DateTime today, int startMonth)
    {
        var startYear = today.Month >= startMonth ? today.Year : today.Year - 1;
        var first = new DateTime(startYear, startMonth, 1);
        return Enumerable.Range(0, 12).Select(i => first.AddMonths(i)).Select(d => (d.Year, d.Month)).ToList();
    }

    /// <summary>
    /// Adds the heads due in each month to the children's invoices. <paramref name="onlyHeadId"/>
    /// limits it to one head; <paramref name="automaticOnly"/> to heads marked "generate automatically".
    /// </summary>
    public static async Task<List<FeeMonthResult>> GenerateAsync(HrmsDbContext db, IEnumerable<(int Year, int Month)> months,
        DateTime today, string byName, int? onlyHeadId = null, bool automaticOnly = false)
    {
        var heads = await db.FeeHeads.Include(h => h.Classes)
            .Where(h => h.IsActive && (onlyHeadId == null || h.Id == onlyHeadId) && (!automaticOnly || h.AutoGenerate))
            .OrderBy(h => h.SortOrder).ThenBy(h => h.Id).ToListAsync();
        var results = new List<FeeMonthResult>();
        if (heads.Count == 0) return results;

        var settings = await db.CompanySettings.AsNoTracking().FirstOrDefaultAsync();
        var dueDay = settings?.FeeDueDay is int d and >= 1 and <= 28 ? d : 10;
        var children = await db.Students.AsNoTracking().Where(s => s.IsActive)
            .Select(s => new { s.Id, s.ClassId, s.JoinedOn, s.BranchId }).ToListAsync();
        var codes = await BranchNumbers.CodesAsync(db, children.Select(c => c.Id));

        foreach (var (year, month) in months.Distinct().OrderBy(m => m.Year).ThenBy(m => m.Month))
        {
            var due = heads.Where(h => h.IsDueIn(year, month)).ToList();
            if (due.Count == 0) { results.Add(new FeeMonthResult(year, month, 0, 0, 0)); continue; }

            var monthStart = new DateTime(year, month, 1);
            var monthName = monthStart.ToString("MMMM yyyy", En);
            var invoices = await db.FeeInvoices.Include(i => i.Lines).Include(i => i.Payments)
                // The month's fees are never added to the invoice of a lost library book or a store sale
                .Where(i => i.Year == year && i.Month == month && i.Status != FeeInvoice.Void && i.Category != FeeCategory.Library && i.Category != FeeCategory.Store)
                .ToListAsync();
            var byChild = invoices.GroupBy(i => i.StudentId).ToDictionary(g => g.Key, g => g.OrderBy(i => i.Id).First());

            // Numbers per branch ("HYD-INV-…"), counted across every branch
            var prefix = $"INV-{year}{month:00}-";
            var numbers = new BranchNumbers.Counter(db.FeeInvoices.IgnoreQueryFilters().Select(i => i.InvoiceNo));
            var dueDate = new DateTime(year, month, Math.Min(dueDay, DateTime.DaysInMonth(year, month)));
            if (dueDate < today && monthStart <= today && today < monthStart.AddMonths(1)) dueDate = today.AddDays(7);

            int created = 0, lines = 0;
            decimal amount = 0;
            foreach (var child in children)
            {
                // Not before the month the child joined
                if (child.JoinedOn is { } joined && new DateTime(joined.Year, joined.Month, 1) > monthStart) continue;

                // School groups: heads for every branch, or for the child's own branch
                var toAdd = due.Where(h => h.BranchId == null || h.BranchId == child.BranchId)
                    .Select(h => (head: h, amount: h.AmountFor(child.ClassId)))
                    .Where(x => x.amount is > 0).ToList();
                if (toAdd.Count == 0) continue;

                if (!byChild.TryGetValue(child.Id, out var inv))
                {
                    inv = new FeeInvoice
                    {
                        InvoiceNo = await numbers.TakeAsync(codes[child.Id] + prefix), StudentId = child.Id, Year = year, Month = month,
                        IssueDate = today, DueDate = dueDate, CreatedByName = byName
                    };
                    db.FeeInvoices.Add(inv);
                    byChild[child.Id] = inv;
                    created++;
                }

                var order = inv.Lines.Count == 0 ? 0 : inv.Lines.Max(l => l.SortOrder) + 1;
                var changed = false;
                foreach (var (head, value) in toAdd)
                {
                    if (inv.Lines.Any(l => l.FeeHeadId == head.Id)) continue;
                    inv.Lines.Add(new FeeInvoiceLine
                    {
                        Description = head.Frequency == FeeHead.Monthly ? $"{head.Name} — {monthName}" : head.Name,
                        Amount = value!.Value, FeeHeadId = head.Id, SortOrder = order++
                    });
                    lines++;
                    amount += value.Value;
                    changed = true;
                }
                if (changed) inv.Recalculate();
            }
            await db.SaveChangesAsync();
            results.Add(new FeeMonthResult(year, month, created, lines, amount));
        }
        return results;
    }

    /// <summary>
    /// Background step (every company, a few times an hour): once a day, add the automatic heads due
    /// this month. Does nothing for companies without fee heads (every Malaysian company today).
    /// </summary>
    public static async Task RunAutomaticAsync(HrmsDbContext db, DateTime nowUtc, ILogger? logger = null)
    {
        if (!await db.FeeHeads.AnyAsync(h => h.IsActive && h.AutoGenerate)) return;
        var s = await db.CompanySettings.FirstOrDefaultAsync();
        if (s == null || !s.SchoolFeaturesEnabled) return;

        var today = (DateTime.SpecifyKind(nowUtc, DateTimeKind.Utc) + Countries.For(s.Country).UtcOffset).Date;
        if (s.FeeHeadsAutoRunOn == today) return;

        var r = (await GenerateAsync(db, new[] { (today.Year, today.Month) }, today, "Automatic", automaticOnly: true)).Single();
        s.FeeHeadsAutoRunOn = today;   // after success: a failure is retried on the next round
        await db.SaveChangesAsync();
        if (r.LinesAdded > 0)
            logger?.LogInformation("Fees Master: {Lines} fee(s) added for {Month}/{Year} ({Invoices} new invoice(s))",
                r.LinesAdded, r.Month, r.Year, r.InvoicesCreated);
    }
}
