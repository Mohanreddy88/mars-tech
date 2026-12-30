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
/// Results for parents: nothing is visible until the office publishes the class; published marks are closed; a parent
/// sees only their own child; the fees rule holds the marks and the PDF back, with exceptions per child.
/// Class V-A: Asiya (1, parent login 10) and Bhanu (2, parent login 11). FA-1 and FA-2, one subject.
/// </summary>
public class ExamPublishingTests
{
    private const int ClassA = 1, Telugu = 1, FA1 = 1, FA2 = 2, Asiya = 1, Bhanu = 2;

    private static HrmsDbContext Setup()
    {
        QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community;
        var db = new HrmsDbContext(new DbContextOptionsBuilder<HrmsDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        db.CompanySettings.Add(new CompanySettings { Id = 1, LegalName = "KT School", SchoolFeaturesEnabled = true, Country = "IN" });
        db.Users.AddRange(new User { Id = 1, Username = "admin", Email = "admin@school.test", Role = "Admin", IsActive = true },
            new User { Id = 10, Username = "asiya.p", Email = "a@p.test", Role = "Parent", IsActive = true },
            new User { Id = 11, Username = "bhanu.p", Email = "b@p.test", Role = "Parent", IsActive = true });
        db.SchoolClasses.Add(new SchoolClass { Id = ClassA, Name = "V-A" });
        db.Students.AddRange(new Student { Id = Asiya, FullName = "Asiya", ClassId = ClassA }, new Student { Id = Bhanu, FullName = "Bhanu", ClassId = ClassA });
        db.Parents.AddRange(new Parent { Id = 1, FullName = "Asiya's father", UserId = 10 }, new Parent { Id = 2, FullName = "Bhanu's father", UserId = 11 });
        db.StudentParents.AddRange(new StudentParent { StudentId = Asiya, ParentId = 1 }, new StudentParent { StudentId = Bhanu, ParentId = 2 });
        db.Subjects.Add(new Subject { Id = Telugu, Name = "Telugu" });
        db.ClassSubjects.Add(new ClassSubject { ClassId = ClassA, SubjectId = Telugu });
        db.AcademicYears.Add(new AcademicYear { Id = 1, Name = "2026-27", StartDate = new(2026, 4, 1), EndDate = new(2027, 3, 31), IsCurrent = true });
        db.Exams.AddRange(new Exam { Id = FA1, AcademicYearId = 1, Name = "FA-1", MaxMarks = 50, SortOrder = 1 },
            new Exam { Id = FA2, AcademicYearId = 1, Name = "FA-2", MaxMarks = 50, SortOrder = 2 });
        db.ExamClasses.AddRange(new ExamClass { ExamId = FA1, ClassId = ClassA }, new ExamClass { ExamId = FA2, ClassId = ClassA });
        db.ExamMarks.AddRange(new ExamMark { ExamId = FA1, StudentId = Asiya, SubjectId = Telugu, Marks = 45 },
            new ExamMark { ExamId = FA1, StudentId = Bhanu, SubjectId = Telugu, Marks = 30 },
            new ExamMark { ExamId = FA2, StudentId = Asiya, SubjectId = Telugu, Marks = 40 });
        db.SaveChanges();
        return db;
    }

    private static ExamsController As(HrmsDbContext db, int userId, string role) => new(db, new Settings(db), new NoAudit())
    {
        ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, $"{userId}"), new Claim(ClaimTypes.Role, role) }, "test"))
            }
        }
    };
    private static ExamsController Admin(HrmsDbContext db) => As(db, 1, "Admin");
    private static ExamsController AsiyasParent(HrmsDbContext db) => As(db, 10, "Parent");

    private static JsonElement Json(IActionResult r) => JsonSerializer.SerializeToElement(((OkObjectResult)r).Value,
        new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
    private static string? Message(IActionResult r) =>
        (r as ObjectResult)?.Value?.GetType().GetProperty("message")?.GetValue((r as ObjectResult)!.Value) as string;
    private static async Task<List<JsonElement>> Seen(HrmsDbContext db) =>
        Json(await AsiyasParent(db).MyResults(Asiya)).GetProperty("exams").EnumerateArray().ToList();
    private static Task<IActionResult> Publish(HrmsDbContext db, int exam) => Admin(db).Publish(exam, new PublishRequest { ClassId = ClassA });
    private static void Invoice(HrmsDbContext db, DateTime due, DateTime? sent, int? plan = null)
    {
        db.FeeInvoices.Add(new FeeInvoice { InvoiceNo = Guid.NewGuid().ToString()[..8], StudentId = Asiya, Year = due.Year, Month = due.Month,
            DueDate = due, Total = 12000, AmountPaid = 2000, Status = FeeInvoice.Partial, SentAt = sent, StudentFeePlanId = plan });
        db.SaveChanges();
    }
    private static Task Rule(HrmsDbContext db, string? rule, bool rank = false) =>
        Admin(db).SaveResultsSettings(new ResultsSettingsRequest { FeeRule = rule, ShowRank = rank });

    [Fact]
    public async Task Parents_see_nothing_until_published_and_nothing_again_after_unpublishing()
    {
        var db = Setup();
        (await Seen(db)).Should().BeEmpty();
        (await AsiyasParent(db).MyCard(FA1, Asiya)).Should().BeOfType<NotFoundObjectResult>();

        (await Publish(db, FA1)).Should().BeOfType<OkObjectResult>();
        var e = (await Seen(db)).Single();
        e.GetProperty("state").GetString().Should().Be("Ready");
        e.GetProperty("result").GetProperty("total").GetDecimal().Should().Be(45);
        (await AsiyasParent(db).MyCard(FA1, Asiya)).Should().BeOfType<FileContentResult>();

        await Admin(db).Unpublish(FA1, ClassA);
        (await Seen(db)).Should().BeEmpty();
    }

    [Fact]
    public async Task A_parent_never_gets_another_child_and_staff_pages_stay_closed_to_parents()
    {
        var db = Setup();
        await Publish(db, FA1);
        (await AsiyasParent(db).MyResults(Bhanu)).Should().BeOfType<ForbidResult>();
        (await AsiyasParent(db).MyCard(FA1, Bhanu)).Should().BeOfType<ForbidResult>();
        (await AsiyasParent(db).Results(FA1, ClassA)).Should().BeOfType<ForbidResult>();
        (await AsiyasParent(db).ProgressCards(FA1, ClassA, Asiya)).Should().BeOfType<ForbidResult>();
    }

    [Fact]
    public async Task Published_marks_and_remarks_are_closed_for_that_exam_only()
    {
        var db = Setup();
        await Publish(db, FA1);
        var cells = new List<GridCell> { new() { StudentId = Asiya, SubjectId = Telugu, Marks = 10 } };
        Message(await Admin(db).SaveGrid(FA1, new GridMarksRequest { ClassId = ClassA, Cells = cells })).Should().Contain("published");
        Message(await Admin(db).SaveMarks(FA1, new MarksRequest { ClassId = ClassA, SubjectId = Telugu })).Should().Contain("published");
        Message(await Admin(db).SaveRemarks(FA1, new RemarksRequest { ClassId = ClassA })).Should().Contain("published");
        db.ExamMarks.Single(m => m.ExamId == FA1 && m.StudentId == Asiya).Marks.Should().Be(45);
        (await Admin(db).SaveGrid(FA2, new GridMarksRequest { ClassId = ClassA, Cells = cells })).Should().BeOfType<OkObjectResult>();
    }

    [Fact]
    public async Task A_child_with_missing_marks_is_not_ready_and_an_empty_exam_cannot_be_published()
    {
        var db = Setup();
        db.ExamMarks.Remove(db.ExamMarks.Single(m => m.ExamId == FA1 && m.StudentId == Asiya));
        db.SaveChanges();
        await Publish(db, FA1);
        var e = (await Seen(db)).Single();
        e.GetProperty("state").GetString().Should().Be("NotReady");
        e.GetProperty("result").ValueKind.Should().Be(JsonValueKind.Null);
        (await AsiyasParent(db).MyCard(FA1, Asiya)).Should().BeOfType<BadRequestObjectResult>();

        db.ExamMarks.RemoveRange(db.ExamMarks.Where(m => m.ExamId == FA2));
        db.SaveChanges();
        Message(await Publish(db, FA2)).Should().Contain("No child");
    }

    [Fact]
    public async Task Fees_due_hold_back_the_marks_and_the_card_until_the_office_allows_the_child()
    {
        var db = Setup();
        await Publish(db, FA1);
        Invoice(db, SchoolClock.Today.AddDays(-3), sent: DateTime.UtcNow);
        (await Seen(db)).Single().GetProperty("state").GetString().Should().Be("Ready", "no rule is set");

        await Rule(db, "DueNow");
        var e = (await Seen(db)).Single();
        e.GetProperty("state").GetString().Should().Be("FeesDue");
        e.GetProperty("feesDue").GetDecimal().Should().Be(10000);
        e.GetProperty("canPay").GetBoolean().Should().BeTrue();
        e.GetProperty("result").ValueKind.Should().Be(JsonValueKind.Null, "the marks must not be sent");
        (await AsiyasParent(db).MyCard(FA1, Asiya)).Should().BeOfType<BadRequestObjectResult>();

        await Admin(db).SetFeeWaiver(FA1, new FeeWaiverRequest { StudentId = Asiya, Allow = true });
        (await Seen(db)).Single().GetProperty("state").GetString().Should().Be("Ready");
        await Admin(db).SetFeeWaiver(FA1, new FeeWaiverRequest { StudentId = Asiya, Allow = false });
        (await Seen(db)).Single().GetProperty("state").GetString().Should().Be("FeesDue");
    }

    [Fact]
    public async Task Later_terms_count_only_under_the_whole_year_rule_and_next_years_fees_never()
    {
        var db = Setup();
        await Publish(db, FA1);
        db.AcademicYears.Add(new AcademicYear { Id = 2, Name = "2027-28", StartDate = new(2027, 4, 1), EndDate = new(2028, 3, 31) });
        db.StudentFeePlans.AddRange(new StudentFeePlan { Id = 1, StudentId = Asiya, AcademicYearId = 1 }, new StudentFeePlan { Id = 2, StudentId = Asiya, AcademicYearId = 2 });
        db.SaveChanges();
        var later = SchoolClock.Today.AddDays(30);
        Invoice(db, later, sent: null, plan: 2);
        await Rule(db, "Year");
        (await Seen(db)).Single().GetProperty("state").GetString().Should().Be("Ready", "only next year's fees are open");

        Invoice(db, later, sent: null, plan: 1);
        await Rule(db, "DueNow");
        (await Seen(db)).Single().GetProperty("state").GetString().Should().Be("Ready");
        await Rule(db, "Year");
        var e = (await Seen(db)).Single();
        e.GetProperty("state").GetString().Should().Be("FeesDue");
        e.GetProperty("canPay").GetBoolean().Should().BeFalse("the invoice was not sent, so the parent can't see it");
    }

    [Fact]
    public async Task The_rank_is_sent_only_when_the_school_shows_it()
    {
        var db = Setup();
        await Publish(db, FA1);
        (await Seen(db)).Single().GetProperty("result").GetProperty("rank").ValueKind.Should().Be(JsonValueKind.Null);
        await Rule(db, null, rank: true);
        (await Seen(db)).Single().GetProperty("result").GetProperty("rank").GetInt32().Should().Be(1);
    }

    [Fact]
    public async Task Taking_the_class_out_of_the_exam_takes_the_results_away_from_parents()
    {
        var db = Setup();
        await Publish(db, FA1);
        db.SchoolClasses.Add(new SchoolClass { Id = 2, Name = "VI-A" });
        db.SaveChanges();
        await Admin(db).UpdateExam(FA1, new ExamRequest { Name = "FA-1", MaxMarks = 50, ClassIds = new() { 2 } });
        db.ExamPublications.Should().BeEmpty();
        (await Seen(db)).Should().BeEmpty();
    }

    private sealed class NoAudit : IAuditService
    {
        public Task LogAsync(string action, string entityType, string? entityId, string description, string username,
            int? userId = null, string? oldValues = null, string? newValues = null, string? ipAddress = null) => Task.CompletedTask;
    }

    private sealed class Settings : ICompanySettingsService
    {
        private readonly HrmsDbContext _db;
        public Settings(HrmsDbContext db) => _db = db;
        public Task<CompanySettings> GetAsync() => _db.CompanySettings.FirstAsync();
    }
}
