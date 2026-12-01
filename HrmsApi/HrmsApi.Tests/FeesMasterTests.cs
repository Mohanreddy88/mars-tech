using FluentAssertions;
using HrmsApi.Data;
using HrmsApi.Models;
using HrmsApi.Services;
using Microsoft.EntityFrameworkCore;

namespace HrmsApi.Tests;

/// <summary>
/// Fees Master (India): fee heads become lines on the children's monthly invoices.
///   Class 5-A: Aarav, Diya.  Class 6-A: Kabir (joined 1 Nov 2026).
///   Tuition monthly: 5-A ₹1,000, 6-A ₹1,200.  ID card ₹200 yearly on 1 April.
/// </summary>
public class FeesMasterTests
{
    private const int C5 = 1, C6 = 2, Aarav = 1, Diya = 2, Kabir = 3;
    private static readonly DateTime Today = new(2026, 11, 12);

    private static HrmsDbContext Setup()
    {
        var db = new HrmsDbContext(new DbContextOptionsBuilder<HrmsDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        db.CompanySettings.Add(new CompanySettings { Id = 1, LegalName = "Sloka", Country = "IN", CompanyType = CompanyTypes.School,
            SchoolFeaturesEnabled = true, FeeDueDay = 10 });
        db.SchoolClasses.AddRange(new SchoolClass { Id = C5, Name = "5-A" }, new SchoolClass { Id = C6, Name = "6-A" });
        db.Students.AddRange(
            new Student { Id = Aarav, FullName = "Aarav", ClassId = C5 },
            new Student { Id = Diya,  FullName = "Diya",  ClassId = C5 },
            new Student { Id = Kabir, FullName = "Kabir", ClassId = C6, JoinedOn = new DateTime(2026, 11, 1) });
        db.FeeHeads.AddRange(
            new FeeHead
            {
                Id = 1, Name = "Tuition fee", Frequency = FeeHead.Monthly, AllClasses = false,
                Classes = { new FeeHeadClass { ClassId = C5, Amount = 1000 }, new FeeHeadClass { ClassId = C6, Amount = 1200 } }
            },
            new FeeHead { Id = 2, Name = "ID card", Frequency = FeeHead.Yearly, DueDate = new DateTime(2026, 4, 1), Amount = 200 });
        db.SaveChanges();
        return db;
    }

    private static Task<List<FeeMonthResult>> Gen(HrmsDbContext db, params (int, int)[] months) =>
        FeeHeadGenerator.GenerateAsync(db, months, Today, "Office");

    [Fact]
    public void Indian_session_runs_April_to_March()
    {
        var m = FeeHeadGenerator.SessionMonths(new DateTime(2026, 11, 12), 4);
        m.First().Should().Be((2026, 4));
        m.Last().Should().Be((2027, 3));
        FeeHeadGenerator.SessionMonths(new DateTime(2027, 2, 1), 4).First().Should().Be((2026, 4));
    }

    [Fact]
    public async Task Monthly_fee_uses_each_class_amount()
    {
        var db = Setup();
        var r = (await Gen(db, (2026, 11))).Single();
        r.InvoicesCreated.Should().Be(3);
        r.LinesAdded.Should().Be(3);

        db.FeeInvoices.Include(i => i.Lines).Single(i => i.StudentId == Aarav).Total.Should().Be(1000);
        var kabir = db.FeeInvoices.Include(i => i.Lines).Single(i => i.StudentId == Kabir);
        kabir.Total.Should().Be(1200);
        kabir.Lines.Single().Description.Should().Be("Tuition fee — November 2026");
        kabir.Status.Should().Be(FeeInvoice.Unpaid);
    }

    [Fact]
    public async Task Generating_again_adds_nothing()
    {
        var db = Setup();
        await Gen(db, (2026, 11));
        var again = (await Gen(db, (2026, 11))).Single();
        again.LinesAdded.Should().Be(0);
        again.InvoicesCreated.Should().Be(0);
        db.FeeInvoiceLines.Count().Should().Be(3);
    }

    [Fact]
    public async Task Yearly_fee_only_in_its_month_and_children_not_before_they_joined()
    {
        var db = Setup();
        var april = (await Gen(db, (2026, 4))).Single();
        april.LinesAdded.Should().Be(4);   // Aarav + Diya: tuition and ID card; Kabir hadn't joined
        db.FeeInvoices.Any(i => i.StudentId == Kabir).Should().BeFalse();
        db.FeeInvoices.Include(i => i.Lines).Single(i => i.StudentId == Aarav).Total.Should().Be(1200);

        var may = (await Gen(db, (2026, 5))).Single();
        may.LinesAdded.Should().Be(2);     // tuition only
    }

    [Fact]
    public async Task Whole_session_skips_months_already_done()
    {
        var db = Setup();
        await Gen(db, (2026, 11));
        var session = FeeHeadGenerator.SessionMonths(Today, 4);
        var results = await FeeHeadGenerator.GenerateAsync(db, session, Today, "Office");
        results.Single(r => r.Month == 11 && r.Year == 2026).LinesAdded.Should().Be(0);
        // Aarav: 12 months of tuition + ID card in April
        db.FeeInvoices.Count(i => i.StudentId == Aarav).Should().Be(12);
        // Kabir: November to March only
        db.FeeInvoices.Count(i => i.StudentId == Kabir).Should().Be(5);
    }

    [Fact]
    public async Task New_one_time_fee_is_added_to_the_existing_invoice_even_when_paid()
    {
        var db = Setup();
        await Gen(db, (2026, 11));
        var inv = db.FeeInvoices.Include(i => i.Lines).Include(i => i.Payments).Single(i => i.StudentId == Aarav);
        inv.Payments.Add(new FeePayment { Amount = 1000, ReceiptNo = "RC-1", PaidOn = Today, RecordedByName = "Office" });
        inv.Recalculate();
        db.SaveChanges();
        inv.Status.Should().Be(FeeInvoice.Paid);

        db.FeeHeads.Add(new FeeHead { Id = 3, Name = "Mumbai tour", Frequency = FeeHead.OneTime, DueDate = new DateTime(2026, 11, 11), Amount = 700 });
        db.SaveChanges();
        var r = (await FeeHeadGenerator.GenerateAsync(db, new[] { (2026, 11) }, Today, "Office", onlyHeadId: 3)).Single();

        r.InvoicesCreated.Should().Be(0);
        r.LinesAdded.Should().Be(3);
        var after = db.FeeInvoices.Include(i => i.Lines).Include(i => i.Payments).Single(i => i.StudentId == Aarav);
        after.Total.Should().Be(1700);
        after.Status.Should().Be(FeeInvoice.Partial);
        after.Balance.Should().Be(700);
    }

    [Fact]
    public async Task Switched_off_heads_and_inactive_children_are_left_out()
    {
        var db = Setup();
        db.FeeHeads.Single(h => h.Id == 1).IsActive = false;
        db.Students.Single(s => s.Id == Diya).IsActive = false;
        db.SaveChanges();
        var april = (await Gen(db, (2026, 4))).Single();
        april.LinesAdded.Should().Be(1);   // Aarav's ID card only
    }

    [Fact]
    public async Task Automatic_run_does_this_month_once_a_day_and_nothing_without_heads()
    {
        var db = Setup();
        var nowUtc = new DateTime(2026, 11, 12, 3, 0, 0, DateTimeKind.Utc);   // 08:30 in India
        await FeeHeadGenerator.RunAutomaticAsync(db, nowUtc);
        db.FeeInvoiceLines.Count().Should().Be(3);
        db.CompanySettings.Single().FeeHeadsAutoRunOn.Should().Be(new DateTime(2026, 11, 12));

        db.Students.Add(new Student { Id = 9, FullName = "Late joiner", ClassId = C5 });
        db.SaveChanges();
        await FeeHeadGenerator.RunAutomaticAsync(db, nowUtc.AddHours(1));
        db.FeeInvoiceLines.Count().Should().Be(3);   // already ran today

        var malaysian = new HrmsDbContext(new DbContextOptionsBuilder<HrmsDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        malaysian.CompanySettings.Add(new CompanySettings { Id = 1, LegalName = "Golden", SchoolFeaturesEnabled = true });
        malaysian.Students.Add(new Student { Id = 1, FullName = "Ali" });
        malaysian.SaveChanges();
        await FeeHeadGenerator.RunAutomaticAsync(malaysian, nowUtc);
        malaysian.FeeInvoices.Should().BeEmpty();
        malaysian.CompanySettings.Single().FeeHeadsAutoRunOn.Should().BeNull();
    }
}
