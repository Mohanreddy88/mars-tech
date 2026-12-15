using FluentAssertions;
using HrmsApi.Data;
using HrmsApi.Models;
using HrmsApi.Services;
using Microsoft.EntityFrameworkCore;

namespace HrmsApi.Tests;

/// <summary>
/// Term-wise fees (India): a fee structure like Johnson Grammar School's — EYP ₹1,50,000 and PYP
/// ₹1,85,000 a year in 3 terms (40 / 30 / 30, due 30 Mar, 30 Aug, 30 Dec), transport in 2 terms,
/// registration ₹1,000 and a ₹5,000 caution deposit — turned into invoices per term, paid any amount
/// at any time (earliest term first), changed mid-year, and set up for the next year.
/// </summary>
public class TermFeesTests
{
    private const int Aarav = 1, EypClass = 10, PypClass = 11, Year1 = 1, Year2 = 2;
    private static readonly DateTime Today = new(2026, 3, 10);

    private static HrmsDbContext Setup()
    {
        var db = new HrmsDbContext(new DbContextOptionsBuilder<HrmsDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        db.SchoolClasses.AddRange(new SchoolClass { Id = EypClass, Name = "EYP I" }, new SchoolClass { Id = PypClass, Name = "PYP 1" });
        db.Students.Add(new Student { Id = Aarav, FullName = "Aarav Rao", ClassId = EypClass, IsActive = true });
        db.AcademicYears.AddRange(
            new AcademicYear { Id = Year1, Name = "2026-27", StartDate = new(2026, 4, 1), EndDate = new(2027, 3, 31), IsCurrent = true },
            new AcademicYear { Id = Year2, Name = "2027-28", StartDate = new(2027, 4, 1), EndDate = new(2028, 3, 31) });
        db.FeeStructures.Add(Structure(1, Year1, 0));
        db.SaveChanges();
        return db;
    }

    private static FeeStructure Structure(int id, int yearId, int yearShift) => new()
    {
        Id = id, AcademicYearId = yearId, Name = "Fee structure",
        Classes = { new FeeStructureClass { ClassId = EypClass, Amount = 150000 }, new FeeStructureClass { ClassId = PypClass, Amount = 185000 } },
        Items =
        {
            new FeeStructureItem { Id = id * 10 + 1, Kind = FeeStructureItem.Transport, Name = "Up to 5 km", Amount = 50000 },
            new FeeStructureItem { Id = id * 10 + 2, Kind = FeeStructureItem.OneTime, Name = "Registration fee", Amount = 1000 },
            new FeeStructureItem { Id = id * 10 + 3, Kind = FeeStructureItem.Deposit, Name = "Caution deposit", Amount = 5000 },
        },
        Terms =
        {
            new FeeStructureTerm { Category = FeeCategory.Tuition, TermNo = 1, Name = "Term 1", DueDate = new(2026 + yearShift, 3, 30), Percent = 40 },
            new FeeStructureTerm { Category = FeeCategory.Tuition, TermNo = 2, Name = "Term 2", DueDate = new(2026 + yearShift, 8, 30), Percent = 30 },
            new FeeStructureTerm { Category = FeeCategory.Tuition, TermNo = 3, Name = "Term 3", DueDate = new(2026 + yearShift, 12, 30), Percent = 30 },
            new FeeStructureTerm { Category = FeeCategory.Transport, TermNo = 1, Name = "Instalment 1", DueDate = new(2026 + yearShift, 4, 30), Percent = 50 },
            new FeeStructureTerm { Category = FeeCategory.Transport, TermNo = 2, Name = "Instalment 2", DueDate = new(2026 + yearShift, 10, 30), Percent = 50 },
        }
    };

    private static FeePlanInput Admission(decimal discount = 0, int? transport = 11) =>
        new(Aarav, Year1, EypClass, null, discount, discount > 0 ? "Staff child" : null, transport, null, null, new[] { 12, 13 });

    private static List<FeeInvoice> Invoices(HrmsDbContext db, string category) =>
        db.FeeInvoices.Include(i => i.Lines).Include(i => i.Payments)
            .Where(i => i.Category == category && i.Status != FeeInvoice.Void).OrderBy(i => i.TermNo).ToList();

    [Fact]
    public void Split_follows_the_school_fee_card()
    {
        FeePlans.Split(150000, new[] { 40m, 30m, 30m }).Should().Equal(60000, 45000, 45000);
        FeePlans.Split(185000, new[] { 40m, 30m, 30m }).Should().Equal(74000, 55500, 55500);
        FeePlans.Split(100, new[] { 1m, 1m, 1m }).Should().Equal(33, 33, 34);   // the last term takes what rounding leaves
    }

    [Fact]
    public void Spread_never_goes_below_what_was_paid()
    {
        FeePlans.Spread(100000, new[] { 40m, 30m, 30m }, new[] { 54000m, 0m, 0m }).Should().Equal(54000, 30000, 16000);
        FeePlans.Spread(50000, new[] { 40m, 30m, 30m }, new[] { 54000m, 0m, 0m }).Should().BeNull();
    }

    [Fact]
    public async Task Admission_makes_term_invoices_with_the_discount_on_tuition_only()
    {
        var db = Setup();
        var (result, error) = await FeePlans.CreateAsync(db, Admission(discount: 15000), Today, "Office");
        error.Should().BeNull();
        result!.Plan.NetTuition.Should().Be(135000);

        var tuition = Invoices(db, FeeCategory.Tuition);
        tuition.Select(i => i.Total).Should().Equal(54000, 40500, 40500);
        tuition[0].Title.Should().Be("Tuition fee — Term 1 (2026-27)");
        tuition[0].DueDate.Should().Be(new DateTime(2026, 3, 30));
        tuition[0].Lines.Select(l => l.Amount).Should().Equal(60000, -6000);

        Invoices(db, FeeCategory.Transport).Select(i => i.Total).Should().Equal(25000, 25000);

        // Each admission fee on its own invoice, collected and receipted on its own
        var registration = Invoices(db, FeeCategory.Admission).Single();
        registration.Should().Match<FeeInvoice>(i => i.Total == 1000 && i.Title == "Registration fee (2026-27)");
        FeeCategory.Label(registration).Should().Be("Registration fee");
        var deposit = Invoices(db, FeeCategory.Deposit).Single();
        deposit.Total.Should().Be(5000);
        db.StudentDeposits.Single().Should().Match<StudentDeposit>(d => d.Amount == 5000 && d.InvoiceId == deposit.Id && d.Status == StudentDeposit.Held);
        result.Plan.DiscountByName.Should().Be("Office");
    }

    [Fact]
    public async Task Concession_is_given_once_on_tuition_and_then_locked()
    {
        var db = Setup();
        var (created, _) = await FeePlans.CreateAsync(db, Admission(), Today, "Office");
        var first = Invoices(db, FeeCategory.Tuition)[0];
        await FeeCollectionService.CollectAsync(db, Aarav, new[] { first.Id }, new[] { new CollectedMoney("Cash", 60000, null) },
            false, Today, "Office", null, Countries.India);

        var (_, error) = await FeePlans.GiveConcessionAsync(db, created!.Plan.Id, 0, null, Today, "Principal");
        error.Should().Contain("Enter the concession amount");

        (_, error) = await FeePlans.GiveConcessionAsync(db, created.Plan.Id, 15000, null, Today, "Principal");   // no reason needed
        error.Should().BeNull();
        Invoices(db, FeeCategory.Tuition).Select(i => i.Total).Should().Equal(60000, 40500, 34500);   // the paid term keeps its money; the rest comes off the latest term
        Invoices(db, FeeCategory.Transport).Sum(i => i.Total).Should().Be(50000, "a concession is on tuition only");
        var plan = db.StudentFeePlans.Single();
        plan.Should().Match<StudentFeePlan>(p => p.Discount == 15000 && p.DiscountByName == "Principal" && p.DiscountAt != null);

        (_, error) = await FeePlans.GiveConcessionAsync(db, plan.Id, 5000, "More", Today, "Office");
        error.Should().Contain("already given by Principal");
        (_, error) = await FeePlans.UpdateAsync(db, plan.Id,
            new FeePlanInput(Aarav, Year1, EypClass, null, 20000, "Sibling", 11, null, null), Today, "Office");
        error.Should().Contain("only once");

        // A class change keeps the concession as it is
        (_, error) = await FeePlans.UpdateAsync(db, plan.Id,
            new FeePlanInput(Aarav, Year1, PypClass, null, 15000, null, 11, null, null), Today, "Office");
        error.Should().BeNull();
        Invoices(db, FeeCategory.Tuition).Sum(i => i.Total).Should().Be(170000);
    }

    [Fact]
    public async Task Any_amount_clears_the_earliest_term_first()
    {
        var db = Setup();
        await FeePlans.CreateAsync(db, Admission(), Today, "Office");
        var ids = Invoices(db, FeeCategory.Tuition).Select(i => i.Id).ToList();

        var (receipt, error) = await FeeCollectionService.CollectAsync(db, Aarav, ids, new[] { new CollectedMoney("UPI", 70000, "991") },
            useAdvance: false, Today, "Office", null, Countries.India);
        error.Should().BeNull();
        receipt!.AdvanceAdded.Should().Be(0);
        var t = Invoices(db, FeeCategory.Tuition);
        t[0].Status.Should().Be(FeeInvoice.Paid);
        t[1].AmountPaid.Should().Be(10000);
        t.Sum(i => i.Balance).Should().Be(80000);
        Invoices(db, FeeCategory.Transport).Sum(i => i.AmountPaid).Should().Be(0, "transport is collected separately");
    }

    [Fact]
    public async Task Changing_the_plan_respreads_only_what_is_unpaid()
    {
        var db = Setup();
        var (created, _) = await FeePlans.CreateAsync(db, Admission(), Today, "Office");
        var first = Invoices(db, FeeCategory.Tuition)[0];
        await FeeCollectionService.CollectAsync(db, Aarav, new[] { first.Id }, new[] { new CollectedMoney("Cash", 60000, null) },
            false, Today, "Office", null, Countries.India);

        // A big discount later: Term 1 keeps the ₹60,000 paid, the rest comes off the last terms
        var (_, error) = await FeePlans.UpdateAsync(db, created!.Plan.Id,
            new FeePlanInput(Aarav, Year1, EypClass, null, 50000, "Scholarship", 11, null, null), Today, "Office");
        error.Should().BeNull();
        Invoices(db, FeeCategory.Tuition).Select(i => i.Total).Should().Equal(60000, 30000, 10000);

        // Moved to PYP mid-year: the office's new fee, spread again
        (_, error) = await FeePlans.UpdateAsync(db, created.Plan.Id,
            new FeePlanInput(Aarav, Year1, PypClass, null, 50000, "Scholarship", 11, null, null), Today, "Office");
        error.Should().BeNull();
        Invoices(db, FeeCategory.Tuition).Select(i => i.Total).Should().Equal(60000, 40500, 34500);   // 1,85,000 − 50,000, Term 1 keeps the 60,000 paid

        // Less than already paid: refused, nothing changed
        (_, error) = await FeePlans.UpdateAsync(db, created.Plan.Id,
            new FeePlanInput(Aarav, Year1, PypClass, 100000, 50000, "Scholarship", 11, null, null), Today, "Office");
        error.Should().Contain("more was already paid");
    }

    [Fact]
    public async Task Dropping_transport_cancels_its_unpaid_terms()
    {
        var db = Setup();
        var (created, _) = await FeePlans.CreateAsync(db, Admission(), Today, "Office");
        var (_, error) = await FeePlans.UpdateAsync(db, created!.Plan.Id,
            new FeePlanInput(Aarav, Year1, EypClass, null, 0, null, null, null, null), Today, "Office");
        error.Should().BeNull();
        Invoices(db, FeeCategory.Transport).Should().BeEmpty();
        db.FeeInvoices.Count(i => i.Category == FeeCategory.Transport && i.VoidReason == FeePlans.ChangedReason).Should().Be(2);
    }

    [Fact]
    public async Task Next_year_uses_the_promoted_class_and_keeps_transport_and_discount()
    {
        var db = Setup();
        await FeePlans.CreateAsync(db, Admission(discount: 10000), Today, "Office");
        db.FeeStructures.Add(Structure(2, Year2, 1));
        db.StudentEnrolments.Add(new StudentEnrolment { StudentId = Aarav, AcademicYearId = Year2, ClassId = PypClass });
        db.SaveChanges();

        var (count, skipped) = await FeePlans.NextYearAsync(db, Year2, keepDiscount: true, Today, "Office");
        count.Should().Be(1);
        skipped.Should().BeEmpty();
        var plan = db.StudentFeePlans.Single(p => p.AcademicYearId == Year2);
        plan.TuitionFee.Should().Be(185000);
        plan.Discount.Should().Be(10000);
        plan.TransportName.Should().Be("Up to 5 km");
        plan.TransportItemId.Should().Be(21);

        (await FeePlans.NextYearAsync(db, Year2, true, Today, "Office")).created.Should().Be(0, "a child is never given a year's fees twice");
    }

    [Fact]
    public async Task Structure_is_saved_checked_and_edited_keeping_transport_slabs()
    {
        var db = Setup();
        var api = new HrmsApi.Controllers.FeeStructuresController(db, new NoAudit())
        {
            ControllerContext = new Microsoft.AspNetCore.Mvc.ControllerContext
            {
                HttpContext = new Microsoft.AspNetCore.Http.DefaultHttpContext
                {
                    User = new System.Security.Claims.ClaimsPrincipal(new System.Security.Claims.ClaimsIdentity(new[]
                        { new System.Security.Claims.Claim(System.Security.Claims.ClaimTypes.Role, "Admin") }, "test"))
                }
            }
        };
        int? slabId = null;
        HrmsApi.Controllers.FeeStructureRequest Req(decimal pyp, string slab, params decimal[] percents) => new()
        {
            AcademicYearId = Year2, Name = "Fee structure 2027-28",
            Classes = new() { new() { ClassId = EypClass, Amount = 165000 }, new() { ClassId = PypClass, Amount = pyp } },
            Items = new() { new() { Id = slabId, Kind = FeeStructureItem.Transport, Name = slab, Amount = 55000 } },
            Terms = percents.Select((p, i) => new HrmsApi.Controllers.FeeStructureTermRequest
                { Category = FeeCategory.Tuition, Name = $"Term {i + 1}", DueDate = new DateTime(2027, 3 + i * 4, 30), Percent = p })
                .Append(new HrmsApi.Controllers.FeeStructureTermRequest { Category = FeeCategory.Transport, Name = "Once", DueDate = new(2027, 4, 30), Percent = 100 })
                .ToList()
        };

        var bad = await api.Create(Req(200000, "Up to 5 km", 40, 30, 20));
        bad.Should().BeOfType<Microsoft.AspNetCore.Mvc.BadRequestObjectResult>("the terms add up to 90%");

        (await api.Create(Req(200000, "Up to 5 km", 40, 30, 30))).Should().BeOfType<Microsoft.AspNetCore.Mvc.OkObjectResult>();
        var saved = db.FeeStructures.Include(s => s.Items).Include(s => s.Classes).Include(s => s.Terms).Single(s => s.AcademicYearId == Year2);
        slabId = saved.Items.Single().Id;

        db.ChangeTracker.Clear();
        (await api.Update(saved.Id, Req(210000, "Up to 6 km", 50, 50))).Should().BeOfType<Microsoft.AspNetCore.Mvc.OkObjectResult>();
        db.ChangeTracker.Clear();
        var edited = db.FeeStructures.Include(s => s.Items).Include(s => s.Classes).Include(s => s.Terms).Single(s => s.Id == saved.Id);
        edited.Items.Single().Should().Match<FeeStructureItem>(i => i.Id == slabId && i.Name == "Up to 6 km", "children's plans point at the slab");
        edited.Classes.Single(c => c.ClassId == PypClass).Amount.Should().Be(210000);
        edited.Terms.Where(t => t.Category == FeeCategory.Tuition).Select(t => t.Percent).Should().Equal(50, 50);
    }

    [Fact]
    public async Task Call_list_has_both_parents_and_keeps_siblings_with_one_caller()
    {
        var db = Setup();
        var mother = new Parent { Id = 50, FullName = "Kavya Rao", Relationship = "Mother", Phone = "+919000000001" };
        var father = new Parent { Id = 51, FullName = "Rahul Rao", Relationship = "Father", Phone = "+919000000002" };
        db.Parents.AddRange(mother, father);
        db.Students.AddRange(new Student { Id = 2, FullName = "Anya Rao", ClassId = PypClass, IsActive = true },
                             new Student { Id = 3, FullName = "Kabir Shah", ClassId = PypClass, IsActive = true });
        db.StudentParents.AddRange(new StudentParent { StudentId = Aarav, ParentId = 50 }, new StudentParent { StudentId = Aarav, ParentId = 51 },
                                   new StudentParent { StudentId = 2, ParentId = 50 }, new StudentParent { StudentId = 2, ParentId = 51 });
        db.SaveChanges();
        (await FeePlans.CreateAsync(db, Admission(), Today, "Office")).error.Should().BeNull();   // Aarav: transport, registration, deposit
        foreach (var id in new[] { 2, 3 })
            (await FeePlans.CreateAsync(db, Admission() with { StudentId = id, AdmissionItemIds = null, TransportItemId = null }, Today, "Office")).error.Should().BeNull();
        Task<List<FeeCallRow>> Rows(DateTime? dueBy, params string[] keys) => FeeCallList.RowsAsync(db, Today, null, new FeeCallFilter(keys, dueBy));

        // Due by today (10 March): only Aarav's admission fees (billed today)
        var today = await Rows(Today);
        today.Should().ContainSingle().Which.Should().Match<FeeCallRow>(r => r.StudentId == Aarav && r.Total == 6000 && r.YearBalance == 206000);

        // Tuition due by 2 April (Term 1), both parents' numbers
        var rows = await Rows(new DateTime(2026, 4, 2), "Tuition");
        rows.Should().HaveCount(3);
        rows.Single(r => r.StudentId == Aarav).Should().Match<FeeCallRow>(r =>
            r.FatherPhone == "+919000000002" && r.MotherName == "Kavya Rao" && r.Total == 60000 && r.Due["Tuition"] == 60000 && r.Due.Count == 1);

        // One term only, the whole year; one admission fee only
        (await Rows(null, "Tuition:2")).Should().HaveCount(3).And.OnlyContain(r => r.Total == 45000);
        (await Rows(null, "item:Caution deposit")).Should().ContainSingle().Which.Total.Should().Be(5000);
        (await Rows(null, "Transport:1", "item:Registration fee")).Single().Total.Should().Be(25000 + 1000);

        var kinds = await FeeCallList.KindsAsync(db);
        kinds.Select(k => k.Key).Should().Equal("Tuition", "Transport", "item:Caution deposit", "item:Registration fee");
        kinds[0].Terms.Select(t => t.Name).Should().Equal("Term 1", "Term 2", "Term 3");
        FeeCallList.Describe(new FeeCallFilter(new[] { "Tuition:2", "item:Caution deposit" }, new DateTime(2026, 8, 30)), kinds)
            .Should().Be("Tuition fee (Term 2), Caution deposit — due by 30 Aug 2026");

        // Calling order: brothers and sisters (same parents) next to each other
        var order = FeeCallList.InCallingOrder(rows).Select(r => r.StudentId).ToList();
        Math.Abs(order.IndexOf(Aarav) - order.IndexOf(2)).Should().Be(1, "brothers and sisters are called together");
        FeeCallList.Excel(new CompanySettings { Country = "IN", LegalName = "Test School" }, rows, "Tuition fee — whole year").Should().NotBeEmpty();
    }

    private sealed class NoAudit : IAuditService
    {
        public Task LogAsync(string action, string entityType, string? entityId, string description, string username,
            int? userId = null, string? oldValues = null, string? newValues = null, string? ipAddress = null) => Task.CompletedTask;
    }

    [Fact]
    public async Task No_structure_or_class_fee_is_explained()
    {
        var db = Setup();
        var (_, error) = await FeePlans.CreateAsync(db, Admission() with { AcademicYearId = Year2 }, Today, "Office");
        error.Should().Contain("no fee structure for 2027-28");
        (_, error) = await FeePlans.CreateAsync(db, Admission() with { ClassId = 99 }, Today, "Office");
        error.Should().Contain("no tuition fee for this class");
        db.StudentFeePlans.Should().BeEmpty();
    }
}
