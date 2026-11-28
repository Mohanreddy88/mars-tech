using HrmsApi.Data;
using HrmsApi.Models;
using Microsoft.EntityFrameworkCore;

namespace HrmsApi.Services;

/// <summary>Money handed over at the counter in one way, e.g. UPI ₹5,400 with its reference.</summary>
public sealed record CollectedMoney(string Method, decimal Amount, string? Reference);

/// <summary>
/// Fee Collection (India): records one visit to the counter. The months ticked are paid oldest
/// first — with the child's advance credit first (when used), then each way of paying in the order
/// given (cash, then UPI …), so one month may be paid partly in cash and partly by UPI. Paying less
/// leaves the last month part-paid; paying more keeps the extra as advance credit. Nothing is saved
/// when the request is invalid.
/// </summary>
public static class FeeCollectionService
{
    public const string AdvanceMethod = "Advance";

    /// <summary>Ways of paying at an Indian school counter.</summary>
    public static readonly string[] IndiaMethods = { "Cash", "UPI", "Card", "Cheque", "Bank transfer", "Online" };

    public static async Task<decimal> CreditBalanceAsync(HrmsDbContext db, int studentId) =>
        await db.StudentCredits.Where(c => c.StudentId == studentId).SumAsync(c => (decimal?)c.Amount) ?? 0;

    public static async Task<(FeeReceipt? receipt, string? error)> CollectAsync(HrmsDbContext db, int studentId,
        IReadOnlyCollection<int> invoiceIds, IReadOnlyList<CollectedMoney> money, bool useAdvance, DateTime paidOn,
        string byName, string? note, CountryProfile country)
    {
        var student = await db.Students.FirstOrDefaultAsync(s => s.Id == studentId);
        if (student == null) return (null, "Student not found.");

        var given = money.Where(m => m.Amount != 0).Select(m => m with { Amount = Math.Round(m.Amount, 2) }).ToList();
        if (given.Any(m => m.Amount < 0)) return (null, "Amounts can't be negative.");
        if (given.Any(m => !IndiaMethods.Contains(m.Method))) return (null, "Choose how each amount was paid.");
        if (given.Any(m => m.Method != "Cash" && m.Reference?.Length > 100)) return (null, "A reference can be at most 100 characters.");

        var invoices = await db.FeeInvoices.Include(i => i.Lines).Include(i => i.Payments)
            .Where(i => invoiceIds.Contains(i.Id)).ToListAsync();
        if (invoices.Count != invoiceIds.Distinct().Count() || invoices.Any(i => i.StudentId != studentId))
            return (null, "One of the months is not this student's. Reload the page.");
        if (invoices.Any(i => i.Status == FeeInvoice.Void)) return (null, "One of the months was cancelled. Reload the page.");
        invoices = invoices.Where(i => i.Balance > 0).OrderBy(i => i.Year).ThenBy(i => i.Month).ThenBy(i => i.Id).ToList();

        var received = given.Sum(m => m.Amount);
        var credit = useAdvance ? Math.Max(0, await CreditBalanceAsync(db, studentId)) : 0;
        var due = invoices.Sum(i => i.Balance);
        if (received <= 0 && (credit <= 0 || due <= 0)) return (null, "Enter the amount received.");

        // Pools of money in the order they are used: advance credit first, then cash / UPI / … as given
        var pools = new List<(string method, string? reference, decimal left)>();
        if (credit > 0 && due > 0) pools.Add((AdvanceMethod, null, Math.Min(credit, due)));
        pools.AddRange(given.Select(m => (m.Method, m.Method == "Cash" || string.IsNullOrWhiteSpace(m.Reference) ? null : m.Reference!.Trim(), m.Amount)));

        var prefix = $"RCT-{paidOn:yyyyMM}-";
        var last = await db.FeeReceipts.Where(r => r.ReceiptNo.StartsWith(prefix))
            .OrderByDescending(r => r.ReceiptNo).Select(r => r.ReceiptNo).FirstOrDefaultAsync();
        var receiptNo = prefix + ((last != null && int.TryParse(last[prefix.Length..], out var n) ? n + 1 : 1)).ToString("0000");

        var receipt = new FeeReceipt
        {
            ReceiptNo = receiptNo, StudentId = studentId, PaidOn = paidOn.Date, AmountReceived = received,
            Methods = string.Join("; ", given.Select(m => $"{m.Method} {country.Money(m.Amount)}" +
                                                         (m.Method != "Cash" && !string.IsNullOrWhiteSpace(m.Reference) ? $" (ref {m.Reference!.Trim()})" : ""))),
            Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim(), RecordedByName = byName
        };
        if (receipt.Methods.Length == 0) receipt.Methods = "Advance credit";
        if (receipt.Methods.Length > 300) receipt.Methods = receipt.Methods[..300];

        var part = 1;
        var p = 0;
        foreach (var inv in invoices)
        {
            var need = inv.Balance;
            while (need > 0 && p < pools.Count)
            {
                var (method, reference, left) = pools[p];
                var take = Math.Min(need, left);
                if (take > 0)
                {
                    var payment = new FeePayment
                    {
                        ReceiptNo = $"{receiptNo}-{part++}", Amount = take, PaidOn = paidOn.Date, Method = method,
                        Reference = reference, RecordedByName = byName
                    };
                    inv.Payments.Add(payment);
                    receipt.Payments.Add(payment);
                    need -= take;
                    if (method == AdvanceMethod) receipt.AdvanceUsed += take;
                }
                left -= take;
                pools[p] = (method, reference, left);
                if (left <= 0) p++;
            }
            inv.Recalculate();
        }
        // Whatever cash / UPI is left over is kept as advance (unused advance simply stays in credit)
        receipt.AdvanceAdded = pools.Where(x => x.method != AdvanceMethod).Sum(x => x.left);

        db.FeeReceipts.Add(receipt);
        await db.SaveChangesAsync();

        if (receipt.AdvanceUsed > 0)
            db.StudentCredits.Add(new StudentCredit { StudentId = studentId, Amount = -receipt.AdvanceUsed, FeeReceiptId = receipt.Id,
                Description = $"Used on receipt {receipt.ReceiptNo}", CreatedByName = byName });
        if (receipt.AdvanceAdded > 0)
            db.StudentCredits.Add(new StudentCredit { StudentId = studentId, Amount = receipt.AdvanceAdded, FeeReceiptId = receipt.Id,
                Description = $"Paid in advance on receipt {receipt.ReceiptNo}", CreatedByName = byName });
        if (receipt.AdvanceUsed > 0 || receipt.AdvanceAdded > 0) await db.SaveChangesAsync();
        return (receipt, null);
    }

