using HrmsApi.Data;
using HrmsApi.Models;
using Microsoft.EntityFrameworkCore;

namespace HrmsApi.Services;

/// <summary>A cheque handed over at the counter.</summary>
public sealed record ChequeGiven(string? Number, string? Bank, DateTime? Date, decimal Amount);

/// <summary>
/// Cheques for fees (India): received (Pending, the fees stay due) → cleared by the bank (the receipt is
/// made then, through <see cref="FeeCollectionService"/>) or bounced / removed (nothing to undo).
/// </summary>
public static class FeeCheques
{
    /// <summary>Indian banks refuse a cheque older than three months.</summary>
    private const int ValidMonths = 3;

    /// <summary>
    /// Checks the cheques and adds them to the context — NOT saved, so the caller saves them together with
    /// any cash / UPI received at the same time.
    /// </summary>
    public static async Task<(List<FeeCheque> cheques, string? error)> AddAsync(HrmsDbContext db, IReadOnlyList<int> studentIds,
        IReadOnlyCollection<int> invoiceIds, IReadOnlyList<ChequeGiven> given, bool useAdvance, int? advanceStudentId,
        DateTime receivedOn, string? note, string byName)
    {
        var ids = studentIds.Distinct().ToList();
        foreach (var c in given)
        {
            if (Math.Round(c.Amount, 2) <= 0) return (new(), "Enter the amount of the cheque.");
            if (!IndiaSchool.IsValidChequeNo(c.Number)) return (new(), IndiaSchool.ChequeNoError);
            if (c.Bank?.Trim().Length > 100) return (new(), "The bank's name can be at most 100 characters.");
            var date = (c.Date ?? receivedOn).Date;
            if (date < receivedOn.Date.AddMonths(-ValidMonths)) return (new(), "This cheque is more than 3 months old, so the bank won't accept it. Ask for a new one.");
            if (date > receivedOn.Date.AddYears(1)) return (new(), "Check the date on the cheque.");
        }
        if (note?.Trim().Length > 300) return (new(), "The note can be at most 300 characters.");
        if (await db.Students.CountAsync(s => ids.Contains(s.Id)) != ids.Count) return (new(), "Student not found. Reload the page.");
        if (await FeeCollectionService.FamilyProblemAsync(db, ids) is { } family) return (new(), family);

        var wanted = invoiceIds.Distinct().ToList();
        var invoices = await db.FeeInvoices.AsNoTracking().Where(i => wanted.Contains(i.Id)).Select(i => new { i.StudentId, i.Status }).ToListAsync();
        if (invoices.Count != wanted.Count || invoices.Any(i => !ids.Contains(i.StudentId)))
            return (new(), "One of the months is not this student's. Reload the page.");
        if (invoices.Any(i => i.Status == FeeInvoice.Void)) return (new(), "One of the months was cancelled. Reload the page.");

        // The same cheque entered twice (a double click, or again the next day)
        var numbers = given.Select(c => c.Number!.Trim()).ToList();
        var mine = "," + ids[0] + ",";
        var twice = numbers.GroupBy(n => n).Where(g => g.Count() > 1).Select(g => g.Key).FirstOrDefault()
                    ?? await db.FeeCheques.Where(c => c.Status == FeeCheque.Pending && c.StudentIds.Contains(mine) && numbers.Contains(c.ChequeNo))
                        .Select(c => c.ChequeNo).FirstOrDefaultAsync();
        if (twice != null) return (new(), $"Cheque {twice} is already entered for this student and is waiting for the bank.");

        var prefix = BranchNumbers.Code(await BranchNumbers.OfStudentAsync(db, ids[0])) + $"CHQ-{receivedOn:yyyyMM}-";
        var slips = new BranchNumbers.Counter(db.FeeCheques.IgnoreQueryFilters().Select(c => c.SlipNo));
        var list = new List<FeeCheque>();
        foreach (var c in given)
            list.Add(new FeeCheque
            {
                SlipNo = await slips.TakeAsync(prefix), StudentId = ids[0], StudentIds = FeeCheque.Join(ids), InvoiceIds = FeeCheque.Join(wanted),
                AdvanceStudentId = advanceStudentId, UseAdvance = useAdvance, Amount = Math.Round(c.Amount, 2), ChequeNo = c.Number!.Trim(),
                BankName = string.IsNullOrWhiteSpace(c.Bank) ? null : c.Bank.Trim(), ChequeDate = (c.Date ?? receivedOn).Date,
                ReceivedOn = receivedOn.Date, Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim(), CreatedByName = byName
            });
        db.FeeCheques.AddRange(list);
        return (list, null);
    }

