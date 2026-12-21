using System.Globalization;
using System.Security.Cryptography;
using ClosedXML.Excel;
using HrmsApi.Models;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace HrmsApi.Services;

/// <summary>The parent printed under the child's name: the father, else the mother, else a guardian.</summary>
public sealed record CardParent(string Label, string Name);

/// <summary>Everything on one child's progress card.</summary>
public sealed record ProgressCard(StudentResult Result, string ClassName, CardParent? Parent, AttendanceSummary Attendance,
    // Annual card: each exam's result, in order (null = a single exam's card)
    List<(string Exam, StudentResult Result)>? Exams);

/// <summary>One child on an empty marks list.</summary>
public sealed record BlankMarksRow(int? RollNo, string? AdmissionNo, string FullName);

/// <summary>Hall ticket codes such as "T4K7Q2": letters and digits that can't be mixed up (no 0/O, 1/I/L).</summary>
public static class HallTicketCodes
{
    private const string Chars = "ABCDEFGHJKMNPQRSTUVWXYZ23456789";
    public static string New() => new(Enumerable.Range(0, 6).Select(_ => Chars[RandomNumberGenerator.GetInt32(Chars.Length)]).ToArray());
}

/// <summary>One child's hall ticket.</summary>
public sealed record HallTicket(string FullName, CardParent? Parent, string? AdmissionNo, string ClassName, int? RollNo, byte[]? Photo, string? Code = null);

/// <summary>One subject of an exam on a class's date sheet; no date = not fixed yet.</summary>
public sealed record ExamPaper(string Subject, DateTime? Date, TimeSpan? Start, TimeSpan? End)
{
    public string DateText => Date?.ToString("dd-MM-yyyy", CultureInfo.InvariantCulture) ?? "";
    public string DayText => Date?.ToString("dddd", CultureInfo.InvariantCulture) ?? "";
    public string TimeText => Start == null ? "" : End == null ? ExamsPdf.T(Start.Value) : $"{ExamsPdf.T(Start.Value)} – {ExamsPdf.T(End.Value)}";

    /// <summary>Dated papers first, by date and time; then the rest in subject order.</summary>
    public static List<ExamPaper> InOrder(IEnumerable<ExamPaper> papers) =>
        papers.Select((p, i) => (p, i)).OrderBy(x => x.p.Date == null).ThenBy(x => x.p.Date).ThenBy(x => x.p.Start).ThenBy(x => x.i)
            .Select(x => x.p).ToList();
}

/// <summary>Classes that write an exam on the same days and times share one table of the date sheet.</summary>
public sealed record DateSheetGroup(IReadOnlyList<string> Classes, IReadOnlyList<ExamPaper> Papers);

/// <summary>
/// Progress cards (one A4 page per child — a single exam, or the whole year with every exam side by
/// side), hall tickets (two per A4 page) and date sheets, in the school's own letterhead.
/// </summary>
public static class ExamsPdf
{
    private const string Accent = "#1E3A8A";
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    static ExamsPdf() => QuestPDF.Settings.License = LicenseType.Community;

    private static string N(decimal? v) => v == null ? "—" : v.Value.ToString("0.##", Inv);

    /// <summary>A time of day as printed, e.g. "9:30 AM".</summary>
    internal static string T(TimeSpan t) => DateTime.MinValue.Add(t).ToString("h:mm tt", Inv);

    /// <summary>The exam's rules, one per line (blank lines dropped), at most <paramref name="max"/>.</summary>
    private static List<string> Rules(Exam exam, int max) =>
        (exam.Instructions ?? "").Split('\n').Select(l => l.Trim().TrimStart('-', '•', '*').Trim()).Where(l => l.Length > 0).Take(max).ToList();

    // ── Progress cards ──────────────────────────────────────────────

