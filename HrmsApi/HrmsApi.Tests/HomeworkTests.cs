using System.Security.Claims;
using System.Text.Json;
using FluentAssertions;
using HrmsApi.Controllers;
using HrmsApi.Data;
using HrmsApi.Hubs;
using HrmsApi.Models;
using HrmsApi.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace HrmsApi.Tests;

/// <summary>
/// Homework: who may give it (office, teachers named on the class, subject teachers for their own subject), what
/// parents see, files, the tick, and the one notice per class at the school's time.
/// Classes 5-A (1) and 5-B (2). Leela (employee 1, login 2) is 5-A's class teacher and takes Maths in 5-B.
/// Asiya (5-A, parent login 10), Bhanu (5-B, parent login 11).
/// </summary>
public class HomeworkTests
{
    private const int A = 1, B = 2, Asiya = 1, Bhanu = 2, Leela = 2, Other = 3;

    private static HrmsDbContext Setup(bool on = true)
    {
        SchoolClock.UseCountry("IN");
        var db = new HrmsDbContext(new DbContextOptionsBuilder<HrmsDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        db.CompanySettings.Add(new CompanySettings { Id = 1, LegalName = "KT School", SchoolFeaturesEnabled = true, Country = "IN", HomeworkEnabled = on });
        db.Users.AddRange(new User { Id = 1, Username = "admin", Email = "admin@school.test", Role = "Admin", IsActive = true },
            new User { Id = Leela, Username = "leela", Email = "leela@school.test", Role = "Employee", IsActive = true },
            new User { Id = Other, Username = "clerk", Email = "clerk@school.test", Role = "Employee", IsActive = true },
            new User { Id = 10, Username = "asiya.p", Email = "a@p.test", Role = "Parent", IsActive = true },
            new User { Id = 11, Username = "bhanu.p", Email = "b@p.test", Role = "Parent", IsActive = true });
        db.Employees.AddRange(new Employee { Id = 1, Name = "Leela", Email = "leela@school.test", IsActive = true },
            new Employee { Id = 2, Name = "Clerk", Email = "clerk@school.test", IsActive = true });
        db.SchoolClasses.AddRange(new SchoolClass { Id = A, Name = "5-A", ClassTeacherId = 1 }, new SchoolClass { Id = B, Name = "5-B" });
        db.TimetableSlots.Add(new TimetableSlot { Id = 1, ClassId = B, DayOfWeek = 1, Subject = "Maths", TeacherEmployeeId = 1, StartTime = new(9, 0, 0), EndTime = new(9, 40, 0) });
        db.Students.AddRange(new Student { Id = Asiya, FullName = "Asiya", ClassId = A }, new Student { Id = Bhanu, FullName = "Bhanu", ClassId = B });
        db.Parents.AddRange(new Parent { Id = 1, FullName = "Asiya's father", UserId = 10 }, new Parent { Id = 2, FullName = "Bhanu's father", UserId = 11 });
        db.StudentParents.AddRange(new StudentParent { StudentId = Asiya, ParentId = 1 }, new StudentParent { StudentId = Bhanu, ParentId = 2 });
        db.SaveChanges();
        return db;
    }

    private static HomeworkController As(HrmsDbContext db, int userId, string role, IMediaStore? media = null) =>
        new(db, new Settings(db), media ?? new Media(), new NoAudit())
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, $"{userId}"), new Claim(ClaimTypes.Role, role) }, "test"))
                }
            }
        };
    private static HomeworkController Admin(HrmsDbContext db) => As(db, 1, "Admin");
    private static HomeworkController Teacher(HrmsDbContext db, IMediaStore? m = null) => As(db, Leela, "Employee", m);
    private static HomeworkController AsiyasParent(HrmsDbContext db, IMediaStore? m = null) => As(db, 10, "Parent", m);

    private static JsonElement Json(IActionResult r) => JsonSerializer.SerializeToElement(((OkObjectResult)r).Value,
        new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
    private static string? Message(IActionResult r) =>
        (r as ObjectResult)?.Value?.GetType().GetProperty("message")?.GetValue((r as ObjectResult)!.Value) as string;
    private static HomeworkRequest Req(string subject, params int[] classes) =>
        new() { ClassIds = classes.ToList(), Subject = subject, Text = "Page 12, sums 1 to 5" };
    private static List<int> Ids(IActionResult r) => Json(r).GetProperty("ids").EnumerateArray().Select(x => x.GetInt32()).ToList();

    [Fact]
    public async Task Off_until_the_school_switches_it_on()
    {
        var db = Setup(on: false);
        Message(await Admin(db).Create(Req("Maths", A))).Should().Contain("switched off");
        Message(await Admin(db).Day(null)).Should().Contain("switched off");
        Message(await AsiyasParent(db).ForChild(Asiya)).Should().Contain("switched off");
        (await Admin(db).SaveSettings(new HomeworkSettingsRequest { Enabled = true, NoticeAt = "25:00" })).Should().BeOfType<BadRequestObjectResult>();
        await Admin(db).SaveSettings(new HomeworkSettingsRequest { Enabled = true, NoticeAt = "17:15" });
        (await Admin(db).Create(Req("Maths", A))).Should().BeOfType<OkObjectResult>();
        Json(await Admin(db).Day(null)).GetProperty("noticeAt").GetString().Should().Be("17:15");
    }

    [Fact]
    public async Task Class_teacher_gives_any_subject_subject_teacher_only_their_own()
    {
        var db = Setup();
        (await Teacher(db).Create(Req("Telugu", A))).Should().BeOfType<OkObjectResult>();
        Ids(await Teacher(db).Create(Req("maths", A, B))).Should().HaveCount(2, "Maths is Leela's subject in 5-B");
        Message(await Teacher(db).Create(Req("Telugu", A, B))).Should().Contain("own subjects in 5-B");
        (await db.Homework.CountAsync(h => h.Subject == "Telugu")).Should().Be(1, "nothing is saved when one class is refused");
        (await As(db, Other, "Employee").Create(Req("Maths", A))).Should().BeOfType<ForbidResult>();
        (await As(db, Other, "Employee").Day(null)).Should().BeOfType<ForbidResult>();
        (await AsiyasParent(db).Create(Req("Maths", A))).Should().BeOfType<ForbidResult>();
        (await AsiyasParent(db).Day(null)).Should().BeOfType<ForbidResult>();
    }

    [Fact]
    public async Task A_removed_timetable_period_ends_the_subject_teachers_access()
    {
        var db = Setup();
        var id = Ids(await Teacher(db).Create(Req("Maths", B))).Single();
        db.TimetableSlots.Single().RemovedOn = SchoolClock.Today;
        db.SaveChanges();
        (await Teacher(db).Create(Req("Maths", B))).Should().BeOfType<ForbidResult>();
        (await Teacher(db).Delete(id)).Should().BeOfType<ForbidResult>();
    }

    [Fact]
    public async Task Only_the_author_or_the_office_changes_it()
    {
        var db = Setup();
        var id = Ids(await Admin(db).Create(Req("Telugu", A))).Single();
        (await Teacher(db).Update(id, Req("Telugu"))).Should().BeOfType<ForbidResult>();
        (await Teacher(db).Delete(id)).Should().BeOfType<ForbidResult>();
        var own = Ids(await Teacher(db).Create(Req("Maths", B))).Single();
        Message(await Teacher(db).Update(own, Req("Telugu"))).Should().Contain("own subjects");
        (await Teacher(db).Update(own, new HomeworkRequest { Subject = "Maths", Text = "Page 13" })).Should().BeOfType<OkObjectResult>();
        (await Admin(db).Delete(own)).Should().BeOfType<NoContentResult>();
        (await db.Homework.CountAsync()).Should().Be(1);
    }

    [Fact]
    public async Task Dates_are_checked_and_the_due_date_skips_holidays_and_sundays()
    {
        var db = Setup();
        var today = SchoolClock.Today;
        Message(await Admin(db).Create(new HomeworkRequest { ClassIds = new() { A }, Subject = "Maths", Text = "x", Date = today.AddDays(-1) })).Should().Contain("not an earlier");
        Message(await Admin(db).Create(new HomeworkRequest { ClassIds = new() { A }, Subject = "Maths", Text = "x", DueDate = today.AddDays(-1) })).Should().Contain("before the homework");
        Message(await Admin(db).Create(new HomeworkRequest { ClassIds = new() { A }, Subject = "Maths", Text = " " })).Should().Contain("Write");
        Message(await Admin(db).Create(Req("Maths"))).Should().Contain("Choose a class");

        var saturday = today.AddDays((DayOfWeek.Saturday - today.DayOfWeek + 7) % 7);
        db.PublicHolidays.Add(new PublicHoliday { Name = "Holiday", Date = saturday.AddDays(2) });
        db.SaveChanges();
        await Admin(db).Create(new HomeworkRequest { ClassIds = new() { A }, Subject = "Maths", Text = "x", Date = saturday });
        db.Homework.Single().DueDate.Should().Be(saturday.AddDays(3), "Sunday and Monday's holiday are skipped");
    }

    [Fact]
    public async Task Parents_see_only_their_childs_class_from_its_date_and_tick_it()
    {
        var db = Setup();
        var today = SchoolClock.Today;
        var mine = Ids(await Admin(db).Create(Req("Maths", A))).Single();
        var theirs = Ids(await Admin(db).Create(Req("Maths", B))).Single();
        var later = Ids(await Admin(db).Create(new HomeworkRequest { ClassIds = new() { A }, Subject = "Hindi", Text = "x", Date = today.AddDays(1) })).Single();
        db.Homework.Add(new Homework { ClassId = A, Date = today.AddDays(-3), DueDate = today.AddDays(-2), Subject = "Science", Text = "old", CreatedByName = "Leela" });
        db.SaveChanges();

        var seen = Json(await AsiyasParent(db).ForChild(Asiya));
        seen.GetProperty("dueSoon").EnumerateArray().Single().GetProperty("id").GetInt32().Should().Be(mine);
        seen.GetProperty("earlier").EnumerateArray().Single().GetProperty("subject").GetString().Should().Be("Science");
        (await AsiyasParent(db).ForChild(Bhanu)).Should().BeOfType<ForbidResult>();

        await AsiyasParent(db).SetDone(mine, new HomeworkDoneRequest { StudentId = Asiya, Done = true });
        await AsiyasParent(db).SetDone(mine, new HomeworkDoneRequest { StudentId = Asiya, Done = true });
        Json(await AsiyasParent(db).ForChild(Asiya)).GetProperty("dueSoon")[0].GetProperty("done").GetBoolean().Should().BeTrue();
        await AsiyasParent(db).SetDone(mine, new HomeworkDoneRequest { StudentId = Asiya, Done = false });
        db.HomeworkDone.Should().BeEmpty();
        foreach (var id in new[] { theirs, later })
            (await AsiyasParent(db).SetDone(id, new HomeworkDoneRequest { StudentId = Asiya, Done = true })).Should().BeOfType<NotFoundObjectResult>();
        (await AsiyasParent(db).SetDone(theirs, new HomeworkDoneRequest { StudentId = Bhanu, Done = true })).Should().BeOfType<ForbidResult>();
    }

    [Fact]
    public async Task Files_are_checked_by_content_copied_per_class_and_closed_to_other_parents()
    {
        var db = Setup();
        var media = new Media();
        var ids = Ids(await Teacher(db).Create(Req("Maths", A, B)));
        (await Teacher(db, media).AddFile(ids, Upload("sheet.pdf", "%PDF-1.7 x"), default)).Should().BeOfType<OkObjectResult>();
        db.HomeworkFiles.Select(f => f.HomeworkId).Should().BeEquivalentTo(ids);
        media.Saved.Should().HaveCount(2).And.OnlyHaveUniqueItems();
        Message(await Teacher(db, media).AddFile(ids, Upload("virus.pdf", "MZ-not-a-pdf"), default)).Should().Contain("photo");
        media.Saved.Should().HaveCount(2);

        var office = Ids(await Admin(db).Create(Req("Telugu", A)));
        (await Teacher(db, media).AddFile(office, Upload("a.pdf", "%PDF-1.7 x"), default)).Should().BeOfType<ForbidResult>();

        var bFile = db.HomeworkFiles.Single(f => f.HomeworkId == ids[1]).Id;
        (await AsiyasParent(db, media).GetFile(bFile)).Should().BeOfType<ForbidResult>();
        (await As(db, 11, "Parent", media).GetFile(bFile)).Should().BeOfType<PhysicalFileResult>();

        for (var i = 1; i < Homework.MaxFiles; i++) await Teacher(db, media).AddFile(ids, Upload("p.pdf", "%PDF-1.7 x"), default);
        Message(await Teacher(db, media).AddFile(ids, Upload("p.pdf", "%PDF-1.7 x"), default)).Should().Contain("at most");
    }

    [Fact]
    public async Task One_notice_per_class_at_the_schools_time_and_later_homework_on_its_own()
    {
        var db = Setup();
        foreach (var s in new[] { "Maths", "Telugu" }) await Admin(db).Create(Req(s, A));
        await Admin(db).Create(new HomeworkRequest { ClassIds = new() { A }, Subject = "Hindi", Text = "x", Date = SchoolClock.Today.AddDays(1) });
        DateTime At(int h, int m) => DateTime.SpecifyKind(SchoolClock.Today.AddHours(h).AddMinutes(m) - SchoolClock.Offset, DateTimeKind.Utc);
        Task Run(DateTime t) => HomeworkNotices.RunAsync(db, new NoPush(), new NoLive(), t);

        await Run(At(16, 29));
        db.Notifications.Should().BeEmpty();
        await Run(At(16, 30));
        await Run(At(16, 32));
        var n = db.Notifications.Single();
        (n.UserId, n.Title, n.Message, n.Link).Should().Be((10, "Homework for 5-A", "Maths, Telugu", $"/parent/child/{Asiya}?view=homework"));

        await Admin(db).Create(Req("Science", A, B));
        await Run(At(18, 0));
        db.Notifications.Where(x => x.Message == "Science").Select(x => x.UserId).Should().BeEquivalentTo(new[] { 10, 11 });

        db.CompanySettings.Single().HomeworkEnabled = false;
        db.Homework.Add(new Homework { ClassId = A, Date = SchoolClock.Today, DueDate = SchoolClock.Today, Subject = "English", Text = "x", CreatedByName = "x" });
        db.SaveChanges();
        await Run(At(18, 2));
        db.Notifications.Should().HaveCount(3, "nothing is sent while homework is off");
    }

    [Fact]
    public async Task The_day_lists_every_class_with_its_subjects()
    {
        var db = Setup();
        db.Subjects.Add(new Subject { Id = 1, Name = "Telugu" });
        db.ClassSubjects.Add(new ClassSubject { ClassId = A, SubjectId = 1 });
        db.SaveChanges();
        await Admin(db).Create(Req("Telugu", A));
        var office = Json(await Admin(db).Day(null)).GetProperty("classes").EnumerateArray().ToList();
        office.Select(c => c.GetProperty("rows").GetArrayLength()).Should().Equal(1, 0);
        office[1].GetProperty("subjects")[0].GetString().Should().Be("Maths", "no subjects list: the timetable's");
        var teacher = Json(await Teacher(db).Day(null)).GetProperty("classes").EnumerateArray().ToList();
        teacher.Select(c => c.GetProperty("anySubject").GetBoolean()).Should().Equal(true, false);
        teacher[0].GetProperty("rows")[0].GetProperty("canEdit").GetBoolean().Should().BeFalse();
    }

    [Fact]
    public void The_menu_has_homework_only_when_switched_on()
    {
        foreach (var c in new[] { "MY", "IN" })
        {
            SchoolMenu.ForAdmin(c).Concat(SchoolMenu.ForTeacher(c)).Should().NotContain(i => i.Key == "homework");
            var keys = SchoolMenu.ForTeacher(c, homework: true).Select(i => i.Key).ToList();
            keys.IndexOf("homework").Should().Be(keys.IndexOf("attendance") + 1);
        }
    }

    private static IFormFile Upload(string name, string content)
    {
        var bytes = System.Text.Encoding.ASCII.GetBytes(content);
        return new FormFile(new MemoryStream(bytes), 0, bytes.Length, "file", name);
    }

    private sealed class Media : IMediaStore
    {
        public List<string> Saved { get; } = new();
        public Task<(string relativePath, long size)> SaveAsync(string folder, string extension, Stream content, long maxBytes, CancellationToken ct = default)
        {
            var path = $"{folder}/{Guid.NewGuid():N}{extension}";
            Saved.Add(path);
            return Task.FromResult((path, content.Length));
        }
        public string? FullPath(string relativePath) => "C:/media/" + relativePath;
        public void Delete(string relativePath) => Saved.Remove(relativePath);
        public void DeleteFolder(string relativeFolder) { }
        public string CompanyFolder => "test";
        public string Sign(string kind, int id, TimeSpan lifetime) => "exp=1&sig=x";
        public bool Verify(string kind, int id, long exp, string? sig) => false;
    }

    private sealed class NoPush : IPushService
    {
        public bool Enabled => false;
        public Task SendToUsersAsync(HrmsDbContext db, IReadOnlyCollection<int> userIds, string title, string body, string type, string? link = null) => Task.CompletedTask;
    }

    private sealed class NoLive : IChatNotifier
    {
        public Task SendAsync(IEnumerable<int> userIds, string eventName, object payload) => Task.CompletedTask;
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