    /// <summary>
    /// The bank confirmed the money: makes the receipt, dated that day, for the fees the cheque was given for.
    /// What was paid in another way meanwhile leaves money over, kept as advance. The cheque and its receipt are
    /// saved together, so a cheque never makes two receipts.
    /// </summary>
    public static async Task<string?> ClearAsync(HrmsDbContext db, int id, DateTime clearedOn, DateTime today, string byName, CountryProfile country)
    {
        var (c, problem) = await PendingAsync(db, id);
        if (c == null) return problem;
        if (clearedOn.Date > today) return "The date can't be in the future.";
        if (clearedOn.Date < c.ReceivedOn) return "The bank can't clear a cheque before it was received.";
        if (clearedOn.Date < c.ChequeDate) return $"This cheque is dated {c.ChequeDate:d MMM yyyy}, so the bank can't clear it before then.";

        var wanted = FeeCheque.Split(c.StudentIds);
        var kept = await db.Students.Where(s => wanted.Contains(s.Id)).Select(s => s.Id).ToListAsync();
        var students = wanted.Where(kept.Contains).ToList();
        var ticked = FeeCheque.Split(c.InvoiceIds);
        // Fees cancelled since the cheque was given are left out
        var invoices = await db.FeeInvoices.Where(i => ticked.Contains(i.Id) && students.Contains(i.StudentId) && i.Status != FeeInvoice.Void)
            .Select(i => i.Id).ToListAsync();

        Decide(c, FeeCheque.Cleared, clearedOn, null, byName);
        var money = new[] { new CollectedMoney("Cheque", c.Amount, c.ChequeNo) };
        try
        {
            var error = students.Count > 1
                ? (await FeeCollectionService.CollectFamilyAsync(db, students, invoices, money, c.UseAdvance, c.AdvanceStudentId, clearedOn, byName, c.Note, country, c)).error
                : (await FeeCollectionService.CollectAsync(db, c.StudentId, invoices, money, c.UseAdvance, clearedOn, byName, c.Note, country, c)).error;
            if (error != null) db.Entry(c).State = EntityState.Detached;   // nothing was saved
            return error;
        }
        // Decided by someone else meanwhile, or two receipts took the same number at the same moment: nothing was saved
        catch (DbUpdateException) { return Changed; }
    }

    /// <summary>The bank returned it, or it was entered by mistake (<paramref name="status"/> Removed).</summary>
    public static async Task<string?> CloseAsync(HrmsDbContext db, int id, string status, string? reason, DateTime today, string byName)
    {
        var (c, problem) = await PendingAsync(db, id);
        if (c == null) return problem;
        if (string.IsNullOrWhiteSpace(reason)) return status == FeeCheque.Bounced ? "Say why the bank returned it, e.g. \"Insufficient funds\"." : "Say why it is removed.";
        if (reason.Trim().Length > 300) return "The reason can be at most 300 characters.";
        Decide(c, status, today, reason.Trim(), byName);
        try { await db.SaveChangesAsync(); }
        catch (DbUpdateConcurrencyException) { return Changed; }
        return null;
    }

    /// <summary>A cheque's receipt was cancelled: the cheque waits for the bank again (not saved here).</summary>
    public static async Task ReopenAsync(HrmsDbContext db, IReadOnlyCollection<int> receiptIds)
    {
        foreach (var c in await db.FeeCheques.Where(c => c.FeeReceiptId != null && receiptIds.Contains(c.FeeReceiptId.Value)).ToListAsync())
        {
            c.Status = FeeCheque.Pending;
            c.FeeReceiptId = null;
            c.ReceiptNo = c.DecidedByName = c.Reason = null;
            c.DecidedOn = c.DecidedAt = null;
        }
    }

    private const string Changed = "Someone else saved a change at the same moment. Reload the page, check the cheque, and try again if it is still waiting.";

