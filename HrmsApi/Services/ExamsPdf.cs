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

/// <summary>The child's details printed on the progress card: date of birth, "Boy"/"Girl", home address.</summary>
public sealed record CardChild(DateTime? DateOfBirth, string? Gender, string? Address);

/// <summary>One bar of the progress chart: an exam of the year, the child's GPA in it and passed / failed (null = not complete).</summary>
public sealed record ChartBar(string Label, decimal? Gpa, bool? Passed);

/// <summary>Everything on one child's progress card.</summary>
public sealed record ProgressCard(StudentResult Result, string ClassName, CardParent? Parent, AttendanceSummary Attendance,
    // Annual card: each exam's result, in order (null = a single exam's card)
    List<(string Exam, StudentResult Result)>? Exams,
    CardChild? Child = null,
    // The progress chart: the year's exams up to this one (annual card: all of them)
    IReadOnlyList<ChartBar>? Chart = null);

/// <summary>One child on an empty marks list.</summary>
public sealed record BlankMarksRow(int? RollNo, string? AdmissionNo, string FullName);

/// <summary>Hall ticket codes such as "T4K7Q2": letters and digits that can't be mixed up (no 0/O, 1/I/L).</summary>
public static class HallTicketCodes
{
    private const string Chars = "ABCDEFGHJKMNPQRSTUVWXYZ23456789";
    public static string New() => new(Enumerable.Range(0, 6).Select(_ => Chars[RandomNumberGenerator.GetInt32(Chars.Length)]).ToArray());
}

