using HrmsApi.Data;
using HrmsApi.Models;
using Microsoft.EntityFrameworkCore;

namespace HrmsApi.Services;

/// <summary>What one employee's month comes to under the Indian rules.</summary>
public sealed record IndiaStatutoryResult(
    decimal PfWages, decimal EpsWages, decimal PfEmployee, decimal PfEmployer, decimal EpsEmployer,
    decimal? EsiWages, decimal EsiEmployee, decimal EsiEmployer,
    decimal ProfessionalTax,
    decimal AnnualTax, decimal Tds)
{
    /// <summary>EPF part of the employer share (employer total minus pension).</summary>
    public decimal EpfEmployer => PfEmployer - EpsEmployer;
}

/// <summary>
/// Indian payroll deductions (CompanySettings.Country "IN"), from the rate set in force:
///   PF   — 12% of PF wages (Basic + DA) up to the ₹15,000 ceiling (or on actual wages); employer
///          12% of which 8.33% goes to pension (EPS, on at most the ceiling, none from age 58).
///   ESI  — 0.75% employee / 3.25% employer of gross when gross is at most ₹21,000 (rounded up).
///   PT   — the state's monthly slab on gross (Telangana: ₹0 / ₹150 / ₹200).
///   TDS  — new regime: (gross already paid this financial year + this month's gross for the rest of
///          the year) − standard deduction → slabs, 87A rebate with marginal relief, cess; minus the
///          TDS already deducted this year, spread over the months left (April–March).
/// Malaysian payroll never comes here.
/// </summary>
public static class IndiaPayroll
{
    /// <summary>The rate set in force for the month; the starting rates are saved the first time.</summary>
    public static async Task<IndiaStatutoryRateSet> RatesForMonthAsync(HrmsDbContext db, int month, int year)
    {
        if (!await db.IndiaStatutoryRateSets.AnyAsync())
        {
            db.IndiaStatutoryRateSets.Add(IndiaStatutoryDefaults.Create());
            await db.SaveChangesAsync();
        }
        var first = new DateTime(year, month, 1);
        return await db.IndiaStatutoryRateSets.AsNoTracking().Where(r => r.EffectiveFrom <= first)
                   .OrderByDescending(r => r.EffectiveFrom).FirstOrDefaultAsync()
               ?? await db.IndiaStatutoryRateSets.AsNoTracking().OrderBy(r => r.EffectiveFrom).FirstAsync();
    }

    /// <summary>The financial year (April–March) a month belongs to: its first month and how many months are left including this one.</summary>
    public static (int fyStartYear, int monthsLeft) FinancialYear(int month, int year)
    {
        var start = month >= 4 ? year : year - 1;
        var monthsLeft = month >= 4 ? 12 - (month - 4) : 4 - month;   // April → 12 … March → 1
        return (start, monthsLeft);
    }

    private static decimal Rupees(decimal v) => Math.Round(v, 0, MidpointRounding.AwayFromZero);

    /// <summary>Annual income tax (new regime) on annual gross salary: standard deduction, slabs, 87A rebate with marginal relief, cess.</summary>
    public static decimal AnnualTax(IndiaStatutoryRateSet r, decimal annualGross)
    {
        var taxable = Math.Max(0, annualGross - r.TdsStandardDeduction);
        decimal tax = 0, lower = 0;
        foreach (var b in r.GetTdsBands().OrderBy(b => b.UpTo ?? decimal.MaxValue))
        {
            var upper = b.UpTo ?? decimal.MaxValue;
            if (taxable > lower) tax += (Math.Min(taxable, upper) - lower) * b.Rate / 100;
            lower = upper;
            if (taxable <= upper) break;
        }
        if (taxable <= r.TdsRebateLimit) tax = Math.Max(0, tax - r.TdsRebateMax);
        else tax = Math.Min(tax, taxable - r.TdsRebateLimit);   // marginal relief just above the rebate limit
        return Rupees(tax * (1 + r.TdsCessRate / 100));
    }

    /// <summary>
    /// The month's deductions. <paramref name="earnedGross"/>: gross after unpaid leave;
    /// <paramref name="pfShare"/>: the part of it that is Basic + DA (0–1);
    /// <paramref name="grossEarlierThisYear"/> / <paramref name="tdsEarlierThisYear"/>: from this financial year's earlier payrolls.
    /// </summary>
    public static IndiaStatutoryResult Calculate(IndiaStatutoryRateSet r, decimal earnedGross, decimal pfShare, bool pfOptOut,
        int? ageAtMonthStart, int month, int year, decimal grossEarlierThisYear, decimal tdsEarlierThisYear)
    {
        // PF
        decimal pfWages = 0, epsWages = 0, pfEe = 0, pfEr = 0, eps = 0;
        if (!pfOptOut)
        {
            var basicDa = Rupees(earnedGross * Math.Clamp(pfShare, 0, 1));
            var capped = Math.Min(basicDa, r.PfWageCeiling);
            pfWages = r.PfOnActualWages ? basicDa : capped;
            epsWages = ageAtMonthStart >= r.EpsAgeLimit ? 0 : capped;
            pfEe = Rupees(pfWages * r.PfEmployeeRate / 100);
            pfEr = Rupees(pfWages * r.PfEmployerRate / 100);
            eps = Math.Min(pfEr, Rupees(epsWages * r.EpsRate / 100));
        }

        // ESI: covered when gross is within the limit; contributions rounded up to the next rupee
        decimal? esiWages = earnedGross > 0 && earnedGross <= r.EsiWageLimit ? earnedGross : null;
        var esiEe = esiWages == null ? 0 : Math.Ceiling(esiWages.Value * r.EsiEmployeeRate / 100);
        var esiEr = esiWages == null ? 0 : Math.Ceiling(esiWages.Value * r.EsiEmployerRate / 100);

        // Professional tax: the slab the month's gross falls in
        var pt = earnedGross <= 0 ? 0
            : r.GetPtSlabs().OrderBy(s => s.UpTo ?? decimal.MaxValue).FirstOrDefault(s => s.UpTo == null || earnedGross <= s.UpTo)?.Amount ?? 0;

        // TDS: the year's tax on projected salary, less what's already deducted, over the months left
        var (_, monthsLeft) = FinancialYear(month, year);
        var annualTax = AnnualTax(r, grossEarlierThisYear + earnedGross * monthsLeft);
        var tds = Math.Max(0, Rupees((annualTax - tdsEarlierThisYear) / monthsLeft));

        return new IndiaStatutoryResult(pfWages, epsWages, pfEe, pfEr, eps, esiWages, esiEe, esiEr, pt, annualTax, tds);
    }

    /// <summary>Age in whole years at a date.</summary>
    public static int? AgeAt(DateTime? birth, DateTime at)
    {
        if (birth == null) return null;
        var age = at.Year - birth.Value.Year;
        if (birth.Value.Date > at.AddYears(-age)) age--;
        return age;
    }
}
