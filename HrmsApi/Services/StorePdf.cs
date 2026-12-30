using HrmsApi.Models;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace HrmsApi.Services;

/// <summary>The paper of one store sale, as it stands now: what was bought and brought back, what is still to be given, and how it was paid. A5, or an 80 mm slip.</summary>
public static class StorePdf
{
    static StorePdf() => QuestPDF.Settings.License = LicenseType.Community;

    private static string Rs(decimal v) => Countries.For(Countries.IndiaCode).Money(v, true);

    public static byte[] Receipt(CompanySettings company, StoreSale sale, string format)
    {
        var slip = format == "thermal";
        return Document.Create(doc => doc.Page(page =>
        {
            if (slip) { page.ContinuousSize(80, Unit.Millimetre); page.Margin(4, Unit.Millimetre); }
            else { page.Size(PageSizes.A5); page.Margin(24); }
            page.DefaultTextStyle(x => x.FontSize(slip ? 8 : 9.5f).FontFamily("Arial"));
            page.Content().Column(col =>
            {
                if (slip)
                {
                    col.Item().AlignCenter().Text(company.NameForDocuments).FontSize(10.5f).Bold();
                    if (!string.IsNullOrWhiteSpace(company.Phone)) col.Item().AlignCenter().Text(company.Phone);
                }
                else col.Item().Element(x => CertificatesPdf.Letterhead(x, company));
                col.Item().PaddingTop(slip ? 4 : 8).AlignCenter().Text(sale.Invoice == null ? "SCHOOL STORE RECEIPT" : "SCHOOL STORE SLIP").FontSize(slip ? 9 : 12).Bold();
                if (sale.Status == StoreSale.Cancelled) col.Item().AlignCenter().Text($"CANCELLED: {sale.CancelReason}").Bold().FontColor(Colors.Red.Darken2);
                col.Item().PaddingTop(slip ? 4 : 8).Row(r =>
                {
                    r.RelativeItem().Text(t => { t.Span("No. "); t.Span(sale.SaleNo).Bold(); });
                    r.AutoItem().Text($"{sale.Date:dd-MM-yyyy}");
                });
                col.Item().PaddingTop(2).Text(t => { t.Span(sale.PersonName).Bold(); t.Span(sale.ClassName != null ? $" ({sale.ClassName})" : sale.StudentId == null ? " (staff)" : ""); });

                col.Item().PaddingTop(slip ? 4 : 8).Table(t =>
                {
                    t.ColumnsDefinition(c => { c.RelativeColumn(3); c.ConstantColumn(slip ? 22 : 34); if (!slip) c.ConstantColumn(66); c.ConstantColumn(slip ? 58 : 72); });
                    IContainer Cell(IContainer c) => c.BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten1).PaddingVertical(slip ? 2 : 3.5f);
                    t.Header(h =>
                    {
                        h.Cell().Element(Cell).Text("Item").Bold();
                        h.Cell().Element(Cell).AlignRight().Text("Qty").Bold();
                        if (!slip) h.Cell().Element(Cell).AlignRight().Text("Price").Bold();
                        h.Cell().Element(Cell).AlignRight().Text("Amount").Bold();
                    });
                    foreach (var l in sale.Lines.OrderBy(l => l.Id))
                    {
                        t.Cell().Element(Cell).Column(c =>
                        {
                            c.Item().Text((l.Qty < 0 ? "Returned: " : "") + l.ItemName);
                            if (l.FullPrice != null && l.Qty > 0) c.Item().Text($"Usual price {Rs(l.FullPrice.Value)}").FontSize(slip ? 7 : 8).FontColor(Colors.Grey.Darken1);
                            if (l.Waiting > 0) c.Item().Text(l.Waiting == l.Qty ? "To be given later" : $"{l.Waiting} to be given later").FontSize(slip ? 7.5f : 8.5f).Bold();
                        });
                        t.Cell().Element(Cell).AlignRight().Text($"{l.Qty}");
                        if (!slip) t.Cell().Element(Cell).AlignRight().Text(Rs(l.Price));
                        t.Cell().Element(Cell).AlignRight().Text(Rs(l.Amount));
                    }
                });
                void Sum(string label, string value, bool bold = false) => col.Item().PaddingTop(3).Row(r =>
                {
                    var (a, b) = (r.RelativeItem().AlignRight().PaddingRight(10).Text(label), r.ConstantItem(slip ? 64 : 84).AlignRight().Text(value));
                    if (bold) { a.Bold(); b.Bold(); }
                });
                Sum("Total", Rs(sale.Total), true);
                foreach (var p in sale.Payments.OrderBy(p => p.Id))
                    Sum($"{(p.Amount < 0 ? "Given back" : "Paid")}, {p.Method}{(p.Reference != null ? $" ({p.Reference})" : "")}{(p.Date != sale.Date ? $", {p.Date:dd-MM-yyyy}" : "")}", Rs(Math.Abs(p.Amount)));
                if (sale.Invoice is { } inv && sale.Status == StoreSale.Active)
                    col.Item().PaddingTop(6).Text(inv.Status == FeeInvoice.Void ? $"Invoice {inv.InvoiceNo} was cancelled." : $"Added to the school fees: invoice {inv.InvoiceNo}" + (inv.Balance > 0 ? $", {Rs(inv.Balance)} still to pay." : ", paid."));
                if (sale.Payments.Sum(p => p.Amount) is > 0 and var paid && sale.Status == StoreSale.Active)
                    col.Item().PaddingTop(4).Text($"Received: {AmountInWords.For(Countries.For(Countries.IndiaCode), paid)}").FontSize(slip ? 7.5f : 8.5f);
                if (sale.Note != null) col.Item().PaddingTop(3).Text($"Note: {sale.Note}").FontSize(slip ? 7.5f : 8.5f);
                if (sale.Lines.Any(l => l.Waiting > 0)) col.Item().PaddingTop(4).Text("Keep this paper: show it when you collect the rest.").FontSize(slip ? 7.5f : 8.5f);
                col.Item().PaddingTop(slip ? 6 : 26).Row(r =>
                {
                    r.RelativeItem().Text($"Served by {sale.CreatedByName}").FontSize(slip ? 7 : 8).FontColor(Colors.Grey.Darken1);
                    if (!slip) r.ConstantItem(120).BorderTop(0.7f).BorderColor(Colors.Grey.Darken1).PaddingTop(3).AlignCenter().Text("Signature").FontSize(8);
                });
            });
        })).GeneratePdf();
    }
}
