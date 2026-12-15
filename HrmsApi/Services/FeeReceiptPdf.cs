using System.Globalization;
using HrmsApi.Models;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace HrmsApi.Services;

/// <summary>A month paid on a Fee Collection receipt.</summary>
public sealed record ReceiptMonth(string Month, string Fees, decimal Paid, decimal BalanceLeft);

/// <summary>Everything printed on a Fee Collection receipt.</summary>
public sealed record ReceiptData(
    FeeReceipt Receipt, string StudentName, string? AdmissionNo, string? ClassName, string? ParentName,
    IReadOnlyList<ReceiptMonth> Months, decimal AdvanceBalance,
    /// <summary>A family payment: several children on one receipt (each month row names the child).</summary>
    bool Family = false,
    /// <summary>What the money was for: "Tuition fee", "Transport fee", "Registration fee", "Monthly fees".</summary>
    string? PaidFor = null);

/// <summary>
/// Fee Collection receipt PDFs, in the sizes Indian school counters print:
///   "a4"      — A4 with two copies (office copy above the cut line, parent copy below);
///   "a5"      — one parent copy on A5;
///   "thermal" — an 80 mm slip for small receipt printers (one long page).
/// Amounts are printed as "Rs. 12,34,567.00" (PDF fonts may lack the ₹ sign).
/// </summary>
public static class FeeReceiptPdf
{
    public static readonly string[] Formats = { "a4", "a5", "thermal" };
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    static FeeReceiptPdf() => QuestPDF.Settings.License = LicenseType.Community;

    /// <param name="duplicate">A copy printed again later: marked "DUPLICATE".</param>
    public static byte[] Generate(CompanySettings company, ReceiptData data, string format, bool duplicate = false)
    {
        var country = Countries.For(company.Country);
        string M(decimal v) => country.Money(v, forPdf: true);
        var r0 = data.Receipt;
        var x = new Extras(
            r0.AmountReceived > 0 ? AmountInWords.For(country, r0.AmountReceived) : null,
            CertificatesPdf.Qr($"{company.NameForDisplay}\nReceipt {r0.ReceiptNo}\nDate {r0.PaidOn:dd-MM-yyyy}\n{data.StudentName}\nReceived {M(r0.AmountReceived)}" +
                               (r0.Status == FeeReceipt.Cancelled ? "\nCANCELLED" : "")),
            duplicate);

        return format switch
        {
            "thermal" => Document.Create(doc => doc.Page(page =>
            {
                page.ContinuousSize(80, Unit.Millimetre);
                page.Margin(4, Unit.Millimetre);
                page.DefaultTextStyle(x => x.FontSize(8).FontFamily("Arial"));
                page.Content().Element(c => Slip(c, company, data, M, x));
            })).GeneratePdf(),

            "a5" => Document.Create(doc => doc.Page(page =>
            {
                page.Size(PageSizes.A5);
                page.Margin(22);
                page.DefaultTextStyle(x => x.FontSize(9).FontFamily("Arial"));
                page.Content().Element(c => Copy(c, company, data, M, "Parent copy", x));
            })).GeneratePdf(),

            _ => Document.Create(doc => doc.Page(page =>
            {
                page.Size(PageSizes.A4);
                page.MarginHorizontal(30);
                page.MarginVertical(22);
                page.DefaultTextStyle(x => x.FontSize(9).FontFamily("Arial"));
                page.Content().Column(col =>
                {
                    col.Item().Element(c => Copy(c, company, data, M, "Office copy", x));
                    col.Item().PaddingVertical(14).Row(r =>
                    {
                        r.RelativeItem().AlignMiddle().LineHorizontal(0.7f).LineColor(Colors.Grey.Medium);
                        r.AutoItem().PaddingHorizontal(6).Text("cut here").FontSize(7).FontColor(Colors.Grey.Darken1);
                        r.RelativeItem().AlignMiddle().LineHorizontal(0.7f).LineColor(Colors.Grey.Medium);
                    });
                    col.Item().Element(c => Copy(c, company, data, M, "Parent copy", x));
                });
            })).GeneratePdf()
        };
    }

