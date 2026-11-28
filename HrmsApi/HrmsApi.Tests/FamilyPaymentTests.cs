using FluentAssertions;
using HrmsApi.Data;
using HrmsApi.Models;
using HrmsApi.Services;
using Microsoft.EntityFrameworkCore;

namespace HrmsApi.Tests;

/// <summary>
/// Family payment (India): brothers and sisters paid together — money spread oldest month first
/// across all the children, one receipt per child under one family number, each child's own advance,
/// extra kept for the chosen child, cancelling undoes the whole family.
///   Lasya (1) and Arjun (2) share their father; Other (3) is not family.
///   Lasya: Oct ₹2,000, Nov ₹2,000.  Arjun: Nov ₹1,500.  Other: Nov ₹1,000.
/// </summary>
public class FamilyPaymentTests
{
    private const int Lasya = 1, Arjun = 2, Other = 3;
    private static readonly DateTime Today = new(2026, 11, 20);
    private static readonly CountryProfile India = Countries.India;

    private static HrmsDbContext Setup()
    {
        var db = new HrmsDbContext(new DbContextOptionsBuilder<HrmsDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        db.Students.AddRange(new Student { Id = Lasya, FullName = "Lasya Reddy" }, new Student { Id = Arjun, FullName = "Arjun Reddy" },
            new Student { Id = Other, FullName = "Ira Rao" });
        db.Parents.AddRange(new Parent { Id = 1, FullName = "Ravi Reddy", Relationship = "Father" }, new Parent { Id = 2, FullName = "Kiran Rao", Relationship = "Father" });
        db.StudentParents.AddRange(new StudentParent { StudentId = Lasya, ParentId = 1 }, new StudentParent { StudentId = Arjun, ParentId = 1 },
            new StudentParent { StudentId = Other, ParentId = 2 });
        void Inv(int id, int student, int month, decimal amount)
        {
            var inv = new FeeInvoice { Id = id, InvoiceNo = $"INV-{id}", StudentId = student, Year = 2026, Month = month,
                IssueDate = Today, DueDate = new DateTime(2026, month, 10), CreatedByName = "Office" };
            inv.Lines.Add(new FeeInvoiceLine { Description = "Tuition fee", Amount = amount });
            inv.Recalculate();
            db.FeeInvoices.Add(inv);
        }
        Inv(10, Lasya, 10, 2000); Inv(11, Lasya, 11, 2000); Inv(20, Arjun, 11, 1500); Inv(30, Other, 11, 1000);
        db.SaveChanges();
        return db;
    }

    private static Task<(List<FeeReceipt> receipts, string? familyNo, string? error)> Pay(HrmsDbContext db, int[] students, int[] invoices,
        int? keeper, params CollectedMoney[] money) =>
        FeeCollectionService.CollectFamilyAsync(db, students, invoices, money, useAdvance: true, keeper, Today, "Office", null, India);

    private static FeeInvoice Inv(HrmsDbContext db, int id) => db.FeeInvoices.Include(i => i.Payments).Include(i => i.Lines).Single(i => i.Id == id);

    [Fact]
    public async Task One_payment_pays_both_children_with_one_family_number()
    {
        var db = Setup();
        var (receipts, familyNo, error) = await Pay(db, new[] { Lasya, Arjun }, new[] { 10, 11, 20 }, null,
            new CollectedMoney("Cash", 4000, null), new CollectedMoney("UPI", 1500, "8812"));

        error.Should().BeNull();
        familyNo.Should().Be("FAM-202611-0001");
        receipts.Should().HaveCount(2).And.OnlyContain(r => r.FamilyReceiptNo == familyNo);
        receipts.Select(r => r.ReceiptNo).Should().Equal("RCT-202611-0001", "RCT-202611-0002");
        new[] { 10, 11, 20 }.Should().OnlyContain(id => Inv(db, id).Status == FeeInvoice.Paid);

        // Oldest first: Lasya Oct (cash 2,000), then November — Lasya (cash 2,000), Arjun (UPI 1,500)
        var lasya = receipts.Single(r => r.StudentId == Lasya);
        var arjun = receipts.Single(r => r.StudentId == Arjun);
        (lasya.AmountReceived, arjun.AmountReceived).Should().Be((4000m, 1500m));
        arjun.Methods.Should().Be("UPI ₹1,500.00 (ref 8812)");
        Inv(db, 20).Payments.Single().Reference.Should().Be("8812");
    }

    [Fact]
    public async Task Less_money_pays_the_oldest_months_first_across_children()
    {
        var db = Setup();
        await Pay(db, new[] { Lasya, Arjun }, new[] { 10, 11, 20 }, null, new CollectedMoney("Cash", 3000, null));
        Inv(db, 10).Status.Should().Be(FeeInvoice.Paid);          // Oct
        Inv(db, 11).Status.Should().Be(FeeInvoice.Partial);       // Lasya Nov: 1,000 of 2,000
        Inv(db, 20).Status.Should().Be(FeeInvoice.Unpaid);        // Arjun Nov: nothing left
        db.FeeReceipts.Should().ContainSingle();                  // Arjun got nothing, so no receipt for him
    }

    [Fact]
    public async Task Extra_money_is_advance_for_the_chosen_child_and_each_child_uses_their_own_advance()
    {
        var db = Setup();
        db.StudentCredits.Add(new StudentCredit { StudentId = Arjun, Amount = 500, Description = "Earlier", CreatedByName = "Office" });
        db.SaveChanges();

        var (receipts, _, _) = await Pay(db, new[] { Lasya, Arjun }, new[] { 11, 20 }, Arjun, new CollectedMoney("Cash", 4000, null));

        var arjun = receipts.Single(r => r.StudentId == Arjun);
        arjun.AdvanceUsed.Should().Be(500);                       // Arjun's own advance, not Lasya's
        // 4,000 cash: Lasya Nov 2,000 + Arjun 1,000 (after his 500 advance) → 1,000 left, kept for Arjun
        arjun.AdvanceAdded.Should().Be(1000);
        (await FeeCollectionService.CreditBalanceAsync(db, Arjun)).Should().Be(1000);
        (await FeeCollectionService.CreditBalanceAsync(db, Lasya)).Should().Be(0);
        receipts.Sum(r => r.AmountReceived).Should().Be(4000);
    }

    [Fact]
    public async Task Children_who_dont_share_a_parent_cant_be_paid_together()
    {
        var db = Setup();
        var (_, _, error) = await Pay(db, new[] { Lasya, Other }, new[] { 11, 30 }, null, new CollectedMoney("Cash", 3000, null));
        error.Should().Contain("don't share a parent");
        db.FeeReceipts.Should().BeEmpty();

        var (_, _, wrongMonth) = await Pay(db, new[] { Lasya, Arjun }, new[] { 11, 30 }, null, new CollectedMoney("Cash", 3000, null));
        wrongMonth.Should().Contain("not one of these children's");
    }

    [Fact]
    public async Task Cancelling_one_receipt_cancels_the_whole_family_payment()
    {
        var db = Setup();
        var (receipts, _, _) = await Pay(db, new[] { Lasya, Arjun }, new[] { 10, 11, 20 }, Lasya, new CollectedMoney("Cash", 6000, null));
        (await FeeCollectionService.CreditBalanceAsync(db, Lasya)).Should().Be(500);

        (await FeeCollectionService.CancelAsync(db, receipts[1].Id, "Wrong amount", "Office")).Should().BeNull();

        db.FeeReceipts.Should().OnlyContain(r => r.Status == FeeReceipt.Cancelled);
        new[] { 10, 11, 20 }.Should().OnlyContain(id => Inv(db, id).Status == FeeInvoice.Unpaid);
        (await FeeCollectionService.CreditBalanceAsync(db, Lasya)).Should().Be(0);
    }

    [Fact]
    public async Task Family_numbers_and_receipt_numbers_carry_on()
    {
        var db = Setup();
        await FeeCollectionService.CollectAsync(db, Other, new[] { 30 }, new[] { new CollectedMoney("Cash", 1000, null) },
            true, Today, "Office", null, India);
        await Pay(db, new[] { Lasya, Arjun }, new[] { 10, 20 }, null, new CollectedMoney("Cash", 3500, null));
        var (r2, fam2, _) = await Pay(db, new[] { Lasya, Arjun }, new[] { 11 }, null, new CollectedMoney("Cash", 2000, null));

        db.FeeReceipts.Select(r => r.ReceiptNo).Should().OnlyHaveUniqueItems();
        fam2.Should().Be("FAM-202611-0002");
        r2.Single().ReceiptNo.Should().Be("RCT-202611-0004");
    }
}
