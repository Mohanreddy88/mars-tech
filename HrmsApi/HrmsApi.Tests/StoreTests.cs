using System.Security.Claims;
using System.Text;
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
/// School store. Children Asiya (1) and Bala (2) in 1st-A, Tara is a teacher (employee 2, login 3), Sunil runs the store (login 2), Asiya's father is login 10.
/// Items: School shirt ₹400, sizes 30 (size 1: 5 in stock, cost 250) and 32 (size 2: 1 in stock, ₹450); Notebook (size 3: ₹40, 10 in stock, low at 8);
/// Chalk (size 4: 20 in stock, only for the school). The day book starts today with nothing in the box.
/// </summary>
public class StoreTests
{
    private const int Admin = 1, Sunil = 2, Tara = 3, Father = 10, S30 = 1, S32 = 2, Notebook = 3, Chalk = 4;
    private static DateTime Today => SchoolClock.Today;

    internal static HrmsDbContext Fill(HrmsDbContext db, bool on = true)
    {
        db.CompanySettings.Add(new CompanySettings { Id = 1, LegalName = "KT School", SchoolFeaturesEnabled = true, Country = "IN", StoreEnabled = on });
        User U(int id, string name, string role) => new() { Id = id, Username = name, Email = $"{name}@s.test", Role = role, IsActive = true };
        db.Users.AddRange(U(Admin, "admin", "Admin"), U(Sunil, "sunil", "Employee"), U(Tara, "tara", "Employee"), U(Father, "father", "Parent"));
        db.StoreStaff.Add(new StoreStaff { UserId = Sunil });
        db.Employees.AddRange(new Employee { Id = 1, Name = "Sunil", Email = "sunil@s.test", EmployeeCode = "E1", IsActive = true }, new Employee { Id = 2, Name = "Tara", Email = "tara@s.test", EmployeeCode = "E2", IsActive = true });
        db.SchoolClasses.AddRange(new SchoolClass { Id = 1, Name = "1st-A", SortOrder = 1 }, new SchoolClass { Id = 2, Name = "2nd-A", SortOrder = 2 });
        db.Students.AddRange(new Student { Id = 1, FullName = "Asiya", ClassId = 1, AdmissionNo = "0101" }, new Student { Id = 2, FullName = "Bala", ClassId = 1, AdmissionNo = "0102" });
        db.Parents.Add(new Parent { Id = 1, FullName = "Imran", UserId = Father });
        db.StudentParents.Add(new StudentParent { StudentId = 1, ParentId = 1 });
        db.StoreItems.AddRange(
            new StoreItem { Id = 1, Name = "School shirt", Category = "Uniform", Price = 400, Sizes = { new() { Id = S30, Size = "30", Stock = 5, Cost = 250 }, new() { Id = S32, Size = "32", Stock = 1, Price = 450, SortOrder = 1 } } },
            new StoreItem { Id = 2, Name = "Notebook", Category = "Stationery", Price = 40, LowStock = 8, Sizes = { new() { Id = Notebook, Stock = 10, Cost = 30 } } },
            new StoreItem { Id = 3, Name = "Chalk", Price = 0, ForSale = false, Sizes = { new() { Id = Chalk, Stock = 20, Cost = 2 } } });
        db.DayBookStarts.Add(new DayBookStart { StartDate = Today, SetByName = "Office" });
        return db;
    }

    private static HrmsDbContext Setup(bool on = true)
    {
        SchoolClock.UseCountry("IN");
        var db = Fill(new HrmsDbContext(new DbContextOptionsBuilder<HrmsDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options), on);
        db.SaveChanges();
        db.ChangeTracker.Clear();
        return db;
    }

