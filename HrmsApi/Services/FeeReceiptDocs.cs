using System.Globalization;
using HrmsApi.Data;
using HrmsApi.Models;
using Microsoft.EntityFrameworkCore;

namespace HrmsApi.Services;

/// <summary>
/// What a Fee Collection receipt PDF shows (<see cref="FeeReceiptPdf"/>): one child's receipt, or a family
/// payment as one receipt. Used by the receipt screens and by WhatsApp (the PDF sent to parents).
/// </summary>
public static class FeeReceiptDocs
{
    private static readonly CultureInfo En = CultureInfo.InvariantCulture;

    /// <summary>A family payment printed as one receipt: the children's months together, money added up.</summary>
    public static async Task<ReceiptData> FamilyAsync(HrmsDbContext db, string familyNo)
    {
        var ids = await db.FeeReceipts.AsNoTracking().Where(x => x.FamilyReceiptNo == familyNo).OrderBy(x => x.Id).Select(x => x.Id).ToListAsync();
        if (ids.Count == 0) throw new KeyNotFoundException("Family receipt not found.");
        var parts = new List<ReceiptData>();
        foreach (var id in ids) parts.Add(await ReceiptAsync(db, id));

        var first = parts[0].Receipt;
        var combined = new FeeReceipt
        {
            Id = first.Id, ReceiptNo = familyNo, FamilyReceiptNo = familyNo, PaidOn = first.PaidOn,
            AmountReceived = parts.Sum(p => p.Receipt.AmountReceived), AdvanceUsed = parts.Sum(p => p.Receipt.AdvanceUsed),
            AdvanceAdded = parts.Sum(p => p.Receipt.AdvanceAdded),
            Methods = string.Join("; ", parts.Select(p => $"{FirstName(p.StudentName)}: {p.Receipt.Methods}")),
            Note = first.Note, Status = first.Status, CancelReason = first.CancelReason, CancelledAt = first.CancelledAt,
            RecordedByName = first.RecordedByName
        };
        var months = parts.SelectMany(p => p.Months.Select(m => m with { Fees = $"{FirstName(p.StudentName)} — {m.Fees}" })).ToList();
        return new ReceiptData(combined,
            string.Join(", ", parts.Select(p => p.StudentName + (p.ClassName != null ? $" ({p.ClassName})" : ""))),
            string.Join(", ", parts.Select(p => p.AdmissionNo).Where(a => !string.IsNullOrWhiteSpace(a))),
            null, parts.Select(p => p.ParentName).FirstOrDefault(n => n != null), months,
            parts.Sum(p => p.AdvanceBalance), Family: true,
            PaidFor: string.Join(", ", parts.SelectMany(p => (p.PaidFor ?? "").Split(", ", StringSplitOptions.RemoveEmptyEntries)).Distinct()) is { Length: > 0 } f ? f : null);
    }

    private static string FirstName(string name) => name.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? name;

    public static async Task<ReceiptData> ReceiptAsync(HrmsDbContext db, int id)
    {
        var r = await db.FeeReceipts.AsNoTracking().Include(x => x.Payments).FirstOrDefaultAsync(x => x.Id == id)
                ?? throw new KeyNotFoundException("Receipt not found.");
        var student = await db.Students.AsNoTracking().Where(s => s.Id == r.StudentId)
            .Select(s => new
            {
                s.FullName, s.AdmissionNo, className = s.Class != null ? s.Class.Name : null,
                parent = s.Parents.OrderBy(p => p.Parent.Relationship == "Father" ? 0 : 1).Select(p => p.Parent.FullName).FirstOrDefault()
            }).FirstAsync();

        // A cancelled receipt's payments were removed, so it lists no months (its totals and methods remain)
        var invoiceIds = r.Payments.Select(p => p.InvoiceId).Distinct().ToList();
        var invoices = await db.FeeInvoices.AsNoTracking().Include(i => i.Lines).Include(i => i.Payments)
            .Where(i => invoiceIds.Contains(i.Id)).OrderBy(i => i.Year).ThenBy(i => i.Month).ToListAsync();
        var months = invoices.Select(i =>
        {
            var mine = r.Payments.Where(p => p.InvoiceId == i.Id).ToList();
            var lastId = mine.Max(p => p.Id);
            var paidUpToHere = i.Payments.Where(p => p.Id <= lastId).Sum(p => p.Amount);
            var label = i.PeriodName;
            // Term-wise fees: each line with its amount (tuition share, concession); monthly: the fee names
            var fees = i.Category != null && i.Lines.Count > 1
                ? string.Join("; ", i.Lines.OrderBy(l => l.SortOrder).Select(l => $"{l.Description} {SchoolClock.Country.Money(l.Amount, forPdf: true)}"))
                : string.Join(", ", i.Lines.OrderBy(l => l.SortOrder)
                .Select(l => l.Description.Replace($" — {label}", "")).Distinct());
            return new ReceiptMonth(i.Title ?? new DateTime(i.Year, i.Month, 1).ToString("MMM yyyy", En), fees,
                mine.Sum(p => p.Amount), Math.Max(0, i.Total - paidUpToHere));
        }).ToList();

        var advance = await FeeCollectionService.CreditBalanceAsync(db, r.StudentId);
        // What the money was for: "Tuition fee", "Transport fee", "Registration fee", "Monthly fees"
        var paidFor = string.Join(", ", invoices.Select(FeeCategory.Label).Distinct());
        return new ReceiptData(r, student.FullName, student.AdmissionNo, student.className, student.parent, months, advance,
            PaidFor: paidFor.Length > 0 ? paidFor : null);
    }

}
