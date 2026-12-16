using HrmsApi.Data;
using HrmsApi.Models;
using Microsoft.EntityFrameworkCore;

namespace HrmsApi.Services;

/// <summary>One subject on a result: marks (or absent), percentage, grade and grade point.</summary>
public sealed record SubjectResult(int SubjectId, string Subject, decimal MaxMarks, decimal? Marks, bool Absent,
    decimal? Percent, string? Grade, decimal? GradePoint);

/// <summary>
/// A child's result in one exam (or several exams added up): every subject, the total, percentage,
/// overall grade, GPA and rank in the class. Overall figures are only given once every subject has
/// marks (or is marked absent).
/// </summary>
public sealed record StudentResult(int StudentId, string FullName, string? AdmissionNo, int? RollNo, string? Gender,
    List<SubjectResult> Subjects, decimal Total, decimal MaxTotal, decimal? Percent, string? Grade, decimal? Gpa,
    bool Complete, int? Rank, string? Remark)
{
    public int? Rank { get; set; } = Rank;
}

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
        ("C1", 51, 6, "Above average"), ("C2", 41, 5, "Average"), ("D", 35, 4, "Pass"), ("E", 0, 3, "Needs improvement")
    };

    public static readonly string[] StandardSubjects =
        { "Telugu", "Hindi", "English", "Mathematics", "Science", "Social Studies", "EVS", "Computers" };

    /// <summary>The usual exams of a year: FA-1 … FA-4 (formative, 50 marks) and SA-1, SA-2 (summative, 100 marks).</summary>
    public static readonly (string name, string kind, decimal max)[] StandardExams =
    {
        ("FA-1", Exam.Formative, 50), ("FA-2", Exam.Formative, 50), ("SA-1", Exam.Summative, 100),
        ("FA-3", Exam.Formative, 50), ("FA-4", Exam.Formative, 50), ("SA-2", Exam.Summative, 100)
    };

    /// <summary>The school's grade scale, highest first; the Telangana scale is saved the first time.</summary>
    public static async Task<List<GradeBand>> ScaleAsync(HrmsDbContext db)
    {
        var bands = await db.GradeBands.AsNoTracking().OrderByDescending(b => b.MinPercent).ToListAsync();
        if (bands.Count > 0) return bands;
        db.GradeBands.AddRange(TelanganaScale.Select(t => new GradeBand { Grade = t.grade, MinPercent = t.min, GradePoint = t.gp, Remark = t.remark }));
        await db.SaveChangesAsync();
        return await db.GradeBands.AsNoTracking().OrderByDescending(b => b.MinPercent).ToListAsync();
    }

    /// <summary>The band a percentage falls in (the scale is highest first).</summary>
    public static GradeBand? BandFor(IReadOnlyList<GradeBand> scale, decimal percent) =>
        scale.FirstOrDefault(b => percent >= b.MinPercent) ?? scale.LastOrDefault();

    /// <summary>
    /// Results of a class's children: each subject's marks across <paramref name="exams"/> added up
    /// (one exam = that exam's result), grades from the scale, and the rank (1, 2, 2, 4 …) among the
    /// children whose results are complete.
    /// </summary>
    public static List<StudentResult> Calculate(IReadOnlyList<(int id, string name, string? admissionNo, int? roll, string? gender)> students,
        IReadOnlyList<Subject> subjects, IReadOnlyList<Exam> exams, IReadOnlyList<ExamMark> marks,
        IReadOnlyList<GradeBand> scale, IReadOnlyDictionary<int, string>? remarks = null)
    {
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
                    max += e.MaxMarks;
                    var m = marks.FirstOrDefault(x => x.ExamId == e.Id && x.StudentId == s.id && x.SubjectId == sub.Id);
                    if (m == null) continue;
                    if (m.IsAbsent) { absent++; entered++; }
                    else if (m.Marks != null) { got += m.Marks.Value; entered++; }
                }
                var complete = entered == exams.Count;
                var allAbsent = absent == exams.Count && exams.Count > 0;
                decimal? pct = complete && max > 0 ? Math.Round(got * 100 / max, 2) : null;
                var band = pct == null ? null : BandFor(scale, pct.Value);
                rows.Add(new SubjectResult(sub.Id, sub.Name, max, complete ? got : (entered > 0 ? got : null), allAbsent,
                    pct, allAbsent ? "AB" : band?.Grade, allAbsent ? 0 : band?.GradePoint));
            }
            var done = rows.Count > 0 && rows.All(r => r.Percent != null);
            var total = rows.Sum(r => r.Marks ?? 0);
            var maxTotal = rows.Sum(r => r.MaxMarks);
            decimal? percent = done && maxTotal > 0 ? Math.Round(total * 100 / maxTotal, 2) : null;
            decimal? gpa = done ? Math.Round(rows.Average(r => r.GradePoint ?? 0), 1) : null;
            results.Add(new StudentResult(s.id, s.name, s.admissionNo, s.roll, s.gender, rows, total, maxTotal, percent,
                percent == null ? null : BandFor(scale, percent.Value)?.Grade, gpa, done, null,
                remarks != null && remarks.TryGetValue(s.id, out var r) ? r : null));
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
}
