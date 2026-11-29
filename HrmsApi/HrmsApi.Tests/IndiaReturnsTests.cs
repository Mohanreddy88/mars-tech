using System.Text;
using FluentAssertions;
using HrmsApi.Data;
using HrmsApi.Models;
using HrmsApi.Services;
using Microsoft.EntityFrameworkCore;

namespace HrmsApi.Tests;

/// <summary>
/// Company work week (Mon–Fri / Mon–Sat, country default), India year-to-date (April–March) and the
/// monthly statutory returns (PF ECR, ESI, PT) built from saved payrolls.
/// </summary>
public class IndiaReturnsTests
{
    private static HrmsDbContext Db(string country = "IN", bool? saturday = null)
    {
        var db = new HrmsDbContext(new DbContextOptionsBuilder<HrmsDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        db.CompanySettings.Add(new CompanySettings { Id = 1, LegalName = "Sri Vidya", Country = country, SaturdayWorkday = saturday });
        db.SaveChanges();
        return db;
    }

    // ── Work week ──

    [Theory]
    [InlineData("MY", null, false)]   // Malaysia default: Mon–Fri (unchanged)
    [InlineData("IN", null, true)]    // India default: Mon–Sat
    [InlineData("IN", false, false)]  // Indian office on a 5-day week
    [InlineData("MY", true, true)]
    public void Work_week_follows_the_setting_or_the_country(string country, bool? saturday, bool works) =>
        WorkWeek.SaturdayWorks(new CompanySettings { Country = country, SaturdayWorkday = saturday }).Should().Be(works);

    [Fact]
    public void Sunday_is_never_a_workday()
    {
        var sunday = new DateTime(2026, 11, 29);
        WorkWeek.IsWorkday(sunday, true).Should().BeFalse();
        WorkWeek.IsWorkday(sunday.AddDays(-1), true).Should().BeTrue();
        WorkWeek.IsWorkday(sunday.AddDays(-1), false).Should().BeFalse();
    }

    [Fact]
    public async Task Payroll_working_days_use_a_five_day_week_when_the_indian_company_chooses_it()
    {
        var db = Db("IN", saturday: false);
        db.Employees.Add(new Employee { Id = 1, Name = "Ravi", Email = "r@s.test", Salary = 30000, JoinDate = new DateTime(2020, 1, 1) });
        db.SaveChanges();

        var r = await new PayrollCalculationService(db).CalculatePayrollAsync(1, 11, 2026);
        r.StatutoryCountry.Should().Be("IN");     // still Indian statutory rules
        r.WorkingDays.Should().Be(21);           // Nov 2026: 30 days − 5 Sundays − 4 Saturdays
    }

    // ── Year to date ──

    [Fact]
    public async Task India_year_to_date_counts_april_to_march()
    {
        var db = Db("IN");
        var emp = new Employee { Id = 1, Name = "Ravi", Email = "r@s.test", Salary = 1000, JoinDate = new DateTime(2020, 1, 1) };
        db.Employees.Add(emp);
        foreach (var (m, y) in new[] { (3, 2026), (4, 2026), (12, 2026), (1, 2027), (4, 2027) })
            db.Payrolls.Add(new Payroll { EmployeeId = 1, Month = m, Year = y, GrossIncome = 1000, NetSalary = 900, Status = "Processed" });
        db.SaveChanges();

        var ytd = await PayrollYtd.BuildAsync(db, emp, 2027, 1);
        Prop<string>(ytd, "periodLabel").Should().Be("FY 2026-27");
        Prop<decimal>(ytd, "ytdGrossIncome").Should().Be(3000);     // Apr 2026, Dec 2026, Jan 2027

        db.CompanySettings.Single().Country = "MY";
        db.SaveChanges();
        Prop<decimal>(await PayrollYtd.BuildAsync(db, emp, 2026, 4), "ytdGrossIncome").Should().Be(3000);   // Mar, Apr, Dec 2026
    }

    private static T Prop<T>(object o, string name) => (T)o.GetType().GetProperty(name)!.GetValue(o)!;

    // ── Returns ──

    private static async Task<HrmsDbContext> MonthWithPayrollsAsync()
    {
        var db = Db("IN");
        db.Employees.AddRange(
            new Employee { Id = 1, EmployeeCode = "E1", Name = "Ravi Kumar", Email = "a@s.test", Uan = "100200300400", EsiNumber = "1122334455" },
            new Employee { Id = 2, EmployeeCode = "E2", Name = "S. Lakshmi", Email = "b@s.test", Uan = null },
            new Employee { Id = 3, EmployeeCode = "E3", Name = "Anil", Email = "c@s.test", EsiNumber = "9988776655" });
        db.Payrolls.AddRange(
            // ESI covered, PF member, 2 unpaid days
            new Payroll { EmployeeId = 1, Month = 11, Year = 2026, StatutoryCountry = "IN", Status = "Approved",
                GrossIncome = 18000, LopDeduction = 1200, UnpaidLeaveDays = 2, PfWages = 15000, EpsWages = 15000,
                EpfAmount = 1800, EpfEmployerAmount = 1800, EpsEmployerAmount = 1250, EsiWages = 16800,
                SocsoAmount = 126, SocsoEmployerAmount = 546, EisAmount = 150 },
            // PF member without UAN, above ESI limit
            new Payroll { EmployeeId = 2, Month = 11, Year = 2026, StatutoryCountry = "IN", Status = "Draft",
                GrossIncome = 40000, PfWages = 15000, EpsWages = 15000, EpfAmount = 1800, EpfEmployerAmount = 1800,
                EpsEmployerAmount = 1250, EisAmount = 200 },
            // Not in PF, has an ESI number but is above the limit this month
            new Payroll { EmployeeId = 3, Month = 11, Year = 2026, StatutoryCountry = "IN", Status = "Processed",
                GrossIncome = 25000, EisAmount = 200 },
            // Rejected: left out
            new Payroll { EmployeeId = 3, Month = 11, Year = 2026, StatutoryCountry = "IN", Status = "Rejected", GrossIncome = 99999 });
        await db.SaveChangesAsync();
        return db;
    }

    [Fact]
    public async Task Pf_ecr_has_one_line_per_member_with_a_uan()
    {
        var db = await MonthWithPayrollsAsync();
        var r = await IndiaReturns.BuildAsync(db, 11, 2026);

        r.Pf.Should().HaveCount(2);
        var text = Encoding.UTF8.GetString(IndiaReturns.PfEcrText(r));
        text.Should().Be("100200300400#~#RAVI KUMAR#~#16800#~#15000#~#15000#~#15000#~#1800#~#1250#~#550#~#2#~#0\r\n");
        r.Warnings.Should().Contain(w => w.Contains("No UAN for S. Lakshmi"));
        r.Warnings.Should().Contain(w => w.Contains("not approved"));
    }

    [Fact]
    public async Task Esi_lists_covered_staff_and_ip_holders_out_of_coverage()
    {
        var db = await MonthWithPayrollsAsync();
        var r = await IndiaReturns.BuildAsync(db, 11, 2026);

        r.Esi.Should().HaveCount(2);
        var ravi = r.Esi.Single(x => x.EmployeeId == 1);
        (ravi.DaysPaid, ravi.Wages, ravi.EmployeeShare, ravi.EmployerShare, ravi.ReasonCode).Should().Be((28, 16800m, 126m, 546m, 0));
        var anil = r.Esi.Single(x => x.EmployeeId == 3);
        (anil.DaysPaid, anil.Wages, anil.ReasonCode).Should().Be((0, 0m, IndiaReturns.ReasonOutOfCoverage));

        IndiaReturns.EsiExcel(r, db.CompanySettings.Single()).Should().NotBeEmpty();
    }

    [Fact]
    public async Task Pt_summary_groups_staff_by_slab()
    {
        var db = await MonthWithPayrollsAsync();
        var r = await IndiaReturns.BuildAsync(db, 11, 2026);

        r.Pt.Should().HaveCount(3);
        r.PtSlabs.Select(s => (s.Rate, s.Employees)).Should().Equal((0m, 0), (150m, 1), (200m, 2));   // Telangana
        r.PtSlabs.Sum(s => s.Total).Should().Be(550);
        r.Warnings.Should().NotContain(w => w.Contains("don't match"));
        IndiaReturns.PtPdf(r, db.CompanySettings.Single()).Should().NotBeEmpty();
        IndiaReturns.PtExcel(r, db.CompanySettings.Single()).Should().NotBeEmpty();
    }
}
