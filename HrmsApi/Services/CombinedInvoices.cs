using HrmsApi.Data;
using HrmsApi.Models;
using Microsoft.EntityFrameworkCore;

namespace HrmsApi.Services;

/// <summary>
/// Paid in one go (India term-wise fees): when one receipt clears everything a child still owed for the year,
/// the invoices it paid are shown, printed and sent as ONE invoice, under the number of the first of them.
/// Nothing is merged in the database — it is worked out from the payments — so cancelling the receipt, or a
/// later change of the child's fees, brings the separate term invoices back by itself.
/// </summary>
public static class CombinedInvoices
{
    /// <summary>
    /// The combined invoices of these fee plans: the invoices each stands for (first = the number it is
    /// shown under) and the one invoice (not tracked, never save it).
    /// </summary>
    public static async Task<List<(List<int> Ids, FeeInvoice Invoice)>> ForPlansAsync(HrmsDbContext db, IEnumerable<int?> planIds)
    {
        var plans = planIds.Where(p => p != null).Select(p => p!.Value).Distinct().ToList();
        var result = new List<(List<int>, FeeInvoice)>();
        if (plans.Count == 0) return result;

        // Only plans with nothing left to pay
        var open = await db.FeeInvoices.Where(i => i.StudentFeePlanId != null && plans.Contains(i.StudentFeePlanId.Value)
                && i.Status != FeeInvoice.Void && i.Total > i.AmountPaid)
            .Select(i => i.StudentFeePlanId!.Value).Distinct().ToListAsync();
        plans = plans.Except(open).ToList();
        if (plans.Count == 0) return result;

        var years = await db.StudentFeePlans.AsNoTracking().Where(p => plans.Contains(p.Id))
            .Select(p => new { p.Id, p.AcademicYear.Name }).ToDictionaryAsync(p => p.Id, p => p.Name);
        var invoices = await db.FeeInvoices.AsNoTracking()
            .Include(i => i.Lines).Include(i => i.Payments).Include(i => i.Student).ThenInclude(s => s.Class)
            .Where(i => i.StudentFeePlanId != null && plans.Contains(i.StudentFeePlanId.Value) && i.Status != FeeInvoice.Void)
            .ToListAsync();

        foreach (var plan in invoices.GroupBy(i => i.StudentFeePlanId!.Value))
        {
            // The receipt that cleared the year: the last one
            var last = plan.SelectMany(i => i.Payments).OrderByDescending(p => p.Id).FirstOrDefault()?.FeeReceiptId;
            if (last == null) continue;
            var members = plan.Where(i => i.Payments.Count > 0 && i.Payments.All(p => p.FeeReceiptId == last))
                .OrderBy(i => i.Year).ThenBy(i => i.Month).ThenBy(i => i.Id).ToList();
            if (members.Count < 2) continue;
            result.Add((members.Select(i => i.Id).ToList(), Merge(members, years.GetValueOrDefault(plan.Key))));
        }
        return result;
    }

    /// <summary>The combined invoice this one is part of, or null.</summary>
    public static async Task<(List<int> Ids, FeeInvoice Invoice)?> OfAsync(HrmsDbContext db, int invoiceId)
    {
        var plan = await db.FeeInvoices.Where(i => i.Id == invoiceId).Select(i => i.StudentFeePlanId).FirstOrDefaultAsync();
        foreach (var c in await ForPlansAsync(db, new[] { plan }))
            if (c.Ids.Contains(invoiceId)) return c;
        return null;
    }

    /// <summary>
    /// The list with each combined invoice in place of the invoices it stands for. A list of one month holds
    /// only some of them: the first one stands for all, the others are left out. With
    /// <paramref name="onlyComplete"/> it is done only where the list has all of them (a parent who was
    /// sent only some of the terms keeps seeing those).
    /// </summary>
    public static async Task<List<FeeInvoice>> CollapseAsync(HrmsDbContext db, List<FeeInvoice> invoices, bool onlyComplete)
    {
        var have = invoices.Select(i => i.Id).ToHashSet();
        var combined = (await ForPlansAsync(db, invoices.Where(i => i.Status == FeeInvoice.Paid).Select(i => i.StudentFeePlanId)))
            .Where(c => !onlyComplete || c.Ids.All(have.Contains)).ToList();
        if (combined.Count == 0) return invoices;
        var first = combined.ToDictionary(c => c.Ids[0], c => c.Invoice);
        var hidden = combined.SelectMany(c => c.Ids.Skip(1)).ToHashSet();
        return invoices.Where(i => !hidden.Contains(i.Id)).Select(i => first.GetValueOrDefault(i.Id) ?? i).ToList();
    }

    private static FeeInvoice Merge(List<FeeInvoice> members, string? year)
    {
        var first = members[0];
        var one = new FeeInvoice
        {
            Id = first.Id, InvoiceNo = first.InvoiceNo, StudentId = first.StudentId, Student = first.Student,
            StudentFeePlanId = first.StudentFeePlanId, Year = first.Year, Month = first.Month,
            IssueDate = members.Min(i => i.IssueDate), DueDate = first.DueDate,
            Title = $"School fees{(year != null ? $" {year}" : "")} (paid together)",
            Category = members.Select(i => i.Category).Distinct().Count() == 1 ? first.Category : null,
            // Sent only once the parents were told about every part
            SentAt = members.All(i => i.SentAt != null) ? members.Max(i => i.SentAt) : null,
            LastSentAt = members.Max(i => i.LastSentAt), SendCount = members.Max(i => i.SendCount),
            Notes = members.Select(i => i.Notes).Where(n => !string.IsNullOrWhiteSpace(n)).Distinct().ToList() is { Count: > 0 } notes
                ? string.Join(" ", notes) : null,
            CreatedByName = first.CreatedByName, CreatedAt = first.CreatedAt
        };
        var order = 0;
        foreach (var l in members.SelectMany(i => i.Lines.OrderBy(l => l.SortOrder)))
            one.Lines.Add(new FeeInvoiceLine { Id = l.Id, Description = l.Description, Amount = l.Amount, SortOrder = order++ });
        // One line per way of paying, with the receipt's own number ("RCT-202611-0001", not "…-1", "…-2")
        foreach (var g in members.SelectMany(i => i.Payments).OrderBy(p => p.Id).GroupBy(p => (p.Method, p.Reference)))
        {
            var p = g.First();
            var dash = p.ReceiptNo.LastIndexOf('-');
            one.Payments.Add(new FeePayment
            {
                Id = p.Id, InvoiceId = first.Id, ReceiptNo = dash > 0 ? p.ReceiptNo[..dash] : p.ReceiptNo, Amount = g.Sum(x => x.Amount),
                PaidOn = p.PaidOn, Method = p.Method, Reference = p.Reference, RecordedByName = p.RecordedByName, FeeReceiptId = p.FeeReceiptId
            });
        }
        one.Recalculate();
        return one;
    }
}
