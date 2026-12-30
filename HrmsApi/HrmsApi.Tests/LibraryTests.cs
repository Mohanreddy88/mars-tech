using System.Security.Claims;
using System.Text;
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
/// Library. Children Asiya (1, adm 0101) and Bala (2, adm 0102) in 1st-A (teacher Tara, login 3), Charan (3) in LKG. Librarian Lina is login 2,
/// Asiya's father login 10. Books: Panchatantra (copies 1 and 2 = numbers 1, 2; ₹150) and Atlas (copy 3 = number 3).
/// </summary>
public class LibraryTests
{
    private const int Lina = 2, Tara = 3, Father = 10;
    private static DateTime Today => SchoolClock.Today;

    private static HrmsDbContext Setup(bool on = true)
    {
        SchoolClock.UseCountry("IN");
        var db = new HrmsDbContext(new DbContextOptionsBuilder<HrmsDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        db.CompanySettings.Add(new CompanySettings { Id = 1, LegalName = "KT School", SchoolFeaturesEnabled = true, Country = "IN", LibraryEnabled = on });
        User U(int id, string name, string role) => new() { Id = id, Username = name, Email = $"{name}@s.test", Role = role, IsActive = true };
        db.Users.AddRange(U(1, "admin", "Admin"), U(Lina, "lina", "Employee"), U(Tara, "tara", "Employee"), U(Father, "father", "Parent"));
        db.LibraryStaff.Add(new LibraryStaff { UserId = Lina });
        db.Employees.AddRange(new Employee { Id = 1, Name = "Lina", Email = "lina@s.test", EmployeeCode = "E1", IsActive = true }, new Employee { Id = 2, Name = "Tara", Email = "tara@s.test", EmployeeCode = "E2", IsActive = true });
        db.SchoolClasses.AddRange(new SchoolClass { Id = 1, Name = "1st-A", ClassTeacherId = 2, SortOrder = 2 }, new SchoolClass { Id = 2, Name = "LKG", SortOrder = 1 });
        db.Students.AddRange(new Student { Id = 1, FullName = "Asiya", ClassId = 1, AdmissionNo = "0101" }, new Student { Id = 2, FullName = "Bala", ClassId = 1, AdmissionNo = "0102" }, new Student { Id = 3, FullName = "Charan", ClassId = 2 });
        db.Parents.Add(new Parent { Id = 1, FullName = "Imran", UserId = Father });
        db.StudentParents.Add(new StudentParent { StudentId = 1, ParentId = 1 });
        db.LibraryBooks.AddRange(
            new LibraryBook { Id = 1, Title = "Panchatantra", Author = "Vishnu Sharma", Price = 150, Shelf = "A1", Copies = { new() { Id = 1, AccessionNo = "1", AddedOn = Today }, new() { Id = 2, AccessionNo = "2", AddedOn = Today } } },
            new LibraryBook { Id = 2, Title = "Atlas", Copies = { new() { Id = 3, AccessionNo = "3", AddedOn = Today } } });
        db.SaveChanges();
        return db;
    }

    private static LibraryController Api(HrmsDbContext db, int userId = Lina, Alerts? alerts = null) => new(db, new Settings(db), new NoAudit(), new NoPush(), alerts ?? new Alerts())
    {
        ControllerContext = new()
        {
            HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, $"{userId}"), new Claim(ClaimTypes.Role, userId == 1 ? "Admin" : userId == Father ? "Parent" : "Employee") }, "test")) }
        }
    };
    private static JsonElement Json(IActionResult r) => JsonSerializer.SerializeToElement(((ObjectResult)r).Value, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
    private static string? Message(IActionResult r) => (r as ObjectResult)?.Value?.GetType().GetProperty("message")?.GetValue((r as ObjectResult)!.Value) as string;
    private static string? S(JsonElement e, string name) => e.GetProperty(name).GetString();
    private static int I(JsonElement e, string name) => e.GetProperty(name).GetInt32();
    private static Task<IActionResult> Give(HrmsDbContext db, int copy, int child, bool confirm = false, DateTime? due = null) =>
        Api(db).Give(new() { CopyId = copy, PersonId = child, Confirm = confirm, DueOn = due });
    private static async Task<LibraryLoan> Given(HrmsDbContext db, int copy, int child, int lateDays = 0)
    {
        (await Give(db, copy, child)).Should().BeOfType<OkObjectResult>();
        var l = await db.LibraryLoans.Include(x => x.Copy).SingleAsync(x => x.CopyId == copy && x.ClosedOn == null);
        if (lateDays != 0) { l.GivenOn = Today.AddDays(-30); l.DueOn = Today.AddDays(-lateDays); await db.SaveChangesAsync(); }
        return l;
    }

    // ── Who ──

    [Fact]
    public async Task Only_admins_and_librarians_run_it_and_only_when_switched_on()
    {
        var db = Setup();
        (await Api(db, 1).Overview()).Should().BeOfType<OkObjectResult>();
        (await Api(db).Overview()).Should().BeOfType<OkObjectResult>();
        foreach (var other in new[] { Tara, Father })
        {
            (await Api(db, other).Overview()).Should().BeOfType<ForbidResult>();
            (await Api(db, other).Books()).Should().BeOfType<ForbidResult>();
            (await Api(db, other).Give(new() { CopyId = 1, PersonId = 1 })).Should().BeOfType<ForbidResult>();
            (await Api(db, other).Report("register")).Should().BeOfType<ForbidResult>();
        }
        var off = Setup(on: false);
        Message(await Api(off, 1).Overview()).Should().Contain("switched off");
        Message(await Api(off, Father).ChildBooks(1)).Should().Contain("switched off");
        (await Api(off, 1).SaveSwitch(new() { Enabled = true })).Should().BeOfType<OkObjectResult>();
        (await Api(off, 1).Overview()).Should().BeOfType<OkObjectResult>();
    }

    // ── Give and take back ──

    [Fact]
    public async Task A_book_is_given_and_comes_back()
    {
        var db = Setup();
        var after = Json(await Give(db, 1, 1));
        S(after.GetProperty("loans")[0], "title").Should().Be("Panchatantra");
        var loan = await db.LibraryLoans.SingleAsync();
        SchoolClock.IsSchoolWeekday(loan.DueOn).Should().BeTrue();
        loan.DueOn.Should().BeOnOrAfter(Today.AddDays(7)).And.BeBefore(Today.AddDays(9));
        Message(await Give(db, 1, 2)).Should().Be("Panchatantra (1) is with Asiya. Take it back first.");

        S(Json(await Api(db).Return(loan.Id)), "person").Should().Be("Asiya");
        (await db.LibraryCopies.FindAsync(1))!.Status.Should().Be("In");
        Message(await Api(db).Return(loan.Id)).Should().Be("This book is back already.");
        (await Give(db, 1, 2)).Should().BeOfType<OkObjectResult>();
    }

    [Fact]
    public async Task Due_dates_skip_holidays()
    {
        var db = Setup();
        db.PublicHolidays.AddRange(new PublicHoliday { Name = "A", Date = Today.AddDays(7) }, new PublicHoliday { Name = "B", Date = Today.AddDays(8) });
        await db.SaveChangesAsync();
        (await Given(db, 1, 1)).DueOn.Should().BeOnOrAfter(Today.AddDays(9));
    }

    [Fact]
    public async Task The_limit_can_be_passed_only_after_confirming()
    {
        var db = Setup();
        await Given(db, 1, 1);
        await Given(db, 3, 1);
        var r = await Give(db, 2, 1);
        Message(r).Should().Be("Asiya has 2 books already, the most allowed.");
        Json(r).GetProperty("confirm").GetBoolean().Should().BeTrue();
        (await Give(db, 2, 1, confirm: true)).Should().BeOfType<OkObjectResult>();
        (await Api(db).Give(new() { CopyId = 1, Kind = "staff", PersonId = 2, Confirm = true })).Should().BeOfType<BadRequestObjectResult>();   // it is out: confirming doesn't help
    }

    [Fact]
    public async Task Renewing_stops_at_the_limit_and_when_someone_waits()
    {
        var db = Setup();
        var l = await Given(db, 3, 1, lateDays: 2);
        (await Api(db).Renew(l.Id)).Should().BeOfType<OkObjectResult>();
        l.DueOn.Should().BeAfter(Today);
        Message(await Api(db).Renew(l.Id)).Should().Be("Renewed once already, which is the most allowed.");
        var other = await Given(db, 1, 1, lateDays: 1);
        await Given(db, 2, 3);
        (await Api(db).Reserve(new() { BookId = 1, PersonId = 2 })).Should().BeOfType<OkObjectResult>();
        Message(await Api(db).Renew(other.Id)).Should().Be("Bala is waiting for this book, so it can't be renewed.");
    }

    [Fact]
    public async Task A_reserved_book_is_kept_for_the_first_in_line()
    {
        var db = Setup();
        Message(await Api(db).Reserve(new() { BookId = 2, PersonId = 2 })).Should().Be("A copy is in the library now. Give it out instead.");
        var l = await Given(db, 3, 1);
        Message(await Api(db).Reserve(new() { BookId = 2, PersonId = 1 })).Should().Be("Asiya has this book now.");
        I(Json(await Api(db).Reserve(new() { BookId = 2, PersonId = 2 })), "place").Should().Be(1);
        Message(await Api(db).Reserve(new() { BookId = 2, PersonId = 2 })).Should().Contain("waiting for this book already");
        S(Json(await Api(db).Return(l.Id)), "keepFor").Should().Be("Bala");
        Message(await Give(db, 3, 3)).Should().Be("This book is reserved for Bala.");
        (await Give(db, 3, 2)).Should().BeOfType<OkObjectResult>();
        (await db.LibraryReservations.SingleAsync()).Status.Should().Be("Done");
    }

    [Fact]
    public async Task A_whole_class_at_once()
    {
        var db = Setup();
        var r = Json(await Api(db).GiveClass(new() { new() { StudentId = 1, Code = "1" }, new() { StudentId = 2, Code = "LIB:2" }, new() { StudentId = 3, Code = "1" }, new() { StudentId = 3, Code = "99" }, new() { StudentId = 3, Code = "" } }));
        I(r, "given").Should().Be(2);
        r.GetProperty("problems").EnumerateArray().Select(p => S(p, "message")).Should().Equal("Panchatantra (1) is with Asiya. Take it back first.", "No book has the number 99.");
        Json(await Api(db, Tara).ClassBooks(1)).EnumerateArray().Sum(c => c.GetProperty("loans").GetArrayLength()).Should().Be(2);
        (await Api(db, Tara).ClassBooks(2)).Should().BeOfType<ForbidResult>();
    }

    [Theory]
    [InlineData("KT School\nName: Asiya\nAdm No: 0101\nClass: 1st-A\nPhone: 98765", "Asiya")]
    [InlineData("KT School Name: Asiya Adm No: 0101 Class: 1st-A Phone: 98765", "Asiya")]
    [InlineData("KT School\nName: Tara\nStaff No: E2\nTeacher\nPhone: 98765", "Tara")]
    [InlineData("0102", "Bala")]
    public async Task ID_cards_are_read(string code, string name) => S(Json(await Api(Setup()).Scan(code, "person")).GetProperty("person"), "name").Should().Be(name);

    [Fact]
    public async Task Book_labels_and_numbers_are_read()
    {
        var db = Setup();
        I(Json(await Api(db).Scan("LIB:3")).GetProperty("copy"), "id").Should().Be(3);
        I(Json(await Api(db).Scan(" 2 ")).GetProperty("copy"), "id").Should().Be(2);
        (await Api(db).Scan("LIB:77")).Should().BeOfType<NotFoundObjectResult>();
        (await Api(db).Scan(null)).Should().BeOfType<NotFoundObjectResult>();
        S(Json(await Api(db).Scan("KT School\nAdm No: 0101")).GetProperty("person"), "name").Should().Be("Asiya", "a card is understood while a book is expected");
    }

    // ── Lost books ──

    [Fact]
    public async Task A_lost_book_is_billed_once_the_office_confirms()
    {
        var db = Setup();
        var l = await Given(db, 1, 1);
        (await Api(db).LostOrDamaged(l.Id, new() { Outcome = "Lost", Amount = 150 })).Should().BeOfType<OkObjectResult>();
        db.FeeInvoices.Should().BeEmpty("the office confirms first");
        (await db.LibraryCopies.FindAsync(1))!.Status.Should().Be("Lost");
        Message(await Give(db, 1, 2)).Should().Contain("marked lost");

        S(Json(await Api(db, 1).Charges())[0], "status").Should().Be("Waiting");
        var alerts = new Alerts();
        (await Api(db, 1, alerts).Bill(l.Id, new() { Amount = 120 })).Should().BeOfType<OkObjectResult>();
        var inv = await db.FeeInvoices.Include(i => i.Lines).SingleAsync();
        inv.Should().BeEquivalentTo(new { StudentId = 1, Total = 120m, Status = "Unpaid", Category = "Library", Title = "Lost library book" }, o => o.ExcludingMissingMembers());
        inv.SentAt.Should().NotBeNull("parents see only sent invoices");
        alerts.Told.Should().Contain(Father);
        Message(await Api(db, 1).Bill(l.Id, new() { Amount = 120 })).Should().Be("This one is settled already.");
        FeeCategory.Label(inv).Should().Be("Library book");
        FeeCallList.LabelOf(FeeCallList.KeyOf(inv.Category, inv.Title)).Should().Be("Library book");

        // Paid like any other fee
        var (receipt, error) = await FeeCollectionService.CollectAsync(db, 1, new[] { inv.Id }, new[] { new CollectedMoney("Cash", 120, null) }, true, Today, "Office", null, Countries.For("IN"));
        error.Should().BeNull();
        receipt.Should().NotBeNull();
        inv.Status.Should().Be("Paid");
    }

    [Fact]
    public async Task No_charge_when_the_office_drops_it_and_staff_are_never_billed()
    {
        var db = Setup();
        var l = await Given(db, 1, 1);
        await Api(db).LostOrDamaged(l.Id, new() { Outcome = "Damaged", Amount = 50 });
        (await Api(db, 1).Drop(l.Id)).Should().BeOfType<NoContentResult>();
        Message(await Api(db, 1).Bill(l.Id, new() { Amount = 50 })).Should().Be("This one is settled already.");
        await Api(db).Give(new() { CopyId = 3, Kind = "staff", PersonId = 2 });
        var staff = await db.LibraryLoans.SingleAsync(x => x.EmployeeId == 2);
        await Api(db).LostOrDamaged(staff.Id, new() { Outcome = "Lost", Amount = 90 });
        staff.ChargeStatus.Should().BeNull();
        db.FeeInvoices.Should().BeEmpty();
    }

    [Fact]
    public async Task The_months_fees_are_never_added_to_a_lost_book_invoice()
    {
        var db = Setup();
        var l = await Given(db, 1, 1);
        await Api(db).LostOrDamaged(l.Id, new() { Outcome = "Lost", Amount = 150 });
        await Api(db, 1).Bill(l.Id, new() { Amount = 150 });
        db.FeeHeads.Add(new FeeHead { Name = "Computer", Frequency = FeeHead.Monthly, Amount = 300, IsActive = true });
        await db.SaveChangesAsync();
        await FeeHeadGenerator.GenerateAsync(db, new[] { (Today.Year, Today.Month) }, Today, "Office");
        (await db.FeeInvoices.SingleAsync(i => i.Category == "Library")).Total.Should().Be(150);
        (await db.FeeInvoices.CountAsync(i => i.StudentId == 1)).Should().Be(2);
    }

    // ── Readers ──

    [Fact]
    public async Task Parents_see_only_their_own_child_and_teachers_their_class()
    {
        var db = Setup();
        await Given(db, 1, 1, lateDays: 3);
        I(Json(await Api(db, Father).ChildBooks(1)).GetProperty("now")[0], "daysLate").Should().Be(3);
        (await Api(db, Father).ChildBooks(2)).Should().BeOfType<ForbidResult>();
        (await Api(db, Father).Mine()).Should().BeOfType<ForbidResult>();
        (await Api(db, Tara).ChildBooks(1)).Should().BeOfType<OkObjectResult>();
        (await Api(db, Tara).ChildBooks(3)).Should().BeOfType<ForbidResult>();
        await Api(db).Give(new() { CopyId = 3, Kind = "staff", PersonId = 2 });
        Json(await Api(db, Tara).Mine()).GetProperty("now").GetArrayLength().Should().Be(1);
        Json(await Api(db, Lina).Mine()).GetProperty("now").GetArrayLength().Should().Be(0);
    }

    [Fact]
    public async Task Notices_go_once_the_day_before_and_when_late()
    {
        var db = Setup();
        var ten = Today.AddHours(10) - SchoolClock.Offset;
        await Given(db, 1, 1, lateDays: -1);   // due tomorrow
        await Given(db, 3, 1, lateDays: 1);    // late since yesterday
        await Given(db, 2, 2, lateDays: 4);    // told already, next after a week
        var live = new Alerts();
        await LibraryNotices.RunAsync(db, new NoPush(), live, DateTime.SpecifyKind(ten, DateTimeKind.Utc).AddHours(-3));
        live.Told.Should().BeEmpty("not before 9 in the morning");
        for (var i = 0; i < 2; i++) await LibraryNotices.RunAsync(db, new NoPush(), live, DateTime.SpecifyKind(ten, DateTimeKind.Utc));
        (await db.Notifications.Where(n => n.UserId == Father).Select(n => n.Title).ToListAsync()).Should().BeEquivalentTo("Library book due tomorrow", "Library book is late");
        (await db.Notifications.CountAsync()).Should().Be(2);
    }

    // ── Books ──

    [Fact]
    public async Task Books_get_the_next_numbers_and_never_the_same_one()
    {
        var db = Setup();
        var r = Json(await Api(db).AddBook(new() { Title = " Tenali Raman ", Count = 3, Price = 99.999m }));
        r.GetProperty("accessionNos").EnumerateArray().Select(x => x.GetString()).Should().Equal("4", "5", "6");
        (await db.LibraryBooks.SingleAsync(b => b.Title == "Tenali Raman")).Price.Should().Be(100);
        Message(await Api(db).AddBook(new() { Title = "X", AccessionNos = new() { "OLD-7", "2" } })).Should().Be("Number 2 is used already.");
        Message(await Api(db).AddBook(new() { Title = "X", AccessionNos = new() { "a1", "A1" } })).Should().Contain("entered twice");
        Message(await Api(db).AddBook(new() { Title = " " })).Should().Be("Enter the title.");
        Message(await Api(db).AddCopies(1, new() { Count = 0 })).Should().Contain("1 to 200");
        Message(await Api(db).UpdateCopy(1, new() { AccessionNo = "3" })).Should().Be("Number 3 is used by another book.");
        await Given(db, 1, 1);
        Message(await Api(db).UpdateCopy(1, new() { AccessionNo = "1", Status = "Withdrawn" })).Should().Contain("given out");
        (await Api(db).UpdateCopy(2, new() { AccessionNo = "2", Status = "Withdrawn", Note = "Torn" })).Should().BeOfType<OkObjectResult>();
        var list = Json(await Api(db).Books("panch"));
        I(list.GetProperty("rows")[0], "copies").Should().Be(1);
        I(list.GetProperty("rows")[0], "free").Should().Be(0);
        I(Json(await Api(db).Books("3")), "total").Should().Be(1);
        var labels = (await Api(db).Labels(new() { AddedFrom = Today, Skip = 5 })).Should().BeOfType<FileContentResult>().Subject;
        if (Environment.GetEnvironmentVariable("LIB_SAMPLES") is { } dir) await File.WriteAllBytesAsync(Path.Combine(dir, "lib-labels.pdf"), labels.FileContents);
    }

    private static IFormFile Csv(string text) { var b = Encoding.UTF8.GetBytes(text); return new FormFile(new MemoryStream(b), 0, b.Length, "file", "books.csv"); }

    [Fact]
    public async Task The_old_register_is_imported()
    {
        var db = Setup();
        const string text = "KT School library,,,,,\nAcc. No.,Name of the Book,Author,Rate,Almirah,Qty\n101,Ramayana,Valmiki,\"Rs. 1,250/-\",B2,\n102,Ramayana,Valmiki,,B2,\n102,Copy,,,,\n,Dictionary,,abc,C1,2\n2,Used,,,,\n103,,Nobody,,,\n";
        var p = Json(await Api(db).ImportPreview(Csv(text)));
        I(p, "total").Should().Be(6);
        I(p, "good").Should().Be(3);
        p.GetProperty("problems").EnumerateArray().Select(x => S(x, "problem")).Should().Equal("Number 102 is in this file twice", "Number 2 is in the library already", "No title");
        var done = Json(await Api(db).Import(Csv(text)));
        (I(done, "titles"), I(done, "copies"), I(done, "leftOut")).Should().Be((2, 4, 3));
        var ramayana = await db.LibraryBooks.Include(b => b.Copies).SingleAsync(b => b.Title == "Ramayana");
        (ramayana.Price, ramayana.Shelf).Should().Be((1250m, "B2"));
        ramayana.Copies.Select(c => c.AccessionNo).Should().Equal("101", "102");
        (await db.LibraryBooks.Include(b => b.Copies).SingleAsync(b => b.Title == "Dictionary")).Copies.Select(c => c.AccessionNo).Should().Equal("103", "104");
        Message(await Api(db).Import(Csv(text))).Should().BeNull();   // only the two without a number are new again
        // A column the librarian corrects: "Author" is left out
        Json(await Api(db).ImportPreview(Csv("No,Title,Author\n9,X,Y\n"), "{\"1\":\"Accession number\",\"3\":null}")).GetProperty("rows")[0].GetProperty("author").ValueKind.Should().Be(JsonValueKind.Null);
        Message(await Api(db).ImportPreview(Csv("a,b\n1,2\n"))).Should().Contain("No heading");
        using var template = new XLWorkbook(new MemoryStream(LibraryImport.Template()));
        template.Worksheet(1).Cell(1, 2).GetString().Should().Be("Title");
    }

    // ── Stock check and reports ──

    [Fact]
    public async Task A_stock_check_finds_the_missing_books()
    {
        var db = Setup();
        await Given(db, 1, 1);
        var id = I(Json(await Api(db).StartStock(new())), "id");
        Message(await Api(db).StartStock(new())).Should().Contain("running already");
        var seen = Json(await Api(db).ScanStock(id, new() { Code = "LIB:3" }));
        (I(seen, "seen"), I(seen, "missing")).Should().Be((1, 1));
        Json(await Api(db).ScanStock(id, new() { Code = "3" })).GetProperty("again").GetBoolean().Should().BeTrue();
        S(Json(await Api(db).ScanStock(id, new() { Code = "1" })), "note").Should().Be("This book is marked as given out.");
        Json(await Api(db).Missing(id)).GetProperty("rows")[0][1].GetString().Should().Be("2");
        I(Json(await Api(db).FinishStock(id, new() { MarkLost = true })), "missing").Should().Be(1);
        (await db.LibraryCopies.FindAsync(2))!.Status.Should().Be("Lost");
        Json(await Api(db).Missing(id)).GetProperty("rows").GetArrayLength().Should().Be(1);
        Message(await Api(db).ScanStock(id, new() { Code = "2" })).Should().Be("This stock check is finished.");
    }

    [Fact]
    public async Task Reports_open_on_screen_and_as_files()
    {
        var db = Setup();
        await Given(db, 1, 1, lateDays: 2);
        var l = await Given(db, 2, 3);
        await Api(db).LostOrDamaged(l.Id, new() { Outcome = "Lost", Note = "On a trip" });
        async Task<JsonElement> R(string kind, int? classId = null) => Json(await Api(db).Report(kind, classId: classId)).GetProperty("rows");
        (await R("late"))[0][6].GetString().Should().Be("2");
        (await R("out", 2)).GetArrayLength().Should().Be(0);
        (await R("register")).GetArrayLength().Should().Be(3);
        (await R("popular"))[0][3].GetString().Should().Be("2", "both copies count for the book");
        (await R("unread")).EnumerateArray().Select(r => r[1].GetString()).Should().Equal("Atlas");
        (await R("lost"))[0][5].GetString().Should().Be("On a trip");
        foreach (var kind in new[] { "out", "late", "register", "popular", "unread", "lost" })
            foreach (var format in new[] { "pdf", "xlsx" }) (await Api(db).Report(kind, format: format)).Should().BeOfType<FileContentResult>();
        (await Api(db).Report("other")).Should().BeOfType<NotFoundResult>();
    }

    // ── Branches ──

    [Fact]
    public async Task Each_branch_has_its_own_books_and_numbers()
    {
        var db = Setup();
        db.Branches.AddRange(new Branch { Id = 1, Name = "Kukatpally" }, new Branch { Id = 2, Name = "Miyapur" });
        foreach (var c in db.SchoolClasses) c.BranchId = 1;
        foreach (var s in db.Students) s.BranchId = 1;
        foreach (var b in db.LibraryBooks) b.BranchId = 1;
        foreach (var c in db.LibraryCopies) c.BranchId = 1;
        await db.SaveChangesAsync();
        Message(await Api(db, 1).AddBook(new() { Title = "X" })).Should().Be("Choose the branch.");
        var copy = Json(await Api(db, 1).AddBook(new() { Title = "Miyapur book", BranchId = 2 })).GetProperty("copyIds")[0].GetInt32();
        (await db.LibraryCopies.FindAsync(copy))!.AccessionNo.Should().Be("1", "every branch counts on its own");
        Message(await Give(db, copy, 1)).Should().Be("This book belongs to Miyapur, not to the child's branch.");
        (await Api(db, 1).Scan("1")).Should().BeOfType<NotFoundObjectResult>("the number is used in both branches");
        db.BranchFilter = 2;
        I(Json(await Api(db, 1).Books()), "total").Should().Be(1);
        I(Json(await Api(db, 1).Scan("1")).GetProperty("copy"), "id").Should().Be(copy);
    }

    private sealed class Settings(HrmsDbContext db) : ICompanySettingsService { public Task<CompanySettings> GetAsync() => db.CompanySettings.FirstAsync(); }
    private sealed class NoPush : IPushService
    {
        public bool Enabled => false;
        public Task SendToUsersAsync(HrmsDbContext db, IReadOnlyCollection<int> userIds, string title, string body, string type, string? link = null) => Task.CompletedTask;
    }
    private sealed class Alerts : IChatNotifier
    {
        public List<int> Told { get; } = new();
        public Task SendAsync(IEnumerable<int> userIds, string eventName, object payload) { Told.AddRange(userIds); return Task.CompletedTask; }
    }
    private sealed class NoAudit : IAuditService
    {
        public Task LogAsync(string action, string entityType, string? entityId, string description, string username,
            int? userId = null, string? oldValues = null, string? newValues = null, string? ipAddress = null) => Task.CompletedTask;
    }
}
