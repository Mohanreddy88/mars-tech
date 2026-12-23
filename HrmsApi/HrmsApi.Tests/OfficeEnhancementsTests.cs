using FluentAssertions;
using HrmsApi.Data;
using HrmsApi.Models;
using HrmsApi.Services;
using Microsoft.EntityFrameworkCore;

namespace HrmsApi.Tests;

/// <summary>
/// Class order by hand, staff Aadhaar, cheque numbers, fees paid in one go shown as one invoice, staff ID cards.
/// </summary>
public class OfficeEnhancementsTests
{
    private const string Secret = "test-secret-key-that-is-long-enough-123456";
    private const string Aadhaar = "234123412346";   // valid check digit
    private static readonly DateTime Today = new(2026, 3, 10);

    private static HrmsDbContext Db(string country = "IN", params string[] classes)
    {
        var db = new HrmsDbContext(new DbContextOptionsBuilder<HrmsDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        db.CompanySettings.Add(new CompanySettings { Id = CompanySettings.SingletonId, Country = country });
        foreach (var c in classes) db.SchoolClasses.Add(new SchoolClass { Name = c });
        db.SaveChanges();
        return db;
    }

    private static string[] Order(HrmsDbContext db) => db.SchoolClasses.OrderBy(c => c.SortOrder).Select(c => c.Name).ToArray();
    private static int IdOf(HrmsDbContext db, string name) => db.SchoolClasses.Single(c => c.Name == name).Id;

    // ── Class order ─────────────────────────────────────────────────

    [Fact]
    public void A_space_or_a_dash_before_the_section_makes_no_difference_to_the_order()
    {
        new[] { "10th-A", "Nursery-C", "Nursery B", "2nd A", "Nursery-A" }.OrderBy(n => n, ClassOrder.ByName)
            .Should().Equal("2nd A", "10th-A", "Nursery-A", "Nursery B", "Nursery-C");
    }

    [Fact]
    public async Task Indian_classes_follow_the_standards_and_sections_stay_beside_them()
    {
        var db = Db("IN", "10th", "1st", "2nd", "LKG", "Nursery", "UKG", "Art club");
        await ClassOrder.RenumberAsync(db);
        Order(db).Should().Equal("Nursery", "LKG", "UKG", "1st", "2nd", "10th", "Art club");

        db.SchoolClasses.AddRange(new SchoolClass { Name = "Nursery A" }, new SchoolClass { Name = "Nursery-B" });
        await db.SaveChangesAsync();
        await ClassOrder.RenumberAsync(db);
        Order(db).Take(4).Should().BeEquivalentTo("Nursery", "Nursery A", "Nursery-B", "LKG");
        Order(db)[3].Should().Be("LKG");
    }

    [Fact]
    public async Task Malaysian_classes_stay_in_name_order()
    {
        var db = Db("MY", "Toddlers", "Nursery", "Casa 10", "Casa 2");
        await ClassOrder.RenumberAsync(db);
        Order(db).Should().Equal("Casa 2", "Casa 10", "Nursery", "Toddlers");
    }

    [Fact]
    public async Task An_order_set_by_hand_is_kept_and_new_classes_join_their_standard()
    {
        var db = Db("IN", "Nursery", "LKG", "UKG", "1st");
        await ClassOrder.RenumberAsync(db);
        (await ClassOrder.ArrangeAsync(db, new[] { "1st", "Nursery", "LKG", "UKG" }.Select(n => IdOf(db, n)).ToList())).Should().BeTrue();
        await ClassOrder.RenumberAsync(db);
        Order(db).Should().Equal("1st", "Nursery", "LKG", "UKG");

        db.SchoolClasses.Add(new SchoolClass { Name = "Nursery-A" });
        await db.SaveChangesAsync();
        await ClassOrder.RenumberAsync(db);
        Order(db).Should().Equal("1st", "Nursery", "Nursery-A", "LKG", "UKG");

        await ClassOrder.PlaceAsync(db, IdOf(db, "UKG"), 0);
        Order(db)[0].Should().Be("UKG");
        await ClassOrder.PlaceAsync(db, IdOf(db, "UKG"), IdOf(db, "1st"));
        Order(db).Should().Equal("1st", "UKG", "Nursery", "Nursery-A", "LKG");

        (await ClassOrder.ArrangeAsync(db, new[] { IdOf(db, "LKG") })).Should().BeFalse("the list must hold every class");

        await ClassOrder.ResetAsync(db);
        Order(db).Should().Equal("Nursery", "Nursery-A", "LKG", "UKG", "1st");
    }

    // ── Staff Aadhaar ───────────────────────────────────────────────

    private static EmployeeRequest Staff(string type, string number) => new("Asha", "asha@school.in", "9876543210", null, "Teacher", Today, 20000, true, number, "", null, "", "", null, type, PhoneCountryCode: "+91", DateOfBirth: new(1990, 5, 1));

    [Fact]
    public void Aadhaar_is_checked_encrypted_and_shown_masked()
    {
        IndiaSchool.IsValidAadhaar(Aadhaar).Should().BeTrue();
        EmployeeIdentity.Check(Staff("Aadhaar", "2341 2341 234")).error.Should().Contain("12 digits");
        EmployeeIdentity.Check(Staff("Aadhaar", "234123412345")).error.Should().Contain("isn't valid");

        var (id, _, error) = EmployeeIdentity.Check(Staff("Aadhaar", "2341 2341 2346"));
        error.Should().BeNull();
        var emp = new Employee();
        EmployeeIdentity.Apply(emp, id!, Secret);
        emp.IcPassport.Should().Be("XXXX XXXX 2346");
        emp.IdCountry.Should().Be("India");
        emp.AadhaarEncrypted.Should().NotBeNullOrEmpty().And.NotContain(Aadhaar);
        SecretBox.TryDecrypt(emp.AadhaarEncrypted!, Secret, IndiaSchool.StaffAadhaarPurpose).Should().Be(Aadhaar);

        // Saved again with the masked number: unchanged
        var saved = emp.AadhaarEncrypted;
        var again = EmployeeIdentity.Check(Staff("Aadhaar", emp.IcPassport!), emp);
        again.error.Should().BeNull();
        EmployeeIdentity.Apply(emp, again.Item1!, Secret);
        emp.AadhaarEncrypted.Should().Be(saved);
        // …but a masked number is never accepted for someone who has none saved
        EmployeeIdentity.Check(Staff("Aadhaar", "XXXX XXXX 2346")).error.Should().NotBeNull();

        // PAN instead: the Aadhaar number goes
        EmployeeIdentity.Apply(emp, EmployeeIdentity.Check(Staff("PAN", "ABCPE1234F"), emp).Item1!, Secret);
        emp.AadhaarEncrypted.Should().BeNull();
        emp.IcPassport.Should().Be("ABCPE1234F");
    }

    // ── Cheque number ───────────────────────────────────────────────

    [Theory]
    [InlineData("012345", true)]
    [InlineData("12345", false)]
    [InlineData("1234567", false)]
    [InlineData("12345A", false)]
    [InlineData(null, false)]
    public async Task Indian_cheque_needs_its_six_digits(string? number, bool ok)
    {
        var db = await WithPlan();
        var first = db.FeeInvoices.OrderBy(i => i.Id).First();
        var (receipt, error) = await Pay(db, new[] { first.Id }, first.Total, "Cheque", number);
        if (ok) { error.Should().BeNull(); receipt.Should().NotBeNull(); }
        else error.Should().Contain("6 digits");
    }

    // ── Paid in one go = one invoice ────────────────────────────────

    private static async Task<HrmsDbContext> WithPlan()
    {
        var db = Db("IN", "1st");
        var classId = db.SchoolClasses.Single().Id;
        db.Students.Add(new Student { Id = 1, FullName = "Aarav Rao", ClassId = classId, IsActive = true });
        db.AcademicYears.Add(new AcademicYear { Id = 1, Name = "2026-27", StartDate = new(2026, 4, 1), EndDate = new(2027, 3, 31), IsCurrent = true });
        db.FeeStructures.Add(new FeeStructure
        {
            Id = 1, AcademicYearId = 1, Name = "Fees", Classes = { new FeeStructureClass { ClassId = classId, Amount = 100000 } },
            Items = { new FeeStructureItem { Id = 12, Kind = FeeStructureItem.OneTime, Name = "Registration fee", Amount = 1000 } },
            Terms =
            {
                new FeeStructureTerm { Category = FeeCategory.Tuition, TermNo = 1, Name = "Term 1", DueDate = new(2026, 4, 30), Percent = 60 },
                new FeeStructureTerm { Category = FeeCategory.Tuition, TermNo = 2, Name = "Term 2", DueDate = new(2026, 9, 30), Percent = 40 }
            }
        });
        await db.SaveChangesAsync();
        var (_, error) = await FeePlans.CreateAsync(db, new FeePlanInput(1, 1, classId, null, 0, null, null, null, null, new[] { 12 }), Today, "Office");
        error.Should().BeNull();
        return db;
    }

    private static Task<(FeeReceipt? receipt, string? error)> Pay(HrmsDbContext db, IReadOnlyList<int> ids, decimal amount, string method = "Cash", string? reference = null) =>
        FeeCollectionService.CollectAsync(db, 1, ids.ToArray(), new[] { new CollectedMoney(method, amount, reference) }, false, Today, "Office", null, Countries.India);

    [Fact]
    public async Task Everything_paid_with_one_receipt_is_one_invoice_until_the_receipt_is_cancelled()
    {
        var db = await WithPlan();
        var all = db.FeeInvoices.OrderBy(i => i.Year).ThenBy(i => i.Month).ThenBy(i => i.Id).ToList();
        all.Should().HaveCount(3);
        (await CombinedInvoices.OfAsync(db, all[0].Id)).Should().BeNull("nothing is paid yet");

        var (receipt, error) = await Pay(db, all.Select(i => i.Id).ToList(), 101000);
        error.Should().BeNull();

        var one = (await CombinedInvoices.OfAsync(db, all[2].Id))!.Value;
        one.Ids.Should().BeEquivalentTo(all.Select(i => i.Id));
        one.Invoice.InvoiceNo.Should().Be(all[0].InvoiceNo);
        one.Invoice.Total.Should().Be(101000);
        one.Invoice.Balance.Should().Be(0);
        one.Invoice.Status.Should().Be(FeeInvoice.Paid);
        one.Invoice.Payments.Should().ContainSingle().Which.Should().Match<FeePayment>(p => p.Amount == 101000 && p.ReceiptNo == receipt!.ReceiptNo);
        FeePdf.Invoice(new CompanySettings { Country = "IN" }, one.Invoice, new[] { "Ravi Rao" }).Should().NotBeEmpty();

        // The list shows one; a parent who was sent only one term keeps that one
        var raw = await db.FeeInvoices.AsNoTracking().ToListAsync();
        (await CombinedInvoices.CollapseAsync(db, raw, onlyComplete: true)).Should().ContainSingle();
        (await CombinedInvoices.CollapseAsync(db, raw.Take(1).ToList(), onlyComplete: true)).Single().Total.Should().Be(raw[0].Total);

        await FeeCollectionService.CancelAsync(db, receipt!.Id, "Mistake", "Office");
        (await CombinedInvoices.OfAsync(db, all[0].Id)).Should().BeNull();
        db.FeeInvoices.Count(i => i.Status == FeeInvoice.Unpaid).Should().Be(3);
    }

    [Fact]
    public async Task Terms_paid_separately_stay_separate()
    {
        var db = await WithPlan();
        foreach (var inv in db.FeeInvoices.ToList()) (await Pay(db, new[] { inv.Id }, inv.Total)).error.Should().BeNull();
        foreach (var inv in db.FeeInvoices.ToList()) (await CombinedInvoices.OfAsync(db, inv.Id)).Should().BeNull();
    }

    // ── One fee for a class and its sections ────────────────────────

    [Fact]
    public async Task A_new_section_has_the_fee_of_its_class()
    {
        var db = Db("IN", "Nursery-A", "Nursery-B", "Nursery C", "LKG-A", "LKG-B", "LKG-C", "Art club");
        var fees = new FeeStructure { Classes =
        {
            new FeeStructureClass { ClassId = IdOf(db, "Nursery-A"), Amount = 20000 }, new FeeStructureClass { ClassId = IdOf(db, "Nursery-B"), Amount = 20000 },
            new FeeStructureClass { ClassId = IdOf(db, "LKG-A"), Amount = 22000 }, new FeeStructureClass { ClassId = IdOf(db, "LKG-B"), Amount = 25000 }
        } };
        (await FeePlans.TuitionAsync(db, fees, IdOf(db, "Nursery-B"))).Should().Be(20000);
        (await FeePlans.TuitionAsync(db, fees, IdOf(db, "Nursery C"))).Should().Be(20000);
        (await FeePlans.TuitionAsync(db, fees, IdOf(db, "LKG-B"))).Should().Be(25000);
        (await FeePlans.TuitionAsync(db, fees, IdOf(db, "LKG-C"))).Should().BeNull("its sections pay different fees");
        (await FeePlans.TuitionAsync(db, fees, IdOf(db, "Art club"))).Should().BeNull();
    }

    // ── Staff ID cards ──────────────────────────────────────────────

    [Fact]
    public void Staff_id_cards_print_with_missing_details_and_many_pages()
    {
        var staff = Enumerable.Range(1, 12).Select(i => new StaffCard(new Employee
        {
            Name = i == 1 ? "Lakshmi Venkata Subrahmanya Annapurna Devi Chakravarthula" : $"Teacher {i}", EmployeeCode = $"EMP{i:000}",
            Designation = i % 2 == 0 ? "Mathematics Teacher" : "", Phone = i % 3 == 0 ? null! : "9876543210", PhoneCountryCode = "+91",
            JoinDate = new(2024, 6, 1), Department = new Department { Name = "Teaching" }
        }, null)).ToList();
        var pdf = StaffIdCardsPdf.Generate(new CompanySettings
        {
            LegalName = "Sloka High School", Country = "IN", Phone = "+91 40 1234 5678",
            Address = "Plot 12, Road No. 3, Banjara Hills, Hyderabad, Telangana 500034"
        }, staff);
        pdf.Should().NotBeEmpty();
        if (Environment.GetEnvironmentVariable("PDF_OUT") is { Length: > 0 } dir) File.WriteAllBytes(Path.Combine(dir, "staff-cards.pdf"), pdf);
    }
}