/// <summary>One child's hall ticket.</summary>
public sealed record HallTicket(string FullName, CardParent? Parent, string? AdmissionNo, string ClassName, int? RollNo, byte[]? Photo, string? Code = null,
    DateTime? DateOfBirth = null);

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

    /// <summary>
    /// Progress cards, one A4 page per child, in the "Statement of Performance" layout Telangana schools use:
    /// the child's details, the marks (FA / SA parts when the exam has internal marks; "*" = failed, "#" = not added
    /// to the total), a progress chart (GPA in each exam of the year so far, the pass line, P / F underneath),
    /// overall grade and attendance, class teacher's and principal's remarks, the parent's acknowledgement with
    /// the address, and the grade scale. <paramref name="exam"/> is the exam of a single card (null = annual card);
    /// <paramref name="shares"/> = each exam's share (%) of the annual result (null = marks added up).
    /// </summary>
    public static byte[] ProgressCards(CompanySettings company, string title, string yearName, IReadOnlyList<ProgressCard> cards,
        IReadOnlyList<GradeBand> scale, Exam? exam = null, string? section = null, decimal passPercent = ExamResults.DefaultPassPercent,
        IReadOnlyList<decimal>? shares = null) =>
        Document.Create(doc =>
        {
            var today = SchoolClock.Today.ToString("dd/MM/yyyy", Inv);
            var bands = scale.OrderByDescending(b => b.MinPercent).ToList();
            var maxGp = bands.Count == 0 ? 10 : Math.Max(1, bands.Max(b => b.GradePoint));
            foreach (var card in cards)
                doc.Page(page =>
                {
                    page.Size(PageSizes.A4);
                    page.Margin(22);
                    page.DefaultTextStyle(x => x.FontSize(8.5f).FontFamily("Arial"));
                    // A very full card (many subjects and areas) is printed a little smaller, never on a second page
                    page.Content().Border(1.2f).BorderColor(Accent).Padding(12).ScaleToFit().Column(col =>
                    {
                        var r = card.Result;
                        col.Item().Element(x => CertificatesPdf.Letterhead(x, company));
                        col.Item().PaddingTop(4).AlignCenter().Text("STATEMENT OF PERFORMANCE").FontSize(13).Bold().FontColor(Accent).LetterSpacing(0.04f);
                        col.Item().Row(row =>
                        {
                            row.RelativeItem();
                            row.RelativeItem(3).AlignCenter().Text(title.Contains(yearName) ? title.ToUpperInvariant() : $"{title.ToUpperInvariant()} ({yearName})").FontSize(11).Bold();
                            row.RelativeItem().AlignRight().AlignBottom().Text(t => { t.Span("Date: ").SemiBold(); t.Span(today); });
                        });

                        // The child
                        col.Item().PaddingTop(5).Border(0.8f).BorderColor(Colors.Grey.Darken1).Padding(5).Table(t =>
                        {
                            t.ColumnsDefinition(c => { c.ConstantColumn(78); c.RelativeColumn(3); c.ConstantColumn(52); c.RelativeColumn(2); c.ConstantColumn(62); c.RelativeColumn(2); });
                            void P(string label, string value)
                            {
                                t.Cell().PaddingVertical(1.5f).Text(label + " :").FontSize(8);
                                t.Cell().PaddingVertical(1.5f).Text(value).Bold();
                            }
                            P("Student name", r.FullName.ToUpperInvariant());
                            P("Class", card.ClassName.ToUpperInvariant());
                            P("Section", $"{(string.IsNullOrWhiteSpace(section) ? "—" : section.ToUpperInvariant())}     Roll no. : {r.RollNo?.ToString() ?? "—"}");
                            P($"{card.Parent?.Label ?? "Father"}'s name", card.Parent?.Name.ToUpperInvariant() ?? "—");
                            P("Admn. no.", r.AdmissionNo ?? "—");
                            P("Date of birth", card.Child?.DateOfBirth?.ToString("dd/MM/yyyy", Inv) ?? "—");
                        });

                        // Marks and the progress chart
                        var chart = card.Chart ?? Array.Empty<ChartBar>();
                        if (card.Exams == null)
                        {
                            // Table and chart share one set of heights, so the chart's result band sits on the TOTAL row
                            var rows = new CardRows(r.Subjects.Count);
                            col.Item().PaddingTop(6).Row(row =>
                            {
                                row.RelativeItem(62).Element(x => SingleTable(x, r, exam, rows));
                                row.ConstantItem(8);
                                row.RelativeItem(38).Element(x => ChartBox(x, chart, maxGp, passPercent, rows.Head, rows.Body, rows.Total));
                            });
                        }
                        else
                        {
                            col.Item().PaddingTop(6).Element(x => AnnualTable(x, r, card.Exams, shares));
                            if (shares != null)
                                col.Item().PaddingTop(2).Text("Each subject's yearly result: " + string.Join(" + ", card.Exams.Select((e, i) => (e.Exam, share: shares[i]))
                                    .Where(x => x.share > 0).Select(x => $"{x.Exam} {N(x.share)}%")) + ".").FontSize(7).Italic();
                            col.Item().PaddingTop(6).Element(x => ChartBox(x, chart, maxGp, passPercent, 18, r.Areas is { Count: > 0 } ? 78 : 104, 26));
                        }
                        if (!r.Complete)
                            col.Item().PaddingTop(2).Text("Some marks are not entered yet: the result is not final.").FontSize(7.5f).Italic().FontColor(Colors.Red.Darken2);

                        var areas = r.Areas ?? new();
                        if (areas.Count > 0) col.Item().PaddingTop(5).Element(x => AreaTable(x, areas));
                        // A card with many areas has a little less room for the hand-written remarks
                        var remarkHeight = areas.Count == 0 ? 80 : 58;

                        // Overall grade, attendance
                        var overallRemark = r.Grade == null ? "" : r.Passed == false ? "NEEDS TO IMPROVE"
                            : (bands.FirstOrDefault(b => b.Grade == r.Grade)?.Remark ?? "").ToUpperInvariant();
                        col.Item().PaddingTop(6).Row(row =>
                        {
                            row.RelativeItem().Table(t =>
                            {
                                t.ColumnsDefinition(c => { c.RelativeColumn(); c.RelativeColumn(); c.RelativeColumn(2); });
                                foreach (var h in new[] { "Overall grade", "Marks %", "Remarks" })
                                    t.Cell().Element(Box).AlignCenter().Text(h.ToUpperInvariant()).FontSize(7.5f).SemiBold();
                                t.Cell().Element(Box).AlignCenter().Text(r.Grade ?? "—").FontSize(10).Bold();
                                t.Cell().Element(Box).AlignCenter().Text(r.Percent == null ? "—" : $"{N(r.Percent)}%").Bold();
                                t.Cell().Element(Box).AlignCenter().Text(overallRemark == "" ? "—" : overallRemark).Bold();
                            });
                            row.ConstantItem(12);
                            row.RelativeItem().Table(t =>
                            {
                                t.ColumnsDefinition(c => { c.RelativeColumn(2.2f); c.RelativeColumn(); c.RelativeColumn(1.3f); });
                                var a = card.Attendance;
                                t.Cell().Element(Box).Text("NO. OF WORKING DAYS").FontSize(7.5f).SemiBold();
                                t.Cell().Element(Box).AlignCenter().Text(a.WorkingDays.ToString()).Bold();
                                t.Cell().Element(Box).AlignCenter().Text("PERCENTAGE").FontSize(7.5f).SemiBold();
                                t.Cell().Element(Box).Text("NO. OF DAYS PRESENT").FontSize(7.5f).SemiBold();
                                t.Cell().Element(Box).AlignCenter().Text(a.WorkingDays == 0 ? "—" : a.PresentDays.ToString()).Bold();
                                t.Cell().Element(Box).AlignCenter().Text(a.Percent == null ? "—" : N(a.Percent)).Bold();
                            });
                        });
                        col.Item().PaddingTop(3).Text("NOTE: \"*\" INDICATES FAIL AND \"#\" MARKED SUBJECT MARKS ARE NOT ADDED IN TOTALS.")
                            .FontSize(7).Bold().Italic();

                        // Remarks: class teacher, principal
                        col.Item().PaddingTop(5).Row(row =>
                        {
                            row.RelativeItem().Element(x => Panel(x, "Remarks", remarkHeight, c =>
                            {
                                c.Item().Text(r.Remark ?? "").Italic();
                                c.Item().ExtendVertical().AlignBottom().Text("CLASS TEACHER").FontSize(7.5f);
                            }));
                            row.ConstantItem(12);
                            row.RelativeItem().Element(x => Panel(x, "Remarks", remarkHeight, c => c.Item().ExtendVertical().AlignBottom().AlignRight()
                                .Width(150).Element(s => PrincipalSign(s, company, 34))));
                        });

                        // Parent's acknowledgement, address
                        var child = card.Child?.Gender switch { "Boy" or "Male" => "Son", "Girl" or "Female" => "Daughter", _ => "Ward" };
                        var reference = string.Join("/", new[]
                        {
                            card.ClassName + (string.IsNullOrWhiteSpace(section) ? "" : $"-{section}"), r.AdmissionNo,
                            r.RollNo?.ToString(), exam?.Name ?? title
                        }.Where(s => !string.IsNullOrWhiteSpace(s))).ToUpperInvariant();
                        col.Item().PaddingTop(5).Row(row =>
                        {
                            row.RelativeItem().Element(x => Panel(x, "Acknowledgement", 66, c =>
                            {
                                c.Item().Text(t => { t.Span("REF : ").SemiBold(); t.Span(reference).Bold(); });
                                c.Item().PaddingTop(2).PaddingLeft(28).Text($"Reviewed the marks list of our {child}").Italic();
                                c.Item().PaddingLeft(28).Text(r.FullName.ToUpperInvariant()).Bold();
                                c.Item().ExtendVertical().AlignBottom().Row(x =>
                                {
                                    x.RelativeItem().Text("DATE :").FontSize(7.5f);
                                    x.RelativeItem().AlignRight().Text("PARENT").FontSize(7.5f);
                                });
                            }));
                            row.ConstantItem(12);
                            row.RelativeItem().Element(x => Panel(x, "Address", 66, c =>
                            {
                                c.Item().Text(card.Parent?.Name.ToUpperInvariant() ?? "").Bold();
                                c.Item().Text(card.Child?.Address ?? "");
                            }));
                        });

                        // The grade scale, in two halves side by side
                        col.Item().PaddingTop(6).Element(x => GradeScale(x, bands));
                    });
                });
        }).GeneratePdf();

    /// <summary>A box with a dark heading bar ("REMARKS", "ADDRESS" …) and room to write.</summary>
    private static void Panel(IContainer container, string heading, float height, Action<ColumnDescriptor> body) =>
        container.Border(0.8f).BorderColor(Colors.Grey.Darken1).Column(c =>
        {
            c.Item().Background(Colors.Grey.Darken3).PaddingVertical(2.5f).AlignCenter().Text(heading.ToUpperInvariant()).FontColor(Colors.White).Bold().FontSize(8);
            c.Item().Height(height).Padding(5).Column(body);
        });

    private static IContainer Box(IContainer c) => c.Border(0.6f).BorderColor(Colors.Grey.Darken1).PaddingVertical(3).PaddingHorizontal(4);

    /// <summary>
    /// One exam's marks: Subject, Max, (FA x% and SA y% when the exam has internal marks, else Marks), Total,
    /// Grade, Grade point; "*" after a failed subject's total, "#" after a subject not added to the totals.
    /// </summary>
    /// <summary>
    /// Fixed heights of the single-exam marks table (two header rows, one row per subject, the TOTAL row); the progress
    /// chart beside it uses the same three heights so the two line up.
    /// </summary>
    private sealed record CardRows(int Subjects)
    {
        public const float HeadRow = 15;
        public float Head => HeadRow * 2;
        // Few subjects get taller rows so the chart keeps room to read (at least 126 points of plot)
        public float Row => Subjects <= 8 ? Math.Max(21, 126f / Math.Max(1, Subjects)) : Subjects <= 11 ? 17 : 14;
        public float Body => Row * Math.Max(1, Subjects);
        public float Total => 26;
    }

    private static void SingleTable(IContainer container, StudentResult r, Exam? exam, CardRows rows)
    {
        var split = r.Subjects.Any(s => s.InternalMax != null);
        var ip = exam?.InternalPercent ?? 0;
        var (inLabel, wrLabel) = exam?.Kind == Exam.Summative ? ($"FA {ip}%", $"SA {100 - ip}%") : ($"Int. {ip}%", $"Wri. {100 - ip}%");
        IContainer H(IContainer c) => c.Background(Colors.Grey.Darken3).Border(0.4f).BorderColor(Colors.White).PaddingHorizontal(2).AlignCenter().AlignMiddle();
        IContainer C(IContainer c) => c.Height(rows.Row).BorderVertical(0.5f).BorderColor(Colors.Grey.Darken1).PaddingHorizontal(3).AlignMiddle();
        IContainer T(IContainer c) => c.Height(rows.Total).Border(0.6f).BorderColor(Colors.Grey.Darken1).Background(Colors.Grey.Lighten4).PaddingHorizontal(3).AlignMiddle();
        container.Border(0.8f).BorderColor(Colors.Grey.Darken1).Table(t =>
        {
            t.ColumnsDefinition(c =>
            {
                c.RelativeColumn(3.2f); c.RelativeColumn();
                if (split) { c.RelativeColumn(); c.RelativeColumn(); }
                c.RelativeColumn(1.1f); c.RelativeColumn(); c.RelativeColumn();
            });
            t.Header(h =>
            {
                void Head(string s, uint span = 1, uint cols = 1) =>
                    h.Cell().RowSpan(span).ColumnSpan(cols).Height(CardRows.HeadRow * span).Element(H).Text(s).FontColor(Colors.White).Bold().FontSize(7.5f).ClampLines(2);
                Head("SUBJECT", 2);
                Head("MARKS SCORED", 1, split ? 4u : 2u);
                Head("GRADE", 2); Head("GRADE POINT", 2);
                Head("MAX");
                if (split) { Head(inLabel); Head(wrLabel); }
                Head("TOTAL");
            });
            foreach (var s in r.Subjects)
            {
                t.Cell().Element(C).Text(s.Subject.ToUpperInvariant() + (s.CountsInTotal ? "" : " #")).SemiBold().ClampLines(1);
                t.Cell().Element(C).AlignCenter().Text(N(s.MaxMarks));
                if (split)
                {
                    t.Cell().Element(C).AlignCenter().Text(s.Absent ? "AB" : N(s.Internal));
                    t.Cell().Element(C).AlignCenter().Text(s.Absent ? "AB" : N(s.Written));
                }
                t.Cell().Element(C).AlignCenter().Text((s.Absent ? "AB" : N(s.Marks)) + (s.Failed ? "*" : "")).SemiBold()
                    .FontColor(s.Failed ? Colors.Red.Darken3 : Colors.Black);
                t.Cell().Element(C).AlignCenter().Text(s.Grade ?? "—").Bold();
                t.Cell().Element(C).AlignCenter().Text(N(s.GradePoint));
            }
            var counted = r.Subjects.Where(s => s.CountsInTotal).ToList();
            t.Cell().Element(T).AlignCenter().Text("TOTAL").Bold();
            t.Cell().Element(T).AlignCenter().Text(N(r.MaxTotal)).Bold();
            if (split)
            {
                t.Cell().Element(T).AlignCenter().Text(N(counted.Sum(s => s.Internal ?? 0))).Bold();
                t.Cell().Element(T).AlignCenter().Text(N(counted.Sum(s => s.Written ?? 0))).Bold();
            }
            t.Cell().Element(T).AlignCenter().Text(N(r.Total)).Bold();
            t.Cell().Element(T).AlignCenter().Text("G.P.A").Bold();
            t.Cell().Element(T).AlignCenter().Text(N(r.Gpa)).Bold();
        });
    }

    /// <summary>
    /// "Progress chart": a bar per exam with the child's GPA (blue = passed, orange = failed a subject, grey = marks not
    /// all in), the pass line (the pass percentage of the top grade point, e.g. 35% → 3.5 of 10) and, in a band at the
    /// bottom, each exam's name with its result (P or F) under its own bar. No grid lines. Beside one exam's marks the
    /// heading, plot and band have the table's heading, subject rows and TOTAL row heights.
    /// </summary>
    private static void ChartBox(IContainer container, IReadOnlyList<ChartBar> bars, decimal maxGp, decimal passPercent,
        float headHeight, float plotHeight, float bandHeight) =>
        container.Border(0.8f).BorderColor(Colors.Grey.Darken1).Column(c =>
        {
            c.Item().Height(headHeight).Background(Colors.Grey.Darken3).AlignCenter().AlignMiddle()
                .Text("PROGRESS CHART (G.P.A)").FontColor(Colors.White).Bold().FontSize(7.5f);
            c.Item().Height(plotHeight + bandHeight)
                .Svg(size => ChartSvg(size.Width, size.Height, bars, maxGp, maxGp * passPercent / 100, bandHeight));
        });

    internal static string ChartSvg(float w, float h, IReadOnlyList<ChartBar> bars, decimal maxGp, decimal passGp, float band = 26)
    {
        static string F(double v) => v.ToString("0.##", Inv);
        const string Pass = "#1E3A8A", Fail = "#EA580C", Open = "#9CA3AF";
        const float left = 18, right = 6, top = 10;
        var baseY = h - band - 3;
        var ch = baseY - top;
        var cw = w - left - right;
        double Y(decimal v) => baseY - (double)(Math.Clamp(v, 0, maxGp) / maxGp) * ch;
        var sb = new System.Text.StringBuilder(
            $"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"{F(w)}\" height=\"{F(h)}\" viewBox=\"0 0 {F(w)} {F(h)}\" font-family=\"Arial\">");

        // Scale numbers only (every 2 points out of 10), the two axes
        var step = maxGp <= 10 ? 2m : Math.Ceiling(maxGp / 5);
        for (var v = 0m; v <= maxGp; v += step)
            sb.Append($"<text x=\"{F(left - 3)}\" y=\"{F(Y(v) + 2)}\" font-size=\"6\" text-anchor=\"end\" fill=\"#374151\">{v.ToString("0", Inv)}</text>");
        sb.Append($"<line x1=\"{F(left)}\" y1=\"{F(top - 4)}\" x2=\"{F(left)}\" y2=\"{F(baseY)}\" stroke=\"#6B7280\" stroke-width=\"0.7\"/>");
        sb.Append($"<line x1=\"{F(left)}\" y1=\"{F(baseY)}\" x2=\"{F(w - right)}\" y2=\"{F(baseY)}\" stroke=\"#6B7280\" stroke-width=\"0.7\"/>");

        // The pass line: below it F, above it P
        var py = Y(passGp);
        sb.Append($"<line x1=\"{F(left)}\" y1=\"{F(py)}\" x2=\"{F(w - right)}\" y2=\"{F(py)}\" stroke=\"#374151\" stroke-width=\"0.6\" stroke-dasharray=\"3,2\"/>");
        sb.Append($"<text x=\"{F(w - right - 1)}\" y=\"{F(py - 2)}\" font-size=\"5.5\" text-anchor=\"end\" fill=\"#374151\">PASS {F((double)passGp)}</text>");

        // The result band (lines up with the TOTAL row)
        var by = h - band;
        sb.Append($"<rect x=\"0\" y=\"{F(by)}\" width=\"{F(w)}\" height=\"{F(band)}\" fill=\"#F3F4F6\"/>");
        sb.Append($"<line x1=\"0\" y1=\"{F(by)}\" x2=\"{F(w)}\" y2=\"{F(by)}\" stroke=\"#6B7280\" stroke-width=\"0.6\"/>");
        var labelY = by + band * 0.38;
        var chipH = Math.Min(10f, band * 0.4f);
        var chipY = by + band * 0.5;
        sb.Append($"<text x=\"2\" y=\"{F(labelY)}\" font-size=\"4.5\" fill=\"#374151\">EXAM</text>");
        sb.Append($"<text x=\"2\" y=\"{F(chipY + chipH * 0.72)}\" font-size=\"4.5\" fill=\"#374151\">RESULT</text>");

        var n = Math.Max(1, bars.Count);
        var slot = cw / n;
        var barW = Math.Min(slot * 0.45f, 24);
        var labelSize = slot < 30 ? 5.5f : 6.5f;
        for (var i = 0; i < bars.Count; i++)
        {
            var b = bars[i];
            var cx = left + slot * i + slot / 2;
            var colour = b.Passed == false ? Fail : b.Passed == true ? Pass : Open;
            if (b.Gpa != null)
            {
                var y = Y(b.Gpa.Value);
                sb.Append($"<rect x=\"{F(cx - barW / 2)}\" y=\"{F(y)}\" width=\"{F(barW)}\" height=\"{F(baseY - y)}\" fill=\"{colour}\"/>");
                sb.Append($"<text x=\"{F(cx)}\" y=\"{F(y - 2)}\" font-size=\"6.5\" font-weight=\"bold\" text-anchor=\"middle\" fill=\"#111827\">{b.Gpa.Value.ToString("0.0", Inv)}</text>");
            }
            var label = System.Security.SecurityElement.Escape(b.Label.Length > 10 ? b.Label[..10] : b.Label);
            sb.Append($"<text x=\"{F(cx)}\" y=\"{F(labelY)}\" font-size=\"{F(labelSize)}\" font-weight=\"bold\" text-anchor=\"middle\" fill=\"#111827\">{label}</text>");
            if (b.Passed == null)
                sb.Append($"<text x=\"{F(cx)}\" y=\"{F(chipY + chipH * 0.75)}\" font-size=\"7\" text-anchor=\"middle\" fill=\"#6B7280\">—</text>");
            else
            {
                const float chipW = 14;
                sb.Append($"<rect x=\"{F(cx - chipW / 2)}\" y=\"{F(chipY)}\" width=\"{F(chipW)}\" height=\"{F(chipH)}\" rx=\"1.5\" fill=\"{colour}\"/>");
                sb.Append($"<text x=\"{F(cx)}\" y=\"{F(chipY + chipH * 0.75)}\" font-size=\"{F(chipH * 0.8)}\" font-weight=\"bold\" text-anchor=\"middle\" fill=\"#FFFFFF\">{(b.Passed.Value ? "P" : "F")}</text>");
            }
        }
        if (bars.Count == 0)
            sb.Append($"<text x=\"{F(left + cw / 2)}\" y=\"{F(top + ch / 2)}\" font-size=\"7\" text-anchor=\"middle\" fill=\"#6B7280\">No results yet</text>");
        sb.Append("</svg>");
        return sb.ToString();
    }

    /// <summary>Co-curricular grades (Art, Sports, Behaviour …), four to a row.</summary>
    private static void AreaTable(IContainer container, IReadOnlyList<AreaGrade> areas) =>
        container.Border(0.8f).BorderColor(Colors.Grey.Darken1).Column(c =>
        {
            c.Item().Background(Colors.Grey.Darken3).PaddingVertical(2).AlignCenter().Text("CO-CURRICULAR GRADES").FontColor(Colors.White).Bold().FontSize(7.5f);
            c.Item().Table(t =>
            {
                t.ColumnsDefinition(d => { for (var i = 0; i < 4; i++) { d.RelativeColumn(3); d.RelativeColumn(); } });
                IContainer B(IContainer x) => x.Border(0.4f).BorderColor(Colors.Grey.Lighten1).PaddingVertical(2).PaddingHorizontal(4);
                foreach (var a in areas)
                {
                    t.Cell().Element(B).Text(a.Area).FontSize(8).ClampLines(1);
                    t.Cell().Element(B).AlignCenter().Text(a.Grade).FontSize(8).Bold();
                }
            });
        });

    /// <summary>"Grade point explanation": grade, marks percentage (e.g. "91 to 100") and grade point, in two halves.</summary>
    private static void GradeScale(IContainer container, List<GradeBand> bands)
    {
        var rows = bands.Select((b, i) => (b.Grade, Range: $"{N(b.MinPercent)} to {N(i == 0 ? 100 : bands[i - 1].MinPercent - 1)}", Gp: N(b.GradePoint))).ToList();
        var half = (rows.Count + 1) / 2;
        IContainer H(IContainer c) => c.Background(Colors.Grey.Lighten3).Border(0.5f).BorderColor(Colors.Grey.Darken1).PaddingVertical(2).AlignCenter();
        IContainer C(IContainer c) => c.Border(0.5f).BorderColor(Colors.Grey.Lighten1).PaddingVertical(1.5f).AlignCenter();
        container.Border(0.8f).BorderColor(Colors.Grey.Darken1).Column(col =>
        {
            col.Item().Background(Colors.Grey.Darken3).PaddingVertical(2.5f).AlignCenter().Text("GRADE POINT EXPLANATION").FontColor(Colors.White).Bold().FontSize(8);
            col.Item().Padding(4).Row(row =>
            {
                foreach (var (part, i) in new[] { rows.Take(half).ToList(), rows.Skip(half).ToList() }.Select((p, i) => (p, i)))
                {
                    if (i > 0) row.ConstantItem(10);
                    row.RelativeItem().Table(t =>
                    {
                        t.ColumnsDefinition(c => { c.RelativeColumn(); c.RelativeColumn(1.6f); c.RelativeColumn(); });
                        foreach (var h in new[] { "GRADE", "MARKS PERCENTAGE", "GRADE POINTS" })
                            t.Cell().Element(H).Text(h).FontSize(7).SemiBold();
                        foreach (var x in part)
                        {
                            t.Cell().Element(C).Text(x.Grade).FontSize(7.5f).SemiBold();
                            t.Cell().Element(C).Text(x.Range).FontSize(7.5f);
                            t.Cell().Element(C).Text(x.Gp).FontSize(7.5f);
                        }
                    });
                }
            });
        });
    }

    private static void AnnualTable(IContainer container, StudentResult overall, List<(string Exam, StudentResult Result)> exams,
        IReadOnlyList<decimal>? shares) =>
        container.Table(t =>
        {
            t.ColumnsDefinition(c =>
            {
                c.RelativeColumn(3);
                foreach (var _ in exams) c.RelativeColumn();
                c.RelativeColumn(1.5f); c.RelativeColumn(); c.RelativeColumn();
            });
            t.Cell().Element(Head).Text("Subject").FontColor(Colors.White).Bold().FontSize(8);
            foreach (var ((name, res), i) in exams.Select((e, i) => (e, i)))
                t.Cell().Element(Head).AlignCenter().Text($"{name}\n/{N(res.Subjects.FirstOrDefault()?.MaxMarks)}{(shares == null ? "" : $" ({N(shares[i])}%)")}").FontColor(Colors.White).Bold().FontSize(8);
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
    /// Two hall tickets per A4 page, each: the school's letterhead, a title band with the exam, the photo with the
    /// ticket number under it and beside them the candidate's details in a grid (name; parent, date of birth; class,
    /// roll and admission no.; exam centre, reporting time), the schedule (date, day, subject, time and a box for the
    /// invigilator's signature; blank rows where no date is set), the class teacher's and principal's
    /// signatures (with the school seal) and the exam's instructions (three standard ones when the exam has none).
    /// </summary>
    public static byte[] HallTickets(CompanySettings company, Exam exam, IReadOnlyList<HallTicket> tickets, IReadOnlyList<ExamPaper> papers,
        string? yearName = null) =>
        Document.Create(doc =>
        {
            foreach (var pair in tickets.Chunk(2))
                doc.Page(page =>
                {
                    page.Size(PageSizes.A4);
                    page.Margin(20);
                    page.DefaultTextStyle(x => x.FontSize(9).FontFamily("Arial"));
                    page.Content().Column(col =>
                    {
                        for (var i = 0; i < pair.Length; i++)
                        {
                            if (i > 0)
                                col.Item().PaddingVertical(7).Row(r =>
                                {
                                    r.RelativeItem().AlignMiddle().LineHorizontal(0.6f).LineColor(Colors.Grey.Medium);
                                    r.AutoItem().PaddingHorizontal(6).Text("cut here").FontSize(6.5f).FontColor(Colors.Grey.Medium);
                                    r.RelativeItem().AlignMiddle().LineHorizontal(0.6f).LineColor(Colors.Grey.Medium);
                                });
                            // Many subjects plus long rules shrink a little rather than spill over
                            col.Item().Height(385).Border(1.4f).BorderColor(Accent).Padding(3)
                                .Border(0.5f).BorderColor(Accent).Padding(9).ScaleToFit()
                                .Element(x => Ticket(x, company, exam, pair[i], papers, yearName));
                        }
                    });
                });
        }).GeneratePdf();

    private static readonly string[] StandardRules =
    {
        "Bring this hall ticket to every exam and show it when asked.",
        "Reach the exam centre before the reporting time.",
        "Mobile phones, smart watches and other electronic gadgets are not allowed."
    };

    private static void Ticket(IContainer container, CompanySettings company, Exam exam, HallTicket h, IReadOnlyList<ExamPaper> papers, string? yearName)
    {
        var photo = CertificatesPdf.SafeImage(h.Photo);
        var rules = Rules(exam, 6);
        if (rules.Count == 0) rules = StandardRules.ToList();
        const string Band = "#1E3A8A", Soft = "#EEF2FF", Zebra = "#F8FAFC", GridLine = "#CBD5E1";

        IContainer BandBox(IContainer c) => c.Background(Band).PaddingVertical(3).PaddingHorizontal(8);

        container.Column(col =>
        {
            col.Item().Element(x => CertificatesPdf.Letterhead(x, company));

            // Title band
            col.Item().PaddingTop(4).Element(BandBox).Row(r =>
            {
                r.RelativeItem().AlignMiddle().Text(t =>
                {
                    t.Span("HALL TICKET").FontSize(12).Bold().FontColor(Colors.White).LetterSpacing(0.06f);
                    t.Span($"   {exam.Name.ToUpperInvariant()}{(string.IsNullOrWhiteSpace(yearName) ? "" : $" ({yearName})")}").FontSize(10).SemiBold().FontColor(Colors.White);
                });
                if (exam.StartDate != null)
                    r.AutoItem().AlignMiddle().Text($"{exam.StartDate:dd-MM-yyyy}{(exam.EndDate != null && exam.EndDate != exam.StartDate ? $" to {exam.EndDate:dd-MM-yyyy}" : "")}")
                        .FontSize(8).FontColor("#C7D2FE");
            });
            // Photo with the ticket number under it; beside them the candidate's details in a grid, side by side
            col.Item().PaddingTop(6).Row(r =>
            {
                r.ConstantItem(82).Column(c =>
                {
                    c.Item().Height(88).Border(0.8f).BorderColor(Colors.Grey.Darken1).Background(Zebra).Element(x =>
                    {
                        if (photo != null) x.Image(photo).FitArea();
                        else x.AlignCenter().AlignMiddle().Text("Affix\nphoto").FontSize(7.5f).FontColor(Colors.Grey.Medium).AlignCenter();
                    });
                    if (!string.IsNullOrEmpty(h.Code))
                        c.Item().PaddingTop(4).Background(Band).PaddingVertical(2).Column(x =>
                        {
                            x.Item().AlignCenter().Text("HALL TICKET NO.").FontSize(5.5f).FontColor("#C7D2FE");
                            x.Item().AlignCenter().Text(h.Code).FontSize(11).Bold().LetterSpacing(0.12f).FontColor(Colors.White);
                        });
                });
                r.ConstantItem(10);
                r.RelativeItem().Table(t =>
                {
                    t.ColumnsDefinition(c => { c.RelativeColumn(); c.RelativeColumn(); c.RelativeColumn(); });
                    void Field(string label, string value, uint span = 1, bool lead = false) =>
                        t.Cell().ColumnSpan(span).Border(0.4f).BorderColor(GridLine).Background(lead ? Zebra : "#FFFFFF")
                            .PaddingVertical(3).PaddingHorizontal(6).Column(c =>
                            {
                                c.Item().Text(label).FontSize(6.5f).FontColor(Colors.Grey.Darken2);
                                c.Item().Text(value).FontSize(lead ? 11 : 9.5f).Bold().ClampLines(1);
                            });
                    Field("Name of the candidate", h.FullName.ToUpperInvariant(), 3, true);
                    Field($"{h.Parent?.Label ?? "Father"}'s name", h.Parent?.Name.ToUpperInvariant() ?? "—", 2);
                    Field("Date of birth", h.DateOfBirth?.ToString("dd/MM/yyyy", Inv) ?? "—");
                    Field("Class", h.ClassName.ToUpperInvariant());
                    Field("Roll no.", h.RollNo?.ToString() ?? "—");
                    Field("Admission no.", h.AdmissionNo ?? "—");
                    Field("Exam centre", string.IsNullOrWhiteSpace(exam.Centre) ? company.DisplayName : exam.Centre!, 2);
                    Field("Reporting time", exam.ReportingTime == null ? "—" : T(exam.ReportingTime.Value));
                });
            });

            // Schedule
            col.Item().PaddingTop(6).Element(BandBox).AlignCenter().Text("EXAMINATION SCHEDULE").FontSize(8.5f).Bold().FontColor(Colors.White).LetterSpacing(0.05f);
            var withTimes = papers.Any(p => p.Start != null);
            col.Item().Border(0.6f).BorderColor(Band).Table(t =>
            {
                t.ColumnsDefinition(c =>
                {
                    c.RelativeColumn(1.6f); c.RelativeColumn(1.6f); c.RelativeColumn(2.8f);
                    if (withTimes) c.RelativeColumn(2.4f);
                    c.RelativeColumn(1.8f);
                });
                IContainer H(IContainer c) => c.Background(Soft).BorderBottom(0.6f).BorderColor(Band).PaddingVertical(3).PaddingHorizontal(4).AlignCenter();
                foreach (var hd in withTimes ? new[] { "Date", "Day", "Subject", "Time", "Invigilator" } : new[] { "Date", "Day", "Subject", "Invigilator" })
                    t.Cell().Element(H).Text(hd).FontSize(8).Bold().FontColor(Band);
                for (var i = 0; i < papers.Count; i++)
                {
                    var p = papers[i];
                    var bg = i % 2 == 1 ? Zebra : "#FFFFFF";
                    IContainer C(IContainer c) => c.Background(bg).BorderBottom(0.4f).BorderColor(Colors.Grey.Lighten2).PaddingVertical(3.5f).PaddingHorizontal(4).AlignCenter();
                    t.Cell().Element(C).Text(p.DateText).FontSize(8.5f);
                    t.Cell().Element(C).Text(p.DayText).FontSize(8.5f);
                    t.Cell().Element(C).Text(p.Subject).FontSize(8.5f).SemiBold();
                    if (withTimes) t.Cell().Element(C).Text(p.TimeText).FontSize(8.5f);
                    t.Cell().Element(C).Text("");
                }
            });

            // Signatures
            col.Item().PaddingTop(8).Row(r =>
            {
                void SignLine(RowDescriptor row, string label) => row.RelativeItem().AlignBottom().Column(c =>
                {
                    c.Item().Width(130).LineHorizontal(0.5f).LineColor(Colors.Grey.Medium);
                    c.Item().Text(label).FontSize(7.5f).FontColor(Colors.Grey.Darken2);
                });
                SignLine(r, "Class teacher's signature");
                r.ConstantItem(160).Element(x => PrincipalSign(x, company, 34));
            });

            // Instructions
            col.Item().PaddingTop(6).Element(BandBox).AlignCenter().Text("IMPORTANT INSTRUCTIONS").FontSize(8).Bold().FontColor(Colors.White).LetterSpacing(0.05f);
            col.Item().Background(Soft).PaddingVertical(3).PaddingHorizontal(8).Column(c =>
            {
                foreach (var (rule, i) in rules.Select((x, i) => (x, i)))
                    c.Item().Text($"{i + 1}.  {rule}").FontSize(7.5f).FontColor(Colors.Grey.Darken4);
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