    /// <summary>One full receipt (A4 half or A5).</summary>
    private static void Copy(IContainer container, CompanySettings company, ReceiptData d, Func<decimal, string> m, string copyLabel, Extras x)
    {
        var r = d.Receipt;
        container.Column(col =>
        {
            col.Item().Row(row =>
            {
                if (company.LogoData != null)
                    row.ConstantItem(52).Height(42).AlignMiddle().Image(company.LogoData).FitArea();
                row.RelativeItem().PaddingLeft(company.LogoData != null ? 8 : 0).AlignMiddle().Column(c =>
                {
                    c.Item().Text(company.NameForDocuments).FontSize(13).Bold().FontColor(company.BrandColor);
                    if (!string.IsNullOrWhiteSpace(company.Address)) c.Item().Text(company.Address).FontSize(7.5f);
                    var contact = string.Join("  ·  ", new[] { company.Phone, company.Website }.Where(x => !string.IsNullOrWhiteSpace(x)));
                    if (contact.Length > 0) c.Item().Text(contact).FontSize(7.5f);
                });
                row.ConstantItem(120).AlignRight().AlignMiddle().Column(c =>
                {
                    c.Item().AlignRight().Text(Title(r, d)).FontSize(11).Bold();
                    c.Item().AlignRight().Text(copyLabel).FontSize(7.5f).FontColor(Colors.Grey.Darken1);
                    if (x.Duplicate) c.Item().AlignRight().Text("DUPLICATE").FontSize(9).Bold().FontColor(Colors.Red.Darken2);
                });
            });
            col.Item().PaddingTop(5).LineHorizontal(1.2f).LineColor(company.BrandColor);

            col.Item().PaddingTop(8).Row(row =>
            {
                row.RelativeItem().Column(c =>
                {
                    Pair(c, d.Family ? "Students" : "Student", d.StudentName + (d.ClassName != null ? $"  ({d.ClassName})" : ""));
                    if (!string.IsNullOrWhiteSpace(d.AdmissionNo)) Pair(c, "Admission no.", d.AdmissionNo!);
                    if (!string.IsNullOrWhiteSpace(d.ParentName)) Pair(c, "Parent", d.ParentName!);
                    if (!string.IsNullOrWhiteSpace(d.PaidFor)) Pair(c, "Paid for", d.PaidFor!);
                });
                row.ConstantItem(170).Column(c =>
                {
                    Pair(c, "Receipt no.", r.ReceiptNo);
                    Pair(c, "Date", r.PaidOn.ToString("d MMM yyyy", Inv));
                });
            });

            col.Item().PaddingTop(8).Table(t =>
            {
                t.ColumnsDefinition(c => { c.RelativeColumn(1.1f); c.RelativeColumn(1.6f); c.ConstantColumn(90); c.ConstantColumn(70); });
                t.Header(h =>
                {
                    Head(h.Cell(), "Month / term", company);
                    Head(h.Cell(), "Fees", company);
                    Head(h.Cell(), "Paid", company, right: true);
                    Head(h.Cell(), "Status", company);
                });
                foreach (var mo in d.Months)
                {
                    Body(t.Cell()).Text(mo.Month);
                    Body(t.Cell()).Text(mo.Fees).FontSize(8);
                    Body(t.Cell()).AlignRight().Text(m(mo.Paid));
                    Body(t.Cell()).Text(mo.BalanceLeft > 0 ? $"Due {m(mo.BalanceLeft)}" : "Paid").FontSize(8)
                        .FontColor(mo.BalanceLeft > 0 ? Colors.Orange.Darken3 : Colors.Green.Darken2);
                }
            });

            col.Item().PaddingTop(6).Row(row =>
            {
                // QR: the receipt's number, date, student and amount, for checking a receipt later
                row.ConstantItem(58).Height(58).Image(x.Qr).FitArea();
                row.RelativeItem();
                row.ConstantItem(250).Column(c =>
                {
                    if (r.AdvanceUsed > 0) Total(c, "Paid from advance", m(r.AdvanceUsed));
                    Total(c, "Amount received", m(r.AmountReceived), bold: true, color: company.BrandColor);
                    if (r.AdvanceAdded > 0) Total(c, "Kept as advance", m(r.AdvanceAdded));
                    if (d.AdvanceBalance > 0) Total(c, "Advance balance now", m(d.AdvanceBalance));
                });
            });
            if (x.Words != null)
                col.Item().PaddingTop(4).Text(t => { t.Span("Amount in words: ").FontSize(8); t.Span(x.Words).FontSize(8.5f).Bold(); });
            col.Item().PaddingTop(4).Text($"Paid by: {PdfText(r.Methods)}").FontSize(8);
            if (!string.IsNullOrWhiteSpace(r.Note)) col.Item().Text($"Note: {r.Note}").FontSize(8);
            if (r.Status == FeeReceipt.Cancelled)
                col.Item().PaddingTop(4).Text($"Cancelled {r.CancelledAt:d MMM yyyy}: {r.CancelReason}").FontSize(8).Bold().FontColor(Colors.Red.Darken2);
            col.Item().PaddingTop(10).Row(row =>
            {
                row.RelativeItem().Text($"Received by: {r.RecordedByName}").FontSize(8);
                row.RelativeItem().AlignRight().Text("Computer-generated receipt; no signature needed.").FontSize(7).FontColor(Colors.Grey.Darken1);
            });
        });
    }

