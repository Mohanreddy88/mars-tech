using System.Globalization;
using HrmsApi.Models;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace HrmsApi.Services;

/// <summary>
/// The slip given for a cheque: only an acknowledgement that it was received, never a fee receipt. Same sizes
/// as the receipts: "a4" (office + parent copy), "a5", "thermal" (80 mm).
/// </summary>
public static class ChequeSlipPdf
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private const string Terms = "This is not a fee receipt. The fees stay due until the bank clears the cheque; the receipt is given then.";

    static ChequeSlipPdf() => QuestPDF.Settings.License = LicenseType.Community;

    public static byte[] Generate(CompanySettings company, ChequeView c, string format)
    {
        var thermal = format == "thermal";
        return Document.Create(doc => doc.Page(page =>
        {
            if (thermal) { page.ContinuousSize(80, Unit.Millimetre); page.Margin(4, Unit.Millimetre); }
            else { page.Size(format == "a5" ? PageSizes.A5 : PageSizes.A4); page.Margin(format == "a5" ? 22 : 30); }
            page.DefaultTextStyle(x => x.FontSize(thermal ? 8 : 9.5f).FontFamily("Arial"));
            page.Content().Column(col =>
            {
                if (thermal || format == "a5") { col.Item().Element(e => Copy(e, company, c, thermal ? null : "Parent copy", thermal)); return; }
                col.Item().Element(e => Copy(e, company, c, "Office copy", false));
                col.Item().PaddingVertical(18).AlignCenter().Text("- - - - - - - - - - - - - - - -  cut here  - - - - - - - - - - - - - - - -").FontSize(7).FontColor(Colors.Grey.Darken1);
                col.Item().Element(e => Copy(e, company, c, "Parent copy", false));
            });
        })).GeneratePdf();
    }

    private static string Day(string ymd) => DateTime.ParseExact(ymd, "yyyy-MM-dd", Inv).ToString("d MMM yyyy", Inv);

    private static void Copy(IContainer container, CompanySettings company, ChequeView c, string? label, bool thermal)
    {
        var country = Countries.For(company.Country);
        container.Column(col =>
        {
            col.Item().Row(row =>
            {
                if (!thermal && company.LogoData != null) row.ConstantItem(52).Height(42).AlignMiddle().Image(company.LogoData).FitArea();
                row.RelativeItem().PaddingLeft(!thermal && company.LogoData != null ? 8 : 0).AlignMiddle().Column(h =>
                {
                    IContainer Line() => thermal ? h.Item().AlignCenter() : h.Item();
                    Line().Text(company.NameForDocuments).FontSize(thermal ? 10 : 13).Bold().FontColor(thermal ? Colors.Black : company.BrandColor);
                    if (!string.IsNullOrWhiteSpace(company.Address)) Line().Text(company.Address).FontSize(7.5f);
                    if (!string.IsNullOrWhiteSpace(company.Phone)) Line().Text(company.Phone).FontSize(7.5f);
                });
                if (label != null) row.ConstantItem(70).AlignRight().AlignMiddle().Text(label).FontSize(7.5f).FontColor(Colors.Grey.Darken1);
            });
            col.Item().PaddingVertical(5).LineHorizontal(thermal ? 0.5f : 1.2f).LineColor(thermal ? Colors.Black : company.BrandColor);
            col.Item().AlignCenter().Text("CHEQUE RECEIVED").FontSize(thermal ? 9 : 12).Bold();
            col.Item().PaddingBottom(6).AlignCenter().Text("Acknowledgement (subject to bank clearance)").FontSize(thermal ? 7 : 8.5f);

            void Pair(string key, string? value)
            {
                if (string.IsNullOrWhiteSpace(value)) return;
                col.Item().PaddingVertical(1.5f).Row(r =>
                {
                    r.ConstantItem(thermal ? 62 : 110).Text(key).FontColor(Colors.Grey.Darken2);
                    r.RelativeItem().Text(value).Bold();
                });
            }
            Pair("Slip no.", c.SlipNo);
            Pair("Received on", Day(c.ReceivedOn));
            Pair(c.StudentName.Contains(", ") ? "Students" : "Student", c.StudentName + (c.ClassName.Length > 0 ? $" ({c.ClassName})" : ""));
            Pair("Parent", c.ParentName);
            Pair("For", c.PaidFor);
            Pair("Cheque no.", c.ChequeNo);
            Pair("Bank", c.BankName);
            Pair("Cheque date", Day(c.ChequeDate));
            Pair("Amount", country.Money(c.Amount, forPdf: true));
            Pair("In words", AmountInWords.For(country, c.Amount));
            Pair("Note", c.Note);
            if (c.Status is FeeCheque.Bounced or FeeCheque.Removed)
                col.Item().PaddingTop(4).Text($"{c.Status.ToUpperInvariant()}: {c.Reason}").Bold().FontColor(Colors.Red.Darken2);

            col.Item().PaddingTop(8).Border(0.7f).BorderColor(Colors.Grey.Medium).Padding(5).Text(Terms).FontSize(thermal ? 7 : 8.5f);
            col.Item().PaddingTop(8).Text($"Received by: {c.CreatedByName}").FontSize(thermal ? 7 : 8);
        });
    }
}