    public static byte[] ProgressCards(CompanySettings company, string title, string yearName, IReadOnlyList<ProgressCard> cards, IReadOnlyList<GradeBand> scale) =>
        Document.Create(doc =>
        {
            foreach (var card in cards)
                doc.Page(page =>
                {
                    page.Size(PageSizes.A4);
                    page.Margin(28);
                    page.DefaultTextStyle(x => x.FontSize(9.5f).FontFamily("Arial"));
                    page.Content().Border(1.2f).BorderColor(Accent).Padding(16).Column(col =>
                    {
                        col.Item().Element(x => CertificatesPdf.Letterhead(x, company));
                        col.Item().PaddingTop(8).AlignCenter().Text($"PROGRESS REPORT — {title.ToUpperInvariant()}").FontSize(14).Bold().FontColor(Accent);
                        col.Item().AlignCenter().Text($"Academic year {yearName}").FontSize(9).FontColor(Colors.Grey.Darken2);

                        var r = card.Result;
                        col.Item().PaddingTop(10).Row(row =>
                        {
                            row.RelativeItem().Column(c =>
                            {
                                Pair(c, "Name", r.FullName.ToUpperInvariant());
                                Pair(c, card.Parent?.Label ?? "Father", card.Parent?.Name ?? "—");
                            });
                            row.RelativeItem().Column(c =>
                            {
                                Pair(c, "Class", card.ClassName + (r.RollNo != null ? $"   Roll no. {r.RollNo}" : ""));
                                Pair(c, "Admission no.", r.AdmissionNo ?? "—");
                            });
                        });

                        col.Item().PaddingTop(10).Element(x =>
                        {
                            if (card.Exams == null) SingleTable(x, r);
                            else AnnualTable(x, r, card.Exams);
                        });

                        // Result, attendance
                        col.Item().PaddingTop(10).Table(t =>
                        {
                            t.ColumnsDefinition(c => { for (var i = 0; i < 6; i++) c.RelativeColumn(); });
                            void H(string s) => t.Cell().Element(Head).Text(s).FontColor(Colors.White).Bold().FontSize(8.5f);
                            void V(string s) => t.Cell().Element(Cell).AlignCenter().Text(s).Bold();
                            H("Percentage"); H("Grade"); H("GPA"); H("Rank"); H("Working days"); H("Days present");
                            V(r.Percent == null ? "—" : $"{N(r.Percent)}%");
                            V(r.Grade ?? "—");
                            V(N(r.Gpa));
                            V(r.Rank?.ToString() ?? "—");
                            V(card.Attendance.WorkingDays.ToString());
                            V(card.Attendance.WorkingDays == 0 ? "—" : $"{card.Attendance.PresentDays} ({N(card.Attendance.Percent)}%)");
                        });
                        if (!r.Complete)
                            col.Item().PaddingTop(3).Text("Some marks are not entered yet: the result is not final.").FontSize(8).Italic().FontColor(Colors.Red.Darken2);

                        col.Item().PaddingTop(10).Text("Class teacher's remarks").SemiBold();
                        col.Item().Border(0.6f).BorderColor(Colors.Grey.Lighten1).MinHeight(42).Padding(6)
                            .Text(r.Remark ?? (r.Grade != null ? scale.FirstOrDefault(b => b.Grade == r.Grade)?.Remark ?? "" : ""));

                        col.Item().PaddingTop(8).Row(row =>
                        {
                            row.RelativeItem().AlignCenter().AlignBottom().Text("Class Teacher");
                            row.RelativeItem().Element(x => PrincipalSign(x, company, 46));
                            row.RelativeItem().AlignCenter().AlignBottom().Text("Parent");
                        });

                        col.Item().ExtendVertical().AlignBottom().Column(g =>
                        {
                            g.Item().Text("Grade scale").FontSize(8).SemiBold();
                            g.Item().Text(string.Join("   ", scale.OrderByDescending(b => b.MinPercent).Select((b, i) =>
                            {
                                var upper = i == 0 ? 100 : scale.OrderByDescending(x => x.MinPercent).ElementAt(i - 1).MinPercent - 1;
                                return $"{b.Grade}: {N(b.MinPercent)}–{N(upper)}% ({N(b.GradePoint)})";
                            }))).FontSize(7.5f).FontColor(Colors.Grey.Darken2);
                        });
                    });
                });
        }).GeneratePdf();

