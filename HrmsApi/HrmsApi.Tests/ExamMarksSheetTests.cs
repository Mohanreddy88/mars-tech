using System.Security.Claims;
using System.Text.Json;
using FluentAssertions;
using HrmsApi.Controllers;
using HrmsApi.Data;
using HrmsApi.Models;
using HrmsApi.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace HrmsApi.Tests;

/// <summary>
/// The whole-class marks sheet (India): every subject of every child in one save; half papers (out of
/// 50 in a 100-mark exam); summative marks as internal (FA, 20%) + written (80%), the internal suggested
/// from the term's FA exams; the pass mark ("*" fail, Pass/Fail) and "#" subjects left out of totals.
/// Class X-A: Telugu (full), Physical Science (half), Computers (#). Children: Asiya (1), Bhanu (2).
/// FA-1, FA-2 (50 marks), SA-1 (100, 20% internal), FA-3.
/// </summary>
public class ExamMarksSheetTests
{
    private const int ClassA = 1, Telugu = 1, PhySci = 2, Computers = 3, FA1 = 1, FA2 = 2, SA1 = 3, FA3 = 4;

    private static HrmsDbContext Setup()
    {
        var db = new HrmsDbContext(new DbContextOptionsBuilder<HrmsDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        db.CompanySettings.Add(new CompanySettings { Id = 1, LegalName = "KT School", SchoolFeaturesEnabled = true, Country = "IN" });
        db.Users.Add(new User { Id = 1, Username = "admin", Email = "admin@school.test", Role = "Admin", IsActive = true });
        db.SchoolClasses.Add(new SchoolClass { Id = ClassA, Name = "X-A" });
        db.Students.AddRange(new Student { Id = 1, FullName = "Asiya", ClassId = ClassA }, new Student { Id = 2, FullName = "Bhanu", ClassId = ClassA });
        db.Subjects.AddRange(new Subject { Id = Telugu, Name = "Telugu", SortOrder = 1 },
            new Subject { Id = PhySci, Name = "Physical Science", SortOrder = 2, MaxPercent = 50 },
            new Subject { Id = Computers, Name = "Computers", SortOrder = 3, CountsInTotal = false });
        db.ClassSubjects.AddRange(new ClassSubject { ClassId = ClassA, SubjectId = Telugu }, new ClassSubject { ClassId = ClassA, SubjectId = PhySci },
            new ClassSubject { ClassId = ClassA, SubjectId = Computers });
        db.AcademicYears.Add(new AcademicYear { Id = 1, Name = "2026-27", StartDate = new(2026, 4, 1), EndDate = new(2027, 3, 31), IsCurrent = true });
        db.Exams.AddRange(
            new Exam { Id = FA1, AcademicYearId = 1, Name = "FA-1", MaxMarks = 50, SortOrder = 1 },
            new Exam { Id = FA2, AcademicYearId = 1, Name = "FA-2", MaxMarks = 50, SortOrder = 2 },
            new Exam { Id = SA1, AcademicYearId = 1, Name = "SA-1", Kind = Exam.Summative, MaxMarks = 100, SortOrder = 3, InternalPercent = 20 },
            new Exam { Id = FA3, AcademicYearId = 1, Name = "FA-3", MaxMarks = 50, SortOrder = 4 });
        foreach (var e in new[] { FA1, FA2, SA1, FA3 }) db.ExamClasses.Add(new ExamClass { ExamId = e, ClassId = ClassA });
        db.SaveChanges();
        return db;
    }

    private static ExamsController Exams(HrmsDbContext db) =>
        new(db, new Settings(db), new NoAudit())
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    User = new ClaimsPrincipal(new ClaimsIdentity(new[]
                    {
                        new Claim(ClaimTypes.NameIdentifier, "1"), new Claim(ClaimTypes.Role, "Admin")
                    }, "test"))
                }
            }
        };

    private static Task<IActionResult> Save(HrmsDbContext db, int exam, params GridCell[] cells) =>
        Exams(db).SaveGrid(exam, new GridMarksRequest { ClassId = ClassA, Cells = cells.ToList() });

    private static GridCell C(int student, int subject, decimal? marks = null, decimal? @internal = null, decimal? written = null, bool absent = false) =>
        new() { StudentId = student, SubjectId = subject, Marks = marks, Internal = @internal, Written = written, Absent = absent };

    private static string? Message(IActionResult r) =>
        (r as ObjectResult)?.Value?.GetType().GetProperty("message")?.GetValue((r as ObjectResult)!.Value) as string;

    private static JsonElement Json(IActionResult r) => JsonSerializer.SerializeToElement(((OkObjectResult)r).Value,
        new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });

    private static List<StudentResult> Results(IActionResult r) =>
        (List<StudentResult>)((OkObjectResult)r).Value!.GetType().GetProperty("results")!.GetValue(((OkObjectResult)r).Value)!;

    [Fact]
    public async Task Every_subject_of_every_child_is_saved_at_once_and_half_papers_have_half_the_maximum()
    {
        var db = Setup();
        var r = await Save(db, FA1, C(1, Telugu, 40), C(1, PhySci, 20), C(1, Computers, 45), C(2, Telugu, absent: true), C(2, PhySci, 12.5m));
        r.Should().BeOfType<OkObjectResult>();
        db.ExamMarks.Should().HaveCount(5);
        db.ExamMarks.Single(m => m.StudentId == 2 && m.SubjectId == Telugu).IsAbsent.Should().BeTrue();

        // Physical Science is a half paper: out of 25 in a 50-mark FA
        Message(await Save(db, FA1, C(1, PhySci, 26))).Should().Contain("0 to 25");
        // Emptying a box removes the mark
        await Save(db, FA1, C(1, Computers));
        db.ExamMarks.Count(m => m.SubjectId == Computers).Should().Be(0);

        var grid = Json(await Exams(db).GetGrid(FA1, ClassA));
        grid.GetProperty("subjects").EnumerateArray().Select(s => s.GetProperty("maxMarks").GetDecimal()).Should().Equal(50, 25, 50);
        grid.GetProperty("passPercent").GetDecimal().Should().Be(35);
    }

    [Fact]
    public async Task Summative_marks_are_internal_plus_written_and_the_internal_is_suggested_from_the_terms_FAs()
    {
        var db = Setup();
        // FA-1: Telugu 40/50 (80%), FA-2: Telugu 30/50 (60%) → average 70% of 20 = 14
        await Save(db, FA1, C(1, Telugu, 40));
        await Save(db, FA2, C(1, Telugu, 30));
        var grid = Json(await Exams(db).GetGrid(SA1, ClassA));
        grid.GetProperty("internalFrom").EnumerateArray().Select(x => x.GetString()).Should().Equal("FA-1", "FA-2");
        var telugu = grid.GetProperty("subjects").EnumerateArray().First();
        (telugu.GetProperty("internalMax").GetDecimal(), telugu.GetProperty("writtenMax").GetDecimal()).Should().Be((20m, 80m));
        var cell = grid.GetProperty("students")[0].GetProperty("cells")[0];
        cell.GetProperty("suggestedInternal").GetDecimal().Should().Be(14);

        Message(await Save(db, SA1, C(1, Telugu, @internal: 21, written: 50))).Should().Contain("internal marks are 0 to 20");
        Message(await Save(db, SA1, C(1, PhySci, @internal: 5, written: 41))).Should().Contain("written marks are 0 to 40");

        await Save(db, SA1, C(1, Telugu, @internal: 9, written: 47), C(1, PhySci, @internal: 3, written: null));
        var t = db.ExamMarks.Single(m => m.ExamId == SA1 && m.SubjectId == Telugu);
        (t.Internal, t.Written, t.Marks).Should().Be((9m, 47m, 56m));
        // Internal only: kept, but not a result yet
        var p = db.ExamMarks.Single(m => m.ExamId == SA1 && m.SubjectId == PhySci);
        (p.Internal, p.Marks).Should().Be((3m, (decimal?)null));
    }

    [Fact]
    public void Formatives_since_the_previous_summative_feed_the_internal_marks()
    {
        var exams = new List<Exam>
        {
            new() { Id = 1, Name = "FA-1", Kind = Exam.Formative, SortOrder = 1 }, new() { Id = 2, Name = "FA-2", Kind = Exam.Formative, SortOrder = 2 },
            new() { Id = 3, Name = "SA-1", Kind = Exam.Summative, SortOrder = 3 }, new() { Id = 4, Name = "FA-3", Kind = Exam.Formative, SortOrder = 4 },
            new() { Id = 5, Name = "FA-4", Kind = Exam.Formative, SortOrder = 5 }, new() { Id = 6, Name = "SA-2", Kind = Exam.Summative, SortOrder = 6 }
        };
        ExamResults.FormativesFor(exams[2], exams).Select(e => e.Name).Should().Equal("FA-1", "FA-2");
        ExamResults.FormativesFor(exams[5], exams).Select(e => e.Name).Should().Equal("FA-3", "FA-4");
    }

    [Fact]
    public async Task Fails_are_marked_and_hash_subjects_stay_out_of_the_total()
    {
        var db = Setup();
        // Asiya: Telugu 56/100, PhySci 15/50 (30% → fail), Computers 90/100 (# not counted)
        await Save(db, SA1, C(1, Telugu, @internal: 9, written: 47), C(1, PhySci, @internal: 3, written: 12), C(1, Computers, @internal: 18, written: 72),
            C(2, Telugu, @internal: 10, written: 60), C(2, PhySci, @internal: 5, written: 30), C(2, Computers, absent: true));
        var results = Results(await Exams(db).Results(SA1, ClassA));

        var asiya = results.Single(r => r.StudentId == 1);
        asiya.Total.Should().Be(71);              // 56 + 15, Computers left out
        asiya.MaxTotal.Should().Be(150);
        asiya.Subjects.Single(s => s.SubjectId == PhySci).Failed.Should().BeTrue();
        asiya.Subjects.Single(s => s.SubjectId == Telugu).Failed.Should().BeFalse();
        asiya.Subjects.Single(s => s.SubjectId == Computers).CountsInTotal.Should().BeFalse();
        asiya.Subjects.Single(s => s.SubjectId == Telugu).Internal.Should().Be(9);
        asiya.Subjects.Single(s => s.SubjectId == Telugu).Written.Should().Be(47);
        asiya.Passed.Should().BeFalse();

        // Bhanu was absent only for a # subject: still passes
        results.Single(r => r.StudentId == 2).Passed.Should().BeTrue();

        // A school with a 30% pass mark: Asiya's 30% passes
        db.CompanySettings.Single().ExamPassPercent = 30;
        db.SaveChanges();
        Results(await Exams(db).Results(SA1, ClassA)).Single(r => r.StudentId == 1).Passed.Should().BeTrue();
    }

    [Fact]
    public async Task A_locked_exam_and_children_of_other_classes_are_refused()
    {
        var db = Setup();
        Message(await Save(db, FA1, C(99, Telugu, 10))).Should().Contain("not in this class");
        db.Exams.Single(e => e.Id == FA1).IsLocked = true;
        db.SaveChanges();
        Message(await Save(db, FA1, C(1, Telugu, 10))).Should().Contain("locked");
    }

    // ── Attendance typed on the sheet (for the progress card) ──

    private static Task<IActionResult> SaveDays(HrmsDbContext db, int exam, int student, int? working, int? present) =>
        Exams(db).SaveGrid(exam, new GridMarksRequest { ClassId = ClassA,
            Attendance = new() { new GridAttendance { StudentId = student, WorkingDays = working, PresentDays = present } } });

    private static async Task<AttendanceSummary> CardDays(HrmsDbContext db, int student, params int[] exams) =>
        (await ExamResults.CardAttendanceAsync(db, new[] { student }, db.AcademicYears.Single(),
            db.Exams.Where(e => exams.Contains(e.Id)).OrderBy(e => e.SortOrder).ToList()))[student];

    [Fact]
    public async Task Attendance_typed_on_the_sheet_is_on_the_progress_card_else_the_registers()
    {
        var db = Setup();
        // The register: open 2 days, Asiya present 1
        db.StudentAttendance.AddRange(
            new StudentAttendance { StudentId = 1, Date = new(2026, 6, 15), Status = StudentAttendance.Present },
            new StudentAttendance { StudentId = 2, Date = new(2026, 6, 16), Status = StudentAttendance.Present });
        db.Exams.Single(e => e.Id == FA1).EndDate = new(2026, 7, 31);
        db.SaveChanges();
        (await CardDays(db, 1, FA1)).Should().Be(new AttendanceSummary(2, 1));

        (await SaveDays(db, FA1, 1, 100, 90)).Should().BeOfType<OkObjectResult>();
        (await CardDays(db, 1, FA1)).Should().Be(new AttendanceSummary(100, 90));
        var child = Json(await Exams(db).GetGrid(FA1, ClassA)).GetProperty("students")[0];
        (child.GetProperty("workingDays").GetInt32(), child.GetProperty("presentDays").GetInt32()).Should().Be((100, 90));
        child.GetProperty("registerWorkingDays").GetInt32().Should().Be(2);

        // The annual card has the latest exam's
        await SaveDays(db, FA2, 1, 150, 140);
        (await CardDays(db, 1, FA1, FA2, SA1)).Should().Be(new AttendanceSummary(150, 140));

        // Both emptied: back to the register
        await SaveDays(db, FA1, 1, null, null);
        (await CardDays(db, 1, FA1)).Should().Be(new AttendanceSummary(2, 1));
    }

    [Fact]
    public async Task Wrong_attendance_is_refused()
    {
        var db = Setup();
        Message(await SaveDays(db, FA1, 1, 100, 101)).Should().Contain("can't be more");
        Message(await SaveDays(db, FA1, 1, 100, null)).Should().Contain("both");
        Message(await SaveDays(db, FA1, 1, null, 90)).Should().Contain("both");
        Message(await SaveDays(db, FA1, 1, 400, 90)).Should().Contain("1 to 366");
        Message(await SaveDays(db, FA1, 99, 100, 90)).Should().Contain("not in this class");
        db.ExamAttendances.Should().BeEmpty();
    }

    private sealed class NoAudit : IAuditService
    {
        public Task LogAsync(string action, string entityType, string? entityId, string description, string username,
            int? userId = null, string? oldValues = null, string? newValues = null, string? ipAddress = null) => Task.CompletedTask;
    }

    private sealed class Settings(HrmsDbContext db) : ICompanySettingsService
    {
        public Task<CompanySettings> GetAsync() => db.CompanySettings.FirstAsync();
    }
}