    /// <summary>
    /// Cancels a receipt (a mistake at the counter): its payments are removed from the months they
    /// paid, and the advance it used is given back / the advance it added is taken back. The receipt
    /// stays, marked cancelled, for the record.
    /// </summary>
    public static async Task<string?> CancelAsync(HrmsDbContext db, int receiptId, string reason, string byName)
    {
        var receipt = await db.FeeReceipts.Include(r => r.Payments).FirstOrDefaultAsync(r => r.Id == receiptId);
        if (receipt == null) return "Receipt not found.";
        if (receipt.Status == FeeReceipt.Cancelled) return "This receipt is already cancelled.";
        if (receipt.AdvanceAdded > 0)
        {
            var balance = await CreditBalanceAsync(db, receipt.StudentId);
            if (balance < receipt.AdvanceAdded)
                return "The advance from this receipt was already used on a later receipt. Cancel that one first.";
        }

        var invoiceIds = receipt.Payments.Select(x => x.InvoiceId).Distinct().ToList();
        var invoices = await db.FeeInvoices.Include(i => i.Lines).Include(i => i.Payments)
            .Where(i => invoiceIds.Contains(i.Id)).ToListAsync();
        foreach (var payment in receipt.Payments.ToList())
        {
            var inv = invoices.First(i => i.Id == payment.InvoiceId);
            inv.Payments.Remove(payment);
            db.FeePayments.Remove(payment);
        }
        foreach (var inv in invoices) inv.Recalculate();

        if (receipt.AdvanceUsed > 0)
            db.StudentCredits.Add(new StudentCredit { StudentId = receipt.StudentId, Amount = receipt.AdvanceUsed, FeeReceiptId = receipt.Id,
                Description = $"Given back: receipt {receipt.ReceiptNo} cancelled", CreatedByName = byName });
        if (receipt.AdvanceAdded > 0)
            db.StudentCredits.Add(new StudentCredit { StudentId = receipt.StudentId, Amount = -receipt.AdvanceAdded, FeeReceiptId = receipt.Id,
                Description = $"Taken back: receipt {receipt.ReceiptNo} cancelled", CreatedByName = byName });

        receipt.Status = FeeReceipt.Cancelled;
        receipt.CancelReason = reason.Trim();
        receipt.CancelledAt = DateTime.UtcNow;
        receipt.CancelledByName = byName;
        await db.SaveChangesAsync();
        return null;
    }
}
