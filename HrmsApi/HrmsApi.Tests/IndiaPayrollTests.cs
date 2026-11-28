using FluentAssertions;
using HrmsApi.Data;
using HrmsApi.Models;
using HrmsApi.Services;
using Microsoft.EntityFrameworkCore;

namespace HrmsApi.Tests;

/// <summary>
/// India payroll with the starting rates (FY 2025-26): PF 12% / 12% (EPS 8.33%) on Basic+DA up to
/// ₹15,000; ESI 0.75% / 3.25% when gross ≤ ₹21,000 (rounded up); Telangana PT ₹0 / ₹150 / ₹200;
/// TDS on the new regime (₹75,000 standard deduction, 87A rebate up to ₹12 lakh with marginal
/// relief, 4% cess), spread over the months left in the April–March year.
/// </summary>
public class IndiaPayrollTests
{
    private static readonly IndiaStatutoryRateSet Rates = IndiaStatutoryDefaults.Create();

    private static IndiaStatutoryResult Calc(decimal gross, decimal pfShare = 1, bool optOut = false, int? age = 30,
        int month = 4, decimal grossBefore = 0, decimal tdsBefore = 0, IndiaStatutoryRateSet? rates = null) =>
        IndiaPayroll.Calculate(rates ?? Rates, gross, pfShare, optOut, age, month, 2026, grossBefore, tdsBefore);

    [Fact]
    public void Pf_is_on_basic_plus_da_up_to_the_ceiling_with_eps_inside_the_employer_share()
    {
        var r = Calc(30000, pfShare: 0.5m);                                  // Basic + DA ₹15,000
        (r.PfWages, r.PfEmployee, r.PfEmployer, r.EpsEmployer, r.EpfEmployer).Should().Be((15000m, 1800m, 1800m, 1250m, 550m));

        var big = Calc(40000, pfShare: 0.625m);                              // Basic + DA ₹25,000 → capped
        (big.PfWages, big.PfEmployee).Should().Be((15000m, 1800m));
    }

    [Fact]
    public void Pf_on_actual_wages_keeps_pension_on_the_ceiling()
    {
        var actual = IndiaStatutoryDefaults.Create();
        actual.PfOnActualWages = true;
        var r = Calc(40000, pfShare: 0.625m, rates: actual);
        (r.PfWages, r.PfEmployee, r.PfEmployer, r.EpsEmployer).Should().Be((25000m, 3000m, 3000m, 1250m));
    }

    [Fact]
    public void No_pension_from_58_and_nothing_when_opted_out()
    {
        var old = Calc(30000, pfShare: 0.5m, age: 58);
        (old.PfEmployer, old.EpsEmployer, old.EpfEmployer).Should().Be((1800m, 0m, 1800m));

        var out_ = Calc(30000, optOut: true);
        (out_.PfWages, out_.PfEmployee, out_.PfEmployer).Should().Be((0m, 0m, 0m));
    }

    [Theory]
    [InlineData(18000, 135, 585, 150)]     // ESI covered; PT ₹150 (15,001–20,000)
    [InlineData(21000, 158, 683, 200)]     // 157.5 → 158, 682.5 → 683 (rounded up); PT ₹200
    [InlineData(21001, 0, 0, 200)]         // above the ESI limit
    [InlineData(15000, 113, 488, 0)]       // PT nil up to 15,000
    public void Esi_and_professional_tax(decimal gross, decimal esiEe, decimal esiEr, decimal pt)
    {
        var r = Calc(gross);
        (r.EsiEmployee, r.EsiEmployer, r.ProfessionalTax).Should().Be((esiEe, esiEr, pt));
    }

