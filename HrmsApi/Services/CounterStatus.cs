using System.Globalization;
using HrmsApi.Data;
using HrmsApi.Models;
using Microsoft.EntityFrameworkCore;

namespace HrmsApi.Services;

/// <summary>What comes due next: "Tuition fee — Term 2 (2026-27)", its balance and its date.</summary>
public record CounterNext(string Label, decimal Balance, string DueDate);
/// <summary>The last receipt still valid (for "Print receipt").</summary>
public record CounterReceipt(int Id, string ReceiptNo, string? FamilyReceiptNo, string PaidOn);
/// <summary>A paid invoice of the year (fees paid together show as one).</summary>
public record CounterInvoice(int Id, string InvoiceNo, string Label, decimal Total);

/// <summary>
/// What the India fee counter shows for a child before any money is taken, so nobody collects the same fees twice:
/// the payment boxes open by themselves only when something is due now. Web and mobile both follow it.
/// </summary>
public record CounterStatus(string State, string? Year, decimal Billed, decimal Paid, CounterReceipt? LastReceipt, CounterNext? Next,
    IReadOnlyList<CounterInvoice> Invoices)
{
    /// <summary>Due = collect; Paid = everything collected; NotDueYet = only later terms left; ChequeWaiting = cheques with the bank
    /// cover what is due now; NoFees = the child has no fees at all.</summary>
    public const string Due = "Due", AllPaid = "Paid", NotDueYet = "NotDueYet", ChequeWaiting = "ChequeWaiting", NoFees = "NoFees";

    public static async Task<CounterStatus> OfAsync(HrmsDbContext db, int studentId, DateTime today)
    {
        var invoices = await db.FeeInvoices.AsNoTracking().Include(i => i.Lines).Include(i => i.Payments)
            .Where(i => i.StudentId == studentId && i.Status != FeeInvoice.Void)
            .OrderBy(i => i.Year).ThenBy(i => i.Month).ThenBy(i => i.Id).ToListAsync();
        // The latest academic year the child has fees for
        var plan = await db.StudentFeePlans.AsNoTracking().Where(p => p.StudentId == studentId)
            .OrderByDescending(p => p.AcademicYear.StartDate).Select(p => new { p.Id, p.AcademicYear.Name, p.AcademicYear.StartDate }).FirstOrDefaultAsync();
        var from = plan == null ? 0 : plan.StartDate.Year * 12 + plan.StartDate.Month;
        var ofYear = plan == null ? invoices
            : invoices.Where(i => i.StudentFeePlanId == plan.Id || i.StudentFeePlanId == null && i.Year * 12 + i.Month >= from).ToList();

        var last = await db.FeeReceipts.AsNoTracking().Where(r => r.StudentId == studentId && r.Status != FeeReceipt.Cancelled)
            .OrderByDescending(r => r.PaidOn).ThenByDescending(r => r.Id).Select(r => new { r.Id, r.ReceiptNo, r.FamilyReceiptNo, r.PaidOn }).FirstOrDefaultAsync();
        var receipt = last == null ? null : new CounterReceipt(last.Id, last.ReceiptNo, last.FamilyReceiptNo, last.PaidOn.ToString("yyyy-MM-dd"));

        var open = invoices.Where(i => i.Total > i.AmountPaid).ToList();
        var thisMonth = today.Year * 12 + today.Month;
        // The same rule as the amount the counter starts with
        var now = open.Where(i => i.Year * 12 + i.Month <= thisMonth || i.DueDate <= today).ToList();

        var state = invoices.Count == 0 ? NoFees : open.Count == 0 ? AllPaid : Due;
        if (state == Due && await CoveredAsync(db, studentId, now.Count > 0 ? now : open)) state = ChequeWaiting;
        else if (state == Due && now.Count == 0) state = NotDueYet;

        CounterNext? next = null;
        if (state == NotDueYet)
        {
            var date = open.Min(i => i.DueDate);
            var first = open.Where(i => i.DueDate == date).ToList();
            next = new CounterNext(string.Join(", ", first.Select(Label)), first.Sum(i => i.Total - i.AmountPaid), date.ToString("yyyy-MM-dd"));
        }

        var paid = state == AllPaid ? await CombinedInvoices.CollapseAsync(db, ofYear, onlyComplete: false) : new List<FeeInvoice>();
        return new CounterStatus(state, plan?.Name, ofYear.Sum(i => i.Total), ofYear.Sum(i => i.AmountPaid), receipt, next,
            paid.Select(i => new CounterInvoice(i.Id, i.InvoiceNo, Label(i), i.Total)).ToList());
    }

    /// <summary>
    /// The cheques waiting for the bank pay all of these fees once they clear. Each cheque is spent as it will be:
    /// on the fees it was given for, earliest first — so a family cheque counts only its share for this child.
    /// </summary>
    private static async Task<bool> CoveredAsync(HrmsDbContext db, int studentId, List<FeeInvoice> fees)
    {
        var mine = "," + studentId + ",";
        var cheques = await db.FeeCheques.AsNoTracking().Where(c => c.Status == FeeCheque.Pending && c.StudentIds.Contains(mine)).OrderBy(c => c.Id).ToListAsync();
        if (cheques.Count == 0) return false;
        var ids = cheques.SelectMany(c => FeeCheque.Split(c.InvoiceIds)).Distinct().ToList();
        var left = (await db.FeeInvoices.AsNoTracking().Where(i => ids.Contains(i.Id) && i.Status != FeeInvoice.Void)
                .OrderBy(i => i.Year).ThenBy(i => i.Month).ThenBy(i => i.Id).Select(i => new { i.Id, i.Total, i.AmountPaid }).ToListAsync())
            .Select(i => (i.Id, balance: i.Total - i.AmountPaid)).ToList();
        foreach (var c in cheques)
        {
            var money = c.Amount;
            // Given together with the child's advance, which is used first when the receipt is made
            if (c.UseAdvance && FeeCheque.Split(c.StudentIds).Count == 1) money += Math.Max(0, await FeeCollectionService.CreditBalanceAsync(db, studentId));
            var its = FeeCheque.Split(c.InvoiceIds);
            for (var i = 0; i < left.Count && money > 0; i++)
            {
                if (!its.Contains(left[i].Id)) continue;
                var take = Math.Min(money, left[i].balance);
                left[i] = (left[i].Id, left[i].balance - take);
                money -= take;
            }
        }
        var clear = left.Where(i => i.balance <= 0).Select(i => i.Id).ToHashSet();
        return fees.All(f => clear.Contains(f.Id));
    }

    private static string Label(FeeInvoice i) => i.Title ?? new DateTime(i.Year, i.Month, 1).ToString("MMM yyyy", CultureInfo.InvariantCulture);
}
