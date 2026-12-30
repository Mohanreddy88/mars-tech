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
/// Expenses and day book. The book starts 5 days ago with ₹1,000 cash. Children Asiya (1) and Bala (2) are brother and sister, each with
/// one invoice of ₹10,000. Logins: 1 admin, 2 clerk Kiran (may add expenses), 3 teacher (may not).
/// </summary>
public class DayBookTests
{
    private const int Kiran = 2, Teacher = 3;
    private static DateTime Today => SchoolClock.Today;

    private static HrmsDbContext Setup(bool started = true)
    {
        SchoolClock.UseCountry("IN");
        var db = new HrmsDbContext(new DbContextOptionsBuilder<HrmsDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        db.CompanySettings.Add(new CompanySettings { Id = 1, LegalName = "KT School", SchoolFeaturesEnabled = true, Country = "IN" });
        User U(int id, string name, string role) => new() { Id = id, Username = name, Email = $"{name}@s.test", Role = role, IsActive = true };
        db.Users.AddRange(U(1, "admin", "Admin"), U(Kiran, "kiran", "Employee"), U(Teacher, "tara", "Employee"));
        db.ExpenseStaff.Add(new ExpenseStaff { UserId = Kiran });
        db.SchoolClasses.Add(new SchoolClass { Id = 1, Name = "1st-A" });
        db.Students.AddRange(new Student { Id = 1, FullName = "Asiya", ClassId = 1 }, new Student { Id = 2, FullName = "Bala", ClassId = 1 });
        db.Parents.Add(new Parent { Id = 1, FullName = "Imran" });
        db.StudentParents.AddRange(new StudentParent { StudentId = 1, ParentId = 1 }, new StudentParent { StudentId = 2, ParentId = 1 });
        for (var i = 1; i <= 2; i++)
            db.FeeInvoices.Add(new FeeInvoice { Id = i, StudentId = i, InvoiceNo = $"INV-{i}", Year = Today.Year, Month = Today.Month, Total = 10000, Lines = { new FeeInvoiceLine { Description = "Tuition", Amount = 10000 } } });
        db.TransportBuses.Add(new TransportBus { Id = 1, Name = "Bus 1", Number = "TS 1", Seats = 40 });
        if (started) db.DayBookStarts.Add(new DayBookStart { StartDate = Today.AddDays(-5), OpeningCash = 1000, SetByName = "Office" });
        db.SaveChanges();
        Expenses.TypesAsync(db).Wait();
        return db;
    }

    private static ControllerContext Ctx(int userId) => new()
    {
        HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, $"{userId}"), new Claim(ClaimTypes.Role, userId == 1 ? "Admin" : "Employee") }, "test")) }
    };
    private static ExpensesController Spend(HrmsDbContext db, int userId = 1) => new(db, new Settings(db), new NoAudit(), null!, new NoPush(), new NoLive()) { ControllerContext = Ctx(userId) };
    private static DayBookController Book(HrmsDbContext db) => new(db, new Settings(db), new NoAudit()) { ControllerContext = Ctx(1) };
    private static JsonElement Json(IActionResult r) => JsonSerializer.SerializeToElement(((ObjectResult)r).Value, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
    private static string? Message(IActionResult r) => (r as ObjectResult)?.Value?.GetType().GetProperty("message")?.GetValue((r as ObjectResult)!.Value) as string;
    private static int Type(HrmsDbContext db, string name) => db.MoneyTypes.First(t => t.Name == name).Id;
    private static MoneyRequest Buy(HrmsDbContext db, decimal amount, string type = "Diesel", string method = "Cash", int daysAgo = 0, string? reference = null) =>
        new() { Kind = "Expense", Amount = amount, TypeId = Type(db, type), Party = "Shop", Method = method, Reference = reference, Date = Today.AddDays(-daysAgo) };
    private static async Task<int> Added(HrmsDbContext db, MoneyRequest r, int by = 1) => Json(await Spend(db, by).Add(r)).GetProperty("id").GetInt32();
    private static async Task<JsonElement> Day(HrmsDbContext db, int daysAgo = 0, int? branch = null) => Json(await Book(db).Day(Today.AddDays(-daysAgo), branch));
    private static decimal D(JsonElement e, string name) => e.GetProperty(name).GetDecimal();
    private static async Task<int> Collect(HrmsDbContext db, int daysAgo, params CollectedMoney[] money)
    {
        var (r, error) = await FeeCollectionService.CollectAsync(db, 1, new[] { 1 }, money, true, Today.AddDays(-daysAgo), "Office", null, Countries.For("IN"));
        error.Should().BeNull();
        return r!.Id;
    }
    private static Task<IActionResult> Close(HrmsDbContext db, int daysAgo, decimal counted, string? reason = null, decimal? expected = null) =>
        Book(db).Close(new() { Date = Today.AddDays(-daysAgo), CountedCash = counted, Reason = reason, ExpectedCash = expected });

    // ── Adding ──

    [Fact]
    public async Task Expenses_are_checked_and_numbered()
    {
        var db = Setup();
        MoneyRequest R(Action<MoneyRequest> change) { var r = Buy(db, 500); change(r); return r; }
        Message(await Spend(db).Add(R(r => r.Amount = 0))).Should().Contain("amount");
        Message(await Spend(db).Add(R(r => r.Date = Today.AddDays(1)))).Should().Contain("future");
        Message(await Spend(db).Add(R(r => r.TypeId = Type(db, "Donation")))).Should().Contain("what it was for");
        Message(await Spend(db).Add(R(r => r.Party = " "))).Should().Contain("who was paid");
        Message(await Spend(db).Add(R(r => r.Method = "Gold"))).Should().Contain("how it was paid");
        Message(await Spend(db).Add(R(r => r.Method = "Cheque"))).Should().Contain("6");
        Message(await Spend(db).Add(R(r => r.BusId = 9))).Should().Contain("bus");
        db.MoneyEntries.Should().BeEmpty();
        await Added(db, Buy(db, 500));
        await Added(db, Buy(db, 700));
        await Added(db, new() { Kind = "Income", TypeId = Type(db, "Donation"), Amount = 50, Method = "Cash" });
        db.MoneyEntries.Select(m => m.VoucherNo).Should().BeEquivalentTo($"EXP-{Today:yyyyMM}-0001", $"EXP-{Today:yyyyMM}-0002", $"INC-{Today:yyyyMM}-0001");
    }

    [Fact]
    public async Task Staff_add_expenses_see_only_their_own_and_the_office_hears_of_large_ones()
    {
        var db = Setup();
        await Added(db, Buy(db, 100));
        var mine = await Added(db, Buy(db, 6000), Kiran);
        await Added(db, Buy(db, 4999), Kiran);
        db.Notifications.Single().UserId.Should().Be(1);
        var list = Json(await Spend(db, Kiran).List(new() { Kind = "Income" }));   // whatever is asked, a clerk gets own expenses
        list.GetProperty("rows").GetArrayLength().Should().Be(2);
        (await Spend(db, Kiran).Voucher(mine)).Should().BeOfType<FileContentResult>();
        (await Spend(db, Kiran).Voucher(1)).Should().BeOfType<ForbidResult>();
        (await Spend(db, Kiran).Add(new() { Kind = "ToBank", Amount = 5 })).Should().BeOfType<ForbidResult>();
        (await Spend(db, Teacher).List(new())).Should().BeOfType<ForbidResult>();
        (await Spend(db, Teacher).Add(Buy(db, 1))).Should().BeOfType<ForbidResult>();
    }

    [Fact]
    public async Task Repeat_offers_last_months_monthly_bills_not_entered_yet()
    {
        var db = Setup(false);
        var last = new DateTime(Today.Year, Today.Month, 1).AddDays(-1);
        foreach (var t in new[] { "Rent", "Electricity", "Diesel" }) { var r = Buy(db, 100, t); r.Date = last; await Added(db, r); }
        await Added(db, Buy(db, 120, "Rent"));
        var offered = Json(await Spend(db).Repeat());
        offered.EnumerateArray().Select(x => x.GetProperty("type").GetString()).Should().Equal("Electricity");
        Message(await Spend(db).AddMany(new() { Buy(db, 10, "Electricity"), Buy(db, 0, "Water") })).Should().StartWith("Water");
        db.MoneyEntries.Count().Should().Be(4, "all or none are saved");
    }

    // ── The day ──

    [Fact]
    public async Task Day_adds_fees_by_way_of_paying_with_advance_as_new_money_only_once()
    {
        var db = Setup();
        await Collect(db, 0, new CollectedMoney("Cash", 7000, null), new CollectedMoney("UPI", 4000, "u1"));   // 1,000 more than the fees
        db.FeeReceipts.Single().AdvanceMethods.Should().Be("UPI=1000.00");
        await Added(db, Buy(db, 300));
        await Added(db, new() { Kind = "ToBank", Amount = 5000 });
        await Added(db, new() { Kind = "Income", TypeId = Type(db, "Donation"), Amount = 200, Method = "UPI" });
        db.StudentDeposits.Add(new StudentDeposit { StudentId = 2, Amount = 150, Status = "Refunded", RefundMethod = "Cash", RefundedOn = Today });
        db.StudentDeposits.Add(new StudentDeposit { StudentId = 2, Amount = 90, Status = "Refunded", SettledAt = DateTime.UtcNow });
        db.SaveChanges();

        var d = await Day(db);
        (D(d, "opening"), D(d, "cashIn"), D(d, "cashOut"), D(d, "cash")).Should().Be((1000, 7000, 5450, 2550));
        (D(d, "moneyIn"), D(d, "moneyOut")).Should().Be((11200, 450), "cash put in the bank is neither in nor out");
        d.GetProperty("methods").EnumerateArray().Single(m => m.GetProperty("method").GetString() == "UPI").GetProperty("moneyIn").GetDecimal().Should().Be(4200);
        d.GetProperty("refundsWithoutMethod").GetInt32().Should().Be(1);
        // The advance pays Bala's… own later fees: no new money
        db.StudentCredits.Sum(c => c.Amount).Should().Be(1000);
        db.FeeInvoices.Add(new FeeInvoice { Id = 3, StudentId = 1, InvoiceNo = "INV-3", Year = Today.Year, Month = Today.Month, Total = 800, Lines = { new FeeInvoiceLine { Description = "Books", Amount = 800 } } });
        db.SaveChanges();
        (await FeeCollectionService.CollectAsync(db, 1, new[] { 3 }, Array.Empty<CollectedMoney>(), true, Today, "Office", null, Countries.For("IN"))).error.Should().BeNull();
        D(await Day(db), "moneyIn").Should().Be(11200);
    }

    [Fact]
    public async Task Family_receipts_add_up_and_test_online_payments_are_left_out()
    {
        var db = Setup();
        var (receipts, family, error) = await FeeCollectionService.CollectFamilyAsync(db, new[] { 1, 2 }, new[] { 1, 2 }, new[] { new CollectedMoney("Cash", 15000, null), new CollectedMoney("Card", 6000, "c") }, false, 2, Today, "Office", null, Countries.For("IN"));
        error.Should().BeNull();
        var d = await Day(db);
        (D(d, "moneyIn"), D(d, "cashIn")).Should().Be((21000, 15000));
        db.OnlinePayments.Add(new OnlinePayment { StudentId = 1, Amount = 21000, FeeReceiptId = receipts[0].Id, FamilyReceiptNo = family, TestMode = true, Status = "Paid" });
        db.SaveChanges();
        D(await Day(db), "moneyIn").Should().Be(0);
        db.OnlinePayments.Single().TestMode = false;
        db.SaveChanges();
        d = await Day(db);
        D(d, "moneyIn").Should().Be(21000);
        d.GetProperty("linesIn").EnumerateArray().Should().OnlyContain(l => l.GetProperty("kind").GetString() == "Online");
    }

    [Fact]
    public void Older_receipts_tell_the_advance_from_their_text()
    {
        var paid = new Dictionary<string, decimal> { ["Cash"] = 10000, ["UPI"] = 1400 };
        DayBook.AdvanceParts(null, "Cash ₹10,000.00; UPI ₹5,400.00 (ref Cash 99.00)", paid, 4000).Should().Equal(new Dictionary<string, decimal> { ["UPI"] = 4000 });
        DayBook.AdvanceParts("Cash=1.50;UPI=2.00", "", paid, 3.5m).Should().Equal(new Dictionary<string, decimal> { ["Cash"] = 1.5m, ["UPI"] = 2 });
        DayBook.AdvanceParts(null, "Advance credit", new Dictionary<string, decimal>(), 0).Should().BeEmpty();
    }

    [Fact]
    public async Task Open_days_follow_every_change_and_carry_forward()
    {
        var db = Setup();
        var receipt = await Collect(db, 3, new CollectedMoney("Cash", 6000, null));
        D(await Day(db), "opening").Should().Be(7000);
        D(await Day(db, 4), "cash").Should().Be(1000);
        (await FeeCollectionService.CancelAsync(db, receipt, "Wrong child", "Office")).Should().BeNull();
        D(await Day(db, 3), "cashIn").Should().Be(0);
        D(await Day(db), "opening").Should().Be(1000);
        db.DayBookLines.Should().BeEmpty();
    }

    // ── Closing ──

    [Fact]
    public async Task Closing_needs_a_reason_when_short_and_the_next_day_opens_with_the_counted_cash()
    {
        var db = Setup();
        await Collect(db, 2, new CollectedMoney("Cash", 5000, null));
        Message(await Close(db, 2, 5900)).Should().Contain("reason");
        Message(await Close(db, 2, 6000, null, 5500)).Should().Contain("changed");
        Message(await Close(db, -1, 1)).Should().Contain("hasn't come");
        Message(await Close(db, 9, 1)).Should().Contain("later");
        (await Close(db, 2, 5900, "Change not returned")).Should().BeOfType<OkObjectResult>();
        var d = await Day(db, 2);
        d.GetProperty("closing").GetProperty("difference").GetDecimal().Should().Be(-100);
        D(await Day(db, 1), "opening").Should().Be(5900);
        Message(await Close(db, 2, 5900)).Should().Contain("already");
        Message(await Close(db, 3, 1000)).Should().Contain("already");
        Message(await Spend(db).Add(Buy(db, 5, daysAgo: 3))).Should().Contain("closed");
        Message(await Book(db).Start(new() { OpeningCash = 5 })).Should().Contain("closed");
    }

    [Fact]
    public async Task What_changes_after_closing_shows_on_the_day_it_is_made()
    {
        var db = Setup();
        var receipt = await Collect(db, 2, new CollectedMoney("Cash", 5000, null));
        var expense = await Added(db, Buy(db, 400, daysAgo: 2));
        await Close(db, 2, 5600);
        await FeeCollectionService.CancelAsync(db, receipt, "Wrong child", "Office");
        await Spend(db).Cancel(expense, new() { Reason = "Twice" });
        await Collect(db, 2, new CollectedMoney("Cash", 700, null));   // typed in late with the old date

        var closed = await Day(db, 2);
        (D(closed, "cashIn"), D(closed, "cashOut"), D(closed, "cash")).Should().Be((5000, 400, 5600), "a closed day never changes");
        var now = await Day(db);
        (D(now, "opening"), D(now, "cashIn"), D(now, "cashOut"), D(now, "cash")).Should().Be((5600, 1100, 5000, 1700));
        now.GetProperty("linesOut")[0].GetProperty("title").GetString().Should().Be("Cancelled: Asiya (1st-A)");
        now.GetProperty("linesIn").EnumerateArray().Concat(now.GetProperty("linesOut").EnumerateArray())
            .Should().OnlyContain(l => l.GetProperty("forDate").GetString() == Today.AddDays(-2).ToString("yyyy-MM-dd"));

        // Again and again changes nothing, also after the correction's own day is closed
        await DayBook.SyncAsync(db, true);
        await Close(db, 0, 1700);
        await DayBook.SyncAsync(db, true);
        D(await Day(db), "cash").Should().Be(1700);
        db.DayBookLines.Count().Should().Be(5);

        // Today is closed: what comes now belongs to tomorrow
        await Collect(db, 0, new CollectedMoney("Cash", 50, null));
        var next = await Day(db, -1);
        (next.GetProperty("latest").GetString(), D(next, "opening"), D(next, "cashIn")).Should().Be((Today.AddDays(1).ToString("yyyy-MM-dd"), 1700, 50));
    }

    [Fact]
    public async Task Only_the_last_closed_day_opens_again_and_corrections_go_back_to_their_day()
    {
        var db = Setup();
        var receipt = await Collect(db, 2, new CollectedMoney("Cash", 5000, null));
        await Close(db, 3, 1000);
        await Close(db, 2, 5900, "Short");
        await FeeCollectionService.CancelAsync(db, receipt, "Wrong", "Office");
        D(await Day(db), "cash").Should().Be(900);
        Message(await Book(db).Reopen(new() { Date = Today.AddDays(-3), Reason = "x" })).Should().Contain("Only the last");
        Message(await Book(db).Reopen(new() { Date = Today.AddDays(-2) })).Should().Contain("why");
        (await Book(db).Reopen(new() { Date = Today.AddDays(-2), Reason = "Counted wrong" })).Should().BeOfType<OkObjectResult>();
        db.DayBookLines.Should().BeEmpty("the cancelled receipt leaves its open day");
        D(await Day(db), "cash").Should().Be(1000);
        db.DayBookCloses.Count(c => c.ReopenedAt != null).Should().Be(1, "the record of the closing stays");
    }

    [Fact]
    public async Task Changing_the_start_drops_earlier_lines()
    {
        var db = Setup(false);
        (await Day(db)).GetProperty("started").GetBoolean().Should().BeFalse();
        await Collect(db, 3, new CollectedMoney("Cash", 5000, null));
        await Book(db).Start(new() { StartDate = Today.AddDays(-4), OpeningCash = 10 });
        D(await Day(db), "cash").Should().Be(5010);
        await Book(db).Start(new() { StartDate = Today.AddDays(-1), OpeningCash = 4000 });
        D(await Day(db), "cash").Should().Be(4000);
    }

    // ── Branches ──

    [Fact]
    public async Task Each_branch_has_its_own_cash_box()
    {
        var db = Setup(false);
        db.Branches.AddRange(new Branch { Id = 1, Name = "KPHB", Code = "KP" }, new Branch { Id = 2, Name = "Miyapur" });
        db.SaveChanges();
        db.DayBookStarts.AddRange(new DayBookStart { BranchId = 1, StartDate = Today, OpeningCash = 100 }, new DayBookStart { BranchId = 2, StartDate = Today, OpeningCash = 200 });
        db.Students.Single(s => s.Id == 1).BranchId = 1;
        db.SaveChanges();
        Message(await Spend(db).Add(Buy(db, 10))).Should().Contain("branch");
        var r = Buy(db, 10); r.BranchId = 1;
        await Added(db, r);
        db.MoneyEntries.Single().VoucherNo.Should().StartWith("KP-EXP-");
        await Collect(db, 0, new CollectedMoney("Cash", 1000, null));
        (D(await Day(db, 0, 1), "cash"), D(await Day(db, 0, 2), "cash")).Should().Be((1090, 200));
        await Book(db).Close(new() { BranchId = 1, Date = Today, CountedCash = 1090 });
        D(await Day(db, 0, 2), "cash").Should().Be(200);

        db.BranchFilter = 2;   // a branch admin of Miyapur
        D(await Day(db, 0, 1), "cash").Should().Be(200, "asking for another branch gives the own one");
        await Added(db, r);
        db.BranchFilter = null;
        db.MoneyEntries.OrderBy(m => m.Id).Last().BranchId.Should().Be(2);
        db.DayBookLines.Where(l => l.BranchId == 1).Count().Should().Be(2, "lines of other branches keep their branch");
        D(await Day(db, 0, 2), "cash").Should().Be(190);
    }

    // ── Reports ──

    [Fact]
    public async Task Report_adds_up_and_everything_prints()
    {
        var db = Setup();
        await Collect(db, 0, new CollectedMoney("Cash", 9000, null));
        var bus = Buy(db, 700); bus.BusId = 1;
        await Added(db, bus);
        await Added(db, Buy(db, 300, "Rent", "UPI"));
        await Added(db, new() { Kind = "Income", TypeId = Type(db, "Donation"), Amount = 500, Method = "Cash" });
        await Added(db, new() { Kind = "ToBank", Amount = 4000 });
        var cancelled = await Added(db, Buy(db, 99));
        await Spend(db).Cancel(cancelled, new() { Reason = "Twice" });

        var r = Json(await Book(db).Report(Today.AddMonths(-2), Today));
        var total = r.GetProperty("total");
        (D(total, "fees"), D(total, "other"), D(total, "expenses"), D(total, "left")).Should().Be((9000, 500, 1000, 8500));
        r.GetProperty("months").GetArrayLength().Should().Be(3);
        r.GetProperty("expenseTypes").EnumerateArray().Select(x => $"{x.GetProperty("name")} {x.GetProperty("amount")}").Should().Equal("Diesel 700", "Rent 300");
        r.GetProperty("buses")[0].GetProperty("amount").GetDecimal().Should().Be(700);

        foreach (var format in new[] { "pdf", "xlsx" })
            foreach (var file in new[] { await Book(db).Export(Today, null, format), await Book(db).ReportExport(Today.AddMonths(-2), Today, null, format), await Spend(db).Export(new(), format) })
                ((FileContentResult)file).FileContents.Length.Should().BeGreaterThan(2000);
        using var wb = new XLWorkbook(new MemoryStream(((FileContentResult)await Spend(db).Export(new(), "xlsx")).FileContents));
        wb.Worksheet(1).LastRowUsed()!.Cell(7).GetValue<decimal>().Should().Be(1000);
    }

    [Fact]
    public async Task Details_change_but_never_the_money()
    {
        var db = Setup();
        var id = await Added(db, Buy(db, 700));
        await Spend(db).Update(id, new() { TypeId = Type(db, "Rent"), Party = "Owner", Note = "Dec" });
        var m = db.MoneyEntries.Single();
        (m.Amount, m.Party, m.TypeId).Should().Be((700, "Owner", Type(db, "Rent")));
        (await Day(db)).GetProperty("linesOut")[0].GetProperty("title").GetString().Should().Be("Rent · Owner");
        Message(await Spend(db).Cancel(id, new())).Should().Contain("why");
        await Spend(db).Cancel(id, new() { Reason = "x" });
        Message(await Spend(db).Cancel(id, new() { Reason = "x" })).Should().Contain("already");
    }

    private sealed class Settings(HrmsDbContext db) : ICompanySettingsService { public Task<CompanySettings> GetAsync() => db.CompanySettings.FirstAsync(); }
    private sealed class NoPush : IPushService
    {
        public bool Enabled => false;
        public Task SendToUsersAsync(HrmsDbContext db, IReadOnlyCollection<int> userIds, string title, string body, string type, string? link = null) => Task.CompletedTask;
    }
    private sealed class NoLive : IChatNotifier { public Task SendAsync(IEnumerable<int> userIds, string eventName, object payload) => Task.CompletedTask; }
    private sealed class NoAudit : IAuditService
    {
        public Task LogAsync(string action, string entityType, string? entityId, string description, string username,
            int? userId = null, string? oldValues = null, string? newValues = null, string? ipAddress = null) => Task.CompletedTask;
    }
}