    /// <summary>The 80 mm thermal slip: centred, one column.</summary>
    private static void Slip(IContainer container, CompanySettings company, ReceiptData d, Func<decimal, string> m, Extras x)
    {
        var r = d.Receipt;
        container.Column(col =>
        {
            col.Item().AlignCenter().Text(company.NameForDocuments).FontSize(10).Bold();
            if (!string.IsNullOrWhiteSpace(company.Address)) col.Item().AlignCenter().Text(company.Address).FontSize(7);
            if (!string.IsNullOrWhiteSpace(company.Phone)) col.Item().AlignCenter().Text(company.Phone).FontSize(7);
            col.Item().PaddingVertical(4).LineHorizontal(0.5f);
            col.Item().AlignCenter().Text(Title(r, d)).Bold();
            if (x.Duplicate) col.Item().AlignCenter().Text("DUPLICATE").Bold().FontColor(Colors.Red.Darken2);
            col.Item().Text($"No: {r.ReceiptNo}");
            col.Item().Text($"Date: {r.PaidOn.ToString("d MMM yyyy", Inv)}");
            col.Item().Text($"{(d.Family ? "Students" : "Student")}: {d.StudentName}");
            if (d.ClassName != null) col.Item().Text($"Class: {d.ClassName}");
            if (!string.IsNullOrWhiteSpace(d.AdmissionNo)) col.Item().Text($"Adm. no: {d.AdmissionNo}");
            if (!string.IsNullOrWhiteSpace(d.PaidFor)) col.Item().Text($"For: {d.PaidFor}").Bold();
            col.Item().PaddingVertical(4).LineHorizontal(0.5f);
            foreach (var mo in d.Months)
            {
                col.Item().Row(row =>
                {
                    row.RelativeItem().Text($"{mo.Month}{(mo.BalanceLeft > 0 ? " (part)" : " paid")}");
                    row.AutoItem().Text(m(mo.Paid));
                });
            }
            col.Item().PaddingVertical(4).LineHorizontal(0.5f);
            if (r.AdvanceUsed > 0) SlipRow(col, "From advance", m(r.AdvanceUsed));
            SlipRow(col, "RECEIVED", m(r.AmountReceived), bold: true);
            if (r.AdvanceAdded > 0) SlipRow(col, "Kept as advance", m(r.AdvanceAdded));
            if (x.Words != null) col.Item().PaddingTop(2).Text($"({x.Words})").FontSize(7).Italic();
            col.Item().PaddingTop(3).Text(PdfText(r.Methods)).FontSize(7);
            col.Item().PaddingTop(4).AlignCenter().Width(26, Unit.Millimetre).Image(x.Qr).FitWidth();
            col.Item().PaddingTop(4).Text($"By: {r.RecordedByName}").FontSize(7);
            col.Item().AlignCenter().PaddingTop(4).Text("Thank you").FontSize(8);
        });
    }

    private static string Title(FeeReceipt r, ReceiptData d) =>
        (d.Family ? "FAMILY FEE RECEIPT" : "FEE RECEIPT") + (r.Status == FeeReceipt.Cancelled ? " (CANCELLED)" : "");

    /// <summary>Stored text such as "UPI ₹9,500.00" with the ₹ sign written as "Rs. " (PDF fonts may lack it).</summary>
    private static string PdfText(string s) => s.Replace("₹", "Rs. ");

    private static void SlipRow(ColumnDescriptor col, string label, string value, bool bold = false) =>
        col.Item().Row(row =>
        {
            var l = row.RelativeItem().Text(label);
            var v = row.AutoItem().Text(value);
            if (bold) { l.Bold(); v.Bold(); }
        });

    private static void Pair(ColumnDescriptor c, string key, string value) =>
        c.Item().Row(r =>
        {
            r.ConstantItem(75).Text(key).FontSize(7.5f).FontColor(Colors.Grey.Darken1);
            r.RelativeItem().Text(value).FontSize(8.5f).Bold();
        });

    private static void Head(IContainer cell, string text, CompanySettings company, bool right = false)
    {
        var inner = cell.Background(company.BrandColor).PaddingVertical(3).PaddingHorizontal(5);
        (right ? inner.AlignRight() : inner).Text(text).FontColor(Colors.White).Bold().FontSize(8);
    }

    private static IContainer Body(IContainer cell) =>
        cell.BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).PaddingVertical(3).PaddingHorizontal(5);

    private static void Total(ColumnDescriptor c, string label, string value, bool bold = false, string? color = null) =>
        c.Item().PaddingVertical(1).Row(r =>
        {
            var l = r.RelativeItem().Text(label);
            var v = r.ConstantItem(110).AlignRight().Text(value);
            if (bold) { l.Bold(); v.Bold(); }
            if (color != null) v.FontColor(color);
        });
}

/// <summary>What every copy of a receipt adds: the amount in words, the QR code, and the DUPLICATE mark on reprints.</summary>
internal sealed record Extras(string? Words, byte[] Qr, bool Duplicate);