    [Theory]
    [InlineData(1200000, 0)]               // taxable 11.25 lakh: 87A rebate → nil
    [InlineData(1275000, 0)]               // taxable exactly 12 lakh → nil
    [InlineData(1300000, 26000)]           // taxable 12.25 lakh: marginal relief → 25,000 + 4% cess
    [InlineData(2000000, 192400)]          // taxable 19.25 lakh: 1,85,000 + 4% cess
    [InlineData(500000, 0)]
    public void Annual_tax_new_regime(decimal annualGross, decimal tax) =>
        IndiaPayroll.AnnualTax(Rates, annualGross).Should().Be(tax);

    [Fact]
    public void Tds_is_spread_over_the_months_left_in_the_financial_year()
    {
        // ₹1,66,667 a month from April: 20 lakh a year → ₹1,92,400 tax → about ₹16,033 a month
        var april = Calc(166666.67m, month: 4);
        april.Tds.Should().Be(Math.Round(april.AnnualTax / 12, 0, MidpointRounding.AwayFromZero));

        // In January (3 months left), after 9 months at ₹1,00,000 with ₹30,000 already deducted, salary rises to ₹2,00,000
        var jan = Calc(200000, month: 1, grossBefore: 900000, tdsBefore: 30000);
        jan.AnnualTax.Should().Be(IndiaPayroll.AnnualTax(Rates, 1500000));
        jan.Tds.Should().Be(Math.Round((jan.AnnualTax - 30000) / 3, 0, MidpointRounding.AwayFromZero));
    }

    [Theory]
    [InlineData(4, 2026, 12)]
    [InlineData(12, 2026, 4)]
    [InlineData(1, 2027, 3)]
    [InlineData(3, 2027, 1)]
    public void Financial_year_months_left(int month, int year, int left) =>
        IndiaPayroll.FinancialYear(month, year).monthsLeft.Should().Be(left);

    [Fact]
    public void Pan_is_an_indian_id_type()
    {
        EmployeeRequest Req(string pan) => new("Ravi", "ravi@school.test", "9876543210", null, "Teacher", DateTime.Today, 30000, true,
            pan, "", null, "", "", "Male", IdType: "PAN", PhoneCountryCode: "+91", DateOfBirth: new DateTime(1990, 1, 1));
        var (ok, _, _) = EmployeeIdentity.Check(Req("abcde1234f"));
        (ok!.IdType, ok.IdNumber, ok.IdCountry).Should().Be(("PAN", "ABCDE1234F", "India"));
        EmployeeIdentity.Check(Req("ABCD1234F")).error.Should().Contain("PAN");
    }

    // ── The payroll run for an Indian company ──

    [Fact]
    public async Task Payroll_for_an_indian_company_uses_pf_esi_pt_tds_and_a_six_day_week()
    {
        var db = new HrmsDbContext(new DbContextOptionsBuilder<HrmsDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        db.CompanySettings.Add(new CompanySettings { Id = 1, LegalName = "Sri Vidya", Country = "IN" });
        db.Employees.Add(new Employee { Id = 1, Name = "Ravi", Email = "r@s.test", Salary = 30000, PfBasicDa = 15000,
            JoinDate = new DateTime(2020, 1, 1), DateOfBirth = new DateTime(1990, 1, 1) });
        db.SaveChanges();

        var r = await new PayrollCalculationService(db).CalculatePayrollAsync(1, 11, 2026);

        r.StatutoryCountry.Should().Be("IN");
        (r.EpfAmount, r.EpfEmployerAmount, r.EpsEmployerAmount).Should().Be((1800m, 1800m, 1250m));   // PF
        (r.SocsoAmount, r.SocsoEmployerAmount).Should().Be((0m, 0m));                                  // ESI: above ₹21,000
        r.EisAmount.Should().Be(200);                                                                   // Professional tax
        r.TaxAmount.Should().Be(0);                                                                     // ₹3.6 lakh a year: no TDS
        r.NetSalary.Should().Be(30000 - 1800 - 200);
        r.WorkingDays.Should().Be(25);                                                                  // Nov 2026: 30 days − 5 Sundays
        db.IndiaStatutoryRateSets.Should().ContainSingle();                                             // starting rates saved
    }
}
