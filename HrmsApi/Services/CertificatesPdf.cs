using System.Globalization;
using HrmsApi.Models;
using QRCoder;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace HrmsApi.Services;

/// <summary>A child's details printed on certificates and ID cards (from the child, the admission form and the parents).</summary>
public sealed record CertificateChild(
    Student Student, StudentAdmission? Admission, SchoolClass? Class, string? Father, string? Mother,
    string? Phone, int? RollNo, byte[]? Photo);

/// <summary>One year of study for the study certificate: "2025-26", "5th".</summary>
public sealed record StudyYear(string Year, string ClassName);

/// <summary>
/// Indian school certificates as PDFs: the Transfer Certificate (Telangana record-sheet layout,
/// numbered items, date of birth and class also in words), the Bonafide &amp; Study Certificate,
/// and student ID cards (10 per A4 sheet, CR80 card size, photo and QR code).
/// </summary>
public static class CertificatesPdf
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private const string Accent = "#1E3A8A";

    static CertificatesPdf() => QuestPDF.Settings.License = LicenseType.Community;

    private static string D(DateTime? d) => d?.ToString("dd-MM-yyyy", Inv) ?? "—";
    private static string V(string? s) => string.IsNullOrWhiteSpace(s) ? "—" : s.Trim();

    // ── Transfer Certificate ────────────────────────────────────────

    public static byte[] TransferCertificate(CompanySettings company, TransferCertificate tc, CertificateChild c, bool duplicate)
    {
        var s = c.Student; var a = c.Admission;
        var dob = s.DateOfBirth;
        var items = new (string label, string value)[]
        {
            ("Name of the School", company.NameForDocuments),
            ("Name of the Pupil (in capitals)", s.FullName.ToUpperInvariant()),
            ("Name of the Father", V(c.Father)),
            ("Name of the Mother", V(c.Mother)),
            ("Nationality and Religion", $"{V(a?.Nationality ?? "Indian")}, {V(a?.Religion)}"),
            ("Caste / Community (whether SC, ST or BC)", a?.Category == null ? "—" : a.Category + (string.IsNullOrWhiteSpace(a.SubCaste) ? "" : $" ({a.SubCaste})")),
            ("Date of Birth (in figures and words)", dob == null ? "—" : $"{D(dob)}  ({IndiaSchool.DateInWords(dob.Value)})"),
            ("Sex", s.Gender switch { "Boy" => "Male", "Girl" => "Female", _ => "—" }),
            ("Personal marks of identification", $"(a) {V(a?.IdentificationMark1)}\n(b) {V(a?.IdentificationMark2)}"),
            ("Date of admission and class admitted to", $"{D(s.JoinedOn)}, {V(a?.AdmittedClass)}"),
            ("Class in which the pupil was studying at the time of leaving (in words)",
                $"{tc.ClassAtLeaving} ({IndiaSchool.StandardInWords(tc.ClassAtLeaving)})"),
            ("Medium of instruction", V(c.Class?.Medium)),
            ("Whether qualified for promotion to a higher class", tc.Promotion),
            ("Whether the pupil has paid all the fees due to the school", tc.FeesPaid ? "Yes" : "No"),
            ("Whether the pupil was in receipt of any scholarship or concession", V(tc.Concession ?? "No")),
            ("Date on which the pupil actually left the school", D(tc.LeavingDate)),
            ("Reason for leaving", tc.Reason),
            ("Conduct", tc.Conduct),
            ("PEN (UDISE+) / APAAR ID", $"{V(a?.Pen)} / {V(a?.ApaarId)}"),
            ("Date of issue of the certificate", D(tc.IssueDate)),
            ("Remarks", V(tc.Remarks)),
        };

        return Document.Create(doc => doc.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.Margin(32);
            page.DefaultTextStyle(x => x.FontSize(10).FontFamily("Arial"));
            page.Content().Border(1.2f).BorderColor(Accent).Padding(18).Column(col =>
            {
                col.Item().Element(x => Letterhead(x, company));
                col.Item().PaddingTop(10).AlignCenter().Text("TRANSFER CERTIFICATE").FontSize(16).Bold().FontColor(Accent).LetterSpacing(0.05f);
                if (duplicate || tc.IsCancelled)
                    col.Item().AlignCenter().Text(tc.IsCancelled ? "CANCELLED" : "DUPLICATE").FontSize(11).Bold().FontColor(Colors.Red.Darken2);

                col.Item().PaddingTop(10).Row(r =>
                {
                    r.RelativeItem().Text(t => { t.Span("T.C. No.: ").SemiBold(); t.Span(tc.TcNo); });
                    r.RelativeItem().AlignCenter().Text(t => { t.Span("Admission No.: ").SemiBold(); t.Span(V(s.AdmissionNo)); });
                    r.RelativeItem().AlignRight().Text(t => { t.Span("Child Info ID: ").SemiBold(); t.Span(V(a?.ChildInfoId)); });
                });

                col.Item().PaddingTop(10).Table(t =>
                {
                    t.ColumnsDefinition(cd => { cd.ConstantColumn(24); cd.RelativeColumn(5); cd.ConstantColumn(10); cd.RelativeColumn(6); });
                    for (var i = 0; i < items.Length; i++)
                    {
                        var (label, value) = items[i];
                        IContainer Cell(IContainer x) => x.BorderBottom(0.4f).BorderColor(Colors.Grey.Lighten2).PaddingVertical(5);
                        t.Cell().Element(Cell).Text($"{i + 1}.");
                        t.Cell().Element(Cell).Text(label);
                        t.Cell().Element(Cell).Text(":");
                        t.Cell().Element(Cell).Text(value).SemiBold();
                    }
                });

                col.Item().PaddingTop(16).Text("Certified that the above information is in accordance with the school admission register.").Italic().FontSize(9);
                col.Item().PaddingTop(46).Row(r =>
                {
                    r.RelativeItem().Column(x => { x.Item().Text($"Place: {Place(company)}"); x.Item().Text($"Date: {D(tc.IssueDate)}"); });
                    r.RelativeItem().AlignCenter().AlignBottom().Text("Signature of the Class Teacher");
                    r.RelativeItem().AlignRight().AlignBottom().Text("Signature of the Headmaster\nwith seal").AlignRight();
                });
            });
        })).GeneratePdf();
    }

    // ── Bonafide & Study Certificate ────────────────────────────────

    public static byte[] Bonafide(CompanySettings company, CertificateChild c, IReadOnlyList<StudyYear> years, string currentYear, string? purpose, DateTime today)
    {
        var s = c.Student; var a = c.Admission;
        var (childOf, his) = s.Gender switch { "Boy" => ("son", "His"), "Girl" => ("daughter", "Her"), _ => ("child", "The student's") };
        var parent = c.Father ?? c.Mother;
        var className = c.Class?.Name;

        return Document.Create(doc => doc.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.Margin(32);
            page.DefaultTextStyle(x => x.FontSize(11).FontFamily("Arial").LineHeight(1.5f));
            page.Content().Border(1.2f).BorderColor(Accent).Padding(22).Column(col =>
            {
                col.Item().Element(x => Letterhead(x, company));
                col.Item().PaddingTop(14).AlignCenter().Text("BONAFIDE & STUDY CERTIFICATE").FontSize(16).Bold().FontColor(Accent);
                col.Item().PaddingTop(4).Row(r =>
                {
                    r.RelativeItem().Text($"Admission No.: {V(s.AdmissionNo)}").FontSize(10);
                    r.RelativeItem().AlignRight().Text($"Date: {D(today)}").FontSize(10);
                });

                col.Item().PaddingTop(18).Text(t =>
                {
                    t.Span("This is to certify that ");
                    t.Span(s.FullName.ToUpperInvariant()).Bold();
                    if (parent != null) { t.Span($", {childOf} of "); t.Span(parent).Bold(); }
                    if (s.IsActive)
                    {
                        t.Span(", is a bonafide student of this school, studying in ");
                        t.Span(className ?? "—").Bold();
                        t.Span($" during the academic year {currentYear}.");
                    }
                    else
                    {
                        t.Span($", was a bonafide student of this school from {D(s.JoinedOn)} to {D(a?.LeftOn)}.");
                    }
                    if (s.DateOfBirth != null)
                    {
                        t.Span($" {his} date of birth as per the school admission register is ");
                        t.Span($"{D(s.DateOfBirth)} ({IndiaSchool.DateInWords(s.DateOfBirth.Value)})").Bold();
                        t.Span(".");
                    }
                    t.Span(" To the best of our knowledge, the student's conduct is good.");
                });

                if (years.Count > 0)
                {
                    col.Item().PaddingTop(14).Text("Years of study in this school").SemiBold();
                    col.Item().PaddingTop(4).Table(tb =>
                    {
                        tb.ColumnsDefinition(cd => { cd.ConstantColumn(40); cd.RelativeColumn(); cd.RelativeColumn(); });
                        IContainer H(IContainer x) => x.Background(Colors.Grey.Lighten3).Border(0.5f).BorderColor(Colors.Grey.Lighten1).Padding(4);
                        IContainer C(IContainer x) => x.Border(0.5f).BorderColor(Colors.Grey.Lighten1).Padding(4);
                        tb.Cell().Element(H).Text("S.No").SemiBold();
                        tb.Cell().Element(H).Text("Academic year").SemiBold();
                        tb.Cell().Element(H).Text("Class").SemiBold();
                        for (var i = 0; i < years.Count; i++)
                        {
                            tb.Cell().Element(C).Text($"{i + 1}");
                            tb.Cell().Element(C).Text(years[i].Year);
                            tb.Cell().Element(C).Text(years[i].ClassName);
                        }
                    });
                }

                if (!string.IsNullOrWhiteSpace(purpose))
                    col.Item().PaddingTop(14).Text(t => { t.Span("This certificate is issued on request for the purpose of "); t.Span(purpose.Trim()).Bold(); t.Span("."); });

                col.Item().PaddingTop(60).Row(r =>
                {
                    r.RelativeItem().Text($"Place: {Place(company)}").FontSize(10);
                    r.RelativeItem().AlignRight().Text("Signature of the Headmaster\nwith seal").FontSize(10).AlignRight();
                });
            });
        })).GeneratePdf();
    }

    // ── ID cards ────────────────────────────────────────────────────

    /// <summary>10 cards per A4 page (2 × 5), each 85.6 × 54 mm (bank-card size) with cut lines.</summary>
    public static byte[] IdCards(CompanySettings company, IReadOnlyList<CertificateChild> children, string yearName)
    {
        const float W = 85.6f, H = 54f;
        var logo = SafeImage(company.LogoData);
        var pages = children.Chunk(10).ToList();

        return Document.Create(doc =>
        {
            foreach (var chunk in pages)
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
                                foreach (var child in pair)
                                    r.ConstantItem(W, Unit.Millimetre).Height(H, Unit.Millimetre)
                                        .Border(0.4f).BorderColor(Colors.Grey.Lighten1)
                                        .Element(x => Card(x, company, child, logo, yearName));
                            });
                    });
                });
        }).GeneratePdf();
    }

    private static void Card(IContainer container, CompanySettings company, CertificateChild c, Image? logo, string yearName)
    {
        var s = c.Student;
        var photo = SafeImage(c.Photo);
        var qr = Qr($"{company.NameForDisplay}\nName: {s.FullName}\nAdm No: {s.AdmissionNo}\nClass: {c.Class?.Name}\nPhone: {c.Phone}");

        container.Column(col =>
        {
            // Band with the school's name
            col.Item().Background(Accent).PaddingHorizontal(5).PaddingVertical(3).Row(r =>
            {
                if (logo != null) r.ConstantItem(18).Height(18).AlignMiddle().Image(logo).FitArea();
                r.RelativeItem().PaddingLeft(logo != null ? 4 : 0).AlignMiddle().Column(x =>
                {
                    x.Item().Text(company.NameForDisplay.ToUpperInvariant()).FontSize(8).Bold().FontColor(Colors.White);
                    if (!string.IsNullOrWhiteSpace(company.Phone))
                        x.Item().Text($"Ph: {company.Phone}").FontSize(5.5f).FontColor(Colors.White);
                });
                r.AutoItem().AlignMiddle().Text($"ID {yearName}").FontSize(6).FontColor(Colors.White);
            });

            col.Item().Padding(5).Row(r =>
            {
                // Photo (or the initials)
                r.ConstantItem(22, Unit.Millimetre).Height(28, Unit.Millimetre).Border(0.5f).BorderColor(Colors.Grey.Lighten1)
                    .Element(x =>
                    {
                        if (photo != null) x.Image(photo).FitArea();
                        else x.AlignCenter().AlignMiddle().Text(Initials(s.FullName)).FontSize(14).Bold().FontColor(Colors.Grey.Medium);
                    });

                r.RelativeItem().PaddingLeft(6).Column(x =>
                {
                    x.Item().Text(s.FullName).FontSize(10).Bold().FontColor(Accent);
                    x.Item().PaddingTop(2).Text(t => { t.Span("Class: ").SemiBold(); t.Span(c.Class?.Name ?? "—"); if (c.RollNo != null) { t.Span("   Roll: ").SemiBold(); t.Span($"{c.RollNo}"); } });
                    x.Item().Text(t => { t.Span("Adm. No: ").SemiBold(); t.Span(V(s.AdmissionNo)); });
                    x.Item().Text(t => { t.Span("D.O.B: ").SemiBold(); t.Span(D(s.DateOfBirth)); });
                    x.Item().Text(t => { t.Span("Blood group: ").SemiBold(); t.Span(V(c.Admission?.BloodGroup)); });
                    x.Item().Text(t => { t.Span("Father: ").SemiBold(); t.Span(V(c.Father ?? c.Mother)); });
                    x.Item().Text(t => { t.Span("Mobile: ").SemiBold(); t.Span(Mobile(c.Phone)); });
                });

                r.ConstantItem(15, Unit.Millimetre).AlignBottom().Image(qr).FitWidth();
            });

            var address = string.Join(", ", new[] { c.Admission?.AddressLine, c.Admission?.Village, c.Admission?.PinCode }.Where(v => !string.IsNullOrWhiteSpace(v)));
            col.Item().ExtendVertical().AlignBottom().PaddingHorizontal(5).PaddingBottom(3).Row(r =>
            {
                r.RelativeItem().AlignBottom().Text(address.Length > 0 ? $"Address: {address}" : "").FontSize(6).FontColor(Colors.Grey.Darken2).ClampLines(2);
                r.ConstantItem(28, Unit.Millimetre).AlignBottom().Column(x =>
                {
                    x.Item().LineHorizontal(0.5f).LineColor(Colors.Grey.Medium);
                    x.Item().AlignCenter().Text("Principal").FontSize(6);
                });
            });
        });
    }

    // ── Shared ──────────────────────────────────────────────────────

    internal static void Letterhead(IContainer container, CompanySettings company)
    {
        var logo = SafeImage(company.LogoData);
        container.BorderBottom(1).BorderColor(Accent).PaddingBottom(8).Row(r =>
        {
            if (logo != null) r.ConstantItem(60).Height(60).Image(logo).FitArea();
            r.RelativeItem().AlignCenter().AlignMiddle().Column(c =>
            {
                c.Item().AlignCenter().Text(company.NameForDocuments.ToUpperInvariant()).FontSize(17).Bold().FontColor(Accent);
                if (!string.IsNullOrWhiteSpace(company.Address)) c.Item().AlignCenter().Text(company.Address).FontSize(9);
                if (!string.IsNullOrWhiteSpace(company.SchoolUdiseCode)) c.Item().AlignCenter().Text($"UDISE Code: {company.SchoolUdiseCode}").FontSize(8.5f).SemiBold();
                var contact = string.Join("   ", new[] { company.Phone, company.Website }.Where(v => !string.IsNullOrWhiteSpace(v)));
                if (contact.Length > 0) c.Item().AlignCenter().Text(contact).FontSize(8.5f).FontColor(Colors.Grey.Darken2);
            });
            if (logo != null) r.ConstantItem(60);   // keeps the name centred
        });
    }

    /// <summary>The town for "Place:": the last part of the address without its PIN ("…, Hyderabad - 500072" → "Hyderabad").</summary>
    private static string Place(CompanySettings company)
    {
        var last = company.Address?.Split(',', StringSplitOptions.RemoveEmptyEntries).LastOrDefault()?.Trim() ?? "";
        last = System.Text.RegularExpressions.Regex.Replace(last, @"[\s\-–]*\d{6}$", "").Trim();
        return last.Length == 0 ? "____________" : last;
    }

    /// <summary>"+919876543210" → "+91 98765 43210".</summary>
    private static string Mobile(string? phone) =>
        phone is { Length: 13 } && phone.StartsWith("+91") ? $"+91 {phone[3..8]} {phone[8..]}" : V(phone);

    internal static string Initials(string name) =>
        string.Concat(name.Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(2).Select(w => char.ToUpperInvariant(w[0])));

    internal static byte[] Qr(string text)
    {
        using var gen = new QRCodeGenerator();
        using var data = gen.CreateQrCode(text, QRCodeGenerator.ECCLevel.M);
        return new PngByteQRCode(data).GetGraphic(8);
    }

    /// <summary>The picture, or null when it can't be read (a damaged upload never stops the PDF).</summary>
    internal static Image? SafeImage(byte[]? bytes)
    {
        if (bytes == null || bytes.Length == 0) return null;
        try { return Image.FromBinaryData(bytes); }
        catch { return null; }
    }
}