    private static async Task<(FeeCheque? cheque, string? problem)> PendingAsync(HrmsDbContext db, int id)
    {
        var c = await db.FeeCheques.FirstOrDefaultAsync(x => x.Id == id);
        return c == null ? (null, "Cheque not found.")
            : c.Status == FeeCheque.Cleared ? (null, $"This cheque is already cleared (receipt {c.ReceiptNo}). Cancel that receipt first.")
            : c.Status != FeeCheque.Pending ? (null, $"This cheque is already marked {c.Status.ToLower()}.")
            : (c, null);
    }

    private static void Decide(FeeCheque c, string status, DateTime on, string? reason, string byName)
    {
        c.Status = status; c.DecidedOn = on.Date; c.Reason = reason; c.DecidedByName = byName; c.DecidedAt = DateTime.UtcNow;
    }

    /// <summary>Cheques as the screens show them; <paramref name="studentId"/> = those for this child (family ones too).</summary>
    public static async Task<List<ChequeView>> ListAsync(HrmsDbContext db, string? status = null, int? studentId = null, int? id = null, DateTime? today = null)
    {
        var q = db.FeeCheques.AsNoTracking();
        if (!string.IsNullOrEmpty(status) && status != "All") q = q.Where(c => c.Status == status);
        if (id != null) q = q.Where(c => c.Id == id);
        if (studentId != null) { var mine = "," + studentId + ","; q = q.Where(c => c.StudentIds.Contains(mine)); }
        // Waiting ones: the oldest first (chase the bank); the rest: the latest first
        q = status == FeeCheque.Pending ? q.OrderBy(c => c.ReceivedOn).ThenBy(c => c.Id) : q.OrderByDescending(c => c.ReceivedOn).ThenByDescending(c => c.Id);
        var rows = await q.Take(500).ToListAsync();

        var ids = rows.SelectMany(c => FeeCheque.Split(c.StudentIds)).Distinct().ToList();
        var children = await db.Students.AsNoTracking().Where(s => ids.Contains(s.Id))
            .Select(s => new
            {
                s.Id, s.FullName, className = s.Class != null ? s.Class.Name : null,
                parent = s.Parents.OrderBy(p => p.Parent.Relationship == "Father" ? 0 : 1).Select(p => new { p.Parent.FullName, p.Parent.Phone }).FirstOrDefault()
            }).ToDictionaryAsync(s => s.Id);
        var invoiceIds = rows.SelectMany(c => FeeCheque.Split(c.InvoiceIds)).Distinct().ToList();
        var fees = (await db.FeeInvoices.AsNoTracking().Where(i => invoiceIds.Contains(i.Id)).ToListAsync()).ToDictionary(i => i.Id, FeeCategory.Label);

        return rows.Select(c =>
        {
            var kids = FeeCheque.Split(c.StudentIds).Where(children.ContainsKey).Select(i => children[i]).ToList();
            var what = string.Join(", ", FeeCheque.Split(c.InvoiceIds).Where(fees.ContainsKey).Select(i => fees[i]).Distinct());
            var parent = kids.Select(k => k.parent).FirstOrDefault(p => p != null);
            return new ChequeView(c.Id, c.SlipNo, c.StudentId, string.Join(", ", kids.Select(k => k.FullName)),
                string.Join(", ", kids.Select(k => k.className).Where(n => n != null).Distinct()), parent?.FullName, parent?.Phone,
                what.Length > 0 ? what : "Advance", c.Amount, c.ChequeNo, c.BankName, c.ChequeDate.ToString("yyyy-MM-dd"), c.ReceivedOn.ToString("yyyy-MM-dd"),
                today != null ? Math.Max(0, (today.Value - c.ReceivedOn).Days) : 0, c.Note, c.Status, c.DecidedOn?.ToString("yyyy-MM-dd"),
                c.Reason, c.FeeReceiptId, c.ReceiptNo, c.CreatedByName, c.DecidedByName);
        }).ToList();
    }
}

public sealed record ChequeView(int Id, string SlipNo, int StudentId, string StudentName, string ClassName, string? ParentName, string? Phone,
    string PaidFor, decimal Amount, string ChequeNo, string? BankName, string ChequeDate, string ReceivedOn, int DaysWaiting, string? Note,
    string Status, string? DecidedOn, string? Reason, int? ReceiptId, string? ReceiptNo, string CreatedByName, string? DecidedByName);