    private static void SingleTable(IContainer container, StudentResult r) =>
        container.Table(t =>
        {
            t.ColumnsDefinition(c => { c.RelativeColumn(4); c.RelativeColumn(); c.RelativeColumn(); c.RelativeColumn(); c.RelativeColumn(); c.RelativeColumn(); });
            foreach (var h in new[] { "Subject", "Max", "Marks", "%", "Grade", "Grade point" })
                t.Cell().Element(Head).Text(h).FontColor(Colors.White).Bold().FontSize(8.5f);
            foreach (var s in r.Subjects)
            {
                t.Cell().Element(Cell).Text(s.Subject);
                t.Cell().Element(Cell).AlignCenter().Text(N(s.MaxMarks));
                t.Cell().Element(Cell).AlignCenter().Text(s.Absent ? "AB" : N(s.Marks));
                t.Cell().Element(Cell).AlignCenter().Text(N(s.Percent));
                t.Cell().Element(Cell).AlignCenter().Text(s.Grade ?? "—").Bold();
                t.Cell().Element(Cell).AlignCenter().Text(N(s.GradePoint));
            }
            t.Cell().Element(Total).Text("Total").Bold();
            t.Cell().Element(Total).AlignCenter().Text(N(r.MaxTotal)).Bold();
            t.Cell().Element(Total).AlignCenter().Text(N(r.Total)).Bold();
            t.Cell().Element(Total).AlignCenter().Text(N(r.Percent)).Bold();
            t.Cell().Element(Total).AlignCenter().Text(r.Grade ?? "—").Bold();
            t.Cell().Element(Total).AlignCenter().Text(r.Gpa == null ? "—" : $"GPA {N(r.Gpa)}").Bold();
        });

    private static void AnnualTable(IContainer container, StudentResult overall, List<(string Exam, StudentResult Result)> exams) =>
        container.Table(t =>
        {
            t.ColumnsDefinition(c =>
            {
                c.RelativeColumn(3);
                foreach (var _ in exams) c.RelativeColumn();
                c.RelativeColumn(1.5f); c.RelativeColumn(); c.RelativeColumn();
            });
            t.Cell().Element(Head).Text("Subject").FontColor(Colors.White).Bold().FontSize(8);
            foreach (var (name, res) in exams)
                t.Cell().Element(Head).AlignCenter().Text($"{name}\n/{N(res.Subjects.FirstOrDefault()?.MaxMarks)}").FontColor(Colors.White).Bold().FontSize(8);
            foreach (var h in new[] { "Total", "%", "Grade" })
                t.Cell().Element(Head).AlignCenter().Text(h).FontColor(Colors.White).Bold().FontSize(8);

            for (var i = 0; i < overall.Subjects.Count; i++)
            {
                var s = overall.Subjects[i];
                t.Cell().Element(Cell).Text(s.Subject);
                foreach (var (_, res) in exams)
                {
                    var e = res.Subjects[i];
                    t.Cell().Element(Cell).AlignCenter().Text(e.Absent ? "AB" : e.Marks == null ? "—" : $"{N(e.Marks)} {e.Grade}").FontSize(8.5f);
                }
                t.Cell().Element(Cell).AlignCenter().Text($"{N(s.Marks)}/{N(s.MaxMarks)}").FontSize(8.5f);
                t.Cell().Element(Cell).AlignCenter().Text(N(s.Percent));
                t.Cell().Element(Cell).AlignCenter().Text(s.Grade ?? "—").Bold();
            }
            t.Cell().Element(Total).Text("Total").Bold();
            foreach (var (_, res) in exams)
                t.Cell().Element(Total).AlignCenter().Text(res.Percent == null ? "—" : $"{N(res.Percent)}% {res.Grade}").Bold().FontSize(8.5f);
            t.Cell().Element(Total).AlignCenter().Text($"{N(overall.Total)}/{N(overall.MaxTotal)}").Bold().FontSize(8.5f);
            t.Cell().Element(Total).AlignCenter().Text(N(overall.Percent)).Bold();
            t.Cell().Element(Total).AlignCenter().Text(overall.Grade ?? "—").Bold();
        });

    // ── Hall tickets ────────────────────────────────────────────────

    /// <summary>
    /// Two hall tickets per A4 page: the child, the exam centre and reporting time, each subject with its
    /// date and time from the date sheet (blank lines where none is set) and a box for the invigilator's
    /// signature, the exam's rules and the principal's signature / school seal.
    /// </summary>
    public static byte[] HallTickets(CompanySettings company, Exam exam, IReadOnlyList<HallTicket> tickets, IReadOnlyList<ExamPaper> papers) =>
        Document.Create(doc =>
        {
            foreach (var pair in tickets.Chunk(2))
                doc.Page(page =>
                {
                    page.Size(PageSizes.A4);
                    page.Margin(24);
                    page.DefaultTextStyle(x => x.FontSize(9).FontFamily("Arial"));
                    page.Content().Column(col =>
                    {
                        for (var i = 0; i < pair.Length; i++)
                        {
                            if (i > 0)
                                col.Item().PaddingVertical(8).LineHorizontal(0.6f).LineColor(Colors.Grey.Medium);
                            // Many subjects plus long rules shrink a little rather than spill over
                            col.Item().Height(375).Border(1.2f).BorderColor(Accent).Padding(12).ScaleToFit()
                                .Element(x => Ticket(x, company, exam, pair[i], papers));
                        }
                    });
                });
        }).GeneratePdf();