    internal static StoreController Api(HrmsDbContext db, int userId = Sunil, Alerts? alerts = null, string? role = null) => new(db, new Settings(db), new NoAudit(), new NoPush(), alerts ?? new Alerts(), new Files())
    {
        ControllerContext = new()
        {
            HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, $"{userId}"), new Claim(ClaimTypes.Role, role ?? (userId == Admin ? "Admin" : userId == Father ? "Parent" : "Employee")) }, "test")) }
        }
    };
    private static JsonElement Json(IActionResult r)
    {
        r.Should().BeOfType<OkObjectResult>(Message(r));
        return JsonSerializer.SerializeToElement(((ObjectResult)r).Value, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
    }
    private static string? Message(IActionResult r) => (r as ObjectResult)?.Value?.GetType().GetProperty("message")?.GetValue((r as ObjectResult)!.Value) as string;
    private static string? S(JsonElement e, string name) => e.GetProperty(name).GetString();
    private static int I(JsonElement e, string name) => e.GetProperty(name).GetInt32();
    private static decimal D(JsonElement e, string name) => e.GetProperty(name).GetDecimal();
    private static StoreLineRequest L(int size, int qty, int waiting = 0, decimal? price = null) => new() { SizeId = size, Qty = qty, Waiting = waiting, Price = price };
    private static StoreSaleRequest Buy(decimal paid, params StoreLineRequest[] lines) => new() { PersonId = 1, Lines = lines.ToList(), Money = new() { new() { Method = "Cash", Amount = paid } } };
    private static async Task<int> Sold(HrmsDbContext db, StoreSaleRequest req) => I(Json(await Api(db).Sell(req)), "id");
    private static async Task<int> Stock(HrmsDbContext db, int size) => await db.StoreSizes.AsNoTracking().Where(s => s.Id == size).Select(s => s.Stock).SingleAsync();
    private static async Task<int> LineId(HrmsDbContext db, int sale, int size) => await db.StoreSaleLines.Where(l => l.SaleId == sale && l.SizeId == size && l.Qty > 0).Select(l => l.Id).FirstAsync();
    private static async Task<decimal> Box(HrmsDbContext db) => await db.DayBookLines.AsNoTracking().Where(l => l.Method == "Cash").SumAsync(l => l.Amount);
    /// <summary>The stock of every size is what its changes add up to, starting from the test's own numbers.</summary>
    private static async Task StockIsExplained(HrmsDbContext db)
    {
        var start = new Dictionary<int, int> { [S30] = 5, [S32] = 1, [Notebook] = 10, [Chalk] = 20 };
        foreach (var s in await db.StoreSizes.AsNoTracking().ToListAsync())
            s.Stock.Should().Be(start.GetValueOrDefault(s.Id) + await db.StoreMoves.Where(m => m.SizeId == s.Id).SumAsync(m => m.Qty));
    }

    // ── Who ──

    [Fact]
    public async Task Only_admins_and_store_staff_run_it_and_only_when_switched_on()
    {
        var db = Setup();
        foreach (var ok in new[] { Admin, Sunil }) (await Api(db, ok).Overview()).Should().BeOfType<OkObjectResult>();
        foreach (var other in new[] { Tara, Father })
        {
            (await Api(db, other).Overview()).Should().BeOfType<ForbidResult>();
            (await Api(db, other).Items()).Should().BeOfType<ForbidResult>();
            (await Api(db, other).Sell(Buy(400, L(S30, 1)))).Should().BeOfType<ForbidResult>();
            (await Api(db, other).Report("stock")).Should().BeOfType<ForbidResult>();
        }
        (await Api(db).Report("profit")).Should().BeOfType<ForbidResult>();
        var off = Setup(on: false);
        Message(await Api(off, Admin).Overview()).Should().Contain("switched off");
        Message(await Api(off, Father).ChildSales(1)).Should().Contain("switched off");
        (await Api(off, Admin).SaveSwitch(new() { Enabled = true })).Should().BeOfType<OkObjectResult>();
        (await Api(off, Admin).Overview()).Should().BeOfType<OkObjectResult>();
    }

    [Theory]
    [InlineData("SaveItem"), InlineData("DeleteItem"), InlineData("SaveSet"), InlineData("DeleteSet"), InlineData("Import"), InlineData("ImportPreview"), InlineData("CancelSale"), InlineData("CancelPurchase"),
     InlineData("SaveSettings"), InlineData("SaveSwitch")]
    public void Prices_items_and_cancelling_are_for_admins(string action) =>
        typeof(StoreController).GetMethod(action)!.GetCustomAttributes(typeof(Microsoft.AspNetCore.Authorization.AuthorizeAttribute), false)
            .Cast<Microsoft.AspNetCore.Authorization.AuthorizeAttribute>().Should().Contain(a => a.Roles == "Admin");

    // ── Selling ──

    [Fact]
    public async Task Paid_now_takes_the_stock_and_goes_into_the_day_book()
    {
        var db = Setup();
        var sale = Json(await Api(db).Sell(new() { PersonId = 1, Lines = new() { L(S30, 2), L(Notebook, 1) }, Total = 840, Money = new() { new() { Method = "Cash", Amount = 500 }, new() { Method = "UPI", Amount = 340, Reference = "771" } } }));
        S(sale, "saleNo").Should().Be($"STR-{Today:yyyyMM}-0001");
        D(sale, "total").Should().Be(840);
        S(sale, "className").Should().Be("1st-A");
        (await Stock(db, S30)).Should().Be(3);
        (await db.DayBookLines.Select(l => new { l.Kind, l.Method, l.Amount, l.Title }).ToListAsync()).Should().BeEquivalentTo(new[]
        {
            new { Kind = "Store", Method = "Cash", Amount = 500m, Title = "School store: Asiya (1st-A)" }, new { Kind = "Store", Method = "UPI", Amount = 340m, Title = "School store: Asiya (1st-A)" }
        });
        (await db.FeeInvoices.AnyAsync()).Should().BeFalse();
        await StockIsExplained(db);
    }

    [Fact]
    public async Task What_does_not_add_up_is_refused_and_nothing_changes()
    {
        var db = Setup();
        Message(await Api(db).Sell(Buy(300, L(S30, 1)))).Should().Contain("isn't the same as the total");
        Message(await Api(db).Sell(new() { PersonId = 1, Lines = new() { L(S30, 1) }, Total = 380, Money = new() { new() { Method = "Cash", Amount = 380 } } })).Should().Contain("price changed");
        Message(await Api(db).Sell(Buy(900, L(S32, 2)))).Should().Be("Only 1 of School shirt (32) are left. Mark the rest as \"to be given\".");
        Message(await Api(db).Sell(Buy(900, L(S32, 1), L(S32, 1)))).Should().Contain("out of stock");
        Message(await Api(db).Sell(Buy(0, L(Chalk, 1)))).Should().Contain("isn't sold");
        Message(await Api(db).Sell(new() { PersonId = 99, Lines = new() { L(S30, 1) } })).Should().Be("Choose who it is for.");
        Message(await Api(db).Sell(Buy(300, L(S30, 1, price: 300)))).Should().Contain("Only the office");
        Message(await Api(db, Admin).Sell(Buy(500, L(S30, 1, price: 500)))).Should().Contain("only be lowered");
        (await db.StoreSales.AnyAsync()).Should().BeFalse();
        (await db.StoreMoves.AnyAsync()).Should().BeFalse();
        (await Stock(db, S30)).Should().Be(5);
    }

    [Fact]
    public async Task The_office_can_give_it_for_less()
    {
        var db = Setup();
        var line = Json(await Api(db, Admin).Sell(Buy(300, L(S30, 1, price: 300)))).GetProperty("lines")[0];
        (D(line, "price"), D(line, "fullPrice")).Should().Be((300, 400));
    }

    [Fact]
    public async Task Save_pressed_twice_is_one_sale()
    {
        var db = Setup();
        var req = Buy(400, L(S30, 1));
        req.Key = "abc";
        var first = await Sold(db, req);
        (await Sold(db, req)).Should().Be(first);
        (await db.StoreSales.CountAsync()).Should().Be(1);
        (await Stock(db, S30)).Should().Be(4);
        (await Box(db)).Should().Be(400);
    }

    [Fact]
    public async Task Out_of_stock_is_paid_and_given_later()
    {
        var db = Setup();
        await Sold(db, Buy(1350, L(S32, 3, waiting: 2)));
        (await Stock(db, S32)).Should().Be(0);
        var w = Json(await Api(db).Waiting())[0];
        (I(w, "qty"), I(w, "stock"), S(w, "person")).Should().Be((2, 0, "Asiya"));
        Message(await Api(db).Give(I(w, "id"), new() { Qty = 1 })).Should().Contain("still out of stock");
        (await Api(db).AddPurchase(new() { Supplier = "Ravi Garments", Lines = new() { new() { SizeId = S32, Qty = 1, Cost = 300 } } })).Should().BeOfType<OkObjectResult>();
        Message(await Api(db).Give(I(w, "id"), new() { Qty = 2 })).Should().Contain("Only 1");
        (await Api(db).Give(I(w, "id"), new() { Qty = 1 })).Should().BeOfType<OkObjectResult>();
        I(Json(await Api(db).Waiting())[0], "qty").Should().Be(1);
        (await Stock(db, S32)).Should().Be(0);
        await StockIsExplained(db);
    }

    [Fact]
    public async Task Staff_buy_too_but_only_paid_now()
    {
        var db = Setup();
        Message(await Api(db).Sell(new() { Kind = "staff", PersonId = 2, ToFees = true, Lines = new() { L(Notebook, 1) } })).Should().Contain("Staff pay at the store");
        var req = Buy(40, L(Notebook, 1));
        (req.Kind, req.PersonId) = ("staff", 2);
        var sale = Json(await Api(db).Sell(req));
        (S(sale, "kind"), S(sale, "person")).Should().Be(("staff", "Tara"));
    }

    // ── On the fees ──

    [Fact]
    public async Task Added_to_the_fees_is_an_ordinary_invoice()
    {
        var db = Setup();
        var alerts = new Alerts();
        var sale = Json(await Api(db, alerts: alerts).Sell(new() { PersonId = 1, ToFees = true, Lines = new() { L(S30, 2), L(Notebook, 3) } }));
        var inv = await db.FeeInvoices.Include(i => i.Lines).SingleAsync();
        (inv.Category, inv.Total, inv.Status, FeeCategory.Label(inv)).Should().Be(("Store", 920, "Unpaid", "School store"));
        inv.Lines.Select(l => l.Description).Should().BeEquivalentTo("School shirt (30) × 2", "Notebook × 3");
        S(sale.GetProperty("invoice"), "invoiceNo").Should().Be(inv.InvoiceNo);
        alerts.Told.Should().Contain(Father);
        (await db.DayBookLines.AnyAsync()).Should().BeFalse();   // no money yet

        // Paid at the counter: the money comes from the fee receipt, once
        var (receipt, error) = await FeeCollectionService.CollectAsync(db, 1, new[] { inv.Id }, new[] { new CollectedMoney("Cash", 920, null) }, false, Today, "Office", null, Countries.For("IN"));
        error.Should().BeNull();
        await DayBook.SyncAsync(db, true);
        (await Box(db)).Should().Be(920);
        Message(await Api(db, Admin).CancelSale(I(sale, "id"), new() { Reason = "Wrong child" })).Should().Contain("Return or exchange");
    }

    [Fact]
    public async Task Returning_from_an_unpaid_invoice_makes_it_smaller_and_at_last_void()
    {
        var db = Setup();
        var id = await Sold(db, new() { PersonId = 1, ToFees = true, Lines = new() { L(S30, 2) } });
        var line = await LineId(db, id, S30);
        var r = Json(await Api(db).Return(id, new() { Lines = new() { new() { LineId = line, Qty = 1 } } }));
        D(r, "money").Should().Be(0);
        (await db.FeeInvoices.AsNoTracking().SingleAsync()).Total.Should().Be(400);
        (await Api(db).Return(id, new() { Lines = new() { new() { LineId = line, Qty = 1 } } })).Should().BeOfType<OkObjectResult>();
        (await db.FeeInvoices.AsNoTracking().SingleAsync()).Status.Should().Be("Void");
        Message(await Api(db).Return(id, new() { Lines = new() { new() { LineId = line, Qty = 1 } } })).Should().Contain("has only 0");
        (await Stock(db, S30)).Should().Be(5);
        (await db.StorePayments.AnyAsync()).Should().BeFalse();
    }

    [Fact]
    public async Task Returning_from_a_paid_invoice_gives_the_money_back()
    {
        var db = Setup();
        var id = await Sold(db, new() { PersonId = 1, ToFees = true, Lines = new() { L(S30, 2) } });
        var inv = await db.FeeInvoices.SingleAsync();
        await FeeCollectionService.CollectAsync(db, 1, new[] { inv.Id }, new[] { new CollectedMoney("Cash", 600, null) }, false, Today, "Office", null, Countries.For("IN"));
        var line = await LineId(db, id, S30);
        Message(await Api(db).Return(id, new() { Lines = new() { new() { LineId = line, Qty = 1 } } })).Should().Contain("given back");
        var r = Json(await Api(db).Return(id, new() { Lines = new() { new() { LineId = line, Qty = 1 } }, Method = "Cash", Difference = -400 }));
        D(r, "money").Should().Be(-200);   // 600 paid, 400 kept
        db.ChangeTracker.Clear();
        inv = await db.FeeInvoices.SingleAsync();
        (inv.Total, inv.AmountPaid, inv.Status).Should().Be((600, 600, "Paid"));
        (await Box(db)).Should().Be(400);   // what the family really paid: one shirt
        D(r.GetProperty("sale"), "total").Should().Be(400);
    }

    [Fact]
    public async Task A_bigger_size_on_the_fees_makes_the_invoice_bigger()
    {
        var db = Setup();
        var id = await Sold(db, new() { PersonId = 1, ToFees = true, Lines = new() { L(S30, 1) } });
        var r = Json(await Api(db).Return(id, new() { Lines = new() { new() { LineId = await LineId(db, id, S30), Qty = 1 } }, NewLines = new() { L(S32, 1) }, Difference = 50 }));
        D(r, "money").Should().Be(0);
        (await db.FeeInvoices.AsNoTracking().SingleAsync()).Balance.Should().Be(450);
        (await Stock(db, S30), await Stock(db, S32)).Should().Be((5, 0));
    }

    // ── Returns, paid at the store ──

    [Fact]
    public async Task Another_size_costs_the_difference_or_gives_it_back()
    {
        var db = Setup();
        var id = await Sold(db, Buy(400, L(S30, 1)));
        var change = new StoreReturnRequest { Lines = new() { new() { LineId = await LineId(db, id, S30), Qty = 1 } }, NewLines = new() { L(S32, 1) } };
        Message(await Api(db).Return(id, change)).Should().Contain("difference of ₹50.00 was paid");
        change.Method = "Cash";
        D(Json(await Api(db).Return(id, change)), "money").Should().Be(50);
        (await Box(db)).Should().Be(450);
        var back = Json(await Api(db).Return(id, new() { Lines = new() { new() { LineId = await LineId(db, id, S32), Qty = 1, Damaged = true } }, Method = "Cash" }));
        D(back, "money").Should().Be(-450);
        (await Box(db)).Should().Be(0);
        (await Stock(db, S30), await Stock(db, S32)).Should().Be((5, 0));   // the damaged one can't be sold again
        await StockIsExplained(db);
        Message(await Api(db).Return(id, new() { Lines = new() { new() { LineId = await LineId(db, id, S30), Qty = 1 } }, Method = "Cash" })).Should().Contain("has only 0");
    }

    [Fact]
    public async Task What_was_not_given_yet_can_be_dropped()
    {
        var db = Setup();
        var id = await Sold(db, Buy(900, L(S32, 2, waiting: 1)));
        var line = await LineId(db, id, S32);
        Message(await Api(db).Return(id, new() { Lines = new() { new() { LineId = line, Qty = 2 } }, Method = "Cash" })).Should().Contain("has only 1");
        D(Json(await Api(db).Return(id, new() { Lines = new() { new() { LineId = line, NotGiven = 1 } }, Method = "Cash" })), "money").Should().Be(-450);
        Json(await Api(db).Waiting()).GetArrayLength().Should().Be(0);
        (await Stock(db, S32)).Should().Be(0);
    }

    [Fact]
    public async Task A_cancelled_sale_leaves_no_trace_in_stock_and_money()
    {
        var db = Setup();
        var id = await Sold(db, Buy(1350, L(S32, 3, waiting: 2)));
        Message(await Api(db, Admin).CancelSale(id, new())).Should().Contain("Say why");
        (await Api(db, Admin).CancelSale(id, new() { Reason = "Wrong child" })).Should().BeOfType<OkObjectResult>();
        (await Stock(db, S32)).Should().Be(1);
        (await db.DayBookLines.AnyAsync()).Should().BeFalse();
        Json(await Api(db).Waiting()).GetArrayLength().Should().Be(0);
        Message(await Api(db, Admin).CancelSale(id, new() { Reason = "Again" })).Should().Contain("already");
        Message(await Api(db).Return(id, new() { Lines = new() { new() { LineId = await LineId(db, id, S32), Qty = 1 } } })).Should().Contain("cancelled");
        await StockIsExplained(db);

        var fees = await Sold(db, new() { PersonId = 1, ToFees = true, Lines = new() { L(S30, 1) } });
        (await Api(db, Admin).CancelSale(fees, new() { Reason = "Wrong child" })).Should().BeOfType<OkObjectResult>();
        (await db.FeeInvoices.AsNoTracking().SingleAsync()).Status.Should().Be("Void");
    }

    [Fact]
    public async Task Money_of_a_closed_day_is_corrected_on_the_next()
    {
        var db = Setup();
        var id = await Sold(db, Buy(400, L(S30, 1)));
        db.DayBookCloses.Add(new DayBookClose { Date = Today, ExpectedCash = 400, CountedCash = 400, ClosedByName = "Office" });
        await db.SaveChangesAsync();
        (await Api(db, Admin).CancelSale(id, new() { Reason = "Mistake" })).Should().BeOfType<OkObjectResult>();
        var lines = await db.DayBookLines.AsNoTracking().OrderBy(l => l.Id).ToListAsync();
        lines.Select(l => (l.Date, l.Amount)).Should().Equal((Today, 400m), (Today.AddDays(1), -400m));
    }

    // ── Stock ──

    [Fact]
    public async Task Stock_in_changes_the_cost_and_can_be_an_expense()
    {
        var db = Setup();
        var req = new StorePurchaseRequest { Supplier = "Ravi Garments", BillNo = "77", Lines = new() { new() { SizeId = S30, Qty = 5, Cost = 350 } }, Expense = true, Method = "Cash" };
        var bill = Json(await Api(db).AddPurchase(req));
        (await db.StoreSizes.AsNoTracking().SingleAsync(s => s.Id == S30)).Cost.Should().Be(300);   // 5 at 250 and 5 at 350
        (await Stock(db, S30)).Should().Be(10);
        var m = await db.MoneyEntries.AsNoTracking().Include(x => x.Type).SingleAsync();
        (m.Amount, m.Party, m.Type!.Name, m.VoucherNo).Should().Be((1750, "Ravi Garments", "School store stock", S(bill, "voucherNo")!));
        (await Box(db)).Should().Be(-1750);
        Message(await Api(db).AddPurchase(req)).Should().Contain("entered already");
        (await db.StorePurchases.CountAsync()).Should().Be(1);

        (await Api(db, Admin).CancelPurchase(I(bill, "id"), new() { Reason = "Wrong supplier" })).Should().BeOfType<OkObjectResult>();
        (await db.StoreSizes.AsNoTracking().SingleAsync(s => s.Id == S30)).Cost.Should().Be(250);
        (await Stock(db, S30)).Should().Be(5);
        (await Box(db)).Should().Be(0);
        await StockIsExplained(db);
    }

    [Fact]
    public async Task A_bill_whose_things_were_sold_cannot_be_cancelled()
    {
        var db = Setup();
        var bill = Json(await Api(db).AddPurchase(new() { Supplier = "Ravi", Lines = new() { new() { SizeId = S32, Qty = 2, Cost = 300 } } }));
        (await db.MoneyEntries.AnyAsync()).Should().BeFalse();
        await Sold(db, Buy(900, L(S32, 2)));
        Message(await Api(db, Admin).CancelPurchase(I(bill, "id"), new() { Reason = "x" })).Should().Contain("Only 1 of the 2");
    }

    [Fact]
    public async Task Expenses_of_stock_respect_a_closed_day()
    {
        var db = Setup();
        db.DayBookCloses.Add(new DayBookClose { Date = Today, ClosedByName = "Office" });
        await db.SaveChangesAsync();
        Message(await Api(db).AddPurchase(new() { Supplier = "Ravi", Lines = new() { new() { SizeId = S30, Qty = 1, Cost = 300 } }, Expense = true, Method = "Cash" })).Should().Contain("closed up to");
        (await Stock(db, S30)).Should().Be(5);
    }

    [Fact]
    public async Task The_school_uses_things_and_some_get_damaged()
    {
        var db = Setup();
        Message(await Api(db).TakeOut(new() { Lines = new() { new() { SizeId = Chalk, Qty = 5 } } })).Should().Contain("who got it");
        (await Api(db).TakeOut(new() { Party = "Tara, 1st-A", Lines = new() { new() { SizeId = Chalk, Qty = 5 } } })).Should().BeOfType<NoContentResult>();
        Message(await Api(db).TakeOut(new() { Kind = "Damaged", Lines = new() { new() { SizeId = S30, Qty = 1 } } })).Should().Contain("reason");
        (await Api(db).TakeOut(new() { Kind = "Damaged", Note = "Torn", Lines = new() { new() { SizeId = S30, Qty = 1 } } })).Should().BeOfType<NoContentResult>();
        Message(await Api(db).TakeOut(new() { Kind = "Missing", Note = "?", Lines = new() { new() { SizeId = S30, Qty = 9 } } })).Should().Contain("Only 4");
        Json(await Api(db).OutList()).GetArrayLength().Should().Be(2);
        (await db.DayBookLines.AnyAsync()).Should().BeFalse();
        await StockIsExplained(db);
    }

    [Fact]
    public async Task A_count_corrects_the_stock()
    {
        var db = Setup();
        var r = Json(await Api(db).Count(new() { Lines = new() { new() { SizeId = S30, Counted = 4, Expected = 5 }, new() { SizeId = Notebook, Counted = 10, Expected = 10 } } }));
        (I(r, "counted"), I(r, "differences")).Should().Be((2, 1));
        (await Stock(db, S30)).Should().Be(4);
        Message(await Api(db).Count(new() { Lines = new() { new() { SizeId = S30, Counted = 5, Expected = 5 } } })).Should().Contain("changed while you were counting");
        await StockIsExplained(db);
    }

    [Fact]
    public async Task The_office_hears_once_when_something_runs_low()
    {
        var db = Setup();
        var alerts = new Alerts();
        async Task Buys(int n) => (await Api(db, alerts: alerts).Sell(Buy(n * 40, L(Notebook, n)))).Should().BeOfType<OkObjectResult>();
        await Buys(1);   // 9 left
        alerts.Told.Should().BeEmpty();
        await Buys(1);   // 8: the low number
        alerts.Told.Should().Equal(Admin);
        await Buys(1);
        alerts.Told.Should().HaveCount(1);
        I(Json(await Api(db).Overview()), "low").Should().Be(1);
    }

    // ── Items and sets ──

    [Fact]
    public async Task Items_get_sizes_with_their_own_price_and_first_stock()
    {
        var db = Setup();
        var item = Json(await Api(db, Admin).SaveItem(new() { Name = "Tie", Category = "Uniform", Price = 100, Sizes = new() { new() { Size = "Small", Stock = 4, Cost = 60 }, new() { Size = "Big", Price = 120 } } }));
        var small = item.GetProperty("sizes")[0];
        (I(small, "stock"), D(small, "price"), D(item.GetProperty("sizes")[1], "price")).Should().Be((4, 100, 120));
        Message(await Api(db, Admin).SaveItem(new() { Name = "tie", Price = 1 })).Should().Contain("already");
        Message(await Api(db, Admin).SaveItem(new() { Name = "Belt", Price = 1, Sizes = new() { new() { Size = "S" }, new() { Size = "s" } } })).Should().Contain("twice");
        Message(await Api(db, Admin).SaveItem(new() { Name = "Belt", Price = 0 })).Should().Contain("own use");

        // The unused size goes, the stock of the other one is not touched by an edit
        var edited = Json(await Api(db, Admin).SaveItem(new() { Id = I(item, "id"), Name = "Tie", Category = "Uniform", Price = 110, Sizes = new() { new() { Id = I(small, "id"), Size = "Small", Stock = 99, Cost = 60 } } }));
        edited.GetProperty("sizes").GetArrayLength().Should().Be(1);
        (I(edited.GetProperty("sizes")[0], "stock"), D(edited.GetProperty("sizes")[0], "price")).Should().Be((4, 110));
        (await Api(db, Admin).DeleteItem(I(item, "id"))).Should().BeOfType<NoContentResult>();

        await Sold(db, Buy(450, L(S32, 1)));
        Message(await Api(db, Admin).SaveItem(new() { Id = 1, Name = "School shirt", Category = "Uniform", Price = 400, Sizes = new() { new() { Id = S30, Size = "30" } } })).Should().Contain("Switch it off");
        Message(await Api(db, Admin).DeleteItem(1)).Should().Contain("Switch it off");
    }

    [Fact]
    public async Task A_class_set_is_offered_to_its_children()
    {
        var db = Setup();
        Message(await Api(db, Admin).SaveSet(new() { Name = "Set", Lines = new() { new() { ItemId = 3 } } })).Should().Contain("isn't sold");
        var id = I(Json(await Api(db, Admin).SaveSet(new() { Name = "Class 1 set", ClassIds = new() { 1 }, Lines = new() { new() { ItemId = 1 }, new() { ItemId = 2, SizeId = Notebook, Qty = 6 } } })), "id");
        Json(await Api(db).Buyer("child", 1)).GetProperty("setIds")[0].GetInt32().Should().Be(id);
        Json(await Api(db).Buyer(code: "0102")).GetProperty("name").GetString().Should().Be("Bala");
        (await Api(db, Admin).SaveSet(new() { Id = id, Name = "Class 1 set", ClassIds = new() { 2 }, Lines = new() { new() { ItemId = 2, Qty = 5 } } })).Should().BeOfType<OkObjectResult>();
        var set = Json(await Api(db).Sets())[0];
        (set.GetProperty("lines").GetArrayLength(), set.GetProperty("classIds")[0].GetInt32()).Should().Be((1, 2));
        Message(await Api(db, Admin).DeleteItem(2)).Should().Contain("in the set");
        (await Api(db, Admin).DeleteSet(id)).Should().BeOfType<NoContentResult>();
    }

    [Fact]
    public async Task A_list_is_imported_with_its_sizes()
    {
        var db = Setup();
        const string csv = "Our store,,,,\nItem name,Type,Size,Rate,Qty\nSchool shirt,Uniform,34,460,7\nSchool shirt,Uniform,32,450,1\nSocks,uniform,S,60,10\nSocks,uniform,M,60,5\nSocks,uniform,L,70,\nDuster,,,,4\n,,,55,\n";
        IFormFile File() { var b = Encoding.UTF8.GetBytes(csv); return new FormFile(new MemoryStream(b), 0, b.Length, "file", "list.csv"); }
        var p = Json(await Api(db, Admin).ImportPreview(File()));
        (I(p, "total"), I(p, "good"), I(p, "items")).Should().Be((7, 5, 3));
        p.GetProperty("problems").EnumerateArray().Select(x => S(x, "problem")).Should().Equal("It is in the store already", "No name");
        var done = Json(await Api(db, Admin).Import(File()));
        (I(done, "items"), I(done, "sizes"), I(done, "leftOut")).Should().Be((2, 5, 2));
        var socks = await db.StoreItems.Include(i => i.Sizes).SingleAsync(i => i.Name == "Socks");
        (socks.Price, socks.Category).Should().Be((60, "Uniform"));
        socks.Sizes.OrderBy(s => s.SortOrder).Select(s => (s.Size, s.Price, s.Stock)).Should().Equal(("S", null, 10), ("M", null, 5), ("L", 70m, 0));
        (await db.StoreItems.SingleAsync(i => i.Name == "Duster")).ForSale.Should().BeFalse();
        (await db.StoreItems.Include(i => i.Sizes).SingleAsync(i => i.Id == 1)).Sizes.Should().HaveCount(3);
    }

    // ── Branches ──

    [Fact]
    public async Task Every_branch_has_its_own_store()
    {
        var db = Setup();
        db.Branches.AddRange(new Branch { Id = 1, Name = "Kukatpally", Code = "KKP" }, new Branch { Id = 2, Name = "Miyapur", Code = "MYP" });
        foreach (var c in db.SchoolClasses) c.BranchId = 1;
        foreach (var s in db.Students) s.BranchId = 1;
        foreach (var s in db.StoreItems.Include(i => i.Sizes)) { s.BranchId = 1; foreach (var z in s.Sizes) z.BranchId = 1; }
        db.StoreItems.Add(new StoreItem { Id = 9, BranchId = 2, Name = "School shirt", Price = 400, Sizes = { new() { Id = 90, BranchId = 2, Stock = 5 } } });
        await db.SaveChangesAsync();
        Message(await Api(db, Admin).Sell(Buy(400, L(90, 1)))).Should().Contain("another branch");
        S(Json(await Api(db, Admin).Sell(Buy(400, L(S30, 1)))), "saleNo").Should().Be($"KKP-STR-{Today:yyyyMM}-0001");
        Message(await Api(db, Admin).SaveItem(new() { Name = "Belt", Price = 90 })).Should().Be("Choose the branch.");
        Message(await Api(db, Admin).AddPurchase(new() { Supplier = "R", Lines = new() { new() { SizeId = 90, Qty = 1 }, new() { SizeId = S30, Qty = 1 } } })).Should().Contain("different branches");
        db.BranchFilter = 2;
        Json(await Api(db, Admin).Items()).GetArrayLength().Should().Be(1);
        Json(await Api(db, Admin).SaleList()).GetProperty("rows").GetArrayLength().Should().Be(0);
    }

    // ── Parents and papers ──

    [Fact]
    public async Task Parents_see_only_their_own_child()
    {
        var db = Setup();
        var id = await Sold(db, Buy(1350, L(S32, 3, waiting: 2)));
        var other = Buy(400, L(S30, 1));
        other.PersonId = 2;
        var hidden = await Sold(db, other);
        var mine = Json(await Api(db, Father).ChildSales(1));
        I(mine[0].GetProperty("lines")[0], "waiting").Should().Be(2);
        (await Api(db, Father).ChildSales(2)).Should().BeOfType<ForbidResult>();
        (await Api(db, Tara).ChildSales(1)).Should().BeOfType<ForbidResult>();
        (await Api(db, Father).Receipt(id)).Should().BeOfType<FileContentResult>();
        (await Api(db, Father).Receipt(hidden)).Should().BeOfType<ForbidResult>();
        (await Api(db, Tara).Receipt(id)).Should().BeOfType<ForbidResult>();
        (await Api(db).Receipt(id, "thermal")).Should().BeOfType<FileContentResult>();
    }

    [Theory]
    [InlineData("stock"), InlineData("low"), InlineData("waiting"), InlineData("days"), InlineData("items"), InlineData("classes"), InlineData("purchases"), InlineData("profit"), InlineData("used"), InlineData("losses")]
    public async Task Every_report_opens_empty_and_full(string kind)
    {
        var db = Setup();
        Json(await Api(db, Admin).Report(kind)).GetProperty("columns").GetArrayLength().Should().BeGreaterThan(2);
        var id = await Sold(db, Buy(1390, L(S32, 3, waiting: 2), L(Notebook, 1)));
        await Api(db).Return(id, new() { Lines = new() { new() { LineId = await LineId(db, id, S32), NotGiven = 1 } }, Method = "Cash" });
        await Sold(db, new() { PersonId = 2, ToFees = true, Lines = new() { L(S30, 1), L(Notebook, 2) } });
        await Api(db).AddPurchase(new() { Supplier = "Ravi", Lines = new() { new() { SizeId = S30, Qty = 2, Cost = 250 } } });
        await Api(db).TakeOut(new() { Party = "Office", Lines = new() { new() { SizeId = Chalk, Qty = 5 } } });
        await Api(db).TakeOut(new() { Kind = "Missing", Note = "?", Lines = new() { new() { SizeId = Chalk, Qty = 1 } } });
        var rows = Json(await Api(db, Admin).Report(kind)).GetProperty("rows");
        rows.GetArrayLength().Should().BeGreaterThan(0);
        var last = rows[rows.GetArrayLength() - 1].EnumerateArray().Select(c => c.ToString()).ToList();
        if (kind == "days") last.Should().Equal("Total", "2", "1870", "450", "940", "480");
        if (kind == "items") last.Should().Equal("Total", "7", "1", "1420");
        if (kind == "classes") last.Should().Equal("Total", "2", "1420");
        if (kind == "profit") last.Should().Equal("Total (only items with a known cost)", "", "520", "340", "180");
        if (kind == "used") last[5].Should().Be("10");
        foreach (var format in new[] { "pdf", "xlsx" }) (await Api(db, Admin).Report(kind, format: format)).Should().BeOfType<FileContentResult>();
    }

    private sealed class Settings(HrmsDbContext db) : ICompanySettingsService { public Task<CompanySettings> GetAsync() => db.CompanySettings.FirstAsync(); }
    private sealed class NoPush : IPushService
    {
        public bool Enabled => false;
        public Task SendToUsersAsync(HrmsDbContext db, IReadOnlyCollection<int> userIds, string title, string body, string type, string? link = null) => Task.CompletedTask;
    }
    internal sealed class Alerts : IChatNotifier
    {
        public List<int> Told { get; } = new();
        public Task SendAsync(IEnumerable<int> userIds, string eventName, object payload) { Told.AddRange(userIds); return Task.CompletedTask; }
    }
    private sealed class NoAudit : IAuditService
    {
        public Task LogAsync(string action, string entityType, string? entityId, string description, string username,
            int? userId = null, string? oldValues = null, string? newValues = null, string? ipAddress = null) => Task.CompletedTask;
    }
    private sealed class Files : IMediaStore
    {
        public async Task<(string relativePath, long size)> SaveAsync(string folder, string extension, Stream content, long maxBytes, CancellationToken ct = default) { await Task.CompletedTask; return ($"{folder}/x{extension}", content.Length); }
        public string? FullPath(string relativePath) => "C:/media/" + relativePath;
        public void Delete(string relativePath) { }
        public void DeleteFolder(string relativeFolder) { }
        public string CompanyFolder => "test";
        public string Sign(string kind, int id, TimeSpan lifetime) => "";
        public bool Verify(string kind, int id, long exp, string? sig) => false;
    }
}
