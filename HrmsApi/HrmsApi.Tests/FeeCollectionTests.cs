using FluentAssertions;
using HrmsApi.Data;
using HrmsApi.Models;
using HrmsApi.Services;
using Microsoft.EntityFrameworkCore;

namespace HrmsApi.Tests;

/// <summary>
/// Fee Collection (India): one receipt for several months, split across cash and UPI, partial
/// payments, advance credit kept and used, cancelling.
///   Rohan: invoices Sep, Oct, Nov 2026 — ₹2,000 each (Nov also has a ₹700 trip later in some tests).
/// </summary>
public class FeeCollectionTests
{
    private const int Rohan = 1, Other = 2;
    private static readonly DateTime Today = new(2026, 11, 12);
    private static readonly CountryProfile India = Countries.India;

    private static HrmsDbContext Setup()
    {
        var db = new HrmsDbContext(new DbContextOptionsBuilder<HrmsDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        db.Students.AddRange(new Student { Id = Rohan, FullName = "Rohan Mishra" }, new Student { Id = Other, FullName = "Ira Mishra" });
        foreach (var (id, month) in new[] { (1, 9), (2, 10), (3, 11) })
        {
            var inv = new FeeInvoice { Id = id, InvoiceNo = $"INV-2026{month:00}-0001", StudentId = Rohan, Year = 2026, Month = month,
                IssueDate = Today, DueDate = new DateTime(2026, month, 10), CreatedByName = "Office" };
            inv.Lines.Add(new FeeInvoiceLine { Description = "Tuition fee", Amount = 2000 });
            inv.Recalculate();
            db.FeeInvoices.Add(inv);
        }
        var others = new FeeInvoice { Id = 9, InvoiceNo = "INV-202611-0009", StudentId = Other, Year = 2026, Month = 11,
            IssueDate = Today, DueDate = Today, CreatedByName = "Office" };
        others.Lines.Add(new FeeInvoiceLine { Description = "Tuition fee", Amount = 1500 });
        others.Recalculate();
        db.FeeInvoices.Add(others);
        db.SaveChanges();
        return db;
    }

    private static Task<(FeeReceipt? receipt, string? error)> Collect(HrmsDbContext db, int[] invoices, params CollectedMoney[] money) =>
        FeeCollectionService.CollectAsync(db, Rohan, invoices, money, useAdvance: true, Today, "Office", null, India);

    private static FeeInvoice Inv(HrmsDbContext db, int id) =>
        db.FeeInvoices.Include(i => i.Payments).Include(i => i.Lines).Single(i => i.Id == id);

    [Fact]
    public async Task Several_months_split_cash_and_upi_one_receipt()
    {
        var db = Setup();
        var (r, error) = await Collect(db, new[] { 1, 2, 3 }, new CollectedMoney("Cash", 3000, null), new CollectedMoney("UPI", 3000, "4471"));
        error.Should().BeNull();
        r!.ReceiptNo.Should().Be("RCT-202611-0001");
        r.AmountReceived.Should().Be(6000);
        r.AdvanceAdded.Should().Be(0);
        r.Methods.Should().Be("Cash ₹3,000.00; UPI ₹3,000.00 (ref 4471)");

        Inv(db, 1).Status.Should().Be(FeeInvoice.Paid);
        Inv(db, 1).Payments.Single().Method.Should().Be("Cash");
        // October: 1,000 cash + 1,000 UPI
        Inv(db, 2).Payments.Select(p => (p.Method, p.Amount)).Should().BeEquivalentTo(new[] { ("Cash", 1000m), ("UPI", 1000m) });
        Inv(db, 3).Payments.Single().Reference.Should().Be("4471");
        db.FeePayments.Select(p => p.ReceiptNo).Should().OnlyHaveUniqueItems();
    }

    [Fact]
    public async Task Paying_less_leaves_the_latest_month_part_paid()
    {
        var db = Setup();
        await Collect(db, new[] { 3, 1, 2 }, new CollectedMoney("Cash", 5000, null));
        Inv(db, 1).Status.Should().Be(FeeInvoice.Paid);
        Inv(db, 2).Status.Should().Be(FeeInvoice.Paid);
        Inv(db, 3).Status.Should().Be(FeeInvoice.Partial);
        Inv(db, 3).Balance.Should().Be(1000);
    }

    [Fact]
    public async Task Extra_money_becomes_advance_and_is_used_next_time()
    {
        var db = Setup();
        var (first, _) = await Collect(db, new[] { 1, 2 }, new CollectedMoney("Cash", 4600, null));
        first!.AdvanceAdded.Should().Be(600);
        (await FeeCollectionService.CreditBalanceAsync(db, Rohan)).Should().Be(600);

        // November: ₹2,000 − ₹600 advance = ₹1,400 to pay
        var (second, error) = await Collect(db, new[] { 3 }, new CollectedMoney("UPI", 1400, null));
        error.Should().BeNull();
        second!.AdvanceUsed.Should().Be(600);
        second.AmountReceived.Should().Be(1400);
        Inv(db, 3).Status.Should().Be(FeeInvoice.Paid);
        Inv(db, 3).Payments.Should().Contain(p => p.Method == FeeCollectionService.AdvanceMethod && p.Amount == 600);
        (await FeeCollectionService.CreditBalanceAsync(db, Rohan)).Should().Be(0);
    }

    [Fact]
    public async Task Advance_alone_can_pay_a_month()
    {
        var db = Setup();
        await FeeCollectionService.CollectAsync(db, Rohan, Array.Empty<int>(), new[] { new CollectedMoney("Cash", 2500, null) },
            true, Today, "Office", null, India);
        (await FeeCollectionService.CreditBalanceAsync(db, Rohan)).Should().Be(2500);

        var (r, error) = await Collect(db, new[] { 1 });
        error.Should().BeNull();
        r!.AmountReceived.Should().Be(0);
        r.AdvanceUsed.Should().Be(2000);
        r.Methods.Should().Be("Advance credit");
        (await FeeCollectionService.CreditBalanceAsync(db, Rohan)).Should().Be(500);
    }

    [Fact]
    public async Task Rejects_other_students_months_bad_methods_and_nothing_received()
    {
        var db = Setup();
        (await Collect(db, new[] { 9 }, new CollectedMoney("Cash", 100, null))).error.Should().Contain("not this student's");
        (await Collect(db, new[] { 1 }, new CollectedMoney("DuitNow", 100, null))).error.Should().Contain("how each amount");
        (await Collect(db, new[] { 1 })).error.Should().Contain("Enter the amount");
        (await Collect(db, new[] { 1 }, new CollectedMoney("Cash", -5, null))).error.Should().Contain("negative");
        db.FeeReceipts.Should().BeEmpty();
        db.FeePayments.Should().BeEmpty();
    }

    [Fact]
    public async Task Cancelling_undoes_payments_and_advance()
    {
        var db = Setup();
        var (r, _) = await Collect(db, new[] { 1 }, new CollectedMoney("Cash", 2300, null));
        (await FeeCollectionService.CreditBalanceAsync(db, Rohan)).Should().Be(300);

        (await FeeCollectionService.CancelAsync(db, r!.Id, "Wrong student", "Office")).Should().BeNull();
        Inv(db, 1).Status.Should().Be(FeeInvoice.Unpaid);
        Inv(db, 1).Payments.Should().BeEmpty();
        (await FeeCollectionService.CreditBalanceAsync(db, Rohan)).Should().Be(0);
        db.FeeReceipts.Single().Status.Should().Be(FeeReceipt.Cancelled);
        (await FeeCollectionService.CancelAsync(db, r.Id, "again", "Office")).Should().Contain("already cancelled");
    }

    [Fact]
    public async Task Cannot_cancel_when_its_advance_was_already_used()
    {
        var db = Setup();
        var (first, _) = await Collect(db, new[] { 1 }, new CollectedMoney("Cash", 2500, null));   // 500 advance
        await Collect(db, new[] { 2 }, new CollectedMoney("Cash", 1500, null));                   // uses the 500
        (await FeeCollectionService.CancelAsync(db, first!.Id, "mistake", "Office")).Should().Contain("Cancel that one first");
    }

    [Theory]
    [InlineData("IN", 1234567.5, false, "₹12,34,567.50")]
    [InlineData("IN", 1234567.5, true, "Rs. 12,34,567.50")]
    [InlineData("MY", 1234567.5, true, "RM 1,234,567.50")]
    [InlineData("MY", -50, false, "- RM 50.00")]
    public void Money_is_written_the_country_way(string country, decimal value, bool pdf, string expected) =>
        Countries.For(country).Money(value, pdf).Should().Be(expected);

    [Fact]
    public void Receipt_pdfs_render_in_every_format()
    {
        var company = new CompanySettings { LegalName = "Demo Public School", Country = "IN", BrandColor = "#0E7490" };
        var receipt = new FeeReceipt { ReceiptNo = "RCT-202611-0001", PaidOn = Today, AmountReceived = 4600, AdvanceAdded = 600,
            Methods = "Cash ₹4,600.00", RecordedByName = "Office" };
        var data = new ReceiptData(receipt, "Rohan Mishra", "ADM260001", "5th-A", "Rakesh Mishra",
            new[] { new ReceiptMonth("Sep 2026", "Tuition fee", 2000, 0), new ReceiptMonth("Oct 2026", "Tuition fee", 2000, 0) }, 600);
        foreach (var f in FeeReceiptPdf.Formats)
            FeeReceiptPdf.Generate(company, data, f).Length.Should().BeGreaterThan(1000, f);
    }
}
