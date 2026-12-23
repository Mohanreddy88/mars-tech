using FluentAssertions;
using HrmsApi.Data;
using HrmsApi.Models;
using HrmsApi.Services;
using Microsoft.EntityFrameworkCore;

namespace HrmsApi.Tests;

/// <summary>Cheques for fees: received (fees stay due) → cleared (receipt) / bounced / removed.</summary>
public class FeeChequesTests
{
    private static readonly DateTime Given = new(2026, 12, 10), Today = new(2026, 12, 15);

    private static async Task<HrmsDbContext> Db()
    {
        var db = new HrmsDbContext(new DbContextOptionsBuilder<HrmsDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        db.CompanySettings.Add(new CompanySettings { Id = CompanySettings.SingletonId, Country = "IN" });
        db.Students.AddRange(new Student { Id = 1, FullName = "Aarav Rao", IsActive = true }, new Student { Id = 2, FullName = "Diya Rao", IsActive = true },
            new Student { Id = 3, FullName = "Other Child", IsActive = true });
        db.Parents.Add(new Parent { Id = 1, FullName = "Ravi Rao", Relationship = "Father", IsActive = true });
        db.StudentParents.AddRange(new StudentParent { StudentId = 1, ParentId = 1 }, new StudentParent { StudentId = 2, ParentId = 1 });
        foreach (var (id, child, amount) in new[] { (11, 1, 8000m), (12, 1, 6000m), (21, 2, 5000m), (31, 3, 4000m) })
        {
            var inv = new FeeInvoice { Id = id, InvoiceNo = $"INV-{id}", StudentId = child, Year = 2026, Month = 12, IssueDate = Given, DueDate = Given,
                Lines = { new FeeInvoiceLine { Description = "Tuition fee", Amount = amount } } };
            inv.Recalculate();
            db.FeeInvoices.Add(inv);
        }
        await db.SaveChangesAsync();
        return db;
    }

    private static async Task<(FeeCheque? cheque, string? error)> Take(HrmsDbContext db, decimal amount, int[]? invoices = null, int[]? children = null,
        string number = "123456", DateTime? date = null, int? keeper = null)
    {
        var (list, error) = await FeeCheques.AddAsync(db, children ?? new[] { 1 }, invoices ?? new[] { 11, 12 },
            new[] { new ChequeGiven(number, "SBI", date, amount) }, true, keeper, Given, null, "Office");
        if (error == null) await db.SaveChangesAsync();
        return (list.FirstOrDefault(), error);
    }

    private static Task<string?> Clear(HrmsDbContext db, int id, DateTime? on = null) => FeeCheques.ClearAsync(db, id, on ?? Today, Today, "Accounts", Countries.India);
    private static decimal Due(HrmsDbContext db, int child) => db.FeeInvoices.Include(i => i.Payments).Include(i => i.Lines).Where(i => i.StudentId == child).ToList().Sum(i => i.Balance);

    [Fact]
    public async Task Fees_stay_due_until_the_bank_clears_the_cheque()
    {
        var db = await Db();
        var (c, error) = await Take(db, 14000);
        error.Should().BeNull();
        c!.SlipNo.Should().Be("CHQ-202612-0001");
        Due(db, 1).Should().Be(14000);
        db.FeeReceipts.Should().BeEmpty();
        (await FeeCheques.ListAsync(db, FeeCheque.Pending, 1, today: Today)).Single().Should().Match<ChequeView>(v => v.DaysWaiting == 5 && v.ParentName == "Ravi Rao");

        (await Clear(db, c.Id)).Should().BeNull();
        Due(db, 1).Should().Be(0);
        var receipt = db.FeeReceipts.Single();
        receipt.PaidOn.Should().Be(Today);
        receipt.AmountReceived.Should().Be(14000);
        db.FeeCheques.Single().Should().Match<FeeCheque>(x => x.Status == FeeCheque.Cleared && x.FeeReceiptId == receipt.Id && x.ReceiptNo == receipt.ReceiptNo);

        (await Clear(db, c.Id)).Should().Contain("already cleared");
        db.FeeReceipts.Should().ContainSingle();
    }

    [Fact]
    public async Task Cancelling_the_receipt_puts_the_cheque_back_with_the_bank()
    {
        var db = await Db();
        var (c, _) = await Take(db, 14000);
        await Clear(db, c!.Id);
        (await FeeCollectionService.CancelAsync(db, db.FeeReceipts.Single().Id, "Wrong cheque", "Office")).Should().BeNull();
        db.FeeCheques.Single().Should().Match<FeeCheque>(x => x.Status == FeeCheque.Pending && x.FeeReceiptId == null && x.DecidedOn == null);
        Due(db, 1).Should().Be(14000);
        (await Clear(db, c.Id)).Should().BeNull();
        db.FeeReceipts.Count(r => r.Status == FeeReceipt.Active).Should().Be(1);
    }

    [Fact]
    public async Task A_bounced_cheque_needs_a_reason_and_leaves_the_fees_due()
    {
        var db = await Db();
        var (c, _) = await Take(db, 14000);
        (await FeeCheques.ListAsync(db, "All")).Should().ContainSingle();
        (await FeeCheques.CloseAsync(db, c!.Id, FeeCheque.Bounced, " ", Today, "Office")).Should().NotBeNull();
        (await FeeCheques.CloseAsync(db, c.Id, FeeCheque.Bounced, "Insufficient funds", Today, "Office")).Should().BeNull();
        Due(db, 1).Should().Be(14000);
        db.FeeReceipts.Should().BeEmpty();
        (await Clear(db, c.Id)).Should().Contain("bounced");
        (await Take(db, 14000)).error.Should().BeNull("the same cheque may be presented again");
    }

    [Fact]
    public async Task Fees_paid_another_way_meanwhile_leave_the_cheque_money_as_advance()
    {
        var db = await Db();
        var (c, _) = await Take(db, 14000);
        await FeeCollectionService.CollectAsync(db, 1, new[] { 11 }, new[] { new CollectedMoney("UPI", 8000, null) }, false, Given, "Office", null, Countries.India);
        var gone = db.FeeInvoices.Single(i => i.Id == 12);
        gone.Status = FeeInvoice.Void;
        await db.SaveChangesAsync();
        (await Clear(db, c!.Id)).Should().BeNull();
        (await FeeCollectionService.CreditBalanceAsync(db, 1)).Should().Be(14000);
    }

    [Fact]
    public async Task One_cheque_for_brothers_and_sisters_makes_a_family_receipt()
    {
        var db = await Db();
        (await Take(db, 9000, new[] { 11, 31 }, new[] { 1, 3 })).error.Should().Contain("don't share a parent");
        var (c, error) = await Take(db, 19500, new[] { 11, 12, 21 }, new[] { 1, 2 }, keeper: 2);
        error.Should().BeNull();
        (await FeeCheques.ListAsync(db, FeeCheque.Pending, 2)).Should().ContainSingle("it is shown for each child");
        (await Clear(db, c!.Id)).Should().BeNull();
        db.FeeReceipts.Should().HaveCount(2);
        db.FeeCheques.Single().ReceiptNo.Should().StartWith("FAM-");
        (Due(db, 1) + Due(db, 2)).Should().Be(0);
        (await FeeCollectionService.CreditBalanceAsync(db, 2)).Should().Be(500);
        await FeeCollectionService.CancelAsync(db, db.FeeReceipts.OrderBy(r => r.Id).Last().Id, "Mistake", "Office");
        db.FeeCheques.Single().Status.Should().Be(FeeCheque.Pending);
    }

    [Fact]
    public async Task Wrong_cheques_and_dates_are_refused()
    {
        var db = await Db();
        (await Take(db, 14000, number: "12345")).error.Should().Contain("6 digits");
        (await Take(db, 0)).error.Should().Contain("amount");
        (await Take(db, 14000, date: Given.AddMonths(-4))).error.Should().Contain("3 months old");
        (await Take(db, 4000, new[] { 31 })).error.Should().Contain("not this student's");
        var (c, error) = await Take(db, 14000, date: new(2026, 12, 14));
        error.Should().BeNull("a post-dated cheque can be taken");
        (await Take(db, 14000)).error.Should().Contain("already entered");
        (await Clear(db, c!.Id, new(2026, 12, 13))).Should().Contain("dated 14 Dec 2026");
        (await Clear(db, c.Id, Given.AddDays(-1))).Should().Contain("before it was received");
        (await Clear(db, c.Id, Today.AddDays(1))).Should().Contain("future");
        Due(db, 1).Should().Be(14000);
    }

    [Fact]
    public async Task A_receipt_is_not_cancelled_while_its_cheque_waits_again()
    {
        var db = await Db();
        var (c, _) = await Take(db, 8000, new[] { 11 });
        await Clear(db, c!.Id);
        (await Take(db, 6000, new[] { 12 })).error.Should().BeNull();
        (await FeeCollectionService.CancelAsync(db, db.FeeReceipts.Single().Id, "Mistake", "Office")).Should().Contain("entered again");
        db.FeeReceipts.Single().Status.Should().Be(FeeReceipt.Active);
    }

    [Theory]
    [InlineData("a4")]
    [InlineData("a5")]
    [InlineData("thermal")]
    public async Task The_acknowledgement_slip_prints(string format)
    {
        var db = await Db();
        var (c, _) = await Take(db, 14000);
        var pdf = ChequeSlipPdf.Generate(new CompanySettings { LegalName = "Sloka High School", Country = "IN", Address = "Banjara Hills, Hyderabad" },
            (await FeeCheques.ListAsync(db, id: c!.Id)).Single(), format);
        pdf.Should().NotBeEmpty();
        if (Environment.GetEnvironmentVariable("PDF_OUT") is { Length: > 0 } dir) File.WriteAllBytes(Path.Combine(dir, $"slip-{format}.pdf"), pdf);
    }
}
