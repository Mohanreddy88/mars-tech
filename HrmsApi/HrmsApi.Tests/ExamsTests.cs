using System.Security.Claims;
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
/// Exams and progress reports (India): grades from the scale, totals, GPA, rank with ties, absent
/// subjects, incomplete results, several exams added up; marks entry rules (maximum, locked exam,
/// class teacher only for their class); progress cards and hall tickets as PDFs.
/// Class 6th-A: Telugu, Maths. Children: Anika (1), Varun (2), Charan (3). Teacher Ms Rao (employee 7) teaches 6th-A.
/// </summary>
public class ExamsTests
{
    private const int ClassA = 1, ClassB = 2, Telugu = 1, Maths = 2, FA1 = 1, SA1 = 2;

    private static HrmsDbContext Setup()
    {
        var db = new HrmsDbContext(new DbContextOptionsBuilder<HrmsDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        db.CompanySettings.Add(new CompanySettings { Id = 1, LegalName = "Sri Vidya School", SchoolFeaturesEnabled = true, Country = "IN" });
        db.Users.AddRange(new User { Id = 1, Username = "admin", Email = "admin@school.test", Role = "Admin", IsActive = true },
            new User { Id = 2, Username = "rao", Email = "rao@school.test", Role = "Employee", IsActive = true });
        db.Employees.Add(new Employee { Id = 7, Name = "Ms Rao", Email = "rao@school.test", IsActive = true });
        db.SchoolClasses.AddRange(new SchoolClass { Id = ClassA, Name = "6th-A", ClassTeacherId = 7 }, new SchoolClass { Id = ClassB, Name = "6th-B" });
        db.Students.AddRange(new Student { Id = 1, FullName = "Anika", ClassId = ClassA }, new Student { Id = 2, FullName = "Varun", ClassId = ClassA },
            new Student { Id = 3, FullName = "Charan", ClassId = ClassA }, new Student { Id = 4, FullName = "Other", ClassId = ClassB });
        db.Subjects.AddRange(new Subject { Id = Telugu, Name = "Telugu", SortOrder = 1 }, new Subject { Id = Maths, Name = "Mathematics", SortOrder = 2 });
        db.ClassSubjects.AddRange(new ClassSubject { ClassId = ClassA, SubjectId = Telugu }, new ClassSubject { ClassId = ClassA, SubjectId = Maths });
        db.AcademicYears.Add(new AcademicYear { Id = 1, Name = "2026-27", StartDate = new(2026, 4, 1), EndDate = new(2027, 3, 31), IsCurrent = true });
        db.Exams.AddRange(new Exam { Id = FA1, AcademicYearId = 1, Name = "FA-1", MaxMarks = 50, SortOrder = 1 },
            new Exam { Id = SA1, AcademicYearId = 1, Name = "SA-1", Kind = Exam.Summative, MaxMarks = 100, SortOrder = 2 });
        db.ExamClasses.AddRange(new ExamClass { ExamId = FA1, ClassId = ClassA }, new ExamClass { ExamId = SA1, ClassId = ClassA });
        db.SaveChanges();
        return db;
    }

    private static ExamsController Exams(HrmsDbContext db, int userId = 1) =>
        new(db, new Settings(db), new NoAudit())
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    User = new ClaimsPrincipal(new ClaimsIdentity(new[]
                    {
                        new Claim(ClaimTypes.NameIdentifier, userId.ToString()),
                        new Claim(ClaimTypes.Role, userId == 1 ? "Admin" : "Employee")
                    }, "test"))
                }
            }
        };

    private static Task<IActionResult> Enter(HrmsDbContext db, int exam, int subject, params (int student, decimal? marks, bool absent)[] rows) =>
        Exams(db).SaveMarks(exam, new MarksRequest
        {
            ClassId = ClassA, SubjectId = subject,
            Rows = rows.Select(r => new MarkRow { StudentId = r.student, Marks = r.marks, Absent = r.absent }).ToList()
        });

    private static List<StudentResult> Results(IActionResult r) =>
        (List<StudentResult>)((OkObjectResult)r).Value!.GetType().GetProperty("results")!.GetValue(((OkObjectResult)r).Value)!;

    private static string? Message(IActionResult r) =>
        (r as ObjectResult)?.Value?.GetType().GetProperty("message")?.GetValue((r as ObjectResult)!.Value) as string;

    [Fact]
    public async Task Results_have_grades_gpa_and_rank_with_ties()
    {
        var db = Setup();
        await Enter(db, FA1, Telugu, (1, 46, false), (2, 40, false), (3, 40, false));
        await Enter(db, FA1, Maths, (1, 48, false), (2, 30, false), (3, 30, false));

        var results = Results(await Exams(db).Results(FA1, ClassA));
        var anika = results.Single(r => r.FullName == "Anika");
        anika.Total.Should().Be(94);
        anika.Percent.Should().Be(94);
        anika.Grade.Should().Be("A1");
        anika.Subjects.Select(s => s.Grade).Should().Equal("A1", "A1");    // 92%, 96%
        anika.Gpa.Should().Be(10);
        anika.Rank.Should().Be(1);

        var varun = results.Single(r => r.FullName == "Varun");
        varun.Subjects.Select(s => s.Grade).Should().Equal("B1", "C1");    // 80% (A2 starts at 81), 60% (B2 starts at 61)
        varun.Gpa.Should().Be(7);                                          // (8 + 6) / 2
        results.Single(r => r.FullName == "Charan").Rank.Should().Be(2);   // same marks as Varun
        varun.Rank.Should().Be(2);
    }

    [Fact]
    public void Grades_follow_the_scale_boundaries()
    {
        var scale = ExamResults.TelanganaScale.Select(t => new GradeBand { Grade = t.grade, MinPercent = t.min, GradePoint = t.gp })
            .OrderByDescending(b => b.MinPercent).ToList();
        string G(decimal p) => ExamResults.BandFor(scale, p)!.Grade;
        (G(100), G(91), G(90.99m), G(81), G(80), G(61), G(41), G(40), G(35), G(34.99m), G(0))
            .Should().Be(("A1", "A1", "A2", "A2", "B1", "B2", "C2", "D", "D", "E", "E"));
    }

    [Fact]
    public async Task Equal_percentages_share_a_rank_and_absent_counts_as_zero()
    {
        var db = Setup();
        await Enter(db, FA1, Telugu, (1, 40, false), (2, 40, false), (3, null, true));
        await Enter(db, FA1, Maths, (1, 40, false), (2, 40, false), (3, 50, false));

        var results = Results(await Exams(db).Results(FA1, ClassA));
        results.Single(r => r.FullName == "Anika").Rank.Should().Be(1);
        results.Single(r => r.FullName == "Varun").Rank.Should().Be(1);
        var charan = results.Single(r => r.FullName == "Charan");
        charan.Subjects[0].Grade.Should().Be("AB");
        charan.Percent.Should().Be(50);
        charan.Rank.Should().Be(3);
    }

    [Fact]
    public async Task A_result_is_not_final_until_every_subject_has_marks()
    {
        var db = Setup();
        await Enter(db, FA1, Telugu, (1, 40, false));
        var anika = Results(await Exams(db).Results(FA1, ClassA)).Single(r => r.FullName == "Anika");
        anika.Complete.Should().BeFalse();
        anika.Percent.Should().BeNull();
        anika.Rank.Should().BeNull();
    }

    [Fact]
    public async Task Marks_are_checked_against_the_maximum_and_a_locked_exam()
    {
        var db = Setup();
        Message(await Enter(db, FA1, Telugu, (1, 51, false))).Should().Contain("between 0 and 50");
        Message(await Enter(db, FA1, Telugu, (4, 10, false))).Should().Contain("not in this class");

        await Enter(db, FA1, Telugu, (1, 45, false));
        await Enter(db, FA1, Telugu, (1, null, false));                     // emptied: removed
        db.ExamMarks.Should().BeEmpty();

        db.Exams.Single(e => e.Id == FA1).IsLocked = true;
        db.SaveChanges();
        Message(await Enter(db, FA1, Telugu, (1, 45, false))).Should().Contain("locked");
    }

    [Fact]
    public async Task A_class_teacher_enters_marks_only_for_their_class()
    {
        var db = Setup();
        db.ExamClasses.Add(new ExamClass { ExamId = FA1, ClassId = ClassB });
        db.ClassSubjects.Add(new ClassSubject { ClassId = ClassB, SubjectId = Telugu });
        db.SaveChanges();

        var own = await Exams(db, userId: 2).SaveMarks(FA1, new MarksRequest { ClassId = ClassA, SubjectId = Telugu,
            Rows = new() { new MarkRow { StudentId = 1, Marks = 30 } } });
        own.Should().BeOfType<OkObjectResult>();

        var other = await Exams(db, userId: 2).SaveMarks(FA1, new MarksRequest { ClassId = ClassB, SubjectId = Telugu,
            Rows = new() { new MarkRow { StudentId = 4, Marks = 30 } } });
        other.Should().BeOfType<ForbidResult>();
    }

    [Fact]
    public async Task Several_exams_add_up_for_the_annual_result()
    {
        var db = Setup();
        await Enter(db, FA1, Telugu, (1, 50, false));
        await Enter(db, FA1, Maths, (1, 25, false));
        await Enter(db, SA1, Telugu, (1, 90, false));
        await Enter(db, SA1, Maths, (1, 60, false));

        var scale = await ExamResults.ScaleAsync(db);
        var exams = db.Exams.OrderBy(e => e.SortOrder).ToList();
        var r = ExamResults.Calculate(new[] { (1, "Anika", (string?)null, (int?)null, (string?)null) }, db.Subjects.OrderBy(s => s.SortOrder).ToList(),
            exams, db.ExamMarks.ToList(), scale).Single();
        r.Subjects[0].Marks.Should().Be(140);       // Telugu 50 + 90 of 150
        r.Subjects[0].MaxMarks.Should().Be(150);
        r.Total.Should().Be(225);
        r.MaxTotal.Should().Be(300);
        r.Percent.Should().Be(75);
        r.Grade.Should().Be("B1");
    }

    [Fact]
    public async Task Progress_cards_annual_cards_and_hall_tickets_are_pdfs()
    {
        var db = Setup();
        await Enter(db, FA1, Telugu, (1, 46, false), (2, 40, false), (3, null, true));
        await Enter(db, FA1, Maths, (1, 48, false), (2, 30, false), (3, 20, false));
        await Exams(db).SaveRemarks(FA1, new RemarksRequest { ClassId = ClassA, Rows = new() { new RemarkRow { StudentId = 1, Remark = "Excellent work" } } });

        foreach (var result in new[]
        {
            await Exams(db).ProgressCards(FA1, ClassA, null),
            await Exams(db).ProgressCards(FA1, ClassA, 1),
            await Exams(db).AnnualCards(ClassA, null),
            await Exams(db).HallTickets(SA1, ClassA),
        })
            ((FileContentResult)result).FileContents.Take(4).Should().Equal("%PDF"u8.ToArray());
    }

    [Fact]
    public async Task Standard_subjects_and_exams_are_set_up_once()
    {
        var db = Setup();
        await Exams(db).StandardSubjects(new StandardSubjectsRequest { Names = new() { "Telugu", "English", "Hindi" } });
        db.Subjects.Select(s => s.Name).Should().BeEquivalentTo(new[] { "Telugu", "Mathematics", "English", "Hindi" });
        db.ClassSubjects.Count(c => c.Subject.Name == "English").Should().Be(2);    // every active class

        await Exams(db).StandardExams();
        db.Exams.Select(e => e.Name).Should().BeEquivalentTo(new[] { "FA-1", "SA-1", "FA-2", "FA-3", "FA-4", "SA-2" });
        db.Exams.Single(e => e.Name == "SA-2").MaxMarks.Should().Be(100);
    }

    [Fact]
    public void Only_india_has_exams_in_the_menu()
    {
        SchoolMenu.ForAdmin("IN").Should().Contain(i => i.Key == "exams").And.Contain(i => i.Key == "marks");
        SchoolMenu.ForTeacher("IN").Should().Contain(i => i.Key == "marks");
        SchoolMenu.ForAdmin("MY").Should().NotContain(i => i.Key == "exams" || i.Key == "marks");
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
