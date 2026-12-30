using HrmsApi.Data;
using HrmsApi.Models;
using Microsoft.EntityFrameworkCore;

namespace HrmsApi.Services;

/// <summary>
/// One subject on a result: marks (or absent), percentage, grade and grade point; failed (below the pass
/// mark, or absent — "*" on the card); not counted in the total ("#"); and, for one exam with internal
/// assessment, its internal and written parts.
/// </summary>
public sealed record SubjectResult(int SubjectId, string Subject, decimal MaxMarks, decimal? Marks, bool Absent,
    decimal? Percent, string? Grade, decimal? GradePoint, bool Failed = false, bool CountsInTotal = true,
    decimal? Internal = null, decimal? Written = null, decimal? InternalMax = null, decimal? WrittenMax = null);

/// <summary>
/// A child's result in one exam (or several exams added up): every subject, the total, percentage,
/// overall grade, GPA and rank in the class. Overall figures are only given once every subject has
/// marks (or is marked absent).
/// </summary>
public sealed record StudentResult(int StudentId, string FullName, string? AdmissionNo, int? RollNo, string? Gender,
    List<SubjectResult> Subjects, decimal Total, decimal MaxTotal, decimal? Percent, string? Grade, decimal? Gpa,
    bool Complete, int? Rank, string? Remark, bool? Passed = null,
    // Co-curricular grades (Art, Sports, Behaviour …), in the school's order; not part of the figures above
    List<AreaGrade>? Areas = null)
{
    public int? Rank { get; set; } = Rank;
}

/// <summary>A child's letter grade in one co-curricular area.</summary>
public sealed record AreaGrade(int AreaId, string Area, string Grade);

/// <summary>Days the school was open and days the child was present, for the progress card.</summary>
public sealed record AttendanceSummary(int WorkingDays, int PresentDays)
{
    public decimal? Percent => WorkingDays == 0 ? null : Math.Round(PresentDays * 100m / WorkingDays, 1);
}

/// <summary>
/// Exams and progress reports (India): the grade scale (Telangana's A1–E by default, editable),
/// standard subjects and exams, and working out results — percentages, grades, GPA, class rank.
/// </summary>
public static class ExamResults
{
    /// <summary>The default scale (CCE as used in Telangana): from this % up → grade, grade point.</summary>
    public static readonly (string grade, decimal min, decimal gp, string remark)[] TelanganaScale =
    {
        ("A1", 91, 10, "Outstanding"), ("A2", 81, 9, "Excellent"), ("B1", 71, 8, "Very good"), ("B2", 61, 7, "Good"),
        ("C1", 51, 6, "Above average"), ("C2", 41, 5, "Average"), ("D1", 35, 4, "Pass"), ("D2", 0, 3, "Needs improvement")
    };

    public static readonly string[] StandardSubjects =
        { "Telugu", "Hindi", "English", "Mathematics", "Science", "Social Studies", "EVS", "Computers" };

    /// <summary>The usual exams of a year: FA-1 … FA-4 (formative, 50 marks) and SA-1, SA-2 (summative, 100 marks).</summary>
    public static readonly (string name, string kind, decimal max)[] StandardExams =
    {
        ("FA-1", Exam.Formative, 50), ("FA-2", Exam.Formative, 50), ("SA-1", Exam.Summative, 100),
        ("FA-3", Exam.Formative, 50), ("FA-4", Exam.Formative, 50), ("SA-2", Exam.Summative, 100)
    };

    /// <summary>Co-curricular areas offered to a new school.</summary>
    public static readonly string[] StandardAreas = { "Art", "Music", "Sports", "Work education", "Behaviour", "Cleanliness" };

    public const string DefaultAreaScale = "A+,A,B,C,D";

    /// <summary>The letters for co-curricular grades, best first.</summary>
    public static List<string> AreaScale(CompanySettings s) =>
        (string.IsNullOrWhiteSpace(s.ExamAreaScale) ? DefaultAreaScale : s.ExamAreaScale)
        .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();

