using FluentAssertions;
using HrmsApi.Data;
using HrmsApi.Models;
using HrmsApi.Services;
using Microsoft.EntityFrameworkCore;

namespace HrmsApi.Tests;

/// <summary>What the India fee counter shows before money is taken: due, all collected, not due yet, cheque waiting.</summary>
public class CounterStatusTests
{
    private static readonly DateTime Today = new(2026, 12, 15);

    private static async Task<HrmsDbContext> Db(params (int id, int child, int month, decimal total, bool ofPlan)[] invoices)
    {
        var db = new HrmsDbContext(new DbContextOptionsBuilder<HrmsDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        db.CompanySettings.Add(new CompanySettings { Id = CompanySettings.SingletonId, Country = "IN" });
        db.Students.AddRange(new Student { Id = 1, FullName = "Aarav Rao", IsActive = true }, new Student { Id = 2, FullName = "Diya Rao", IsActive = true });
        db.Parents.Add(new Parent { Id = 1, FullName = "Ravi Rao", Relationship = "Father", IsActive = true });
        db.StudentParents.AddRange(new StudentParent { StudentId = 1, ParentId = 1 }, new StudentParent { StudentId = 2, ParentId = 1 });
        db.AcademicYears.Add(new AcademicYear { Id = 1, Name = "2026-27", StartDate = new(2026, 4, 1), EndDate = new(2027, 3, 31) });
        db.StudentFeePlans.Add(new StudentFeePlan { Id = 1, StudentId = 1, AcademicYearId = 1, TuitionFee = 20000 });
        foreach (var (id, child, month, total, ofPlan) in invoices)
        {
            var date = new DateTime(2026, 1, 10).AddMonths(month - 1);   // 13 = January 2027
            var inv = new FeeInvoice { Id = id, InvoiceNo = $"INV-{id}", StudentId = child, Year = date.Year, Month = date.Month, IssueDate = date, DueDate = date,
                Title = $"Fee {id}", StudentFeePlanId = ofPlan ? 1 : null, Lines = { new FeeInvoiceLine { Description = "Tuition fee", Amount = total } } };
            inv.Recalculate();
            db.FeeInvoices.Add(inv);
        }
        await db.SaveChangesAsync();
        return db;
    }

    private static Task<CounterStatus> Status(HrmsDbContext db, int child = 1) => CounterStatus.OfAsync(db, child, Today);

    private static async Task<FeeReceipt> Pay(HrmsDbContext db, decimal amount, params int[] ids)
    {
        var (r, error) = await FeeCollectionService.CollectAsync(db, 1, ids, new[] { new CollectedMoney("Cash", amount, null) }, true, Today, "Office", null, Countries.India);
        error.Should().BeNull();
        return r!;
    }

    private static async Task Cheque(HrmsDbContext db, decimal amount, int[] ids, int[]? children = null, string no = "123456")
    {
        var (_, error) = await FeeCheques.AddAsync(db, children ?? new[] { 1 }, ids, new[] { new ChequeGiven(no, "SBI", null, amount) }, true, null, Today, null, "Office");
        error.Should().BeNull();
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task Paid_in_full_until_a_new_fee_or_a_cancelled_receipt_opens_it_again()
    {
        var db = await Db((11, 1, 6, 8000, true), (12, 1, 13, 12000, true));
        (await Status(db)).State.Should().Be(CounterStatus.Due);

        var receipt = await Pay(db, 20000, 11, 12);
        var s = await Status(db);
        s.State.Should().Be(CounterStatus.AllPaid);
        s.Year.Should().Be("2026-27");
        s.Paid.Should().Be(20000);
        s.LastReceipt!.ReceiptNo.Should().Be(receipt.ReceiptNo);
        s.Invoices.Should().ContainSingle().Which.Total.Should().Be(20000);   // paid together = one invoice

        var bus = new FeeInvoice { Id = 13, InvoiceNo = "INV-13", StudentId = 1, Year = 2026, Month = 12, IssueDate = Today, DueDate = Today,
            Lines = { new FeeInvoiceLine { Description = "Transport", Amount = 900 } } };
        bus.Recalculate();
        db.FeeInvoices.Add(bus);
        await db.SaveChangesAsync();
        (await Status(db)).State.Should().Be(CounterStatus.Due);
        db.FeeInvoices.Remove(bus);
        await db.SaveChangesAsync();

        (await FeeCollectionService.CancelAsync(db, receipt.Id, "Wrong child", "Office")).Should().BeNull();
        s = await Status(db);
        s.State.Should().Be(CounterStatus.Due);
        s.LastReceipt.Should().BeNull();
    }

    [Fact]
    public async Task Only_later_terms_left_says_what_comes_next()
    {
        var db = await Db((11, 1, 6, 8000, true), (12, 1, 13, 7000, true), (13, 1, 13, 1000, true), (14, 1, 14, 4000, true));
        await Pay(db, 8000, 11);
        var s = await Status(db);
        s.State.Should().Be(CounterStatus.NotDueYet);
        s.Next.Should().Be(new CounterNext("Fee 12, Fee 13", 8000, "2027-01-10"));
    }

    [Fact]
    public async Task A_cheque_that_covers_what_is_due_now_is_waited_for()
    {
        var db = await Db((11, 1, 6, 8000, true), (12, 1, 13, 7000, true));
        await Cheque(db, 5000, new[] { 11 });
        (await Status(db)).State.Should().Be(CounterStatus.Due);          // 3,000 still to collect
        await Cheque(db, 3000, new[] { 11 }, no: "222222");
        (await Status(db)).State.Should().Be(CounterStatus.ChequeWaiting);
    }

    [Fact]
    public async Task A_family_cheque_counts_only_its_share_for_each_child()
    {
        var db = await Db((11, 1, 6, 8000, true), (21, 2, 7, 5000, false));
        await Cheque(db, 10000, new[] { 11, 21 }, new[] { 1, 2 });
        (await Status(db, 1)).State.Should().Be(CounterStatus.ChequeWaiting);
        (await Status(db, 2)).State.Should().Be(CounterStatus.Due);       // only 2,000 of the 5,000
    }

    [Fact]
    public async Task A_child_without_fees_and_an_advance_cheque_are_not_taken_for_paid()
    {
        var db = await Db();
        (await Status(db)).State.Should().Be(CounterStatus.NoFees);
        await Cheque(db, 1000, Array.Empty<int>());
        (await Status(db)).State.Should().Be(CounterStatus.NoFees);
    }
}