    private static void Ticket(IContainer container, CompanySettings company, Exam exam, HallTicket h, IReadOnlyList<ExamPaper> papers)
    {
        var photo = CertificatesPdf.SafeImage(h.Photo);
        var rules = Rules(exam, 6);
        container.Column(col =>
        {
            col.Item().Element(x => CertificatesPdf.Letterhead(x, company));
            col.Item().PaddingTop(5).AlignCenter().Text($"HALL TICKET — {exam.Name}").FontSize(12).Bold().FontColor(Accent);
            if (exam.StartDate != null)
                col.Item().AlignCenter().Text($"{exam.StartDate:dd-MM-yyyy}{(exam.EndDate != null && exam.EndDate != exam.StartDate ? $" to {exam.EndDate:dd-MM-yyyy}" : "")}").FontSize(8.5f);

            col.Item().PaddingTop(6).Row(r =>
            {
                r.RelativeItem().Column(c =>
                {
                    Pair(c, "Name", h.FullName.ToUpperInvariant());
                    Pair(c, h.Parent?.Label ?? "Father", h.Parent?.Name ?? "—");
                    Pair(c, "Class", h.ClassName + (h.RollNo != null ? $"   Roll no. {h.RollNo}" : ""));
                    Pair(c, "Admission no.", h.AdmissionNo ?? "—");
                    if (!string.IsNullOrWhiteSpace(exam.Centre)) Pair(c, "Exam centre", exam.Centre!);
                    if (exam.ReportingTime != null) Pair(c, "Reporting time", T(exam.ReportingTime.Value));
                });
                r.ConstantItem(62).Height(74).Border(0.6f).BorderColor(Colors.Grey.Lighten1).Element(x =>
                {
                    if (photo != null) x.Image(photo).FitArea();
                    else x.AlignCenter().AlignMiddle().Text("Photo").FontSize(7).FontColor(Colors.Grey.Medium);
                });
            });

            var withTimes = papers.Any(p => p.Start != null);
            col.Item().PaddingTop(6).Table(t =>
            {
                t.ColumnsDefinition(c =>
                {
                    c.ConstantColumn(30); c.RelativeColumn(3); c.RelativeColumn(2.4f);
                    if (withTimes) c.RelativeColumn(2.2f);
                    c.RelativeColumn(2);
                });
                var heads = withTimes ? new[] { "S.No", "Subject", "Date", "Time", "Teacher's initial" } : new[] { "S.No", "Subject", "Date", "Teacher's initial" };
                foreach (var hd in heads)
                    t.Cell().Element(Head).Text(hd).FontColor(Colors.White).Bold().FontSize(8);
                for (var i = 0; i < papers.Count; i++)
                {
                    var p = papers[i];
                    t.Cell().Element(Line).Text($"{i + 1}");
                    t.Cell().Element(Line).Text(p.Subject);
                    t.Cell().Element(Line).Text(p.Date == null ? "" : $"{p.DateText} ({p.Date:ddd})").FontSize(8.5f);
                    if (withTimes) t.Cell().Element(Line).Text(p.TimeText).FontSize(8.5f);
                    t.Cell().Element(Line).Text("");
                }
            });

            if (rules.Count > 0)
                col.Item().PaddingTop(5).Column(c =>
                {
                    c.Item().Text("Instructions").FontSize(7.5f).SemiBold();
                    foreach (var (rule, i) in rules.Select((x, i) => (x, i)))
                        c.Item().Text($"{i + 1}. {rule}").FontSize(7f).FontColor(Colors.Grey.Darken3);
                });

            col.Item().ExtendVertical().AlignBottom().Row(r =>
            {
                r.RelativeItem().AlignBottom().Column(c =>
                {
                    if (!string.IsNullOrEmpty(h.Code))
                        c.Item().Text(t => { t.Span("Ticket code: ").FontSize(8).FontColor(Colors.Grey.Darken2); t.Span(h.Code).FontSize(10).Bold().LetterSpacing(0.08f); });
                    if (rules.Count == 0) c.Item().Text("Bring this hall ticket to every exam.").FontSize(7.5f).Italic().FontColor(Colors.Grey.Darken2);
                });
                r.ConstantItem(150).Element(x => PrincipalSign(x, company, 40));
            });
        });
    }

