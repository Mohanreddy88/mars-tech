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
/// numbered items, date of birth and class also in words), the numbered certificates (bonafide, conduct, fee paid, date of birth),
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

    public static byte[] TransferCertificate(CompanySettings company, TransferCertificate tc, CertificateChild c, bool duplicate) =>
        TransferCertificates(company, new[] { (tc, c) }, duplicate);

    /// <summary>Several TCs in one PDF, each on its own page.</summary>
    public static byte[] TransferCertificates(CompanySettings company, IReadOnlyList<(TransferCertificate Tc, CertificateChild Child)> list, bool duplicate) =>
        Document.Create(doc => { foreach (var (tc, child) in list) TcPage(doc, company, tc, child, duplicate); }).GeneratePdf();

    private static void TcPage(IDocumentContainer doc, CompanySettings company, TransferCertificate tc, CertificateChild c, bool duplicate)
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
            ("Sex", IsBoy(s.Gender) switch { true => "Male", false => "Female", _ => "—" }),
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

        doc.Page(page =>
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
        });
    }

    // ── Bonafide, conduct, fee paid and date of birth certificates ──

    /// <summary>Numbered certificates in one PDF, each on its own page.</summary>
    public static byte[] Others(CompanySettings company, IReadOnlyList<(IssuedCertificate Certificate, CertificateDetails Details)> list, bool duplicate) =>
        Document.Create(doc =>
        {
            foreach (var (cert, d) in list)
                switch (cert.Type)
                {
                    case IssuedCertificate.Conduct:   ConductPage(doc, company, cert, d, duplicate); break;
                    case IssuedCertificate.FeePaid:   FeePage(doc, company, cert, d, duplicate); break;
                    case IssuedCertificate.BirthDate: BirthDatePage(doc, company, cert, d, duplicate); break;
                    case var t when d.Own != null:    OwnPage(doc, company, cert, d.Own, d, duplicate); break;
                    default:                          BonafidePage(doc, company, cert, d, duplicate); break;
                }
        }).GeneratePdf();

    /// <summary>Older records have "Male" / "Female" instead of "Boy" / "Girl".</summary>
    internal static bool? IsBoy(string? gender) => gender switch { "Boy" or "Male" => true, "Girl" or "Female" => false, _ => null };
    private static (string ChildOf, string His) Words(string? gender) =>
        IsBoy(gender) switch { true => ("son", "His"), false => ("daughter", "Her"), _ => ("child", "The student's") };

    /// <summary>The frame all of them share: letterhead, title, numbers and dates, the text, purpose and signature.</summary>
    private static void CertificatePage(IDocumentContainer doc, CompanySettings company, IssuedCertificate cert, CertificateDetails d, bool duplicate, string title, Action<ColumnDescriptor> body, Action<IContainer>? signatures = null) =>
        doc.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.Margin(32);
            page.DefaultTextStyle(x => x.FontSize(11).FontFamily("Arial").LineHeight(1.5f));
            page.Content().Border(1.2f).BorderColor(Accent).Padding(22).Column(col =>
            {
                col.Item().Element(x => Letterhead(x, company));
                col.Item().PaddingTop(14).AlignCenter().Text(title).FontSize(16).Bold().FontColor(Accent);
                if (duplicate || cert.IsCancelled)
                    col.Item().AlignCenter().Text(cert.IsCancelled ? "CANCELLED" : "DUPLICATE").FontSize(11).Bold().FontColor(Colors.Red.Darken2);
                col.Item().PaddingTop(4).Row(r =>
                {
                    r.RelativeItem().Text($"No.: {cert.Number}").FontSize(10);
                    r.RelativeItem().AlignCenter().Text($"Admission No.: {V(d.AdmissionNo)}").FontSize(10);
                    r.RelativeItem().AlignRight().Text($"Date: {D(cert.IssueDate)}").FontSize(10);
                });

                body(col);

                if (!string.IsNullOrWhiteSpace(cert.Purpose))
                    col.Item().PaddingTop(14).Text(t => { t.Span("This certificate is issued on request for the purpose of "); t.Span(cert.Purpose.Trim()).Bold(); t.Span("."); });

                if (signatures != null) { col.Item().PaddingTop(60).Element(signatures); return; }
                col.Item().PaddingTop(60).Row(r =>
                {
                    r.RelativeItem().Text($"Place: {Place(company)}").FontSize(10);
                    r.RelativeItem().AlignRight().Text("Signature of the Headmaster\nwith seal").FontSize(10).AlignRight();
                });
            });
        });

    /// <summary>"This is to certify that NAME, son of FATHER, is a … of this school, studying in 6th-B during the academic year 2026-27."</summary>
    private static void Opening(TextDescriptor t, IssuedCertificate cert, CertificateDetails d, string studentWord)
    {
        t.Span("This is to certify that ");
        t.Span(d.FullName.ToUpperInvariant()).Bold();
        if ((d.Father ?? d.Mother) is { } parent) { t.Span($", {Words(d.Gender).ChildOf} of "); t.Span(parent).Bold(); }
        if (d.IsActive)
        {
            t.Span($", is a {studentWord} of this school, studying in ");
            t.Span(d.ClassName ?? "—").Bold();
            t.Span($" during the academic year {cert.YearName}.");
        }
        else t.Span($", was a {studentWord} of this school from {D(d.JoinedOn)} to {D(d.LeftOn)}.");
    }

    private static void BonafidePage(IDocumentContainer doc, CompanySettings company, IssuedCertificate cert, CertificateDetails d, bool duplicate) =>
        CertificatePage(doc, company, cert, d, duplicate, "BONAFIDE & STUDY CERTIFICATE", col =>
        {
            col.Item().PaddingTop(18).Text(t =>
            {
                Opening(t, cert, d, "bonafide student");
                if (d.DateOfBirth != null)
                {
                    t.Span($" {Words(d.Gender).His} date of birth as per the school admission register is ");
                    t.Span($"{D(d.DateOfBirth)} ({IndiaSchool.DateInWords(d.DateOfBirth.Value)})").Bold();
                    t.Span(".");
                }
                t.Span(" To the best of our knowledge, the student's conduct is good.");
            });
            if (d.Years.Count == 0) return;
            col.Item().PaddingTop(14).Text("Years of study in this school").SemiBold();
            col.Item().PaddingTop(4).Table(tb =>
            {
                tb.ColumnsDefinition(cd => { cd.ConstantColumn(40); cd.RelativeColumn(); cd.RelativeColumn(); });
                tb.Cell().Element(HeadCell).Text("S.No").SemiBold();
                tb.Cell().Element(HeadCell).Text("Academic year").SemiBold();
                tb.Cell().Element(HeadCell).Text("Class").SemiBold();
                for (var i = 0; i < d.Years.Count; i++)
                {
                    tb.Cell().Element(BodyCell).Text($"{i + 1}");
                    tb.Cell().Element(BodyCell).Text(d.Years[i].Year);
                    tb.Cell().Element(BodyCell).Text(d.Years[i].ClassName);
                }
            });
        });

    private static IContainer HeadCell(IContainer x) => x.Background(Colors.Grey.Lighten3).Border(0.5f).BorderColor(Colors.Grey.Lighten1).Padding(4);
    private static IContainer BodyCell(IContainer x) => x.Border(0.5f).BorderColor(Colors.Grey.Lighten1).Padding(4);

    private static void ConductPage(IDocumentContainer doc, CompanySettings company, IssuedCertificate cert, CertificateDetails d, bool duplicate) =>
        CertificatePage(doc, company, cert, d, duplicate, "CONDUCT CERTIFICATE", col =>
        {
            col.Item().PaddingTop(24).Text(t =>
            {
                Opening(t, cert, d, "student");
                if (d.IsActive && d.JoinedOn != null) t.Span($" The student joined the school on {D(d.JoinedOn)}.");
            });
            col.Item().PaddingTop(10).Text(t =>
            {
                t.Span($"{Words(d.Gender).His} conduct and character during this period {(d.IsActive ? "have been" : "were")} ");
                t.Span((d.Conduct ?? "Good").ToUpperInvariant()).Bold();
                t.Span(", to the best of our knowledge.");
            });
        });

    private static void BirthDatePage(IDocumentContainer doc, CompanySettings company, IssuedCertificate cert, CertificateDetails d, bool duplicate) =>
        CertificatePage(doc, company, cert, d, duplicate, "DATE OF BIRTH CERTIFICATE", col =>
        {
            col.Item().PaddingTop(24).Text(t => Opening(t, cert, d, "student"));
            col.Item().PaddingTop(10).Text($"{Words(d.Gender).His} date of birth, as recorded in the school admission register, is:");
            col.Item().PaddingTop(10).Border(0.8f).BorderColor(Accent).Background("#F5F8FF").Padding(12).Column(c =>
            {
                c.Item().AlignCenter().Text(D(d.DateOfBirth)).FontSize(18).Bold().FontColor(Accent);
                if (d.DateOfBirth != null) c.Item().AlignCenter().Text(IndiaSchool.DateInWords(d.DateOfBirth.Value)).SemiBold();
            });
        });

    /// <summary>The school's own wording: as the other certificates, or a wide one with a frame (sports, merit…).</summary>
    private static void OwnPage(IDocumentContainer doc, CompanySettings company, IssuedCertificate cert, OwnCertificate own, CertificateDetails d, bool duplicate)
    {
        void Wording(TextDescriptor t) { foreach (var (text, bold) in own.Pieces()) { var span = t.Span(text); if (bold) span.Bold(); } }
        void Signatures(IContainer x) => x.Row(r =>
        {
            r.RelativeItem().AlignBottom().Text(own.SignLeft ?? $"Place: {Place(company)}").FontSize(10);
            r.RelativeItem().AlignRight().AlignBottom().Text("Signature of the Headmaster\nwith seal").FontSize(10).AlignRight();
        });
        if (!own.Landscape)
        {
            CertificatePage(doc, company, cert, d, duplicate, own.Title.ToUpperInvariant(), col => col.Item().PaddingTop(24).Text(Wording), Signatures);
            return;
        }
        var length = own.Pieces().Sum(p => p.Text.Length);
        doc.Page(page =>
        {
            page.Size(PageSizes.A4.Landscape());
            page.Margin(26);
            page.DefaultTextStyle(x => x.FontSize(11).FontFamily("Arial"));
            page.Content().Border(3).BorderColor(Accent).Padding(5).Border(0.8f).BorderColor("#C9A227").PaddingVertical(20).PaddingHorizontal(40).Decoration(body =>
            {
                body.Before().Column(col =>
                {
                    col.Item().Element(x => Letterhead(x, company));
                    col.Item().PaddingTop(16).AlignCenter().Text(own.Title.ToUpperInvariant()).FontSize(own.Title.Length > 40 ? 20 : 27).Bold().FontColor(Accent).LetterSpacing(0.06f);
                    col.Item().PaddingTop(5).AlignCenter().Width(130).LineHorizontal(1.5f).LineColor("#C9A227");
                    if (duplicate || cert.IsCancelled)
                        col.Item().PaddingTop(4).AlignCenter().Text(cert.IsCancelled ? "CANCELLED" : "DUPLICATE").FontSize(11).Bold().FontColor(Colors.Red.Darken2);
                });
                // The wording in the middle of what is left (smaller when it is long), the signatures at the bottom
                body.Content().ExtendVertical().AlignMiddle().PaddingVertical(10).ScaleToFit().Text(t =>
                {
                    t.AlignCenter();
                    t.DefaultTextStyle(x => x.FontSize(length > 900 ? 11 : length > 500 ? 14 : 18).LineHeight(length > 500 ? 1.45f : 1.8f));
                    Wording(t);
                });
                body.After().Column(col =>
                {
                    col.Item().PaddingTop(length > 500 ? 24 : 40).Element(Signatures);
                    col.Item().PaddingTop(12).Row(r =>
                    {
                        r.RelativeItem().Text($"No.: {cert.Number}").FontSize(9).FontColor(Colors.Grey.Darken2);
                        r.RelativeItem().AlignRight().Text($"Date: {D(cert.IssueDate)}").FontSize(9).FontColor(Colors.Grey.Darken2);
                    });
                });
            });
        });
    }

    private static void FeePage(IDocumentContainer doc, CompanySettings company, IssuedCertificate cert, CertificateDetails d, bool duplicate) =>
        CertificatePage(doc, company, cert, d, duplicate, "FEE PAID CERTIFICATE", col =>
        {
            var india = Countries.For(Countries.IndiaCode);
            var fees = d.Fees!;
            col.Item().PaddingTop(18).Text(t =>
            {
                Opening(t, cert, d, "student");
                t.Span($" The following fees were received by the school {(fees.Period.StartsWith("financial") ? "in" : "for")} the {fees.Period}");
                t.Span($", as per our receipts up to {D(cert.IssueDate)}.");
            });
            col.Item().PaddingTop(12).Table(tb =>
            {
                tb.ColumnsDefinition(cd => { cd.ConstantColumn(40); cd.RelativeColumn(); cd.ConstantColumn(140); });
                tb.Cell().Element(HeadCell).Text("S.No").SemiBold();
                tb.Cell().Element(HeadCell).Text("Fee").SemiBold();
                tb.Cell().Element(HeadCell).AlignRight().Text("Amount paid").SemiBold();
                for (var i = 0; i < fees.Lines.Count; i++)
                {
                    tb.Cell().Element(BodyCell).Text($"{i + 1}");
                    tb.Cell().Element(BodyCell).Text(fees.Lines[i].Name);
                    tb.Cell().Element(BodyCell).AlignRight().Text(india.Money(fees.Lines[i].Amount, true));
                }
                tb.Cell().ColumnSpan(2).Element(HeadCell).AlignRight().Text("Total").Bold();
                tb.Cell().Element(HeadCell).AlignRight().Text(india.Money(fees.Total, true)).Bold();
            });
            col.Item().PaddingTop(8).Text(t => { t.Span("In words: "); t.Span(AmountInWords.For(india, fees.Total)).SemiBold(); });
            if (fees.Receipts.Count > 0) col.Item().PaddingTop(6).Text($"Receipt nos.: {string.Join(", ", fees.Receipts)}").FontSize(9).FontColor(Colors.Grey.Darken2);
        });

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
