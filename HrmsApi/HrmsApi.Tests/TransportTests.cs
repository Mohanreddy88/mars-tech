using System.Security.Claims;
using System.Text.Json;
using ClosedXML.Excel;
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
/// School transport. Bus 1 (2 seats) runs North (stops Gate, Park; driver Dev typed in, attendant Asha = login 2);
/// South has no bus (stop Lake; attendant Ravi = login 3). Children: Asiya (1) and Bala (2) in 1st-A (teacher Tara,
/// login 4), Charan (3) in LKG. Asiya's father is login 10, Bala's mother login 11. Fee slabs Near 5000, Far 9000.
/// </summary>
public class TransportTests
{
    private const int Asha = 2, Ravi = 3, Tara = 4, Father = 10, Mother = 11;
    private const int Gate = 1, Park = 2, Lake = 3;

    private static HrmsDbContext Setup(bool attendance = true, bool driverPhone = false)
    {
        SchoolClock.UseCountry("IN");
        var today = SchoolClock.Today;
        var db = new HrmsDbContext(new DbContextOptionsBuilder<HrmsDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        db.CompanySettings.Add(new CompanySettings { Id = 1, LegalName = "KT School", SchoolFeaturesEnabled = true, Country = "IN", BusAttendanceEnabled = attendance, BusShowDriverPhone = driverPhone });
        User U(int id, string name, string role) => new() { Id = id, Username = name, Email = $"{name}@s.test", Role = role, IsActive = true };
        db.Users.AddRange(U(1, "admin", "Admin"), U(Asha, "asha", "Employee"), U(Ravi, "ravi", "Employee"), U(Tara, "tara", "Employee"), U(Father, "father", "Parent"), U(Mother, "mother", "Parent"));
        Employee E(int id, string name) => new() { Id = id, Name = name, Email = $"{name.ToLower()}@s.test", IsActive = true, Phone = "9876500000", PhoneCountryCode = "+91" };
        db.Employees.AddRange(E(1, "Asha"), E(2, "Ravi"), E(3, "Tara"));
        db.SchoolClasses.AddRange(new SchoolClass { Id = 1, Name = "LKG", SortOrder = 1 }, new SchoolClass { Id = 2, Name = "1st-A", SortOrder = 2, ClassTeacherId = 3 });
        db.Students.AddRange(new Student { Id = 1, FullName = "Asiya", ClassId = 2, AdmissionNo = "0101" }, new Student { Id = 2, FullName = "Bala", ClassId = 2 }, new Student { Id = 3, FullName = "Charan", ClassId = 1 });
        db.Parents.AddRange(new Parent { Id = 1, FullName = "Imran", UserId = Father, Phone = "+919876500001", Relationship = "Father" }, new Parent { Id = 2, FullName = "Bhavani", UserId = Mother, Phone = "+919876500002", Relationship = "Mother" });
        db.StudentParents.AddRange(new StudentParent { StudentId = 1, ParentId = 1 }, new StudentParent { StudentId = 2, ParentId = 2 });

        db.TransportBuses.Add(new TransportBus { Id = 1, Name = "Bus 1", Number = "TS 09 UB 1234", Seats = 2, InsuranceUntil = today.AddDays(30), FitnessUntil = today.AddDays(-1), PermitUntil = today.AddDays(200) });
        db.TransportPeople.AddRange(
            new TransportPerson { Id = 1, Role = "Driver", Name = "Dev", Mobile = "+919000000001", LicenceNo = "TS1", LicenceUntil = today.AddDays(7) },
            new TransportPerson { Id = 2, Role = "Attendant", Name = "Asha", Mobile = "+919000000002", EmployeeId = 1 },
            new TransportPerson { Id = 3, Role = "Attendant", Name = "Ravi", Mobile = "+919000000003", EmployeeId = 2 });
        db.TransportRoutes.AddRange(
            new TransportRoute { Id = 1, Name = "North", BusId = 1, DriverId = 1, AttendantId = 2, Stops =
            {
                new TransportStop { Id = Gate, Name = "Gate", PickupTime = "07:40", DropTime = "16:30", SlabName = "Near", SortOrder = 1 },
                new TransportStop { Id = Park, Name = "Park", PickupTime = "07:55", DropTime = "16:10", SlabName = "Far", SortOrder = 2 }
            } },
            new TransportRoute { Id = 2, Name = "South", AttendantId = 3, Stops = { new TransportStop { Id = Lake, Name = "Lake", SlabName = "Near", SortOrder = 1 } } });

        db.AcademicYears.Add(new AcademicYear { Id = 1, Name = "This year", StartDate = today.AddMonths(-3), EndDate = today.AddMonths(8), IsCurrent = true });
        db.FeeStructures.Add(new FeeStructure
        {
            Id = 1, AcademicYearId = 1, Name = "Fees", Classes = { new FeeStructureClass { ClassId = 1, Amount = 20000 }, new FeeStructureClass { ClassId = 2, Amount = 30000 } },
            Items = { new FeeStructureItem { Id = 1, Kind = "Transport", Name = "Near", Amount = 5000 }, new FeeStructureItem { Id = 2, Kind = "Transport", Name = "Far", Amount = 9000 } },
            Terms =
            {
                new FeeStructureTerm { Category = "Tuition", TermNo = 1, Name = "Term 1", DueDate = today.AddMonths(1), Percent = 100 },
                new FeeStructureTerm { Category = "Transport", TermNo = 1, Name = "Term 1", DueDate = today.AddMonths(1), Percent = 60 },
                new FeeStructureTerm { Category = "Transport", TermNo = 2, Name = "Term 2", DueDate = today.AddMonths(2), Percent = 40 }
            }
        });
        db.SaveChanges();
        return db;
    }

    private static HrmsDbContext WithRiders(bool attendance = true, bool driverPhone = false)
    {
        var db = Setup(attendance, driverPhone);
        db.StudentTransports.AddRange(new StudentTransport { StudentId = 1, MorningStopId = Gate, EveningStopId = Gate },
            new StudentTransport { StudentId = 2, MorningStopId = Park }, new StudentTransport { StudentId = 3, MorningStopId = Lake, EveningStopId = Lake });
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
    private static TransportController Office(HrmsDbContext db) => new(db, new Settings(db), new NoAudit(), new NoPush(), new NoLive()) { ControllerContext = Ctx(1, "Admin") };
    private static BusController Bus(HrmsDbContext db, int userId = Asha, string role = "Employee") => new(db, new Settings(db), new NoPush(), new NoLive()) { ControllerContext = Ctx(userId, role) };
    private static JsonElement Json(IActionResult r) => JsonSerializer.SerializeToElement(((ObjectResult)r).Value, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
    private static string? Message(IActionResult r) => (r as ObjectResult)?.Value?.GetType().GetProperty("message")?.GetValue((r as ObjectResult)!.Value) as string;
    private static List<string> Told(HrmsDbContext db, int userId) => db.Notifications.Where(n => n.UserId == userId).OrderBy(n => n.Id).Select(n => n.Message).ToList();
    private static TransportAssignRequest On(int? morning, int? evening, params int[] ids) => new() { StudentIds = ids.ToList(), MorningStopId = morning, EveningStopId = evening };
    private static BusMarkRequest Tap(string action, params int[] ids) => new() { Action = action, StudentIds = ids.ToList() };
    private static async Task GivePlan(HrmsDbContext db, int student, int? slab = null) =>
        (await FeePlans.CreateAsync(db, new FeePlanInput(student, 1, student == 3 ? 1 : 2, null, 0, null, slab, null, null, Array.Empty<int>()), SchoolClock.Today, "Office")).error.Should().BeNull();

    // ── Set-up ──

    [Fact]
    public async Task Buses_are_checked_and_kept_while_a_route_uses_them()
    {
        var db = Setup();
        TransportBusRequest B(string name = "Bus 2", string number = "ts 09  uc 1", int seats = 40) => new() { Name = name, Number = number, Seats = seats };
        (await Office(db).AddBus(B())).Should().BeOfType<OkObjectResult>();
        db.TransportBuses.Single(b => b.Name == "Bus 2").Number.Should().Be("TS 09 UC 1");
        Message(await Office(db).AddBus(B("bus 2", "X1"))).Should().Contain("already");
        Message(await Office(db).AddBus(B("Bus 3", "TS 09 UB 1234"))).Should().Contain("already");
        Message(await Office(db).AddBus(B("Bus 3", "X", 0))).Should().Contain("seats");
        Message(await Office(db).DeleteBus(1)).Should().Contain("North");
        var off = B("Bus 1", "TS 09 UB 1234"); off.IsActive = false;
        Message(await Office(db).UpdateBus(1, off)).Should().Contain("North");
        (await Office(db).DeleteBus(db.TransportBuses.Single(b => b.Name == "Bus 2").Id)).Should().BeOfType<NoContentResult>();
    }

    [Fact]
    public async Task Drivers_come_from_the_staff_or_are_typed_in()
    {
        var db = Setup();
        (await Office(db).AddPerson(new() { Role = "Driver", EmployeeId = 2, Name = "ignored", Mobile = "98765 11111", LicenceNo = "ts2" })).Should().BeOfType<OkObjectResult>();
        var p = db.TransportPeople.Single(x => x.EmployeeId == 2 && x.Role == "Driver");
        (p.Name, p.Mobile, p.LicenceNo).Should().Be(("Ravi", "+919876511111", "TS2"));
        Message(await Office(db).AddPerson(new() { Role = "Driver", EmployeeId = 2, Mobile = "98765 11111" })).Should().Contain("already");
        Message(await Office(db).AddPerson(new() { Role = "Driver", Name = " ", Mobile = "98765 11111" })).Should().Contain("name");
        Message(await Office(db).AddPerson(new() { Role = "Driver", Name = "Om", Mobile = "123" })).Should().Contain("10 digits");
        Message(await Office(db).DeletePerson(1)).Should().Contain("North");
        Message(await Office(db).UpdatePerson(1, new() { Role = "Attendant", Name = "Dev", Mobile = "90000 00001" })).Should().Contain("North", "the route's driver can't quietly become an attendant");
    }

    [Fact]
    public async Task Route_keeps_its_stops_ids_and_refuses_to_drop_a_used_stop()
    {
        var db = WithRiders();
        TransportRouteRequest R(params TransportStopRequest[] stops) => new() { Name = "North", BusId = 1, DriverId = 1, AttendantId = 2, Stops = stops.ToList() };
        TransportStopRequest St(string name, int? id = null, string? time = null) => new() { Id = id, Name = name, PickupTime = time };
        Message(await Office(db).UpdateRoute(1, R())).Should().Contain("at least one stop");
        Message(await Office(db).UpdateRoute(1, R(St("Gate", Gate), St("gate")))).Should().Contain("twice");
        Message(await Office(db).UpdateRoute(1, R(St("Gate", Gate, "7:4")))).Should().Contain("07:40");
        Message(await Office(db).UpdateRoute(1, R(St("Gate", Gate)))).Should().Contain("1 child uses the stop Park");
        Message(await Office(db).UpdateRoute(1, R(St("Gate", Lake)))).Should().Contain("Reload", "a stop of another route can't be taken over");
        (await Office(db).UpdateRoute(1, R(St("New", null, "07:30"), St("Park", Park), St("Gate 2", Gate)))).Should().BeOfType<OkObjectResult>();
        db.TransportStops.Where(s => s.RouteId == 1).OrderBy(s => s.SortOrder).Select(s => s.Name).Should().Equal("New", "Park", "Gate 2");
        db.TransportStops.Find(Gate)!.Name.Should().Be("Gate 2");
        var off = R(St("Park", Park), St("Gate 2", Gate)); off.IsActive = false; off.Stops!.Add(St("New", db.TransportStops.Single(s => s.Name == "New").Id));
        Message(await Office(db).UpdateRoute(1, off)).Should().Contain("Children still use");
        Message(await Office(db).DeleteRoute(1)).Should().Contain("Children still use");
        Message(await Office(db).AddRoute(new() { Name = "West", DriverId = 2, Stops = new() { St("A") } })).Should().Contain("driver", "Asha is an attendant");
    }

    // ── Children and fees ──

    [Fact]
    public async Task Assigning_warns_when_the_bus_is_too_full_but_saves()
    {
        var db = Setup();
        Json(await Office(db).Assign(On(Gate, Gate, 1, 2))).GetProperty("warning").ValueKind.Should().Be(JsonValueKind.Null);
        Json(await Office(db).Assign(On(null, Park, 3))).GetProperty("warning").GetString().Should().Contain("3 children").And.Contain("2 seats");
        db.StudentTransports.Count().Should().Be(3);
        Message(await Office(db).Assign(On(99, null, 1))).Should().Contain("stop");
        Message(await Office(db).Assign(On(Gate, null, 1, 99))).Should().Contain("Reload");
        await Office(db).Assign(On(null, null, 3));
        db.StudentTransports.Any(t => t.StudentId == 3).Should().BeFalse("no stop = no bus");
        var route = Json(await Office(db).Get()).GetProperty("routes")[0];
        (route.GetProperty("morning").GetInt32(), route.GetProperty("evening").GetInt32(), route.GetProperty("seats").GetInt32()).Should().Be((2, 2, 2));
    }

    [Theory]
    [InlineData(true, "Near", null, 0, null, "NoFee")]
    [InlineData(false, null, null, 5000, "Near", "NoBus")]
    [InlineData(false, null, null, 0, null, null)]
    [InlineData(true, "Near", "Far", 5000, "near", null)]
    [InlineData(true, "Near", null, 9000, "Far", "OtherSlab")]
    [InlineData(true, null, null, 9000, "Far", null)]
    public void What_to_check(bool onBus, string? m, string? e, int fee, string? slab, string? expected) =>
        Transport.Check(onBus, m, e, fee, slab).Should().Be(expected);

    [Fact]
    public async Task The_fee_changes_only_when_the_office_confirms()
    {
        var db = Setup();
        await GivePlan(db, 1); await GivePlan(db, 2, slab: 1);
        await Office(db).Assign(On(Gate, Park, 1));
        db.StudentFeePlans.Single(p => p.StudentId == 1).TransportFee.Should().Be(0, "choosing a stop only suggests");
        db.FeeInvoices.Any(i => i.StudentId == 1 && i.Category == "Transport").Should().BeFalse();

        var rows = Json(await Office(db).FeePreview(new() { StudentIds = new() { 1, 2, 3 } })).GetProperty("rows").EnumerateArray().ToDictionary(r => r.GetProperty("studentId").GetInt32());
        rows[1].GetProperty("suggestedAmount").GetDecimal().Should().Be(9000, "two stops: the dearer slab");
        rows[1].GetProperty("change").GetBoolean().Should().BeTrue();
        (rows[2].GetProperty("onBus").GetBoolean(), rows[2].GetProperty("change").GetBoolean()).Should().Be((false, true), "pays, but has no bus");
        (rows[3].GetProperty("hasPlan").GetBoolean(), rows[3].GetProperty("change").GetBoolean()).Should().Be((false, false));

        var saved = Json(await Office(db).SaveFees(new() { Items = new() { new() { StudentId = 1, SlabId = 2, Amount = 8000 }, new() { StudentId = 2 }, new() { StudentId = 3, SlabId = 1 } } }));
        saved.GetProperty("changed").GetInt32().Should().Be(2);
        saved.GetProperty("problems")[0].GetString().Should().Contain("Charan");
        var plan = db.StudentFeePlans.Single(p => p.StudentId == 1);
        (plan.TransportFee, plan.TransportName, plan.TuitionFee).Should().Be((8000m, "Far", 30000m));
        db.FeeInvoices.Where(i => i.StudentId == 1 && i.Category == "Transport").OrderBy(i => i.TermNo).Select(i => i.Total).Should().Equal(4800, 3200);
        db.FeeInvoices.Where(i => i.StudentId == 2 && i.Category == "Transport").All(i => i.Status == FeeInvoice.Void).Should().BeTrue();
        Json(await Office(db).FeePreview(new() { StudentIds = new() { 1 } })).GetProperty("rows")[0].GetProperty("change").GetBoolean()
            .Should().BeFalse("an agreed amount of the right slab stays");
    }

    [Fact]
    public async Task A_fee_already_paid_is_not_taken_away_and_the_others_still_save()
    {
        var db = Setup();
        await GivePlan(db, 1, slab: 2); await GivePlan(db, 2, slab: 2);
        var paid = db.FeeInvoices.Include(i => i.Payments).First(i => i.StudentId == 1 && i.Category == "Transport");
        paid.AmountPaid = paid.Total; paid.Status = FeeInvoice.Paid; db.SaveChanges();
        var r = Json(await Office(db).SaveFees(new() { Items = new() { new() { StudentId = 1 }, new() { StudentId = 2 } } }));
        r.GetProperty("changed").GetInt32().Should().Be(1);
        r.GetProperty("problems")[0].GetString().Should().Contain("already paid");
        db.ChangeTracker.Clear();
        (db.StudentFeePlans.Single(p => p.StudentId == 1).TransportFee, db.StudentFeePlans.Single(p => p.StudentId == 2).TransportFee).Should().Be((9000, 0));
    }

    // ── Trips ──

    [Fact]
    public async Task Only_the_routes_own_driver_or_attendant_and_only_when_switched_on()
    {
        var db = WithRiders();
        Json(await Bus(db).MyTrips()).GetProperty("trips").EnumerateArray().Select(t => t.GetProperty("routeId").GetInt32()).Distinct().Should().Equal(1);
        (await Bus(db, Ravi).Trip(1, "Morning")).Should().BeOfType<ForbidResult>();
        (await Bus(db, Ravi).Mark(1, "Morning", Tap("On", 1))).Should().BeOfType<ForbidResult>();
        (await Bus(db, Ravi).End(1, "Morning", new() { Checked = true })).Should().BeOfType<ForbidResult>();
        (await Bus(db, Father, "Parent").Trip(1, "Morning")).Should().BeOfType<ForbidResult>();
        (await Bus(db, Father, "Parent").MyTrips()).Should().BeOfType<ForbidResult>();
        (await Bus(db, 1, "Admin").Trip(1, "Morning")).Should().BeOfType<OkObjectResult>();
        Message(await Bus(db).Mark(1, "Morning", Tap("On", 3))).Should().Contain("not on this route");
        db.TransportPeople.Find(2)!.IsActive = false; db.SaveChanges();
        (await Bus(db).Trip(1, "Morning")).Should().BeOfType<ForbidResult>("no longer an attendant");

        var off = WithRiders(attendance: false);
        (await Bus(off).MyTrips()).Should().BeOfType<ForbidResult>();
        Message(await Bus(off).Mark(1, "Morning", Tap("On", 1))).Should().Contain("switched off");
        off.Notifications.Any().Should().BeFalse();
    }

    [Fact]
    public async Task Getting_on_and_off_tells_that_childs_parents_once()
    {
        var db = WithRiders();
        await Bus(db).Mark(1, "Morning", Tap("On", 1));
        await Bus(db).Mark(1, "Morning", Tap("On", 1));
        Told(db, Father).Should().ContainSingle().Which.Should().StartWith("Asiya got on Bus 1 at ");
        Told(db, Mother).Should().BeEmpty();
        await Bus(db).Mark(1, "Morning", Tap("Off", 1, 2));
        Told(db, Father)[1].Should().StartWith("Asiya got off Bus 1 at school at ");
        Told(db, Mother).Should().BeEmpty("Bala never got on");
        await Bus(db).Mark(1, "Evening", Tap("On", 1)); await Bus(db).Mark(1, "Evening", Tap("Off", 1));
        Told(db, Father).Last().Should().StartWith("Asiya got off Bus 1 at Gate at ");
        db.TransportTrips.Count().Should().Be(2);
        db.Notifications.First().Link.Should().Be("/parent/child/1?view=bus");
    }

    [Fact]
    public async Task A_wrong_tap_is_corrected_for_the_parents_too()
    {
        var db = WithRiders();
        await Bus(db).Mark(1, "Morning", Tap("On", 1)); await Bus(db).Mark(1, "Morning", Tap("Off", 1)); await Bus(db).Mark(1, "Morning", Tap("NotOff", 1));
        Told(db, Father).Last().Should().Contain("still on Bus 1");
        await Bus(db).Mark(1, "Morning", Tap("NotOn", 1));
        Told(db, Father).Last().Should().Contain("did not get on");
        db.TransportTripChildren.Any().Should().BeFalse();
        (await Bus(db).Mark(1, "Morning", Tap("Delete", 1))).Should().BeOfType<BadRequestObjectResult>();
    }

    [Fact]
    public async Task Trip_lists_children_by_time_and_shows_who_is_absent()
    {
        var db = WithRiders();
        db.StudentTransports.Find(2)!.EveningStopId = Park;
        db.ParentNotes.Add(new ParentNote { StudentId = 2, Kind = ParentNote.Absence, FromDate = SchoolClock.Today.AddDays(-1), ToDate = SchoolClock.Today });
        db.ParentNotes.Add(new ParentNote { StudentId = 1, Kind = ParentNote.Absence, FromDate = SchoolClock.Today, ToDate = SchoolClock.Today, CancelledAt = DateTime.UtcNow });
        db.SaveChanges();
        var m = Json(await Bus(db).Trip(1, "Morning")).GetProperty("stops").EnumerateArray().ToList();
        m.Select(s => s.GetProperty("name").GetString()).Should().Equal("Gate", "Park");
        m[0].GetProperty("children")[0].GetProperty("absent").GetBoolean().Should().BeFalse("that note was cancelled");
        m[0].GetProperty("children")[0].GetProperty("parents")[0].GetProperty("phone").GetString().Should().Be("+919876500001");
        m[1].GetProperty("children")[0].GetProperty("absent").GetBoolean().Should().BeTrue();
        Json(await Bus(db).Trip(1, "Evening")).GetProperty("stops").EnumerateArray().Select(s => s.GetProperty("name").GetString())
            .Should().Equal(new[] { "Park", "Gate" }, "the way home runs the other way round");
    }

    [Fact]
    public async Task Trip_does_not_end_with_a_child_on_the_bus_until_someone_checked()
    {
        var db = WithRiders();
        Message(await Bus(db).End(1, "Morning", new())).Should().Contain("Nobody");
        await Bus(db).Mark(1, "Morning", Tap("On", 1, 2)); await Bus(db).Mark(1, "Morning", Tap("Off", 1));
        var r = Json(await Bus(db).End(1, "Morning", new()));
        r.GetProperty("ended").GetBoolean().Should().BeFalse();
        r.GetProperty("stillOn")[0].GetString().Should().Be("Bala");
        db.TransportTrips.Single().EndedAt.Should().BeNull();
        Told(db, 1).Should().BeEmpty();
        Json(await Bus(db).End(1, "Morning", new() { Checked = true })).GetProperty("ended").GetBoolean().Should().BeTrue();
        Told(db, 1).Should().ContainSingle().Which.Should().Contain("Bala").And.Contain("Asha");
        await Bus(db).Mark(1, "Morning", Tap("Off", 2));
        db.TransportTrips.Single().EndedAt.Should().NotBeNull();
        var day = Json(await Office(db).Trips(null)).GetProperty("trips")[0];
        day.GetProperty("children").GetArrayLength().Should().Be(2);
        day.GetProperty("endedByName").GetString().Should().Be("Asha");
    }

    // ── Parents, teachers, messages, lists ──

    [Fact]
    public async Task Parents_see_the_attendants_number_and_the_drivers_only_when_allowed()
    {
        var db = WithRiders();
        var m = Json(await Bus(db, Father, "Parent").Child(1)).GetProperty("morning");
        (m.GetProperty("stop").GetString(), m.GetProperty("time").GetString(), m.GetProperty("busNumber").GetString()).Should().Be(("Gate", "07:40", "TS 09 UB 1234"));
        m.GetProperty("people")[0].GetProperty("role").GetString().Should().Be("Attendant");
        m.GetProperty("people")[0].GetProperty("phone").GetString().Should().Be("+919000000002");
        m.GetProperty("people")[1].GetProperty("phone").ValueKind.Should().Be(JsonValueKind.Null);
        Json(await Bus(WithRiders(driverPhone: true), Father, "Parent").Child(1)).GetProperty("morning").GetProperty("people")[1].GetProperty("phone").GetString().Should().Be("+919000000001");
        Json(await Bus(db, 1, "Admin").Child(1)).GetProperty("morning").GetProperty("people")[1].GetProperty("phone").GetString().Should().Be("+919000000001");
        (await Bus(db, Father, "Parent").Child(2)).Should().BeOfType<ForbidResult>();
        Json(await Bus(db, Mother, "Parent").Child(2)).GetProperty("evening").ValueKind.Should().Be(JsonValueKind.Null, "one way only");
    }

    [Fact]
    public async Task Class_teachers_see_the_buses_of_their_own_class()
    {
        var db = WithRiders();
        Json(await Bus(db, Tara).Children(null)).EnumerateArray().Select(r => r.GetProperty("studentId").GetInt32()).Should().BeEquivalentTo(new[] { 1, 2 });
        Json(await Bus(db, Tara).Children(1)).GetArrayLength().Should().Be(0);
        Json(await Bus(db, Tara).Child(1)).GetProperty("morning").GetProperty("busName").GetString().Should().Be("Bus 1");
        (await Bus(db, Tara).Child(3)).Should().BeOfType<ForbidResult>();
        (await Bus(db).Children(null)).Should().BeOfType<ForbidResult>("an attendant isn't a class teacher");
    }

    [Fact]
    public async Task A_message_reaches_only_that_routes_parents()
    {
        var db = WithRiders();
        var r = Json(await Office(db).Message(1, new() { Text = "20 minutes late" }));
        r.GetProperty("parents").GetInt32().Should().Be(2);
        await Office(db).Message(1, new() { Text = "Evening only", Direction = "Evening" });
        Told(db, Father).Should().Equal("20 minutes late", "Evening only");
        Told(db, Mother).Should().Equal("20 minutes late");
        Json(await Office(db).Message(2, new() { Text = "Hi" })).GetProperty("withoutApp").GetInt32().Should().Be(1);
        Message(await Office(db).Message(1, new() { Text = " " })).Should().Contain("Type");
    }

    [Fact]
    public async Task Lists_as_pdf_and_excel()
    {
        var db = WithRiders();
        foreach (var list in new[] { "children", "routes", "papers" })
        {
            var pdf = (FileContentResult)await Office(db).Export(list);
            System.Text.Encoding.ASCII.GetString(pdf.FileContents, 0, 4).Should().Be("%PDF");
            ((FileContentResult)await Office(db).Export(list, "xlsx")).FileContents.Should().NotBeEmpty();
        }
        using var wb = new XLWorkbook(new MemoryStream(((FileContentResult)await Office(db).Export("children", "xlsx")).FileContents));
        wb.Worksheets.Select(w => w.Name).Should().Equal("North", "South");
        var ws = wb.Worksheet("North");
        (ws.Cell(4, 2).GetString(), ws.Cell(4, 3).GetString(), ws.Cell(4, 10).GetString()).Should().Be(("Asiya", "0101", "+919876500001"));
        (ws.Cell(5, 2).GetString(), ws.Cell(5, 7).GetString()).Should().Be(("Bala", "—"));
    }

    [Fact]
    public async Task The_office_hears_about_papers_30_and_7_days_before_and_only_once()
    {
        var db = Setup();
        var morning = SchoolClock.Today.AddHours(9.5) - SchoolClock.Offset;
        await TransportNotices.RunAsync(db, new NoPush(), new NoLive(), morning.AddHours(-2));
        Told(db, 1).Should().BeEmpty("before 9:00");
        await TransportNotices.RunAsync(db, new NoPush(), new NoLive(), morning);
        await TransportNotices.RunAsync(db, new NoPush(), new NoLive(), morning.AddHours(1));
        Told(db, 1).Should().ContainSingle().Which.Should().Contain("insurance").And.Contain("Dev: driving licence").And.NotContain("permit");
        // Not run for three days: the day missed is caught up
        db.TransportBuses.Find(1)!.PermitUntil = SchoolClock.Today.AddDays(8); db.SaveChanges();
        await TransportNotices.RunAsync(db, new NoPush(), new NoLive(), morning.AddDays(3));
        Told(db, 1).Last().Should().Contain("permit").And.NotContain("insurance");
    }

    [Fact]
    public async Task Each_branch_has_its_own_buses()
    {
        var db = Setup();
        db.Branches.AddRange(new Branch { Id = 1, Name = "A" }, new Branch { Id = 2, Name = "B" });
        foreach (var x in db.TransportBuses) x.BranchId = 1;
        foreach (var x in db.TransportRoutes) x.BranchId = 1;
        foreach (var x in db.SchoolClasses) x.BranchId = x.Id;
        db.SaveChanges();
        foreach (var s in db.Students) s.BranchId = s.ClassId;
        db.SaveChanges();
        Message(await Office(db).AddBus(new() { Name = "Bus 9", Number = "N9", Seats = 10 })).Should().Contain("branch");
        Message(await Office(db).Assign(On(Gate, null, 1))).Should().Contain("another branch");
        db.BranchFilter = 2;
        (await Office(db).AddBus(new() { Name = "Bus 1", Number = "N1", Seats = 10, BranchId = 1 })).Should().BeOfType<OkObjectResult>("each branch may have a Bus 1");
        db.TransportBuses.Single().BranchId.Should().Be(2);
        db.TransportRoutes.Any().Should().BeFalse();
        Message(await Office(db).Assign(On(Gate, null, 1))).Should().Contain("not on a route");
    }

    private sealed class Settings : ICompanySettingsService
    {
        private readonly HrmsDbContext _db;
        public Settings(HrmsDbContext db) => _db = db;
        public Task<CompanySettings> GetAsync() => _db.CompanySettings.FirstAsync();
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
}
