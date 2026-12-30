using System.Security.Claims;
using System.Text.Json;
using ClosedXML.Excel;
using FluentAssertions;
using HrmsApi.Controllers;
using HrmsApi.Data;
using HrmsApi.Hubs;
using HrmsApi.Models;
using HrmsApi.Platform;
using HrmsApi.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace HrmsApi.Tests;

/// <summary>
/// Admission enquiries: who may use them, follow-ups, admission from an enquiry, the public form, the report and the
/// morning notice. Classes 1st-A and 1st-B (two sections), LKG (one). Asha (login 2) is the chosen receptionist,
/// Ravi (login 3) a teacher who isn't chosen; login 10 is a parent with mobile +919876500001 (child Old Child).
/// </summary>
public class EnquiryTests
{
    private const int Asha = 2, Ravi = 3;
    private const string Known = "98765 00001", Fresh = "98765 43210";

    private static HrmsDbContext Setup(string country = "IN", bool form = true)
    {
        SchoolClock.UseCountry(country);
        var db = new HrmsDbContext(new DbContextOptionsBuilder<HrmsDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        db.CompanySettings.Add(new CompanySettings { Id = 1, LegalName = "KT School", SchoolFeaturesEnabled = true, Country = country, EnquiryFormEnabled = form });
        db.Users.AddRange(new User { Id = 1, Username = "admin", Email = "admin@school.test", Role = "Admin", IsActive = true },
            new User { Id = Asha, Username = "asha", Email = "asha@school.test", Role = "Employee", IsActive = true },
            new User { Id = Ravi, Username = "ravi", Email = "ravi@school.test", Role = "Employee", IsActive = true },
            new User { Id = 10, Username = "parent", Email = "p@p.test", Role = "Parent", IsActive = true });
        db.Employees.AddRange(new Employee { Id = 1, Name = "Asha", Email = "asha@school.test", IsActive = true },
            new Employee { Id = 2, Name = "Ravi", Email = "ravi@school.test", IsActive = true });
        db.EnquiryStaff.Add(new EnquiryStaff { UserId = Asha });
        db.SchoolClasses.AddRange(new SchoolClass { Id = 1, Name = "LKG", SortOrder = 1 }, new SchoolClass { Id = 2, Name = "1st-A", SortOrder = 2 },
            new SchoolClass { Id = 3, Name = "1st-B", SortOrder = 3 });
        db.Students.Add(new Student { Id = 1, FullName = "Old Child", ClassId = 2 });
        db.Parents.Add(new Parent { Id = 1, FullName = "Imran", UserId = 10, Phone = "+919876500001", Relationship = "Father" });
        db.StudentParents.Add(new StudentParent { StudentId = 1, ParentId = 1 });
        db.SaveChanges();
        return db;
    }

    private static ControllerContext Ctx(int userId, string role) => new()
    {
        HttpContext = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, $"{userId}"), new Claim(ClaimTypes.Role, role) }, "test"))
        }
    };
    private static EnquiriesController As(HrmsDbContext db, int userId, string role = "Employee") =>
        new(db, new Settings(db), new NoAudit(), new Tenant()) { ControllerContext = Ctx(userId, role) };
    private static EnquiriesController Admin(HrmsDbContext db) => As(db, 1, "Admin");
    private static EnquiryFormController Form(HrmsDbContext db) =>
        new(db, new Settings(db), new NoPush(), new NoLive()) { ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() } };

    private static JsonElement Json(IActionResult r) => JsonSerializer.SerializeToElement(((ObjectResult)r).Value,
        new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
    private static string? Message(IActionResult r) =>
        (r as ObjectResult)?.Value?.GetType().GetProperty("message")?.GetValue((r as ObjectResult)!.Value) as string;
    private static EnquiryRequest Req(string name = "Suresh", string mobile = Fresh, string cls = "1st", string? child = null) =>
        new() { ParentName = name, Mobile = mobile, ClassWanted = cls, ChildName = child };
    private static async Task<int> Add(HrmsDbContext db, EnquiryRequest? req = null, int by = 1) =>
        Json(await As(db, by, by == 1 ? "Admin" : "Employee").Create(req ?? Req())).GetProperty("id").GetInt32();
    private static EnquiryFollowUpRequest Call(string status = Enquiry.FollowingUp, string note = "Will visit on Monday", int days = 2) =>
        new() { Status = status, Note = note, NextDate = SchoolClock.Today.AddDays(days) };

    [Fact]
    public async Task Only_admins_and_the_chosen_staff()
    {
        var db = Setup();
        var id = await Add(db);
        (await As(db, Asha).List()).Should().BeOfType<OkObjectResult>();
        foreach (var c in new[] { As(db, Ravi), As(db, 10, "Parent") })
        {
            (await c.List()).Should().BeOfType<ForbidResult>();
            (await c.Get(id)).Should().BeOfType<ForbidResult>();
            (await c.Options()).Should().BeOfType<ForbidResult>();
            (await c.Check(Known)).Should().BeOfType<ForbidResult>();
            (await c.Create(Req())).Should().BeOfType<ForbidResult>();
            (await c.Update(id, Req())).Should().BeOfType<ForbidResult>();
            (await c.FollowUp(id, Call())).Should().BeOfType<ForbidResult>();
        }
        // No longer chosen, or the login became a parent's: access ends at once
        db.Users.Find(Asha)!.Role = "Parent"; db.SaveChanges();
        (await As(db, Asha).List()).Should().BeOfType<ForbidResult>();
    }

    [Theory]
    [InlineData(nameof(EnquiriesController.Delete)), InlineData(nameof(EnquiriesController.ForAdmission)), InlineData(nameof(EnquiriesController.LinkStudent))]
    [InlineData(nameof(EnquiriesController.Report)), InlineData(nameof(EnquiriesController.ExportReport))]
    [InlineData(nameof(EnquiriesController.GetSettings)), InlineData(nameof(EnquiriesController.SaveSettings))]
    public void Admission_report_and_settings_are_for_admins(string action) =>
        typeof(EnquiriesController).GetMethod(action)!.GetCustomAttributes(typeof(Microsoft.AspNetCore.Authorization.AuthorizeAttribute), true)
            .Cast<Microsoft.AspNetCore.Authorization.AuthorizeAttribute>().Should().Contain(a => a.Roles == "Admin");

    [Fact]
    public async Task Name_mobile_and_class_are_enough()
    {
        var db = Setup();
        var e = db.Enquiries.Find(await Add(db))!;
        e.Mobile.Should().Be("+919876543210");
        e.Status.Should().Be(Enquiry.New);
        e.NextDate.Should().BeAfter(SchoolClock.Today, "the first call is on the next school day");
        e.NextDate!.Value.DayOfWeek.Should().NotBe(DayOfWeek.Sunday);
        e.ForYear.Should().Be(Enquiries.UsualYear(SchoolClock.Today));
        Message(await Admin(db).Create(Req(name: " "))).Should().Contain("name");
        Message(await Admin(db).Create(Req(mobile: "12345"))).Should().Contain("10 digits");
        Message(await Admin(db).Create(Req(mobile: "40 2345 6789"))).Should().Contain("mobile", "a landline can't get WhatsApp");
        Message(await Admin(db).Create(Req(cls: "13th"))).Should().Contain("class");
        var bad = Req(); bad.HandledByUserId = Ravi;
        Message(await Admin(db).Create(bad)).Should().Contain("handles");
        bad = Req(); bad.NextDate = SchoolClock.Today.AddDays(-1);
        Message(await Admin(db).Create(bad)).Should().Contain("past");
        db.Enquiries.Count().Should().Be(1);
    }

    [Fact]
    public async Task Tells_when_the_mobile_is_already_known()
    {
        var db = Setup();
        var id = await Add(db, Req(mobile: Known));
        var r = Json(await As(db, Asha).Check("+91 98765 00001"));
        r.GetProperty("enquiries").GetArrayLength().Should().Be(1);
        r.GetProperty("children")[0].GetProperty("fullName").GetString().Should().Be("Old Child");
        Json(await Admin(db).Check(Known, id)).GetProperty("enquiries").GetArrayLength().Should().Be(0);
        Json(await Admin(db).Check("98")).GetProperty("children").GetArrayLength().Should().Be(0);
    }

    [Fact]
    public async Task Follow_ups_keep_the_history_and_need_a_next_date()
    {
        var db = Setup();
        var id = await Add(db);
        Message(await As(db, Asha).FollowUp(id, new() { Status = Enquiry.FollowingUp, Note = "Rang" })).Should().Contain("next");
        Message(await As(db, Asha).FollowUp(id, Call(note: " "))).Should().Contain("one line");
        Message(await As(db, Asha).FollowUp(id, Call(status: Enquiry.Admitted))).Should().Contain("status", "only the admission itself admits");
        (await As(db, Asha).FollowUp(id, Call())).Should().BeOfType<OkObjectResult>();
        (await Admin(db).FollowUp(id, Call(Enquiry.Visited, "Liked the school", 5))).Should().BeOfType<OkObjectResult>();
        var e = db.Enquiries.Find(id)!;
        e.HandledByUserId.Should().Be(Asha, "the first to call handles it");
        Message(await Admin(db).FollowUp(id, new() { Status = Enquiry.NotJoining })).Should().Contain("why");
        Message(await Admin(db).FollowUp(id, new() { Status = Enquiry.NotJoining, Reason = "Other" })).Should().Contain("reason");
        await Admin(db).FollowUp(id, new() { Status = Enquiry.NotJoining, Reason = "Too far" });
        e.NextDate.Should().BeNull();
        var got = Json(await Admin(db).Get(id));
        got.GetProperty("history").EnumerateArray().Select(h => h.GetProperty("note").GetString())
            .Should().Equal("Not joining: Too far", "Liked the school", "Will visit on Monday");
        await Admin(db).FollowUp(id, Call());
        (e.Status, e.Reason).Should().Be((Enquiry.FollowingUp, null), "they rang back: it is open again");
    }

    [Fact]
    public async Task Call_today_lists_late_ones_first_and_search_looks_everywhere()
    {
        var db = Setup();
        var today = SchoolClock.Today;
        db.Enquiries.AddRange(
            new Enquiry { Id = 1, ParentName = "Today", Mobile = "+919000000001", ClassWanted = "LKG", ForYear = "2020-21", NextDate = today, EnquiredOn = today },
            new Enquiry { Id = 2, ParentName = "Late", Mobile = "+919000000002", ClassWanted = "LKG", ForYear = "2020-21", NextDate = today.AddDays(-3), EnquiredOn = today, HandledByUserId = Asha },
            new Enquiry { Id = 3, ParentName = "Later", Mobile = "+919000000003", ClassWanted = "LKG", ForYear = "2020-21", NextDate = today.AddDays(1), EnquiredOn = today },
            new Enquiry { Id = 4, ParentName = "Gone", Mobile = "+919000000004", ClassWanted = "LKG", ForYear = "2020-21", Status = Enquiry.NotJoining, EnquiredOn = today });
        db.SaveChanges();
        static List<int> Ids(IActionResult r) => Json(r).GetProperty("rows").EnumerateArray().Select(x => x.GetProperty("id").GetInt32()).ToList();
        var list = await Admin(db).List();
        Ids(list).Should().Equal(2, 1);
        Json(list).GetProperty("rows")[0].GetProperty("late").GetBoolean().Should().BeTrue();
        var counts = Json(list).GetProperty("counts");
        (counts.GetProperty("today").GetInt32(), counts.GetProperty("late").GetInt32(), counts.GetProperty("open").GetInt32()).Should().Be((2, 1, 3));
        Ids(await Admin(db).List("open")).Should().Equal(2, 1, 3);
        Ids(await As(db, Asha).List(handler: "me")).Should().Equal(2);
        Ids(await Admin(db).List(handler: "none")).Should().Equal(1);
        Ids(await Admin(db).List("notjoining", "2020-21")).Should().Equal(4);
        Ids(await Admin(db).List("notjoining", "2021-22")).Should().BeEmpty();
        Ids(await Admin(db).List(q: "gone")).Should().Equal(4);
        Ids(await Admin(db).List(q: "00000 003")).Should().Equal(3);
    }

    [Fact]
    public async Task Admission_form_is_filled_from_the_enquiry()
    {
        var db = Setup();
        var one = Json(await Admin(db).ForAdmission(await Add(db, Req(cls: "LKG", mobile: Known, child: "New Child"))));
        one.GetProperty("classId").GetInt32().Should().Be(1, "LKG has one section");
        one.GetProperty("parentId").GetInt32().Should().Be(1, "the father is on record: a sibling is in the school");
        var two = Json(await Admin(db).ForAdmission(await Add(db)));
        two.GetProperty("classId").ValueKind.Should().Be(JsonValueKind.Null, "the office picks 1st-A or 1st-B");
        two.GetProperty("sections").GetInt32().Should().Be(2);
        two.GetProperty("parentId").ValueKind.Should().Be(JsonValueKind.Null);
    }

    [Fact]
    public async Task Saving_the_admission_closes_the_enquiry()
    {
        var db = Setup();
        var id = await Add(db);
        var school = new SchoolController(db, new Settings(db), new NoAudit()) { ControllerContext = Ctx(1, "Admin") };
        (await school.CreateStudent(new StudentRequest { FullName = " ", EnquiryId = id })).Should().BeOfType<BadRequestObjectResult>();
        db.Enquiries.Find(id)!.Status.Should().Be(Enquiry.New, "a refused form changes nothing");
        (await school.CreateStudent(new StudentRequest { FullName = "New Child", ClassId = 2, EnquiryId = id })).Should().BeOfType<OkObjectResult>();
        var e = db.Enquiries.Include(x => x.FollowUps).Single(x => x.Id == id);
        e.Status.Should().Be(Enquiry.Admitted);
        e.NextDate.Should().BeNull();
        e.StudentId.Should().Be(db.Students.Single(s => s.FullName == "New Child").Id);
        e.FollowUps.Single().Note.Should().StartWith("Admitted: New Child");
        Message(await Admin(db).FollowUp(id, Call())).Should().Contain("already admitted");
        Message(await Admin(db).ForAdmission(id)).Should().Contain("already admitted");
        Message(await Admin(db).Delete(id)).Should().Contain("admitted");
    }

    [Fact]
    public async Task A_child_admitted_another_way_is_linked_only_by_the_same_mobile()
    {
        var db = Setup();
        Message(await Admin(db).LinkStudent(await Add(db), new() { StudentId = 1 })).Should().Contain("mobile");
        var id = await Add(db, Req(mobile: Known));
        (await Admin(db).LinkStudent(id, new() { StudentId = 1 })).Should().BeOfType<OkObjectResult>();
        db.Enquiries.Find(id)!.StudentId.Should().Be(1);
    }

    [Fact]
    public async Task Branch_staff_see_only_their_branch()
    {
        var db = Setup();
        db.Branches.AddRange(new Branch { Id = 1, Name = "North" }, new Branch { Id = 2, Name = "South" });
        db.Employees.Find(1)!.BranchId = 1;
        db.SaveChanges();
        Message(await Admin(db).Create(Req())).Should().Contain("branch");
        var south = Req(); south.BranchId = 2;
        var id = await Add(db, south);
        var sent = Req(); sent.BranchId = 2;
        var own = await Add(db, sent, Asha);   // the branch sent by the client is ignored
        db.BranchFilter = null;                // the next request starts without a limit
        db.Enquiries.Find(own)!.BranchId.Should().Be(1);
        var list = Json(await As(db, Asha).List("open"));
        list.GetProperty("rows").GetArrayLength().Should().Be(1);
        db.ChangeTracker.Clear();
        (await As(db, Asha).Get(id)).Should().BeOfType<NotFoundObjectResult>();
        (await As(db, Asha).FollowUp(id, Call())).Should().BeOfType<NotFoundObjectResult>();
        db.BranchFilter = null;
        var wrong = Req(); wrong.BranchId = 2; wrong.HandledByUserId = Asha;
        Message(await Admin(db).Create(wrong)).Should().Contain("handles", "Asha works in the other branch");
    }

    // ── Public form ──

    private static EnquiryFormRequest Online(string mobile = Fresh, string? child = "Asiya", string cls = "LKG") =>
        new() { ParentName = "Fatima", Relation = "Mother", Mobile = mobile, ClassWanted = cls, ChildName = child };

    [Fact]
    public async Task Public_form_is_off_until_switched_on()
    {
        var db = Setup(form: false);
        (await Form(db).Form()).Should().BeOfType<NotFoundObjectResult>();
        (await Form(db).Send(Online())).Should().BeOfType<NotFoundObjectResult>();
        db.Enquiries.Should().BeEmpty();
        await Admin(db).SaveSettings(new() { FormEnabled = true, StaffUserIds = new() { Asha, Ravi, 1, 10, 99 } });
        db.EnquiryStaff.Select(s => s.UserId).Should().BeEquivalentTo(new[] { Asha, Ravi }, "admins and parents aren't staff to choose");
        (await Form(db).Form()).Should().BeOfType<OkObjectResult>();
        var s = Json(await Admin(db).GetSettings());
        s.GetProperty("formUrl").GetString().Should().Be("https://kt.test/enquiry");
        s.GetProperty("formQr").GetString().Should().StartWith("data:image/png;base64,");
    }

    [Fact]
    public async Task Online_enquiry_reaches_the_office_once()
    {
        var db = Setup();
        await Form(db).Send(Online());
        var e = db.Enquiries.Single();
        (e.Online, e.Status, e.Relation, e.HandledByUserId).Should().Be((true, Enquiry.New, "Mother", null));
        e.NextDate.Should().NotBeNull();
        db.Notifications.Select(n => n.UserId).Should().BeEquivalentTo(new[] { 1, Asha });
        // Pressed twice: one enquiry, a line in its history, no second notice
        await Form(db).Send(Online(child: "asiya"));
        db.Enquiries.Should().HaveCount(1);
        db.EnquiryFollowUps.Single().Note.Should().Contain("again");
        db.Notifications.Should().HaveCount(2);
        await Form(db).Send(Online(child: "Brother"));
        db.Enquiries.Should().HaveCount(2, "another child is another enquiry");
    }

    [Fact]
    public async Task Spam_and_wrong_entries_are_stopped()
    {
        var db = Setup();
        var bot = Online(); bot.Website = "http://spam";
        (await Form(db).Send(bot)).Should().BeOfType<OkObjectResult>();
        Message(await Form(db).Send(Online(mobile: "123"))).Should().Contain("10 digits");
        Message(await Form(db).Send(Online(cls: "12th"))).Should().Contain("class");
        db.Enquiries.Should().BeEmpty();
        for (var i = 0; i < 5; i++) await Form(db).Send(Online(child: $"Child {i}"));
        ((ObjectResult)await Form(db).Send(Online(child: "Child 6"))).StatusCode.Should().Be(429);
        db.Enquiries.Should().HaveCount(5);
    }

    [Fact]
    public async Task The_form_never_says_the_mobile_is_known()
    {
        var db = Setup();
        Json(await Form(db).Send(Online(mobile: Known))).ToString().Should().Be(Json(await Form(db).Send(Online())).ToString());
    }

    // ── Morning notice, report, menu ──

    [Fact]
    public async Task Each_person_is_told_once_in_the_morning_how_many_to_call()
    {
        var db = Setup();
        var day = new DateTime(2026, 12, 29);   // Tuesday
        Enquiry E(int id, int? by, int ago) => new() { Id = id, ParentName = "P", Mobile = "+919000000001", ClassWanted = "LKG", ForYear = "2027-28", NextDate = day.AddDays(-ago), EnquiredOn = day, HandledByUserId = by };
        db.Enquiries.AddRange(E(1, Asha, 0), E(2, Asha, 2), E(3, null, 0), E(4, Ravi, 0), E(5, 1, -1));   // Ravi isn't chosen: counts for everyone
        db.SaveChanges();
        Task Run(int hour, int minute = 0) => EnquiryNotices.RunAsync(db, new NoPush(), new NoLive(), day.AddHours(hour).AddMinutes(minute) - TimeSpan.FromMinutes(330));
        await Run(8, 59);
        db.Notifications.Should().BeEmpty();
        await Run(9); await Run(9, 2);
        db.Notifications.OrderBy(n => n.UserId).Select(n => $"{n.UserId} {n.Title}").Should().Equal("1 2 parents to call today", $"{Asha} 4 parents to call today");
        db.Notifications.Single(n => n.UserId == Asha).Message.Should().Contain("1 from earlier");
        // Sunday: nobody is disturbed
        db.Notifications.RemoveRange(db.Notifications); db.SaveChanges();
        await EnquiryNotices.RunAsync(db, new NoPush(), new NoLive(), new DateTime(2027, 1, 3, 4, 0, 0));
        db.Notifications.Should().BeEmpty();
    }

    [Fact]
    public async Task Report_counts_one_year_and_exports()
    {
        var db = Setup();
        Enquiry E(string cls, string status, string? source, string? by, string? reason = null, string year = "2027-28", bool online = false) => new()
        { ParentName = "=1+1", Mobile = "+919000000001", ClassWanted = cls, ForYear = year, Status = status, Source = source, HandledByName = by, Reason = reason, Online = online, EnquiredOn = SchoolClock.Today };
        db.Enquiries.AddRange(E("1st", Enquiry.Admitted, "Google", "Asha"), E("LKG", Enquiry.NotJoining, null, "Asha", "Too far", online: true),
            E("LKG", Enquiry.New, null, null), E("LKG", Enquiry.Admitted, "Google", "Asha", year: "2026-27"));
        db.SaveChanges();
        var r = (EnquiryReport)((OkObjectResult)await Admin(db).Report("2027-28")).Value!;
        r.Total.Should().Be(new EnquiryReportRow("Total", 3, 1, 1, 1));
        r.ByClass.Select(x => x.Name).Should().Equal("LKG", "1st");
        r.BySource.Select(x => x.Name).Should().BeEquivalentTo("Google", "Online form", "Not asked");
        r.ByPerson.Should().Contain(new EnquiryReportRow("Nobody yet", 1, 0, 0, 1));
        r.Reasons.Should().Equal(new EnquiryReasonRow("Too far", 1));
        var file = (FileContentResult)await Admin(db).ExportReport("2027-28");
        using var wb = new XLWorkbook(new MemoryStream(file.FileContents));
        wb.Worksheet("Enquiries").LastRowUsed()!.RowNumber().Should().Be(4);
        wb.Worksheet("Enquiries").Cell(2, 2).HasFormula.Should().BeFalse("a parent's name is text");
        wb.Worksheet("Enquiries").Cell(2, 4).GetString().Should().Be("+919000000001");
    }

    [Theory]
    [InlineData("2026-12-29", "2027-28"), InlineData("2027-03-31", "2027-28"), InlineData("2027-04-01", "2027-28"), InlineData("2026-10-31", "2026-27"), InlineData("2026-11-01", "2027-28")]
    public void The_year_asked_for(string day, string year)
    {
        SchoolClock.UseCountry("IN");
        Enquiries.UsualYear(DateTime.Parse(day)).Should().Be(year);
        Enquiries.Years(DateTime.Parse(day)).Should().Contain(year);
    }

    [Fact]
    public async Task Menu_and_flag_are_for_India_only()
    {
        SchoolMenu.ForAdmin("IN").Should().Contain(i => i.Key == "enquiries");
        SchoolMenu.ForAdmin("MY").Should().NotContain(i => i.Key == "enquiries");
        async Task<bool> Flag(HrmsDbContext db, int user, string role) =>
            Json(await new SchoolController(db, new Settings(db), new NoAudit()) { ControllerContext = Ctx(user, role) }.Me()).GetProperty("enquiries").GetBoolean();
        var india = Setup();
        (await Flag(india, 1, "Admin")).Should().BeTrue();
        (await Flag(india, Asha, "Employee")).Should().BeTrue();
        (await Flag(india, Ravi, "Employee")).Should().BeFalse();
        (await Flag(Setup("MY"), 1, "Admin")).Should().BeFalse();
    }

    private sealed class Tenant : ITenantContext
    {
        public bool MultiTenant => false;
        TenantInfo? ITenantContext.Tenant => null;
        public bool IsPlatform => false;
        public string ConnectionString => "";
        public string TokenScope => "";
        public string FrontendUrl => "https://kt.test/";
        public void Use(TenantInfo tenant) { }
        public void UsePlatform() { }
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
