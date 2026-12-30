using HrmsApi.Models;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace HrmsApi.Services;

/// <summary>Labels for the books: 24 stickers (70 × 37 mm, 3 across) on an A4 sheet, each with a QR code and the accession number.</summary>
public static class LibraryPdf
{
    static LibraryPdf() => QuestPDF.Settings.License = LicenseType.Community;

    public static byte[] Labels(string school, IReadOnlyList<LibraryCopy> copies, int skip)
    {
        const float H = 37f;   // a third of the page wide
        var cells = Enumerable.Repeat<LibraryCopy?>(null, skip).Concat(copies).ToList();
        return Document.Create(doc =>
        {
            foreach (var sheet in cells.Chunk(24))
                doc.Page(page =>
                {
                    page.Size(PageSizes.A4);
                    page.MarginVertical(0.4f, Unit.Millimetre);
                    page.DefaultTextStyle(x => x.FontSize(8).FontFamily("Arial"));
                    page.Content().Column(col =>
                    {
                        foreach (var line in sheet.Chunk(3))
                            col.Item().Row(r =>
                            {
                                foreach (var c in line.Concat(Enumerable.Repeat<LibraryCopy?>(null, 3 - line.Length)))
                                {
                                    var box = r.RelativeItem().Height(H, Unit.Millimetre).Padding(4, Unit.Millimetre);
                                    if (c != null) box.Element(x => Label(x, school, c));
                                }
                            });
                    });
                });
        }).GeneratePdf();
    }

    private static void Label(IContainer container, string school, LibraryCopy c) =>
        container.Row(r =>
        {
            r.ConstantItem(24, Unit.Millimetre).AlignMiddle().Image(CertificatesPdf.Qr(Library.CopyCode(c.Id))).FitWidth();
            r.RelativeItem().PaddingLeft(5).AlignMiddle().Column(col =>
            {
                col.Item().Text(school).FontSize(6.5f).FontColor(Colors.Grey.Darken2).ClampLines(1);
                col.Item().Text(c.AccessionNo).FontSize(c.AccessionNo.Length > 12 ? 10 : 15).Bold().ClampLines(1);
                col.Item().PaddingTop(1).Text(c.Book.Title).FontSize(7.5f).ClampLines(2);
                if (c.Book.Shelf != null) col.Item().PaddingTop(1).Text($"Shelf {c.Book.Shelf}").FontSize(7).FontColor(Colors.Grey.Darken2).ClampLines(1);
            });
        });
}
