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

    /// <summary>India: a cheque needs its 6-digit number.</summary>
    private static string? ChequeProblem(IEnumerable<CollectedMoney> money, CountryProfile country) =>
        country.Code == Countries.IndiaCode && money.Any(m => m.Method == "Cheque" && !IndiaSchool.IsValidChequeNo(m.Reference))
            ? IndiaSchool.ChequeNoError : null;

    public static async Task<decimal> CreditBalanceAsync(HrmsDbContext db, int studentId) =>
        await db.StudentCredits.Where(c => c.StudentId == studentId).SumAsync(c => (decimal?)c.Amount) ?? 0;

    public static async Task<(FeeReceipt? receipt, string? error)> CollectAsync(HrmsDbContext db, int studentId,
        IReadOnlyCollection<int> invoiceIds, IReadOnlyList<CollectedMoney> money, bool useAdvance, DateTime paidOn,
        string byName, string? note, CountryProfile country, FeeCheque? cheque = null)
    {
        var student = await db.Students.FirstOrDefaultAsync(s => s.Id == studentId);
        if (student == null) return (null, "Student not found.");

        var given = money.Where(m => m.Amount != 0).Select(m => m with { Amount = Math.Round(m.Amount, 2) }).ToList();
        if (given.Any(m => m.Amount < 0)) return (null, "Amounts can't be negative.");
        if (given.Any(m => !IndiaMethods.Contains(m.Method))) return (null, "Choose how each amount was paid.");
        if (given.Any(m => m.Method != "Cash" && m.Reference?.Length > 100)) return (null, "A reference can be at most 100 characters.");
        if (ChequeProblem(given, country) is { } badCheque) return (null, badCheque);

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

        // Receipt numbers per branch ("HYD-RCT-…"), counted across every branch
        var prefix = BranchNumbers.Code(await BranchNumbers.OfStudentAsync(db, studentId)) + $"RCT-{paidOn:yyyyMM}-";
        var receiptNo = await new BranchNumbers.Counter(db.FeeReceipts.IgnoreQueryFilters().Select(r => r.ReceiptNo)).TakeAsync(prefix);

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
        if (receipt.AdvanceAdded > 0) receipt.AdvanceMethods = DayBook.SaveParts(pools.Where(x => x.method != AdvanceMethod).Select(x => (x.method, x.left)));

        if (cheque != null) { cheque.FeeReceipt = receipt; cheque.ReceiptNo = receipt.ReceiptNo; }   // a cleared cheque: saved with its receipt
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
    /// Family payment: one visit to the counter paying brothers' and sisters' fees together (children
    /// who share a parent with the first child). The months ticked — of all the children — are paid
    /// oldest first (in the same month, in the order the children are given): each child's own advance
    /// credit first (when used), then the money handed over, in the order given. Each child gets their
    /// own receipt (so every child's ledger stays right), all sharing one family receipt number; money
    /// left over is kept as advance for <paramref name="advanceStudentId"/>. Nothing is saved when the
    /// request is invalid.
    /// </summary>
    public static async Task<(List<FeeReceipt> receipts, string? familyNo, string? error)> CollectFamilyAsync(HrmsDbContext db,
        IReadOnlyList<int> studentIds, IReadOnlyCollection<int> invoiceIds, IReadOnlyList<CollectedMoney> money, bool useAdvance,
        int? advanceStudentId, DateTime paidOn, string byName, string? note, CountryProfile country, FeeCheque? cheque = null)
    {
        var ids = studentIds.Distinct().ToList();
        if (ids.Count < 2) return (new(), null, "Choose at least two children for a family payment.");
        var keeper = advanceStudentId != null && ids.Contains(advanceStudentId.Value) ? advanceStudentId.Value : ids[0];

        if (await db.Students.CountAsync(s => ids.Contains(s.Id)) != ids.Count) return (new(), null, "One of the children was not found. Reload the page.");
        // (checked when a cheque was taken; its money must still be recorded if the family changed since)
        if (cheque == null && await FamilyProblemAsync(db, ids) is { } family) return (new(), null, family);

        var given = money.Where(m => m.Amount != 0).Select(m => m with { Amount = Math.Round(m.Amount, 2) }).ToList();
        if (given.Any(m => m.Amount < 0)) return (new(), null, "Amounts can't be negative.");
        if (given.Any(m => !IndiaMethods.Contains(m.Method))) return (new(), null, "Choose how each amount was paid.");
        if (given.Any(m => m.Method != "Cash" && m.Reference?.Length > 100)) return (new(), null, "A reference can be at most 100 characters.");
        if (ChequeProblem(given, country) is { } badCheque) return (new(), null, badCheque);

        var invoices = await db.FeeInvoices.Include(i => i.Lines).Include(i => i.Payments)
            .Where(i => invoiceIds.Contains(i.Id)).ToListAsync();
        if (invoices.Count != invoiceIds.Distinct().Count() || invoices.Any(i => !ids.Contains(i.StudentId)))
            return (new(), null, "One of the months is not one of these children's. Reload the page.");
        if (invoices.Any(i => i.Status == FeeInvoice.Void)) return (new(), null, "One of the months was cancelled. Reload the page.");
        invoices = invoices.Where(i => i.Balance > 0)
            .OrderBy(i => i.Year).ThenBy(i => i.Month).ThenBy(i => ids.IndexOf(i.StudentId)).ThenBy(i => i.Id).ToList();

        var received = given.Sum(m => m.Amount);
        var credit = new Dictionary<int, decimal>();
        foreach (var id in ids) credit[id] = useAdvance ? Math.Max(0, await CreditBalanceAsync(db, id)) : 0;
        var creditUsable = invoices.GroupBy(i => i.StudentId).Sum(g => Math.Min(credit[g.Key], g.Sum(i => i.Balance)));
        if (received <= 0 && creditUsable <= 0) return (new(), null, "Enter the amount received.");

        var pools = given.Select(m => (method: m.Method, reference: m.Method == "Cash" || string.IsNullOrWhiteSpace(m.Reference) ? null : m.Reference!.Trim(), left: m.Amount)).ToList();
        // Per child: payments made, advance used, and how much of each way of paying went to them
        var payments = ids.ToDictionary(id => id, _ => new List<(FeeInvoice inv, FeePayment pay)>());
        var advanceUsed = ids.ToDictionary(id => id, _ => 0m);
        var share = ids.ToDictionary(id => id, _ => new decimal[pools.Count]);

        var p = 0;
        foreach (var inv in invoices)
        {
            var sid = inv.StudentId;
            var need = inv.Balance;
            var fromCredit = Math.Min(need, credit[sid]);
            if (fromCredit > 0)
            {
                payments[sid].Add((inv, new FeePayment { Amount = fromCredit, PaidOn = paidOn.Date, Method = AdvanceMethod, RecordedByName = byName }));
                credit[sid] -= fromCredit;
                advanceUsed[sid] += fromCredit;
                need -= fromCredit;
            }
            while (need > 0 && p < pools.Count)
            {
                var take = Math.Min(need, pools[p].left);
                if (take > 0)
                {
                    payments[sid].Add((inv, new FeePayment { Amount = take, PaidOn = paidOn.Date, Method = pools[p].method,
                        Reference = pools[p].reference, RecordedByName = byName }));
                    share[sid][p] += take;
                    need -= take;
                    pools[p] = (pools[p].method, pools[p].reference, pools[p].left - take);
                }
                if (pools[p].left <= 0) p++;
            }
        }
        // Money left over: kept as advance for the chosen child
        var leftover = pools.Sum(x => x.left);
        for (var i = 0; i < pools.Count; i++) share[keeper][i] += pools[i].left;

        // Receipt numbers: the next RCT- numbers this month, and the next FAM- number
        // School groups: each child's receipt carries their branch ("HYD-RCT-…"); the family number the
        // branch of the child who keeps any advance. Counted across every branch.
        var prefix = $"RCT-{paidOn:yyyyMM}-";
        var codes = await BranchNumbers.CodesAsync(db, ids);
        var numbers = new BranchNumbers.Counter(db.FeeReceipts.IgnoreQueryFilters().Select(r => r.ReceiptNo));
        var familyNo = await new BranchNumbers.Counter(db.FeeReceipts.IgnoreQueryFilters()
                .Where(r => r.FamilyReceiptNo != null).Select(r => r.FamilyReceiptNo!))
            .TakeAsync(codes[keeper] + $"FAM-{paidOn:yyyyMM}-");

        var receipts = new List<FeeReceipt>();
        foreach (var sid in ids)
        {
            var added = sid == keeper ? leftover : 0;
            if (payments[sid].Count == 0 && added <= 0) continue;
            var receiptNo = await numbers.TakeAsync(codes[sid] + prefix);
            var methods = string.Join("; ", pools.Select((pool, i) => (pool, amount: share[sid][i])).Where(x => x.amount > 0)
                .Select(x => $"{x.pool.method} {country.Money(x.amount)}" + (x.pool.reference != null ? $" (ref {x.pool.reference})" : "")));
            var receipt = new FeeReceipt
            {
                ReceiptNo = receiptNo, FamilyReceiptNo = familyNo, StudentId = sid, PaidOn = paidOn.Date,
                AmountReceived = share[sid].Sum(), AdvanceUsed = advanceUsed[sid], AdvanceAdded = added,
                AdvanceMethods = added > 0 ? DayBook.SaveParts(pools.Select(x => (x.method, x.left))) : null,
                Methods = methods.Length == 0 ? "Advance credit" : methods.Length > 300 ? methods[..300] : methods,
                Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim(), RecordedByName = byName
            };
            var part = 1;
            foreach (var (inv, pay) in payments[sid])
            {
                pay.ReceiptNo = $"{receiptNo}-{part++}";
                inv.Payments.Add(pay);
                receipt.Payments.Add(pay);
            }
            receipts.Add(receipt);
        }
        if (receipts.Count == 0) return (new(), null, "Tick the months to pay.");
        foreach (var inv in invoices) inv.Recalculate();

        if (cheque != null) { cheque.FeeReceipt = receipts[0]; cheque.ReceiptNo = familyNo; }
        db.FeeReceipts.AddRange(receipts);
        await db.SaveChangesAsync();

        foreach (var r in receipts)
        {
            if (r.AdvanceUsed > 0)
                db.StudentCredits.Add(new StudentCredit { StudentId = r.StudentId, Amount = -r.AdvanceUsed, FeeReceiptId = r.Id,
                    Description = $"Used on receipt {r.ReceiptNo} (family {familyNo})", CreatedByName = byName });
            if (r.AdvanceAdded > 0)
                db.StudentCredits.Add(new StudentCredit { StudentId = r.StudentId, Amount = r.AdvanceAdded, FeeReceiptId = r.Id,
                    Description = $"Paid in advance on receipt {r.ReceiptNo} (family {familyNo})", CreatedByName = byName });
        }
        await db.SaveChangesAsync();
        return (receipts, familyNo, null);
    }

    /// <summary>Paid together: every child must share a mother, father or guardian with the first child.</summary>
    public static async Task<string?> FamilyProblemAsync(HrmsDbContext db, IReadOnlyList<int> ids)
    {
        if (ids.Count < 2) return null;
        var links = await db.StudentParents.Where(sp => ids.Contains(sp.StudentId)).Select(sp => new { sp.StudentId, sp.ParentId }).ToListAsync();
        var firstParents = links.Where(l => l.StudentId == ids[0]).Select(l => l.ParentId).ToHashSet();
        return ids.Skip(1).Any(id => !links.Any(l => l.StudentId == id && firstParents.Contains(l.ParentId)))
            ? "These children don't share a parent, so they can't be paid together. Collect them one by one." : null;
    }

    /// <summary>
    /// Cancels a receipt (a mistake at the counter): its payments are removed from the months they
    /// paid, and the advance it used is given back / the advance it added is taken back. The receipt
    /// stays, marked cancelled, for the record. A receipt of a family payment cancels the whole family
    /// payment (every child's receipt with the same family number).
    /// </summary>
    public static async Task<string?> CancelAsync(HrmsDbContext db, int receiptId, string reason, string byName)
    {
        var (group, problem) = await CancelGroupAsync(db, receiptId);
        if (problem != null) return problem;

        foreach (var receipt in group) await UndoAsync(db, receipt, reason, byName);
        await FeeCheques.ReopenAsync(db, group.Select(r => r.Id).ToList());   // paid by cheque: it waits for the bank again
        await db.SaveChangesAsync();
        return null;
    }

    /// <summary>Why the receipt can't be cancelled (nothing is changed), or null when it can.</summary>
    public static async Task<string?> CancelProblemAsync(HrmsDbContext db, int receiptId) =>
        (await CancelGroupAsync(db, receiptId)).problem;

    /// <summary>The receipt and its family's receipts, or why they can't be cancelled.</summary>
    private static async Task<(List<FeeReceipt> group, string? problem)> CancelGroupAsync(HrmsDbContext db, int receiptId)
    {
        var first = await db.FeeReceipts.Include(r => r.Payments).FirstOrDefaultAsync(r => r.Id == receiptId);
        if (first == null) return (new(), "Receipt not found.");
        if (first.Status == FeeReceipt.Cancelled) return (new(), "This receipt is already cancelled.");
        var group = first.FamilyReceiptNo == null ? new List<FeeReceipt> { first }
            : await db.FeeReceipts.Include(r => r.Payments)
                .Where(r => r.FamilyReceiptNo == first.FamilyReceiptNo && r.Status == FeeReceipt.Active).ToListAsync();
        // Its cheque would wait for the bank again, but the same cheque was entered anew and waits already
        var receiptIds = group.Select(r => r.Id).ToList();
        if (await db.FeeCheques.AnyAsync(c => c.FeeReceiptId != null && receiptIds.Contains(c.FeeReceiptId.Value)
                && db.FeeCheques.Any(o => o.Status == FeeCheque.Pending && o.StudentId == c.StudentId && o.ChequeNo == c.ChequeNo)))
            return (group, "The same cheque is entered again and is waiting for the bank. Remove that one under Cheques first.");
        foreach (var r in group.Where(r => r.AdvanceAdded > 0))
            if (await CreditBalanceAsync(db, r.StudentId) < r.AdvanceAdded)
                return (group, "The advance from this receipt was already used on a later receipt. Cancel that one first.");
        return (group, null);
    }

    private static async Task UndoAsync(HrmsDbContext db, FeeReceipt receipt, string reason, string byName)
    {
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
    }
}