    // ── Date sheet ──────────────────────────────────────────────────

    /// <summary>
    /// The exam's date sheet on A4: one table per group of classes that write on the same days and times
    /// (date, day, subject, time), the reporting time, centre and rules, and the principal's signature.
    /// </summary>
    public static byte[] DateSheet(CompanySettings company, Exam exam, string yearName, IReadOnlyList<DateSheetGroup> groups) =>
        Document.Create(doc =>
            doc.Page(page =>
            {
                page.Size(PageSizes.A4);
                page.Margin(30);
                page.DefaultTextStyle(x => x.FontSize(9.5f).FontFamily("Arial"));
                page.Header().Column(col =>
                {
                    col.Item().Element(x => CertificatesPdf.Letterhead(x, company));
                    col.Item().PaddingTop(8).AlignCenter().Text($"DATE SHEET — {exam.Name.ToUpperInvariant()}").FontSize(14).Bold().FontColor(Accent);
                    col.Item().AlignCenter().Text($"Academic year {yearName}").FontSize(9).FontColor(Colors.Grey.Darken2);
                    var info = new List<string>();
                    if (exam.ReportingTime != null) info.Add($"Reporting time: {T(exam.ReportingTime.Value)}");
                    if (!string.IsNullOrWhiteSpace(exam.Centre)) info.Add($"Centre: {exam.Centre}");
                    if (info.Count > 0) col.Item().PaddingTop(2).AlignCenter().Text(string.Join("     ", info)).FontSize(9).SemiBold();
                    col.Item().PaddingBottom(6);
                });
                page.Content().Column(col =>
                {
                    foreach (var g in groups)
                        col.Item().PaddingTop(8).ShowEntire().Column(block =>
                        {
                            block.Item().PaddingBottom(3).Text(text =>
                            {
                                text.Span(g.Classes.Count == 1 ? "Class " : "Classes ").FontColor(Colors.Grey.Darken2);
                                text.Span(string.Join(", ", g.Classes)).Bold().FontColor(Accent);
                            });
                            var withTimes = g.Papers.Any(p => p.Start != null);
                            block.Item().Table(t =>
                            {
                                t.ColumnsDefinition(c =>
                                {
                                    c.RelativeColumn(2); c.RelativeColumn(2); c.RelativeColumn(3.5f);
                                    if (withTimes) c.RelativeColumn(2.5f);
                                });
                                foreach (var hd in withTimes ? new[] { "Date", "Day", "Subject", "Time" } : new[] { "Date", "Day", "Subject" })
                                    t.Cell().Element(Head).Text(hd).FontColor(Colors.White).Bold().FontSize(8.5f);
                                foreach (var p in g.Papers)
                                {
                                    t.Cell().Element(Cell).Text(p.DateText);
                                    t.Cell().Element(Cell).Text(p.DayText);
                                    t.Cell().Element(Cell).Text(p.Subject).SemiBold();
                                    if (withTimes) t.Cell().Element(Cell).Text(p.TimeText);
                                }
                            });
                        });

                    // The rules with the principal's signature beside them (kept together, so the signature
                    // never ends up alone on a page of its own)
                    var rules = Rules(exam, 15);
                    col.Item().PaddingTop(14).ShowEntire().Row(row =>
                    {
                        row.RelativeItem().Column(c =>
                        {
                            if (rules.Count == 0) return;
                            c.Item().Text("Instructions").SemiBold();
                            foreach (var (rule, i) in rules.Select((x, i) => (x, i)))
                                c.Item().PaddingTop(1).Text($"{i + 1}. {rule}").FontSize(8.5f);
                        });
                        row.ConstantItem(16);
                        row.ConstantItem(170).AlignBottom().Element(x => PrincipalSign(x, company, 46));
                    });
                });
                page.Footer().AlignCenter().Text(t =>
                {
                    t.DefaultTextStyle(x => x.FontSize(7.5f).FontColor(Colors.Grey.Darken1));
                    t.Span("Page "); t.CurrentPageNumber(); t.Span(" of "); t.TotalPages();
                });
            })).GeneratePdf();

