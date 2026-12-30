using ClosedXML.Excel;
using HrmsApi.Models;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace HrmsApi.Services;

/// <summary>One table of a transport list: a heading (and a line under it), column names and rows of text.</summary>
public sealed record TransportTable(string Title, string? Subtitle, string[] Columns, List<string[]> Rows);

/// <summary>Transport lists (children by route, routes, papers) as PDF or Excel; each table starts on its own page / sheet.</summary>
public static class TransportPdf
{
    private const string Accent = "#1E3A8A";

    static TransportPdf() => QuestPDF.Settings.License = LicenseType.Community;

    public static byte[] Pdf(CompanySettings company, string heading, IReadOnlyList<TransportTable> tables, float[] widths, bool landscape) =>
        Document.Create(doc =>
        {
            foreach (var table in tables)
                doc.Page(page =>
                {
                    page.Size(landscape ? PageSizes.A4.Landscape() : PageSizes.A4);
                    page.Margin(28);
                    page.DefaultTextStyle(x => x.FontSize(9).FontFamily("Arial"));
                    page.Header().Column(col =>
                    {
                        col.Item().Element(x => CertificatesPdf.Letterhead(x, company));
                        col.Item().PaddingTop(6).AlignCenter().Text(heading.ToUpperInvariant()).FontSize(13).Bold().FontColor(Accent);
                        if (table.Title.Length > 0) col.Item().PaddingTop(3).Text(table.Title).FontSize(11).Bold();
                        if (!string.IsNullOrEmpty(table.Subtitle)) col.Item().PaddingTop(1).Text(table.Subtitle).FontColor(Colors.Grey.Darken2);
                        col.Item().PaddingBottom(6);
                    });
                    page.Content().Table(t =>
                    {
                        t.ColumnsDefinition(c => { foreach (var w in widths) c.RelativeColumn(w); });
                        t.Header(h =>
                        {
                            foreach (var name in table.Columns)
                                h.Cell().Background(Accent).PaddingVertical(4).PaddingHorizontal(5).Text(name).FontColor(Colors.White).Bold().FontSize(8.5f);
                        });
                        foreach (var row in table.Rows)
                            foreach (var cell in row)
                                t.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten1).PaddingVertical(4).PaddingHorizontal(5).Text(cell);
                        if (table.Rows.Count == 0)
                            t.Cell().ColumnSpan((uint)widths.Length).PaddingVertical(14).AlignCenter().Text("Nobody on this list yet.").FontColor(Colors.Grey.Darken1);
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
                });
        }).GeneratePdf();

    public static byte[] Excel(string heading, IReadOnlyList<TransportTable> tables)
    {
        using var wb = new XLWorkbook();
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var table in tables)
        {
            var ws = wb.AddWorksheet(SheetName(table.Title.Length > 0 ? table.Title : heading, used));
            ws.Cell(1, 1).Value = table.Title.Length > 0 ? $"{heading}: {table.Title}" : heading;
            ws.Cell(1, 1).Style.Font.Bold = true;
            if (!string.IsNullOrEmpty(table.Subtitle)) ws.Cell(2, 1).Value = table.Subtitle;
            for (var c = 0; c < table.Columns.Length; c++)
            {
                ws.Cell(3, c + 1).Value = table.Columns[c];
                ws.Cell(3, c + 1).Style.Font.Bold = true;
                ws.Cell(3, c + 1).Style.Fill.BackgroundColor = XLColor.FromHtml("#E8EEF7");
            }
            for (var r = 0; r < table.Rows.Count; r++)
                for (var c = 0; c < table.Rows[r].Length; c++)
                {
                    var cell = ws.Cell(r + 4, c + 1);
                    cell.Style.NumberFormat.Format = "@";   // phone and admission numbers stay as typed
                    cell.SetValue(table.Rows[r][c]);
                }
            ws.Columns().AdjustToContents(3, Math.Max(3, table.Rows.Count + 3), 8, 60);
            ws.SheetView.FreezeRows(3);
        }
        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }

    /// <summary>Excel sheet names: at most 31 characters, no []:*?/\, each used once.</summary>
    private static string SheetName(string name, HashSet<string> used)
    {
        var clean = new string(name.Select(c => "[]:*?/\\".Contains(c) ? ' ' : c).ToArray()).Trim().Trim('\'');
        if (clean.Length == 0) clean = "List";
        clean = clean.Length > 31 ? clean[..31].TrimEnd() : clean;
        var result = clean;
        for (var n = 2; !used.Add(result); n++) result = (clean.Length > 27 ? clean[..27] : clean) + $" {n}";
        return result;
    }
}
