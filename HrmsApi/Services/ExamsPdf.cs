using System.Globalization;
using HrmsApi.Models;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace HrmsApi.Services;

/// <summary>Everything on one child's progress card.</summary>
public sealed record ProgressCard(StudentResult Result, string ClassName, string? Father, AttendanceSummary Attendance,
    // Annual card: each exam's result, in order (null = a single exam's card)
    List<(string Exam, StudentResult Result)>? Exams);

/// <summary>One child's hall ticket.</summary>
public sealed record HallTicket(string FullName, string? Father, string? AdmissionNo, string ClassName, int? RollNo, byte[]? Photo);

/// <summary>
/// Progress cards (one A4 page per child — a single exam, or the whole year with every exam side by
/// side) and hall tickets (two per A4 page), in the school's own letterhead.
/// </summary>
public static class ExamsPdf
{
    private const string Accent = "#1E3A8A";
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    static ExamsPdf() => QuestPDF.Settings.License = LicenseType.Community;

    private static string N(decimal? v) => v == null ? "—" : v.Value.ToString("0.##", Inv);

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
                                Pair(c, "Father", card.Father ?? "—");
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

                        col.Item().PaddingTop(36).Row(row =>
                        {
                            row.RelativeItem().AlignCenter().Text("Class Teacher");
                            row.RelativeItem().AlignCenter().Text("Principal");
                            row.RelativeItem().AlignCenter().Text("Parent");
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
                c.RelativeColumn(); c.RelativeColumn(); c.RelativeColumn();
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

    /// <summary>Two hall tickets per A4 page, each with the subjects, and lines for the date and the invigilator's signature.</summary>
    public static byte[] HallTickets(CompanySettings company, Exam exam, IReadOnlyList<HallTicket> tickets, IReadOnlyList<string> subjects) =>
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
                            col.Item().Height(375).Border(1.2f).BorderColor(Accent).Padding(12)
                                .Element(x => Ticket(x, company, exam, pair[i], subjects));
                        }
                    });
                });
        }).GeneratePdf();

    private static void Ticket(IContainer container, CompanySettings company, Exam exam, HallTicket h, IReadOnlyList<string> subjects)
    {
        var photo = CertificatesPdf.SafeImage(h.Photo);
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
                    Pair(c, "Father", h.Father ?? "—");
                    Pair(c, "Class", h.ClassName + (h.RollNo != null ? $"   Roll no. {h.RollNo}" : ""));
                    Pair(c, "Admission no.", h.AdmissionNo ?? "—");
                });
                r.ConstantItem(62).Height(74).Border(0.6f).BorderColor(Colors.Grey.Lighten1).Element(x =>
                {
                    if (photo != null) x.Image(photo).FitArea();
                    else x.AlignCenter().AlignMiddle().Text("Photo").FontSize(7).FontColor(Colors.Grey.Medium);
                });
            });

            col.Item().PaddingTop(6).Table(t =>
            {
                t.ColumnsDefinition(c => { c.ConstantColumn(36); c.RelativeColumn(3); c.RelativeColumn(2); c.RelativeColumn(2); });
                foreach (var hd in new[] { "S.No", "Subject", "Date", "Invigilator's signature" })
                    t.Cell().Element(Head).Text(hd).FontColor(Colors.White).Bold().FontSize(8);
                for (var i = 0; i < subjects.Count; i++)
                {
                    t.Cell().Element(Line).Text($"{i + 1}");
                    t.Cell().Element(Line).Text(subjects[i]);
                    t.Cell().Element(Line).Text("");
                    t.Cell().Element(Line).Text("");
                }
            });

            col.Item().ExtendVertical().AlignBottom().Row(r =>
            {
                r.RelativeItem().Text("Bring this hall ticket to every exam.").FontSize(7.5f).Italic().FontColor(Colors.Grey.Darken2);
                r.ConstantItem(120).Column(c =>
                {
                    c.Item().LineHorizontal(0.5f).LineColor(Colors.Grey.Medium);
                    c.Item().AlignCenter().Text("Principal").FontSize(8);
                });
            });
        });
    }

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
