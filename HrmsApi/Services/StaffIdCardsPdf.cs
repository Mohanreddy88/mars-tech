using System.Globalization;
using HrmsApi.Models;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace HrmsApi.Services;

/// <summary>One person on the staff ID card sheet, with their photo (null = initials).</summary>
public sealed record StaffCard(Employee Employee, byte[]? Photo);

/// <summary>
/// Staff ID cards (India), the partner of the student cards in <see cref="CertificatesPdf"/>: 10 per A4 page,
/// each 85.6 × 54 mm (bank-card size) with cut lines, a photo and a QR code. No identity number is printed.
/// </summary>
public static class StaffIdCardsPdf
{
    private const string Accent = "#0F766E";   // a different band from the students' navy, so the two are told apart

    static StaffIdCardsPdf() => QuestPDF.Settings.License = LicenseType.Community;

    public static byte[] Generate(CompanySettings company, IReadOnlyList<StaffCard> staff)
    {
        const float W = 85.6f, H = 54f;
        var logo = CertificatesPdf.SafeImage(company.LogoData);
        return Document.Create(doc =>
        {
            foreach (var chunk in staff.Chunk(10))
                doc.Page(page =>
                {
                    page.Size(PageSizes.A4);
                    page.MarginHorizontal(19, Unit.Millimetre);
                    page.MarginVertical(13, Unit.Millimetre);
                    page.DefaultTextStyle(x => x.FontSize(7.5f).FontFamily("Arial"));
                    page.Content().Column(col =>
                    {
                        foreach (var pair in chunk.Chunk(2))
                            col.Item().Row(r =>
                            {
                                foreach (var card in pair)
                                    r.ConstantItem(W, Unit.Millimetre).Height(H, Unit.Millimetre)
                                        .Border(0.4f).BorderColor(Colors.Grey.Lighten1)
                                        .Element(x => Card(x, company, card, logo));
                            });
                    });
                });
        }).GeneratePdf();
    }

    private static void Card(IContainer container, CompanySettings company, StaffCard card, Image? logo)
    {
        var e = card.Employee;
        var photo = CertificatesPdf.SafeImage(card.Photo);
        var phone = string.IsNullOrWhiteSpace(e.Phone) ? "" : $"{e.PhoneCountryCode} {e.Phone}".Trim();
        var qr = CertificatesPdf.Qr($"{company.NameForDisplay}\nName: {e.Name}\nStaff No: {e.EmployeeCode}\n{e.Designation}\nPhone: {phone}");

        container.Column(col =>
        {
            col.Item().Background(Accent).PaddingHorizontal(5).PaddingVertical(3).Row(r =>
            {
                if (logo != null) r.ConstantItem(18).Height(18).AlignMiddle().Image(logo).FitArea();
                r.RelativeItem().PaddingLeft(logo != null ? 4 : 0).AlignMiddle().Column(x =>
                {
                    x.Item().Text(company.NameForDisplay.ToUpperInvariant()).FontSize(8).Bold().FontColor(Colors.White).ClampLines(1);
                    if (!string.IsNullOrWhiteSpace(company.Phone))
                        x.Item().Text($"Ph: {company.Phone}").FontSize(5.5f).FontColor(Colors.White);
                });
                r.AutoItem().AlignMiddle().Text("STAFF").FontSize(7).Bold().FontColor(Colors.White);
            });

            col.Item().Padding(5).Row(r =>
            {
                r.ConstantItem(22, Unit.Millimetre).Height(28, Unit.Millimetre).Border(0.5f).BorderColor(Colors.Grey.Lighten1)
                    .Element(x =>
                    {
                        if (photo != null) x.Image(photo).FitArea();
                        else x.AlignCenter().AlignMiddle().Text(CertificatesPdf.Initials(e.Name)).FontSize(14).Bold().FontColor(Colors.Grey.Medium);
                    });

                r.RelativeItem().PaddingLeft(6).Column(x =>
                {
                    void Line(string label, string? value) => x.Item().Text(t =>
                    {
                        t.ClampLines(1);
                        t.Span($"{label}: ").SemiBold();
                        t.Span(string.IsNullOrWhiteSpace(value) ? "—" : value.Trim());
                    });
                    x.Item().Text(e.Name).FontSize(10).Bold().FontColor(Accent).ClampLines(2);
                    x.Item().PaddingBottom(2).Text(string.IsNullOrWhiteSpace(e.Designation) ? "Staff" : e.Designation).FontSize(8).SemiBold().ClampLines(1);
                    Line("Staff no", e.EmployeeCode);
                    Line("Department", e.Department?.Name);
                    Line("Joined", e.JoinDate.ToString("dd-MM-yyyy", CultureInfo.InvariantCulture));
                    Line("Mobile", phone);
                });

                r.ConstantItem(15, Unit.Millimetre).AlignBottom().Image(qr).FitWidth();
            });

            col.Item().ExtendVertical().AlignBottom().PaddingHorizontal(5).PaddingBottom(3).Row(r =>
            {
                r.RelativeItem().AlignBottom().PaddingRight(6).Text(company.Address ?? "").FontSize(6).FontColor(Colors.Grey.Darken2).ClampLines(2);
                r.ConstantItem(28, Unit.Millimetre).AlignBottom().Column(x =>
                {
                    x.Item().LineHorizontal(0.5f).LineColor(Colors.Grey.Medium);
                    x.Item().AlignCenter().Text("Principal").FontSize(6);
                });
            });
        });
    }
}
