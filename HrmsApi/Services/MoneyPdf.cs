using ClosedXML.Excel;
using HrmsApi.Models;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace HrmsApi.Services;

/// <summary>A table of a money list. Cells are text, or decimals (right-aligned; real numbers in Excel). The last row is a total when <paramref name="Total"/>.</summary>
public sealed record MoneyTable(string Title, string[] Columns, float[] Widths, List<object?[]> Rows, bool Total = false, string Empty = "Nothing here.");

/// <summary>Expense lists, a day of the day book and the reports as PDF or Excel, and the voucher of one entry.</summary>
public static class MoneyPdf
{
    private const string Accent = "#1E3A8A";

    static MoneyPdf() => QuestPDF.Settings.License = LicenseType.Community;

    private static string Rs(decimal v) => Countries.For(Countries.IndiaCode).Money(v, true);

    public static byte[] Pdf(CompanySettings company, string heading, string? subtitle, IReadOnlyList<MoneyTable> tables, bool landscape, bool signatures = false) =>
        Document.Create(doc => doc.Page(page =>
        {
            page.Size(landscape ? PageSizes.A4.Landscape() : PageSizes.A4);
            page.Margin(28);
            page.DefaultTextStyle(x => x.FontSize(9).FontFamily("Arial"));
            page.Header().Column(col =>
            {
                col.Item().Element(x => CertificatesPdf.Letterhead(x, company));
                col.Item().PaddingTop(6).AlignCenter().Text(heading.ToUpperInvariant()).FontSize(13).Bold().FontColor(Accent);
                if (!string.IsNullOrEmpty(subtitle)) col.Item().PaddingTop(2).AlignCenter().Text(subtitle).FontColor(Colors.Grey.Darken2);
                col.Item().PaddingBottom(4);
            });
            page.Content().Column(col =>
            {
                foreach (var table in tables)
                {
                    if (table.Title.Length > 0) col.Item().PaddingTop(8).PaddingBottom(3).Text(table.Title).FontSize(10.5f).Bold();
                    col.Item().Table(t =>
                    {
                        t.ColumnsDefinition(c => { foreach (var w in table.Widths) c.RelativeColumn(w); });
                        var money = table.Columns.Select((_, i) => table.Rows.Any(r => r[i] is decimal)).ToArray();
                        t.Header(h =>
                        {
                            for (var i = 0; i < table.Columns.Length; i++)
                                Side(h.Cell().Background(Accent).PaddingVertical(4).PaddingHorizontal(5), money[i]).Text(table.Columns[i]).FontColor(Colors.White).Bold().FontSize(8.5f);
                        });
                        for (var r = 0; r < table.Rows.Count; r++)
                        {
                            var bold = table.Total && r == table.Rows.Count - 1;
                            for (var i = 0; i < table.Columns.Length; i++)
                            {
                                var v = table.Rows[r][i];
                                var box = Side(t.Cell().Background(bold ? "#EEF2FB" : "#FFFFFF").BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten1).PaddingVertical(3.5f).PaddingHorizontal(5), money[i]);
                                var text = box.Text(v is decimal d ? Rs(d) : v?.ToString() ?? "");
                                if (bold) text.Bold();
                            }
                        }
                        if (table.Rows.Count == 0)
                            t.Cell().ColumnSpan((uint)table.Widths.Length).PaddingVertical(8).Text(table.Empty).FontColor(Colors.Grey.Darken1);
                    });
                }
                if (signatures) col.Item().ShowEntire().Element(x => Signatures(x, "Counted by", "Checked by"));
            });
            page.Footer().PaddingTop(6).Row(r =>
            {
                r.RelativeItem().Text($"Printed on {SchoolClock.Today:dd-MM-yyyy}").FontSize(7.5f).FontColor(Colors.Grey.Darken1);
                r.RelativeItem().AlignRight().Text(x =>
                {
                    x.DefaultTextStyle(s => s.FontSize(7.5f).FontColor(Colors.Grey.Darken1));
                    x.Span("Page "); x.CurrentPageNumber(); x.Span(" of "); x.TotalPages();
                });
            });
        })).GeneratePdf();

    private static IContainer Side(IContainer c, bool right) => right ? c.AlignRight() : c;

    private static void Signatures(IContainer container, params string[] names) =>
        container.PaddingTop(46).Row(r =>
        {
            foreach (var n in names)
                r.RelativeItem().PaddingHorizontal(14).BorderTop(0.7f).BorderColor(Colors.Grey.Darken1).PaddingTop(3).AlignCenter().Text(n).FontSize(8.5f);
        });

    /// <summary>Half a page: what, how much, to whom, how, and places to sign.</summary>
    public static byte[] Voucher(CompanySettings company, MoneyEntry m) =>
        Document.Create(doc => doc.Page(page =>
        {
            page.Size(PageSizes.A5.Landscape());
            page.Margin(24);
            page.DefaultTextStyle(x => x.FontSize(10).FontFamily("Arial"));
            var expense = m.Kind == MoneyEntry.Expense;
            page.Content().Column(col =>
            {
                col.Item().Element(x => CertificatesPdf.Letterhead(x, company));
                col.Item().PaddingTop(8).AlignCenter().Text(expense ? "PAYMENT VOUCHER" : m.Kind == MoneyEntry.Income ? "RECEIPT VOUCHER" : "CASH AND BANK SLIP").FontSize(13).Bold().FontColor(Accent);
                if (m.Status == MoneyEntry.Cancelled)
                    col.Item().PaddingTop(2).AlignCenter().Text($"CANCELLED: {m.CancelReason}").Bold().FontColor(Colors.Red.Darken2);
                col.Item().PaddingTop(8).Row(r =>
                {
                    r.RelativeItem().Text(t => { t.Span("No. "); t.Span(m.VoucherNo).Bold(); });
                    r.RelativeItem().AlignRight().Text(t => { t.Span("Date "); t.Span($"{m.Date:dd-MM-yyyy}").Bold(); });
                });
                col.Item().PaddingTop(8).Border(0.7f).BorderColor(Colors.Grey.Lighten1).Padding(9).Column(c =>
                {
                    void Line(string label, string? value)
                    {
                        if (string.IsNullOrWhiteSpace(value)) return;
                        c.Item().PaddingVertical(2.5f).Row(r =>
                        {
                            r.ConstantItem(95).Text(label).FontColor(Colors.Grey.Darken2);
                            r.RelativeItem().Text(value).SemiBold();
                        });
                    }
                    Line(expense ? "Paid to" : "Received from", m.Party);
                    Line("For", m.Type?.Name ?? (m.Kind == MoneyEntry.ToBank ? "Cash put in the bank" : m.Kind == MoneyEntry.FromBank ? "Cash taken from the bank" : null));
                    Line("Bus", m.Bus == null ? null : $"{m.Bus.Name} ({m.Bus.Number})");
                    Line("Note", m.Note);
                    if (m.TypeId != null) Line("Paid by", m.Method + (m.Reference != null ? $" (ref {m.Reference})" : ""));
                    else Line("Reference", m.Reference);
                    c.Item().PaddingTop(5).BorderTop(0.7f).BorderColor(Colors.Grey.Lighten1).PaddingTop(5).Row(r =>
                    {
                        r.ConstantItem(95).Text("Amount").FontColor(Colors.Grey.Darken2);
                        r.RelativeItem().Text(Rs(m.Amount)).FontSize(14).Bold();
                    });
                });
                col.Item().PaddingTop(4).Text($"Entered by {m.CreatedByName}").FontSize(8).FontColor(Colors.Grey.Darken1);
                col.Item().Element(x => Signatures(x, "Prepared by", "Approved by", expense ? "Received by" : "Paid by"));
            });
        })).GeneratePdf();

    public static byte[] Excel(string heading, string? subtitle, IReadOnlyList<MoneyTable> tables)
    {
        using var wb = new XLWorkbook();
        var ws = wb.AddWorksheet(heading.Length > 31 ? heading[..31] : heading);
        ws.Cell(1, 1).Value = heading;
        ws.Cell(1, 1).Style.Font.Bold = true;
        ws.Cell(1, 1).Style.Font.FontSize = 13;
        if (!string.IsNullOrEmpty(subtitle)) ws.Cell(2, 1).Value = subtitle;
        var row = 4;
        foreach (var table in tables)
        {
            if (table.Title.Length > 0) { ws.Cell(row, 1).Value = table.Title; ws.Cell(row++, 1).Style.Font.Bold = true; }
            for (var c = 0; c < table.Columns.Length; c++)
            {
                ws.Cell(row, c + 1).Value = table.Columns[c];
                ws.Cell(row, c + 1).Style.Font.Bold = true;
                ws.Cell(row, c + 1).Style.Fill.BackgroundColor = XLColor.FromHtml("#E8EEF7");
            }
            row++;
            for (var r = 0; r < table.Rows.Count; r++, row++)
                for (var c = 0; c < table.Columns.Length; c++)
                {
                    var cell = ws.Cell(row, c + 1);
                    if (table.Rows[r][c] is decimal d) { cell.Value = d; cell.Style.NumberFormat.Format = "#,##0.00"; }
                    else { cell.Style.NumberFormat.Format = "@"; cell.SetValue(table.Rows[r][c]?.ToString() ?? ""); }   // references stay as typed
                    if (table.Total && r == table.Rows.Count - 1) cell.Style.Font.Bold = true;
                }
            if (table.Rows.Count == 0) ws.Cell(row++, 1).Value = table.Empty;
            row++;
        }
        ws.Columns().AdjustToContents(4, Math.Max(4, row), 8, 60);
        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }
}
