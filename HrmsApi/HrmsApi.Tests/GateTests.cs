using System.Security.Claims;
using System.Text.Json;
using FluentAssertions;
using HrmsApi.Controllers;
using HrmsApi.Data;
using HrmsApi.Hubs;
using HrmsApi.Models;
using HrmsApi.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace HrmsApi.Tests;

/// <summary>
/// Visitors &amp; Gate. Gopal works at the gate (login 2), Tara is class teacher of 1st-A (employee 2, login 3), Ravi teaches nothing (employee 3, login 4).
/// Asiya (1, 1st-A) has a father, Imran (login 10), and an approved grandmother; Bala (2) is in 2nd-A. Nobody is checked in unless a test does it.
/// </summary>
public class GateTests
{
    private const int Admin = 1, Gopal = 2, Tara = 3, Ravi = 4, Father = 10;
    private const string FatherPhone = "+919876500001", GrannyPhone = "+919876500002", Stranger = "9876511111";
    /// <summary>The first bytes of a JPG.</summary>
    private static readonly string Photo = "data:image/jpeg;base64," + Convert.ToBase64String(new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 1, 2, 3, 4, 5, 6 });
    private static DateTime Today => SchoolClock.Today;

    private static HrmsDbContext Setup(bool on = true, bool approval = true, bool photo = false)
    {
        SchoolClock.UseCountry("IN");
        var db = new HrmsDbContext(new DbContextOptionsBuilder<HrmsDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        db.CompanySettings.Add(new CompanySettings { Id = 1, LegalName = "KT School", SchoolFeaturesEnabled = true, Country = "IN", GateEnabled = on, GateApproval = approval, GatePhotoRequired = photo });
        User U(int id, string name, string role) => new() { Id = id, Username = name, Email = $"{name}@s.test", Role = role, IsActive = true };
        db.Users.AddRange(U(Admin, "admin", "Admin"), U(Gopal, "gopal", "Employee"), U(Tara, "tara", "Employee"), U(Ravi, "ravi", "Employee"), U(Father, "father", "Parent"));
        db.GateStaff.Add(new GateStaff { UserId = Gopal });
        Employee E(int id, string name) => new() { Id = id, Name = name, Email = $"{name.ToLower()}@s.test", EmployeeCode = $"E{id}", IsActive = true };
        db.Employees.AddRange(E(1, "Gopal"), E(2, "Tara"), E(3, "Ravi"), E(4, "Nologin"));
        db.SchoolClasses.AddRange(new SchoolClass { Id = 1, Name = "1st-A", SortOrder = 1, ClassTeacherId = 2 }, new SchoolClass { Id = 2, Name = "2nd-A", SortOrder = 2 });
        db.Students.AddRange(new Student { Id = 1, FullName = "Asiya", ClassId = 1, AdmissionNo = "0101" }, new Student { Id = 2, FullName = "Bala", ClassId = 2, AdmissionNo = "0102" });
        db.Parents.Add(new Parent { Id = 1, FullName = "Imran", Relationship = "Father", Phone = FatherPhone, UserId = Father });
        db.StudentParents.Add(new StudentParent { StudentId = 1, ParentId = 1 });
        db.PickupPeople.AddRange(new PickupPerson { Id = 1, StudentId = 1, FullName = "Granny", Relationship = "Grandmother", Phone = GrannyPhone, Status = PickupPerson.Approved },
            new PickupPerson { Id = 2, StudentId = 1, FullName = "Uncle", Relationship = "Uncle", Phone = "+919876500003" });
        db.SaveChanges();
        db.ChangeTracker.Clear();
        return db;
    }

    private static GateController Api(HrmsDbContext db, int userId = Gopal, Alerts? alerts = null, Files? files = null) => new(db, new Settings(db), new NoAudit(), new NoPush(), alerts ?? new Alerts(), files ?? new Files())
    {
        ControllerContext = new()
        {
            HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, $"{userId}"), new Claim(ClaimTypes.Role, userId == Admin ? "Admin" : userId == Father ? "Parent" : "Employee") }, "test")) }
        }
    };
    private static JsonElement Json(IActionResult r)
    {
        r.Should().BeOfType<OkObjectResult>(Message(r));
        return JsonSerializer.SerializeToElement(((ObjectResult)r).Value, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
    }
    private static string? Message(IActionResult r) => (r as ObjectResult)?.Value?.GetType().GetProperty("message")?.GetValue((r as ObjectResult)!.Value) as string;
    private static string? S(JsonElement e, string name) => e.GetProperty(name).GetString();
    private static int Id(JsonElement e) => e.GetProperty("id").GetInt32();
    private static VisitRequest Visitor(int? host = 2, string phone = Stranger, string name = "Suresh") => new() { Name = name, Phone = phone, Purpose = "Meeting", HostId = host };
    private static ChildPassRequest Leave(string? collector = "parent:1", int child = 1) => new() { StudentId = child, Reason = "Doctor", Collector = collector };
    private static ChildPassRequest WithOther() => new() { StudentId = 1, Reason = "Doctor", OtherName = "Kiran", OtherPhone = Stranger, OtherAs = "Neighbour" };
    private static Task<List<string>> Titles(HrmsDbContext db, int user) => db.Notifications.Where(n => n.UserId == user).OrderBy(n => n.Id).Select(n => n.Title).ToListAsync();
    private static async Task CheckIn(HrmsDbContext db, int child)
    {
        db.StudentAttendance.Add(new StudentAttendance { StudentId = child, Date = Today, CheckInAt = DateTime.UtcNow.AddHours(-1), CheckInBy = "Tara" });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
    }

    // ── Who ──

    [Fact]
    public async Task The_gate_is_for_admins_and_gate_staff_and_only_when_switched_on()
    {
        var db = Setup();
        foreach (var ok in new[] { Admin, Gopal }) Json(await Api(db, ok).Overview());
        foreach (var other in new[] { Tara, Ravi, Father })
        {
            (await Api(db, other).Overview()).Should().BeOfType<ForbidResult>();
            (await Api(db, other).Person(Stranger)).Should().BeOfType<ForbidResult>();
            (await Api(db, other).Scan("VIS:1")).Should().BeOfType<ForbidResult>();
            (await Api(db, other).Arrive(Visitor())).Should().BeOfType<ForbidResult>();
            (await Api(db, other).Visits()).Should().BeOfType<ForbidResult>();
            (await Api(db, other).NewStaffPass(new() { EmployeeId = 3, Reason = "x", AllowedBy = "y" })).Should().BeOfType<ForbidResult>();
        }
        foreach (var r in new[] { await Api(db, Father).Mine(), await Api(db, Father).Announce(Visitor()), await Api(db, Father).Passes(), await Api(db, Father).NewChildPass(Leave()), await Api(db, Father).Collectors(1) }) r.Should().BeOfType<ForbidResult>();
        var off = Setup(on: false);
        foreach (var r in new[] { await Api(off, Admin).Overview(), await Api(off, Ravi).Mine(), await Api(off, Father).ChildPasses(1), await Api(off, Admin).VisitPhoto(1) }) Message(r).Should().Contain("switched off");
        Json(await Api(off, Admin).SaveSwitch(new() { Enabled = true })).GetProperty("enabled").GetBoolean().Should().BeTrue();
        Json(await Api(off, Admin).Overview());
    }

    [Theory]
    [InlineData("Blocks"), InlineData("Block"), InlineData("Lift"), InlineData("Report"), InlineData("SaveSwitch"), InlineData("GetSettings"), InlineData("SaveSettings"), InlineData("Decide")]
    public void Office_work_is_for_admins(string action) =>
        typeof(GateController).GetMethod(action)!.GetCustomAttributes(typeof(AuthorizeAttribute), false).Cast<AuthorizeAttribute>().Should().Contain(a => a.Roles == "Admin");

    // ── Visitors ──

    [Fact]
    public async Task The_person_visited_is_asked_answers_and_the_visitor_goes_in_and_out()
    {
        var db = Setup();
        var v = Json(await Api(db).Arrive(Visitor()));
        S(v, "status").Should().Be("Waiting");
        S(v, "passNo").Should().Be($"VIS-{Today:yyMMdd}-0001");
        S(v, "phone").Should().Be("+919876511111");
        (await Titles(db, Tara)).Should().Equal("Suresh is at the gate to meet you");
        (await Api(db, Ravi).AnswerVisit(Id(v), new() { Answer = "in" })).Should().BeOfType<ForbidResult>();
        Message(await Api(db, Tara).AnswerVisit(Id(v), new() { Answer = "maybe" })).Should().Be("Choose an answer.");
        S(Json(await Api(db, Tara).AnswerVisit(Id(v), new() { Answer = "wait", Note = "5 minutes" })), "status").Should().Be("Wait");
        S(Json(await Api(db, Tara).AnswerVisit(Id(v), new() { Answer = "in" })), "status").Should().Be("Approved");
        (await Titles(db, Gopal)).Should().Equal("Suresh: please wait", "Send Suresh in");
        var inside = Json(await Api(db).LetIn(Id(v), new() { VehicleNo = "ts 09 ab 1234", People = 2 }));
        S(inside, "status").Should().Be("Inside");
        S(inside, "vehicleNo").Should().Be("TS 09 AB 1234");
        inside.GetProperty("noAnswer").GetBoolean().Should().BeFalse();
        (await Titles(db, Tara)).Should().HaveCount(1, "Tara sent them in herself");
        Message(await Api(db, Tara).AnswerVisit(Id(v), new() { Answer = "no" })).Should().Contain("inside already");
        Json(await Api(db).Overview()).GetProperty("inside").GetArrayLength().Should().Be(1);
        S(Json(await Api(db).Leave(Id(v))), "status").Should().Be("Left");
        S(Json(await Api(db).Leave(Id(v))), "status").Should().Be("Left", "pressed twice");
        Json(await Api(db).Overview()).GetProperty("inside").GetArrayLength().Should().Be(0);
    }

    [Fact]
    public async Task Nobody_answers_the_gate_may_let_them_in_and_it_is_written_down()
    {
        var db = Setup();
        var v = Json(await Api(db).Arrive(Visitor()));
        var inside = Json(await Api(db).LetIn(Id(v), new()));
        inside.GetProperty("noAnswer").GetBoolean().Should().BeTrue();
        S(inside, "inBy").Should().Be("Gopal");
    }

    [Fact]
    public async Task Cannot_meet_means_only_the_office_lets_them_in()
    {
        var db = Setup();
        var v = Id(Json(await Api(db).Arrive(Visitor())));
        Json(await Api(db, Tara).AnswerVisit(v, new() { Answer = "no" }));
        Message(await Api(db).LetIn(v, new())).Should().Contain("Only the office");
        Json(await Api(db).Close(v));
        Json(await Api(db).Overview()).GetProperty("atGate").GetArrayLength().Should().Be(0);
        Message(await Api(db, Admin).LetIn(v, new())).Should().Contain("over");
        var again = Id(Json(await Api(db).Arrive(Visitor())));
        Json(await Api(db, Tara).AnswerVisit(again, new() { Answer = "no" }));
        S(Json(await Api(db, Admin).LetIn(again, new())), "status").Should().Be("Inside");
    }

    [Theory]
    [InlineData(false, 2), InlineData(true, null), InlineData(true, 4)]
    public async Task Straight_in_when_nobody_has_to_or_can_be_asked(bool approval, int? host)
    {
        var db = Setup(approval: approval);
        S(Json(await Api(db).Arrive(Visitor(host))), "status").Should().Be("Inside");
        if (host == 2) (await Titles(db, Tara)).Should().Equal("Suresh is coming to meet you");
    }

    [Fact]
    public async Task Sent_twice_or_already_here_is_one_visit()
    {
        var db = Setup();
        var req = Visitor(); req.Key = "k1";
        var first = Id(Json(await Api(db).Arrive(req)));
        Id(Json(await Api(db).Arrive(req))).Should().Be(first);
        Message(await Api(db).Arrive(Visitor())).Should().Contain("already");
        (await db.GateVisits.CountAsync()).Should().Be(1);
        S(Json(await Api(db).Arrive(Visitor(phone: "9876522222", name: "Mani"))), "passNo").Should().EndWith("-0002");
    }

    [Fact]
    public async Task What_is_typed_is_checked()
    {
        var db = Setup();
        async Task Refused(Action<VisitRequest> change, string because) { var r = Visitor(); change(r); Message(await Api(db).Arrive(r)).Should().Contain(because); }
        await Refused(r => r.Name = " ", "name");
        await Refused(r => r.Phone = "12", "number");
        await Refused(r => r.Phone = null, "mobile");
        await Refused(r => r.Purpose = "Party", "why");
        await Refused(r => r.HostId = 99, "whom");
        await Refused(r => r.StudentId = 99, "Child");
        await Refused(r => r.People = 0, "people");
        await Refused(r => r.CardNo = "1234 5678 9012", "Aadhaar");
        await Refused(r => r.Photo = "data:image/jpeg;base64,!!", "photo");
        await Refused(r => r.Photo = Convert.ToBase64String(new byte[] { 0x25, 0x50, 0x44, 0x46, 1, 2, 3, 4, 5 }), "JPG or PNG");
        (await db.GateVisits.AnyAsync()).Should().BeFalse();
    }

    [Fact]
    public async Task A_photo_can_be_compulsory_and_only_the_gate_and_the_host_see_it()
    {
        var db = Setup(photo: true);
        Message(await Api(db).Arrive(Visitor())).Should().Contain("photo");
        var req = Visitor(); req.Photo = Photo;
        var v = Json(await Api(db).Arrive(req));
        v.GetProperty("hasPhoto").GetBoolean().Should().BeTrue();
        foreach (var ok in new[] { Admin, Gopal, Tara }) (await Api(db, ok).VisitPhoto(Id(v))).Should().BeOfType<PhysicalFileResult>();
        foreach (var other in new[] { Ravi, Father }) (await Api(db, other).VisitPhoto(Id(v))).Should().BeOfType<ForbidResult>();
        // Announced before, without a photo: the gate takes it
        var e = Id(Json(await Api(db, Tara).Announce(Visitor(phone: "9876522222", name: "Mani"))));
        Message(await Api(db).LetIn(e, new())).Should().Contain("photo");
        S(Json(await Api(db).LetIn(e, new() { Photo = Photo })), "status").Should().Be("Inside");
    }

    [Fact]
    public async Task A_known_number_fills_in_who_it_is()
    {
        var db = Setup();
        var father = Json(await Api(db).Person("98765 00001"));
        S(father, "name").Should().Be("Imran");
        father.GetProperty("isParent").GetBoolean().Should().BeTrue();
        S(father.GetProperty("children")[0], "name").Should().Be("Asiya");
        Json(await Api(db).Person("9876500002")).GetProperty("children")[0].GetProperty("className").GetString().Should().Be("1st-A");
        var req = Visitor(null); req.From = "Book House"; req.VehicleNo = "ap1";
        Json(await Api(db).Leave(Id(Json(await Api(db).Arrive(req)))));
        var known = Json(await Api(db).Person(Stranger));
        (S(known, "name"), S(known, "from"), S(known, "vehicleNo")).Should().Be(("Suresh", "Book House", "AP1"));
        Json(await Api(db).Person("9876599999")).GetProperty("name").ValueKind.Should().Be(JsonValueKind.Null);
    }

    // ── Announced before ──

    [Fact]
    public async Task Staff_announce_their_own_visitors_and_the_gate_only_confirms()
    {
        var db = Setup();
        // Whoever is sent as host, it is their own visitor
        var v = Json(await Api(db, Ravi).Announce(new() { Name = "Plumber", Phone = Stranger, Purpose = "Repair or service", HostId = 2, Time = "15:30" }));
        (S(v, "host"), S(v, "status"), S(v, "expectedAt")).Should().Be(("Ravi", "Expected", "15:30"));
        Message(await Api(db, Ravi).Announce(Visitor())).Should().Contain("already");
        Message(await Api(db, Ravi).Announce(new() { Name = "X", Phone = "9876522222", Purpose = "Meeting", Date = Today.AddDays(-1) })).Should().Contain("next 60 days");
        Message(await Api(db, Ravi).Announce(new() { Name = "X", Phone = "9876522222", Purpose = "Meeting", Time = "3pm" })).Should().Contain("15:30");
        Json(await Api(db).Person(Stranger)).GetProperty("expected").GetProperty("id").GetInt32().Should().Be(Id(v));
        (await Api(db, Tara).CancelExpected(Id(v))).Should().BeOfType<ForbidResult>();
        S(Json(await Api(db).LetIn(Id(v), new())), "status").Should().Be("Inside");
        (await Titles(db, Ravi)).Should().Equal("Plumber is coming to meet you");
        Message(await Api(db, Ravi).CancelExpected(Id(v))).Should().Contain("already");
        var mine = Json(await Api(db, Ravi).Mine());
        mine.GetProperty("now").GetArrayLength().Should().Be(1);
        mine.GetProperty("passes").GetBoolean().Should().BeFalse();
        var later = Id(Json(await Api(db, Ravi).Announce(new() { Name = "Later", Phone = "9876533333", Purpose = "Meeting", Date = Today.AddDays(2) })));
        Message(await Api(db).LetIn(later, new())).Should().Contain("This visit is for");
        S(Json(await Api(db, Ravi).CancelExpected(later)), "status").Should().Be("Cancelled");
    }

    // ── Blocked people ──

    [Fact]
    public async Task A_blocked_person_is_written_down_but_not_let_in_and_the_office_hears()
    {
        var db = Setup();
        Message(await Api(db, Admin).Block(new() { Name = "Suresh", Phone = "", Reason = "x" })).Should().Contain("mobile");
        Json(await Api(db, Admin).Block(new() { Name = "Suresh", Phone = Stranger, Reason = "Shouted at staff" }));
        Message(await Api(db, Admin).Block(new() { Name = "S", Phone = Stranger, Reason = "x" })).Should().Contain("already");
        S(Json(await Api(db).Person(Stranger)), "blocked").Should().Be("Shouted at staff");
        var v = Json(await Api(db).Arrive(Visitor()));
        (S(v, "status"), S(v, "answer")).Should().Be(("Blocked", "Shouted at staff"));
        (await Titles(db, Admin)).Should().Equal("Blocked person at the gate: Suresh");
        (await Titles(db, Tara)).Should().BeEmpty();
        Message(await Api(db).LetIn(Id(v), new())).Should().Contain("blocked");
        // Staff aren't told the reason
        Message(await Api(db, Ravi).Announce(Visitor(null))).Should().Contain("ask the office").And.NotContain("Shouted");
        S(Json(await Api(db, Admin).LetIn(Id(v), new())), "status").Should().Be("Inside");
        Json(await Api(db, Admin).Lift(1)).GetArrayLength().Should().Be(0);
        Json(await Api(db).Person(Stranger)).GetProperty("blocked").ValueKind.Should().Be(JsonValueKind.Null);
    }

    [Fact]
    public async Task Blocked_after_being_announced_is_still_stopped()
    {
        var db = Setup();
        var v = Id(Json(await Api(db, Ravi).Announce(Visitor(null))));
        Json(await Api(db, Admin).Block(new() { Name = "Suresh", Phone = Stranger, Reason = "x" }));
        Message(await Api(db).LetIn(v, new())).Should().Contain("blocked");
    }

    // ── Children leaving early ──

    [Fact]
    public async Task Leaving_with_a_parent_needs_nobody_checks_the_child_out_and_tells_the_parents()
    {
        var db = Setup();
        await CheckIn(db, 1);
        var p = Json(await Api(db, Tara).NewChildPass(Leave()));
        (S(p, "status"), S(p, "collector"), S(p, "collectorAs"), S(p, "className")).Should().Be(("Approved", "Imran", "Father", "1st-A"));
        S(p, "passNo").Should().Be($"OUT-{Today:yyMMdd}-0001");
        (await Titles(db, Father)).Should().BeEmpty();
        Message(await Api(db, Tara).NewChildPass(Leave())).Should().Contain("already");
        S(Json(await Api(db).GoOut(Id(p), new())), "status").Should().Be("Out");
        S(Json(await Api(db).GoOut(Id(p), new())), "status").Should().Be("Out", "pressed twice");
        (await Titles(db, Father)).Should().Equal("Asiya left school early");
        var day = await db.StudentAttendance.AsNoTracking().SingleAsync();
        (day.PickedUpBy, day.CheckOutBy, day.CheckOutAt != null).Should().Be(("Imran (Father)", "Gopal", true));
        var seen = Json(await Api(db, Father).ChildPasses(1));
        seen.GetArrayLength().Should().Be(1);
        (await Api(db, Father).ChildPasses(2)).Should().BeOfType<ForbidResult>();
        Message(await Api(db, Tara).NewChildPass(Leave())).Should().Contain("gone home");
    }

    [Fact]
    public async Task Coming_back_undoes_the_check_out()
    {
        var db = Setup();
        await CheckIn(db, 1);
        var req = Leave("pickup:1"); req.WillReturn = true; req.ReturnBy = "13:30";
        var p = Id(Json(await Api(db, Tara).NewChildPass(req)));
        Message(await Api(db).ComeBack(p)).Should().Contain("isn't out");
        Json(await Api(db).GoOut(p, new()));
        Json(await Api(db).Overview()).GetProperty("outNow").GetArrayLength().Should().Be(1);
        S(Json(await Api(db).ComeBack(p)), "status").Should().Be("Back");
        var day = await db.StudentAttendance.AsNoTracking().SingleAsync();
        (day.Status, day.CheckOutAt, day.PickedUpBy).Should().Be(("Present", null, null));
        (await Titles(db, Father)).Should().Equal("Asiya left school early", "Asiya is back at school");
    }

    [Fact]
    public async Task Someone_else_needs_an_admin()
    {
        var db = Setup();
        Message(await Api(db, Tara).NewChildPass(new() { StudentId = 1, Reason = "Doctor", OtherName = "Kiran" })).Should().Contain("mobile");
        Message(await Api(db, Tara).NewChildPass(Leave("pickup:2"))).Should().Contain("Choose who", "the uncle isn't approved");
        var p = Id(Json(await Api(db, Tara).NewChildPass(WithOther())));
        (await Titles(db, Admin)).Should().Equal("May Kiran collect Asiya?");
        Message(await Api(db).GoOut(p, new())).Should().Contain("hasn't allowed");
        (await Api(db, Tara).PassPaper(p)).Should().BeOfType<BadRequestObjectResult>();
        Message(await Api(db, Admin).Decide(p, new() { Allow = false })).Should().Contain("why");
        S(Json(await Api(db, Admin).Decide(p, new() { Allow = true })), "allowedBy").Should().Be("admin");
        (await Titles(db, Tara)).Should().Equal("Kiran may collect Asiya");
        S(Json(await Api(db).GoOut(p, new())), "status").Should().Be("Out");
        Message(await Api(db, Admin).Decide(p, new() { Allow = false, Note = "x" })).Should().Contain("isn't waiting");
    }

    [Fact]
    public async Task Refused_or_the_father_comes_himself()
    {
        var db = Setup();
        var p = Id(Json(await Api(db, Tara).NewChildPass(WithOther())));
        Json(await Api(db, Admin).Decide(p, new() { Allow = false, Note = "Mother says no" }));
        Message(await Api(db).GoOut(p, new() { Collector = "parent:1" })).Should().Contain("didn't allow");
        var q = Id(Json(await Api(db, Tara).NewChildPass(WithOther())));
        Json(await Api(db).Collectors(1)).GetArrayLength().Should().Be(2);
        (await Api(db).Collectors(2)).Should().BeOfType<ForbidResult>("the gate only sees children with a pass today");
        Message(await Api(db).GoOut(q, new() { Collector = "parent:9" })).Should().Contain("isn't on the child's list");
        var o = Json(await Api(db).GoOut(q, new() { Collector = "parent:1" }));
        (S(o, "status"), S(o, "collector"), o.GetProperty("collectorOther").GetBoolean()).Should().Be(("Out", "Imran", false));
    }

    [Fact]
    public async Task An_admin_decides_with_the_pass_and_todays_note_counts()
    {
        var db = Setup();
        var a = Json(await Api(db, Admin).NewChildPass(WithOther()));
        (S(a, "status"), S(a, "allowedBy")).Should().Be(("Approved", "admin"));
        Json(await Api(db, Admin).CancelPass(Id(a)));
        db.ParentNotes.AddRange(new ParentNote { Id = 5, StudentId = 1, Kind = ParentNote.Pickup, FromDate = Today, ToDate = Today, PickupName = "Aunt", PickupPhone = "+919876500009", CreatedByName = "Imran" },
            new ParentNote { Id = 6, StudentId = 1, Kind = ParentNote.Pickup, FromDate = Today.AddDays(1), ToDate = Today.AddDays(1), PickupName = "Tomorrow", CreatedByName = "Imran" });
        await db.SaveChangesAsync();
        S(Json(await Api(db, Tara).NewChildPass(Leave("note:5"))), "collector").Should().Be("Aunt");
        Json(await Api(db, Tara).Collectors(1)).EnumerateArray().Select(c => S(c, "key")).Should().Equal("parent:1", "pickup:1", "note:5");
    }

    [Fact]
    public async Task Teachers_only_for_their_class_and_never_a_blocked_or_absent_one()
    {
        var db = Setup();
        Message(await Api(db, Tara).NewChildPass(new() { StudentId = 2, Reason = "x", OtherName = "K", OtherPhone = Stranger })).Should().Be("Choose the child.");
        (await Api(db, Ravi).NewChildPass(Leave())).Should().BeOfType<ForbidResult>();
        (await Api(db, Gopal).NewChildPass(Leave())).Should().BeOfType<ForbidResult>("the office or a teacher makes it");
        Json(await Api(db, Tara).Children("a")).GetArrayLength().Should().Be(0);
        Json(await Api(db, Tara).Children("ba")).GetArrayLength().Should().Be(0);
        Json(await Api(db, Admin).Children("ba")).GetArrayLength().Should().Be(1);
        Json(await Api(db, Admin).NewChildPass(new() { StudentId = 2, Reason = "x", OtherName = "K", OtherPhone = Stranger }));
        Json(await Api(db, Tara).Passes()).GetArrayLength().Should().Be(0);
        Json(await Api(db, Gopal).Passes()).GetArrayLength().Should().Be(1);
        Json(await Api(db, Admin).Block(new() { Name = "Imran", Phone = FatherPhone, Reason = "Court order" }));
        Message(await Api(db, Admin).NewChildPass(Leave())).Should().Contain("blocked");
        // Blocked after the pass was made
        var p = Id(Json(await Api(db, Tara).NewChildPass(Leave("pickup:1"))));
        Json(await Api(db, Admin).Block(new() { Name = "Granny", Phone = GrannyPhone, Reason = "x" }));
        Message(await Api(db).GoOut(p, new())).Should().Contain("Don't let the child go");
        (await Api(db, Ravi).CancelPass(p)).Should().BeOfType<ForbidResult>();
        Json(await Api(db, Tara).CancelPass(p));
        db.StudentAttendance.Add(new StudentAttendance { StudentId = 1, Date = Today, Status = "Absent" });
        await db.SaveChangesAsync();
        Message(await Api(db, Tara).NewChildPass(Leave())).Should().Contain("absent");
    }

    // ── Staff ──

    [Fact]
    public async Task Staff_go_out_and_come_back()
    {
        var db = Setup();
        Message(await Api(db).NewStaffPass(new() { EmployeeId = 3, Reason = "Bank" })).Should().Contain("allowed");
        var p = Json(await Api(db).NewStaffPass(new() { EmployeeId = 3, Reason = "Bank", AllowedBy = "Principal", WillReturn = true }));
        S(p, "status").Should().Be("Out");
        Message(await Api(db).NewStaffPass(new() { EmployeeId = 3, Reason = "Bank", AllowedBy = "Principal" })).Should().Contain("out already");
        Id(Json(await Api(db).Scan("E3")).GetProperty("pass")).Should().Be(Id(p));
        S(Json(await Api(db).ComeBack(Id(p))), "status").Should().Be("Back");
        (await db.StudentAttendance.AnyAsync()).Should().BeFalse();
    }

    // ── Scanning ──

    [Fact]
    public async Task A_scanned_pass_or_card_opens_the_right_thing()
    {
        var db = Setup();
        var v = Json(await Api(db).Arrive(Visitor(null)));
        foreach (var code in new[] { $"VIS:{Id(v)}", S(v, "passNo")!.ToLower() }) Id(Json(await Api(db).Scan(code)).GetProperty("visit")).Should().Be(Id(v));
        Message(await Api(db).Scan("0101")).Should().Be("Asiya has no gate pass today.");
        var p = Id(Json(await Api(db, Tara).NewChildPass(Leave())));
        foreach (var code in new[] { $"OUT:{p}", "Asiya\nAdm No: 0101\nClass: 1st-A" }) Id(Json(await Api(db).Scan(code)).GetProperty("pass")).Should().Be(p);
        (await Api(db).Scan("VIS:99")).Should().BeOfType<NotFoundObjectResult>();
        (await db.GateVisits.SingleAsync()).Date = Today.AddDays(-1);
        await db.SaveChangesAsync();
        Message(await Api(db).Scan($"VIS:{Id(v)}")).Should().Contain("This pass was for");
        Message(await Api(db).Leave(Id(v))).Should().Contain("never signed out");
        Json(await Api(db).Visits(Today.AddDays(-7), open: true)).GetProperty("count").GetInt32().Should().Be(1);
    }

    // ── Paper, reports, settings, notices ──

    [Fact]
    public async Task Passes_and_reports_can_be_printed()
    {
        var db = Setup();
        var v = Id(Json(await Api(db).Arrive(Visitor(null))));
        var p = Id(Json(await Api(db, Tara).NewChildPass(Leave())));
        Json(await Api(db).NewStaffPass(new() { EmployeeId = 3, Reason = "Bank", AllowedBy = "Principal", WillReturn = true }));
        foreach (var format in new[] { "a6", "thermal" })
        {
            (await Api(db).VisitPass(v, format)).Should().BeOfType<FileContentResult>();
            (await Api(db, Tara).PassPaper(p, format)).Should().BeOfType<FileContentResult>();
        }
        foreach (var kind in new[] { "visitors", "purposes", "hosts", "open", "children", "staff" })
        {
            Json(await Api(db, Admin).Report(kind)).GetProperty("rows").GetArrayLength().Should().Be(kind == "open" ? 0 : kind is "purposes" or "hosts" ? 2 : 1, kind);
            foreach (var format in new[] { "pdf", "xlsx" }) (await Api(db, Admin).Report(kind, format: format)).Should().BeOfType<FileContentResult>();
        }
        (await Api(db, Admin).Report("other")).Should().BeOfType<NotFoundResult>();
    }

    [Fact]
    public async Task Settings_keep_only_staff_logins()
    {
        var db = Setup();
        Message(await Api(db, Admin).SaveSettings(new() { CloseAt = "5pm" })).Should().Contain("17:00");
        var s = Json(await Api(db, Admin).SaveSettings(new() { CloseAt = "16:00", PhotoRequired = true, StaffUserIds = new() { Tara, Admin, Father } }));
        (S(s, "closeAt"), s.GetProperty("approval").GetBoolean(), s.GetProperty("photoRequired").GetBoolean()).Should().Be(("16:00", false, true));
        (await db.GateStaff.Select(g => g.UserId).ToListAsync()).Should().Equal(Tara);
        (await Api(db, Gopal).Overview()).Should().BeOfType<ForbidResult>();
    }

    [Fact]
    public async Task At_closing_time_the_gate_hears_once_who_is_inside_and_old_photos_go()
    {
        var db = Setup();
        Json(await Api(db).Arrive(Visitor(null)));
        db.GateVisits.AddRange(new GateVisit { PassNo = "a", Name = "Old", Phone = "1", Date = Today.AddDays(-91), PhotoPath = "old.jpg", Status = GateVisit.Left, CreatedByName = "x" },
            new GateVisit { PassNo = "b", Name = "Newer", Phone = "1", Date = Today.AddDays(-90), PhotoPath = "new.jpg", Status = GateVisit.Left, CreatedByName = "x" });
        await db.SaveChangesAsync();
        var files = new Files();
        DateTime At(int hour) => DateTime.SpecifyKind(Today.AddHours(hour) - SchoolClock.Offset, DateTimeKind.Utc);
        await GateNotices.RunAsync(db, new NoPush(), new Alerts(), files, At(16));
        files.Deleted.Should().Equal("old.jpg");
        (await db.GateVisits.CountAsync(v => v.PhotoPath != null)).Should().Be(1);
        (await db.GateVisits.CountAsync()).Should().Be(3, "the register stays");
        (await Titles(db, Gopal)).Should().BeEmpty();
        for (var i = 0; i < 2; i++) await GateNotices.RunAsync(db, new NoPush(), new Alerts(), files, At(17));
        (await Titles(db, Gopal)).Should().Equal("1 visitor is still inside");
        (await Titles(db, Admin)).Should().BeEmpty();
    }

    [Fact]
    public async Task Every_branch_has_its_own_gate_and_a_block_without_a_branch_counts_everywhere()
    {
        var db = Setup();
        db.Branches.AddRange(new Branch { Id = 1, Name = "Kukatpally", Code = "KKP" }, new Branch { Id = 2, Name = "Miyapur", Code = "MYP" });
        (await db.Employees.FindAsync(1))!.BranchId = 1;
        (await db.Employees.FindAsync(3))!.BranchId = 2;
        db.GateBlocks.AddRange(new GateBlock { Name = "Everywhere", Phone = "+919876511111", Reason = "x", CreatedByName = "x" }, new GateBlock { Name = "Miyapur only", Phone = "+919876522222", Reason = "x", CreatedByName = "x", BranchId = 2 });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        Message(await Api(db, Admin).Arrive(Visitor(null, "9876533333"))).Should().Be("Choose the branch.");
        S(Json(await Api(db).Arrive(Visitor(null))), "status").Should().Be("Blocked");
        var v = Json(await Api(db).Arrive(Visitor(null, "9876522222")));
        (S(v, "status"), S(v, "passNo")).Should().Be(("Inside", $"KKP-VIS-{Today:yyMMdd}-0001".Replace("0001", "0002")));
        Message(await Api(db).Arrive(Visitor(3, "9876544444"))).Should().Contain("whom", "Ravi works in the other branch");
        db.BranchFilter = 2;
        Json(await Api(db, Admin).Overview()).GetProperty("inside").GetArrayLength().Should().Be(0);
        Json(await Api(db, Admin).Blocks()).GetArrayLength().Should().Be(2);
        Message(await Api(db, Admin).Lift(1)).Should().Contain("head office");
        Json(await Api(db, Admin).Lift(2)).GetArrayLength().Should().Be(1);
    }

    [Fact]
    public void The_menu_shows_it_only_when_on()
    {
        SchoolMenu.ForAdmin("IN").Should().NotContain(i => i.Key == "gate");
        SchoolMenu.ForAdmin("IN", gate: true).Should().Contain(i => i.Key == "gate");
    }

    private sealed class Settings(HrmsDbContext db) : ICompanySettingsService { public Task<CompanySettings> GetAsync() => db.CompanySettings.FirstAsync(); }
    private sealed class NoPush : IPushService
    {
        public bool Enabled => false;
        public Task SendToUsersAsync(HrmsDbContext db, IReadOnlyCollection<int> userIds, string title, string body, string type, string? link = null) => Task.CompletedTask;
    }
    private sealed class Alerts : IChatNotifier { public Task SendAsync(IEnumerable<int> userIds, string eventName, object payload) => Task.CompletedTask; }
    private sealed class NoAudit : IAuditService
    {
        public Task LogAsync(string action, string entityType, string? entityId, string description, string username,
            int? userId = null, string? oldValues = null, string? newValues = null, string? ipAddress = null) => Task.CompletedTask;
    }
    private sealed class Files : IMediaStore
    {
        public List<string> Deleted { get; } = new();
        public async Task<(string relativePath, long size)> SaveAsync(string folder, string extension, Stream content, long maxBytes, CancellationToken ct = default) { await Task.CompletedTask; return ($"{folder}/x{extension}", content.Length); }
        public string? FullPath(string relativePath) => "C:/media/" + relativePath;
        public void Delete(string relativePath) => Deleted.Add(relativePath);
        public void DeleteFolder(string relativeFolder) { }
        public string CompanyFolder => "test";
        public string Sign(string kind, int id, TimeSpan lifetime) => "";
        public bool Verify(string kind, int id, long exp, string? sig) => false;
    }
}