    /// <summary>The principal's signature (and the school seal beside it) above a line and "Principal".</summary>
    private static void PrincipalSign(IContainer container, CompanySettings company, float height)
    {
        var sign = CertificatesPdf.SafeImage(company.PrincipalSignatureData);
        var seal = CertificatesPdf.SafeImage(company.SchoolSealData);
        container.Column(c =>
        {
            c.Item().Height(height).Row(r =>
            {
                if (seal != null) r.ConstantItem(height).AlignBottom().Image(seal).FitArea();
                r.RelativeItem().AlignCenter().AlignBottom().Element(x =>
                {
                    if (sign != null) x.Height(height * 0.8f).Image(sign).FitArea();
                });
            });
            c.Item().LineHorizontal(0.5f).LineColor(Colors.Grey.Medium);
            c.Item().AlignCenter().Text("Principal").FontSize(8);
        });
    }

    // ── Empty marks list ────────────────────────────────────────────

    /// <summary>
    /// The empty marks list for teachers (A4; landscape when there are many subjects): the school, exam,
    /// class and class teacher, then one row per child — roll no., admission no., name — and an empty box
    /// per subject (its maximum marks in the heading), with lines for the teacher's and checker's signatures.
    /// </summary>
    public static byte[] BlankMarks(CompanySettings company, Exam exam, string className, string? teacher,
        IReadOnlyList<(string Name, decimal Max)> subjects, IReadOnlyList<BlankMarksRow> rows) =>
        Document.Create(doc =>
            doc.Page(page =>
            {
                page.Size(subjects.Count > 4 ? PageSizes.A4.Landscape() : PageSizes.A4);
                page.Margin(28);
                page.DefaultTextStyle(x => x.FontSize(9.5f).FontFamily("Arial"));
                page.Header().Column(col =>
                {
                    col.Item().Element(x => CertificatesPdf.Letterhead(x, company));
                    col.Item().PaddingTop(6).AlignCenter().Text($"MARKS LIST — {exam.Name.ToUpperInvariant()}").FontSize(13).Bold().FontColor(Accent);
                    col.Item().PaddingTop(4).PaddingBottom(6).Row(r =>
                    {
                        r.RelativeItem().Text(t => { t.Span("Class: ").FontColor(Colors.Grey.Darken2); t.Span(className).Bold(); });
                        r.RelativeItem().AlignCenter().Text(t =>
                        {
                            t.Span(subjects.Count == 1 ? "Subject: " : "Subjects: ").FontColor(Colors.Grey.Darken2);
                            t.Span(subjects.Count == 1 ? subjects[0].Name : $"{subjects.Count}").Bold();
                        });
                        r.RelativeItem().AlignRight().Text(t => { t.Span("Teacher: ").FontColor(Colors.Grey.Darken2); t.Span(teacher ?? "________________").Bold(); });
                    });
                });
                page.Content().Table(t =>
                {
                    t.ColumnsDefinition(c =>
                    {
                        c.ConstantColumn(32); c.ConstantColumn(62); c.RelativeColumn(subjects.Count > 1 ? 2.6f : 3);
                        foreach (var _ in subjects) c.RelativeColumn(subjects.Count > 1 ? 1 : 1.4f);
                        if (subjects.Count == 1) c.RelativeColumn(2);
                    });
                    t.Header(h =>
                    {
                        h.Cell().Element(Head).Text("Roll").FontColor(Colors.White).Bold().FontSize(8.5f);
                        h.Cell().Element(Head).Text("Adm. no.").FontColor(Colors.White).Bold().FontSize(8.5f);
                        h.Cell().Element(Head).Text("Student").FontColor(Colors.White).Bold().FontSize(8.5f);
                        foreach (var s in subjects)
                            h.Cell().Element(Head).AlignCenter().Text($"{s.Name}\n(max {s.Max:0.##})").FontColor(Colors.White).Bold().FontSize(8);
                        if (subjects.Count == 1) h.Cell().Element(Head).Text("Remarks").FontColor(Colors.White).Bold().FontSize(8.5f);
                    });
                    foreach (var r in rows)
                    {
                        t.Cell().Element(BlankLine).Text(r.RollNo?.ToString() ?? "");
                        t.Cell().Element(BlankLine).Text(r.AdmissionNo ?? "").FontSize(8.5f);
                        t.Cell().Element(BlankLine).Text(r.FullName);
                        foreach (var _ in subjects) t.Cell().Element(BlankLine).Text("");
                        if (subjects.Count == 1) t.Cell().Element(BlankLine).Text("");
                    }
                });
                page.Footer().Column(col =>
                {
                    col.Item().PaddingTop(18).Row(r =>
                    {
                        r.RelativeItem().Text("Teacher's signature: ____________________").FontSize(9);
                        r.RelativeItem().AlignCenter().Text("Date: ______________").FontSize(9);
                        r.RelativeItem().AlignRight().Text("Checked by: ____________________").FontSize(9);
                    });
                    col.Item().PaddingTop(6).AlignRight().Text(t =>
                    {
                        t.Span("Page ").FontSize(7.5f).FontColor(Colors.Grey.Darken1);
                        t.CurrentPageNumber().FontSize(7.5f).FontColor(Colors.Grey.Darken1);
                        t.Span(" of ").FontSize(7.5f).FontColor(Colors.Grey.Darken1);
                        t.TotalPages().FontSize(7.5f).FontColor(Colors.Grey.Darken1);
                    });
                });
            })).GeneratePdf();