    /// <summary>
    /// The children's co-curricular grades in the exams (active areas, in the school's order). Several exams = the
    /// latest exam that has a grade for the area.
    /// </summary>
    public static async Task<Dictionary<int, List<AreaGrade>>> AreaGradesAsync(HrmsDbContext db, IReadOnlyCollection<int> studentIds, IReadOnlyList<Exam> exams)
    {
        var order = exams.Select((e, i) => (e.Id, i)).ToDictionary(x => x.Id, x => x.i);
        var examIds = order.Keys.ToList();
        var rows = await db.ExamAreaGrades.AsNoTracking()
            .Where(g => examIds.Contains(g.ExamId) && studentIds.Contains(g.StudentId) && g.Area.IsActive)
            .Select(g => new { g.ExamId, g.StudentId, g.AreaId, g.Grade, g.Area.Name, g.Area.SortOrder }).ToListAsync();
        return rows.GroupBy(g => g.StudentId).ToDictionary(g => g.Key, g => g.GroupBy(x => x.AreaId)
            .Select(a => a.MaxBy(x => order[x.ExamId])!).OrderBy(x => x.SortOrder).ThenBy(x => x.AreaId)
            .Select(x => new AreaGrade(x.AreaId, x.Name, x.Grade)).ToList());
    }

    /// <summary>
    /// Each exam's share (%) of the yearly result of a class sitting <paramref name="exams"/>, adding up to 100: a class
    /// that doesn't sit every exam has the others' weights shared out in proportion. Null = no weights (marks are added up).
    /// </summary>
    public static Dictionary<int, decimal>? YearlyShares(IReadOnlyList<Exam> exams)
    {
        var all = exams.Sum(e => e.WeightPercent ?? 0);
        return exams.Count < 2 || all <= 0 ? null : exams.ToDictionary(e => e.Id, e => (e.WeightPercent ?? 0) * 100 / all);
    }

    /// <summary>The school's grade scale, highest first; the Telangana scale is saved the first time.</summary>
    public static async Task<List<GradeBand>> ScaleAsync(HrmsDbContext db)
    {
        var bands = await db.GradeBands.AsNoTracking().OrderByDescending(b => b.MinPercent).ToListAsync();
        if (bands.Count > 0) return bands;
        db.GradeBands.AddRange(TelanganaScale.Select(t => new GradeBand { Grade = t.grade, MinPercent = t.min, GradePoint = t.gp, Remark = t.remark }));
        await db.SaveChangesAsync();
        return await db.GradeBands.AsNoTracking().OrderByDescending(b => b.MinPercent).ToListAsync();
    }

    public const decimal DefaultPassPercent = 35;

    /// <summary>
    /// The internal (FA) marks suggested for a summative exam: the child's average percentage in the
    /// formative exams since the previous summative (e.g. FA-1 and FA-2 for SA-1), scaled to the internal
    /// part (e.g. 20% of 100 = 20). Null when the child has no FA marks in the subject.
    /// </summary>
    public static decimal? SuggestedInternal(Exam summative, Subject subject, IReadOnlyList<Exam> formatives, IEnumerable<ExamMark> marks, int studentId)
    {
        var internalMax = InternalMax(summative, subject);
        if (internalMax <= 0) return null;
        var percents = new List<decimal>();
        foreach (var fa in formatives)
        {
            var max = subject.MaxIn(fa);
            var m = marks.FirstOrDefault(x => x.ExamId == fa.Id && x.StudentId == studentId && x.SubjectId == subject.Id);
            if (m == null || max <= 0) continue;
            percents.Add(m.IsAbsent || m.Marks == null ? 0 : m.Marks.Value * 100 / max);
        }
        return percents.Count == 0 ? null : Math.Round(percents.Average() * internalMax / 100, 1);
    }

    /// <summary>The formative exams that feed a summative's internal marks: those after the previous summative, before this one.</summary>
    public static List<Exam> FormativesFor(Exam summative, IReadOnlyList<Exam> examsOfYear)
    {
        var ordered = examsOfYear.OrderBy(e => e.SortOrder).ThenBy(e => e.Id).ToList();
        var at = ordered.FindIndex(e => e.Id == summative.Id);
        if (at < 0) return new();
        var previous = at == 0 ? -1 : ordered.FindLastIndex(at - 1, e => e.Kind == Exam.Summative);
        var from = previous + 1;
        return ordered.Skip(from).Take(at - from).Where(e => e.Kind == Exam.Formative).ToList();
    }

    public static decimal InternalMax(Exam exam, Subject subject) =>
        exam.InternalPercent <= 0 ? 0 : Math.Round(subject.MaxIn(exam) * exam.InternalPercent / 100m, 2);

    /// <summary>The band a percentage falls in (the scale is highest first).</summary>
    public static GradeBand? BandFor(IReadOnlyList<GradeBand> scale, decimal percent) =>
        scale.FirstOrDefault(b => percent >= b.MinPercent) ?? scale.LastOrDefault();

