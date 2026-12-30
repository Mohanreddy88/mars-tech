using HrmsApi.Models;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace HrmsApi.Services;

/// <summary>The paper passes of the gate, with a QR code the gate scans when the person leaves: A6, or an 80 mm slip.</summary>
public static class GatePdf
{
    static GatePdf() => QuestPDF.Settings.License = LicenseType.Community;

    public static byte[] Visitor(CompanySettings company, GateVisit v, byte[]? photo, string format) =>
        Paper(company, "VISITOR PASS", v.PassNo, Gate.VisitCode(v.Id), photo, format, new (string, string?)[]
        {
            ("Name", v.Name), ("From", v.From), ("To meet", v.HostName), ("Purpose", v.Purpose + (v.StudentName != null ? $" ({v.StudentName})" : "")), ("People", v.People > 1 ? $"{v.People}" : null),
            ("Vehicle", v.VehicleNo), ("Card no.", v.CardNo), ("In", $"{v.Date:dd-MM-yyyy} {SchoolClock.LocalTime(v.InAt!.Value)}")
        }, "Please wear this pass and give it back at the gate.", null);

    public static byte[] Pass(CompanySettings company, GatePass p, string format) =>
        Paper(company, p.Kind == GatePass.Child ? "GATE PASS" : "STAFF GATE PASS", p.PassNo, Gate.PassCode(p.Id), null, format, new (string, string?)[]
        {
            ("Name", p.PersonName), ("Class", p.ClassName), ("Date", $"{p.Date:dd-MM-yyyy}"), ("Reason", p.Reason),
            ("With", p.CollectorName == null ? null : $"{p.CollectorName} ({p.CollectorAs})"), ("Mobile", p.CollectorPhone), ("Allowed by", p.AllowedByName ?? p.CreatedByName),
            ("Out", p.OutAt == null ? null : SchoolClock.LocalTime(p.OutAt.Value)), ("Back by", p.WillReturn ? p.ReturnBy ?? "Coming back today" : null)
        }, null, "Signature");

    private static byte[] Paper(CompanySettings company, string title, string number, string code, byte[]? photo, string format, (string Label, string? Value)[] rows, string? foot, string? sign)
    {
        var slip = format == "thermal";
        var picture = CertificatesPdf.SafeImage(photo);
        return Document.Create(doc => doc.Page(page =>
        {
            if (slip) { page.ContinuousSize(80, Unit.Millimetre); page.Margin(4, Unit.Millimetre); }
            else { page.Size(PageSizes.A6); page.Margin(16); }
            page.DefaultTextStyle(x => x.FontSize(slip ? 8.5f : 9f).FontFamily("Arial"));
            page.Content().Column(col =>
            {
                col.Item().AlignCenter().Text(company.NameForDocuments).FontSize(11.5f).Bold();
                if (!string.IsNullOrWhiteSpace(company.Phone)) col.Item().AlignCenter().Text(company.Phone).FontColor(Colors.Grey.Darken2);
                col.Item().PaddingTop(5).PaddingBottom(5).Background("#1E3A8A").PaddingVertical(3).AlignCenter().Text(title).FontSize(11).Bold().FontColor(Colors.White);
                col.Item().Row(r =>
                {
                    r.RelativeItem().PaddingRight(8).Column(c =>
                    {
                        c.Item().PaddingBottom(3).Text(number).Bold().FontSize(9.5f);
                        foreach (var (label, value) in rows.Where(x => !string.IsNullOrWhiteSpace(x.Value)))
                            c.Item().PaddingBottom(2.5f).Text(t => { t.Span(label + ": ").FontColor(Colors.Grey.Darken2); t.Span(value).SemiBold(); });
                    });
                    r.ConstantItem(slip ? 66 : 84).Column(c =>
                    {
                        if (picture != null) c.Item().PaddingBottom(6).Image(picture).FitWidth();
                        c.Item().Image(CertificatesPdf.Qr(code)).FitWidth();
                    });
                });
                if (foot != null) col.Item().PaddingTop(8).AlignCenter().Text(foot).FontSize(8).FontColor(Colors.Grey.Darken2);
                if (sign != null) col.Item().PaddingTop(28).AlignRight().Width(110).BorderTop(0.7f).PaddingTop(2).AlignCenter().Text(sign).FontSize(8);
            });
        })).GeneratePdf();
    }
}