    /// <summary>The same empty marks list as an Excel sheet, for a teacher to fill in on the computer.</summary>
    public static byte[] BlankMarksExcel(Exam exam, string className, string? teacher,
        IReadOnlyList<(string Name, decimal Max)> subjects, IReadOnlyList<BlankMarksRow> rows)
    {
        using var wb = new XLWorkbook();
        var ws = wb.AddWorksheet("Marks");
        ws.Cell(1, 1).Value = $"{exam.Name} — marks list, {className}" + (teacher != null ? $" (teacher: {teacher})" : "");
        ws.Cell(1, 1).Style.Font.Bold = true;
        var headers = new List<string> { "Roll", "Admission No", "Student" };
        headers.AddRange(subjects.Select(s => $"{s.Name} (max {s.Max:0.##})"));
        if (subjects.Count == 1) headers.Add("Remarks");
        for (var c = 0; c < headers.Count; c++)
        {
            var cell = ws.Cell(3, c + 1);
            cell.Value = headers[c];
            cell.Style.Font.Bold = true;
            cell.Style.Fill.BackgroundColor = XLColor.FromHtml("#E8EEF7");
        }
        var row = 4;
        foreach (var r in rows)
        {
            if (r.RollNo != null) ws.Cell(row, 1).Value = r.RollNo.Value;
            ws.Cell(row, 2).Value = r.AdmissionNo ?? "";
            ws.Cell(row, 3).Value = r.FullName;
            row++;
        }
        var table = ws.Range(3, 1, Math.Max(3, row - 1), headers.Count);
        table.Style.Border.InsideBorder = XLBorderStyleValues.Thin;
        table.Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
        ws.Columns().AdjustToContents();
        ws.Column(3).Width = Math.Max(ws.Column(3).Width, 24);
        for (var c = 4; c <= headers.Count; c++) ws.Column(c).Width = Math.Max(ws.Column(c).Width, 14);
        ws.SheetView.FreezeRows(3);
        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }

    private static IContainer BlankLine(IContainer c) => c.Border(0.5f).BorderColor(Colors.Grey.Medium).MinHeight(22).PaddingVertical(4).PaddingHorizontal(4);

    // ── Shared ──────────────────────────────────────────────────────

    private static void Pair(ColumnDescriptor c, string key, string value) =>
        c.Item().PaddingVertical(1).Row(r =>
        {
            r.ConstantItem(80).Text(key).FontSize(8.5f).FontColor(Colors.Grey.Darken1);
            r.RelativeItem().Text(value).Bold();
        });

    private static IContainer Head(IContainer c) => c.Background(Accent).PaddingVertical(4).PaddingHorizontal(5);
    private static IContainer Cell(IContainer c) => c.BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).PaddingVertical(4).PaddingHorizontal(5);
    private static IContainer Total(IContainer c) => c.Background(Colors.Grey.Lighten4).BorderBottom(0.8f).BorderColor(Accent).PaddingVertical(4).PaddingHorizontal(5);
    private static IContainer Line(IContainer c) => c.Border(0.5f).BorderColor(Colors.Grey.Lighten1).PaddingVertical(5).PaddingHorizontal(4);
}