    /// <summary>
    /// Results of a class's children: each subject's marks across <paramref name="exams"/> added up
    /// (one exam = that exam's result), grades from the scale, and the rank (1, 2, 2, 4 …) among the
    /// children whose results are complete. Several exams with weights (<see cref="YearlyShares"/>): each subject is
    /// out of 100 (a half paper out of 50), made of each exam's percentage × its share; exams without a share don't count.
    /// </summary>
    public static List<StudentResult> Calculate(IReadOnlyList<(int id, string name, string? admissionNo, int? roll, string? gender)> students,
        IReadOnlyList<Subject> subjects, IReadOnlyList<Exam> exams, IReadOnlyList<ExamMark> marks,
        IReadOnlyList<GradeBand> scale, IReadOnlyDictionary<int, string>? remarks = null, decimal passPercent = DefaultPassPercent)
    {
        // One exam with internal assessment: each subject's internal and written parts are shown too
        var split = exams.Count == 1 && exams[0].InternalPercent > 0 ? exams[0] : null;
        var shares = YearlyShares(exams);
        if (shares != null) exams = exams.Where(e => shares[e.Id] > 0).ToList();
        var results = new List<StudentResult>();
        foreach (var s in students)
        {
            var rows = new List<SubjectResult>();
            foreach (var sub in subjects)
            {
                decimal max = 0, got = 0;
                var entered = 0; var absent = 0;
                foreach (var e in exams)
                {
                    // With weights: this exam's marks brought to its share of the subject's 100
                    var scaleTo = shares == null || sub.MaxIn(e) <= 0 ? 1 : shares[e.Id] * sub.MaxPercent / 100m / sub.MaxIn(e);
                    max += sub.MaxIn(e) * scaleTo;
                    var m = marks.FirstOrDefault(x => x.ExamId == e.Id && x.StudentId == s.id && x.SubjectId == sub.Id);
                    if (m == null) continue;
                    if (m.IsAbsent) { absent++; entered++; }
                    else if (m.Marks != null) { got += m.Marks.Value * scaleTo; entered++; }
                }
                if (shares != null) { max = Math.Round(max, 2); got = Math.Round(got, 2); }
                var complete = entered == exams.Count;
                var allAbsent = absent == exams.Count && exams.Count > 0;
                decimal? pct = complete && max > 0 ? Math.Round(got * 100 / max, 2) : null;
                var band = pct == null ? null : BandFor(scale, pct.Value);
                var one = split == null ? null : marks.FirstOrDefault(x => x.ExamId == split.Id && x.StudentId == s.id && x.SubjectId == sub.Id);
                var internalMax = split == null ? (decimal?)null : InternalMax(split, sub);
                rows.Add(new SubjectResult(sub.Id, sub.Name, max, complete ? got : (entered > 0 ? got : null), allAbsent,
                    pct, allAbsent ? "AB" : band?.Grade, allAbsent ? 0 : band?.GradePoint,
                    Failed: allAbsent || (pct != null && pct < passPercent), CountsInTotal: sub.CountsInTotal,
                    Internal: one?.Internal, Written: one?.Written ?? (one?.Internal == null ? null : one?.Marks - one?.Internal),
                    InternalMax: internalMax, WrittenMax: internalMax == null ? null : max - internalMax));
            }
            // "#" subjects are shown but not added to the total, percentage or GPA
            var counted = rows.Where(r => r.CountsInTotal).ToList();
            var done = counted.Count > 0 && counted.All(r => r.Percent != null);
            var total = counted.Sum(r => r.Marks ?? 0);
            var maxTotal = counted.Sum(r => r.MaxMarks);
            decimal? percent = done && maxTotal > 0 ? Math.Round(total * 100 / maxTotal, 2) : null;
            decimal? gpa = done ? Math.Round(counted.Average(r => r.GradePoint ?? 0), 1) : null;
            results.Add(new StudentResult(s.id, s.name, s.admissionNo, s.roll, s.gender, rows, total, maxTotal, percent,
                percent == null ? null : BandFor(scale, percent.Value)?.Grade, gpa, done, null,
                remarks != null && remarks.TryGetValue(s.id, out var r) ? r : null,
                Passed: done ? !counted.Any(x => x.Failed) : null));
        }

        // Rank among complete results: equal percentages share a rank (1, 2, 2, 4)
        var ranked = results.Where(r => r.Percent != null).OrderByDescending(r => r.Percent).ToList();
        for (var i = 0; i < ranked.Count; i++)
            ranked[i].Rank = i > 0 && ranked[i].Percent == ranked[i - 1].Percent ? ranked[i - 1].Rank : i + 1;
        return results;
    }

