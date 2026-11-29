using HrmsApi.Data;
using HrmsApi.Models;
using Microsoft.EntityFrameworkCore;

namespace HrmsApi.Services;

/// <summary>
/// Year-to-date payroll totals for one employee (payslip pages). Malaysia: the calendar year.
/// India: the financial year April–March that contains the given month (the payslip PDF uses the same).
/// </summary>
public static class PayrollYtd
{
    public static async Task<object> BuildAsync(HrmsDbContext db, Employee employee, int year, int? month)
    {
        var india = Countries.For((await db.CompanySettings.AsNoTracking().FirstOrDefaultAsync())?.Country).Code
                    == Countries.IndiaCode;

        int fromKey, toKey;
        string label;
        if (india)
        {
            var (fy, _) = IndiaPayroll.FinancialYear(month ?? 4, year);
            fromKey = fy * 12 + 4;
            toKey   = (fy + 1) * 12 + 3;
            label   = $"FY {fy}-{(fy + 1) % 100:00}";
        }
        else
        {
            fromKey = year * 12 + 1;
            toKey   = year * 12 + 12;
            label   = year.ToString();
        }

        var payrolls = await db.Payrolls.AsNoTracking()
            .Where(p => p.EmployeeId == employee.Id
                        && p.Year * 12 + p.Month >= fromKey && p.Year * 12 + p.Month <= toKey)
            .OrderBy(p => p.Year).ThenBy(p => p.Month)
            .ToListAsync();

        return new
        {
            employeeId       = employee.Id,
            employeeName     = employee.Name,
            employeeCode     = employee.EmployeeCode,
            designation      = employee.Designation,
            departmentName   = employee.Department?.Name ?? "",
            year,
            periodLabel      = label,
            monthsProcessed  = payrolls.Count,
            ytdGrossIncome   = payrolls.Sum(p => p.GrossIncome),
            ytdBasicSalary   = payrolls.Sum(p => p.BasicSalary),
            ytdAllowances    = payrolls.Sum(p => p.Allowances),
            ytdDeductions    = payrolls.Sum(p => p.Deductions),
            ytdEpf           = payrolls.Sum(p => p.EpfAmount),
            ytdSocso         = payrolls.Sum(p => p.SocsoAmount),
            ytdEis           = payrolls.Sum(p => p.EisAmount),
            ytdTax           = payrolls.Sum(p => p.TaxAmount),
            ytdNetSalary     = payrolls.Sum(p => p.NetSalary),
            ytdPaidLeaveDays = payrolls.Sum(p => p.PaidLeaveDays ?? 0),
            ytdUnpaidLeaveDays = payrolls.Sum(p => p.UnpaidLeaveDays ?? 0),
            monthlyBreakdown = payrolls.Select(p => new
            {
                p.Id,
                p.Month,
                p.Year,
                monthName    = new DateTime(p.Year, p.Month, 1).ToString(india ? "MMM yyyy" : "MMMM"),
                p.GrossIncome,
                p.BasicSalary,
                p.Allowances,
                p.Deductions,
                p.EpfAmount,
                p.SocsoAmount,
                p.EisAmount,
                p.TaxAmount,
                p.NetSalary,
                p.Status,
                p.IsProrated,
                p.ProratedDays,
                p.TotalMonthDays
            }).ToList()
        };
    }
}