    /// <summary>
    /// The parent printed on progress cards and hall tickets: the father, else the mother (single mothers), else a
    /// guardian — labelled with what they are, so a mother is never printed as "Father".
    /// </summary>
    public static async Task<Dictionary<int, CardParent>> CardParentsAsync(HrmsDbContext db, IReadOnlyCollection<int> studentIds) =>
        (await db.StudentParents.AsNoTracking().Where(sp => studentIds.Contains(sp.StudentId))
            .Select(sp => new { sp.StudentId, sp.Parent.FullName, sp.Parent.Relationship }).ToListAsync())
        .GroupBy(x => x.StudentId)
        .ToDictionary(g => g.Key, g =>
        {
            var p = g.FirstOrDefault(x => x.Relationship == "Father") ?? g.FirstOrDefault(x => x.Relationship == "Mother")
                    ?? g.OrderBy(x => x.FullName).First();
            return new CardParent(p.Relationship is "Father" or "Mother" ? p.Relationship : "Guardian", p.FullName);
        });

    /// <summary>
    /// Annual card: each child's class-teacher remark from the latest of <paramref name="exams"/> (in the order given)
    /// that has one. Children without any written remark are left out (the card then shows the grade's word).
    /// </summary>
    public static async Task<Dictionary<int, string>> LatestRemarksAsync(HrmsDbContext db, IReadOnlyList<Exam> exams)
    {
        var order = exams.Select((e, i) => (e.Id, i)).ToDictionary(x => x.Id, x => x.i);
        var ids = order.Keys.ToList();
        return (await db.ExamRemarks.AsNoTracking().Where(r => ids.Contains(r.ExamId)).ToListAsync())
            .GroupBy(r => r.StudentId).ToDictionary(g => g.Key, g => g.MaxBy(r => order[r.ExamId])!.Remark);
    }

    /// <summary>
    /// Days the school took attendance (any child) between the dates, and the days this child was present.
    /// </summary>
    public static async Task<Dictionary<int, AttendanceSummary>> AttendanceAsync(HrmsDbContext db, IReadOnlyCollection<int> studentIds, DateTime from, DateTime to)
    {
        var working = await db.StudentAttendance.Where(a => a.Date >= from && a.Date <= to).Select(a => a.Date).Distinct().CountAsync();
        var present = await db.StudentAttendance
            .Where(a => studentIds.Contains(a.StudentId) && a.Date >= from && a.Date <= to && a.Status == StudentAttendance.Present)
            .GroupBy(a => a.StudentId).Select(g => new { g.Key, n = g.Count() }).ToListAsync();
        return studentIds.ToDictionary(id => id, id => new AttendanceSummary(working, present.FirstOrDefault(p => p.Key == id)?.n ?? 0));
    }

    /// <summary>
    /// The register's attendance for an exam's card: from the start of the year to the end of the (last) exam, or today when it has no end date.
    /// </summary>
    public static Task<Dictionary<int, AttendanceSummary>> RegisterAttendanceAsync(HrmsDbContext db, IReadOnlyCollection<int> studentIds,
        AcademicYear year, IReadOnlyList<Exam> exams)
    {
        var until = exams.Max(e => e.EndDate) ?? SchoolClock.Today;
        return AttendanceAsync(db, studentIds, year.StartDate, until < year.EndDate ? until : year.EndDate);
    }

    /// <summary>
    /// The attendance printed on the progress cards. One exam: what was typed on its marks sheet, else the register.
    /// Annual card: the latest exam with typed attendance, unless the register covers more days.
    /// </summary>
    public static async Task<Dictionary<int, AttendanceSummary>> CardAttendanceAsync(HrmsDbContext db, IReadOnlyCollection<int> studentIds,
        AcademicYear year, IReadOnlyList<Exam> exams)
    {
        var result = await RegisterAttendanceAsync(db, studentIds, year, exams);
        var order = exams.Select((e, i) => (e.Id, i)).ToDictionary(x => x.Id, x => x.i);
        var examIds = order.Keys.ToList();
        var typed = await db.ExamAttendances.AsNoTracking()
            .Where(a => examIds.Contains(a.ExamId) && studentIds.Contains(a.StudentId)).ToListAsync();
        foreach (var g in typed.GroupBy(a => a.StudentId))
        {
            var last = g.MaxBy(a => order[a.ExamId])!;
            if (exams.Count == 1 || last.WorkingDays >= result[g.Key].WorkingDays)
                result[g.Key] = new AttendanceSummary(last.WorkingDays, last.PresentDays);
        }
        return result;
    }
}
