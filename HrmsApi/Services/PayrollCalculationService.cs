using HrmsApi.Data;
using HrmsApi.Models;
using Microsoft.EntityFrameworkCore;

namespace HrmsApi.Services;

public class PayrollCalculationService : IPayrollCalculationService
{
    private readonly HrmsDbContext _db;

    private const decimal STANDARD_HOURS_PER_DAY = 8m;

    // EPF, SOCSO, EIS and PCB rates are not hard-coded: they come from the company's
    // StatutoryRateSets (Master → Statutory Rates), chosen by the payroll month.
    // See StatutoryCalculator for the formulas.

    public PayrollCalculationService(HrmsDbContext db)
    {
        _db = db;
    }

    // ── India (CompanySettings.Country "IN"): PF / ESI / PT / TDS, Monday–Saturday week ──

    private bool? _india;
    private bool _saturdayWorks;

    private async Task<bool> IsIndiaAsync() =>
        _india ??= Countries.For((await _db.CompanySettings.AsNoTracking().FirstOrDefaultAsync())?.Country).Code == Countries.IndiaCode;

    /// <summary>A working day of the week: Monday–Friday (Malaysia), Monday–Saturday (India).</summary>
    private bool IsWorkday(DateTime date) =>
        date.DayOfWeek != DayOfWeek.Sunday && (date.DayOfWeek != DayOfWeek.Saturday || _saturdayWorks);

    /// <summary>
    /// India: the statutory deductions on the earned gross (after unpaid leave), stored in the
    /// shared slots (EPF = PF, SOCSO = ESI, EIS = Professional Tax, PCB = TDS) so net pay,
    /// adjustments and totals work as for Malaysia.
    /// </summary>
    private async Task ApplyIndiaAsync(PayrollCalculationResult result, Employee employee, int month, int year)
    {
        var rates = await IndiaPayroll.RatesForMonthAsync(_db, month, year);
        var earned = Math.Max(0, result.GrossIncome - result.UnpaidLeaveDeduction);
        var pfShare = employee.PfBasicDa is > 0 && employee.Salary > 0 ? employee.PfBasicDa.Value / employee.Salary : 1m;

        // This financial year's earlier months (April onwards), for TDS
        var (fyStart, _) = IndiaPayroll.FinancialYear(month, year);
        var key = year * 12 + month;
        var earlier = await _db.Payrolls.AsNoTracking()
            .Where(p => p.EmployeeId == employee.Id && p.Status != "Rejected"
                        && p.Year * 12 + p.Month >= fyStart * 12 + 4 && p.Year * 12 + p.Month < key)
            .Select(p => new { p.GrossIncome, p.LopDeduction, p.TaxAmount }).ToListAsync();

        var s = IndiaPayroll.Calculate(rates, earned, pfShare, employee.PfOptOut,
            IndiaPayroll.AgeAt(employee.DateOfBirth, new DateTime(year, month, 1)), month, year,
            earlier.Sum(p => p.GrossIncome - (p.LopDeduction ?? 0)), earlier.Sum(p => p.TaxAmount));

        result.StatutoryCountry     = Countries.IndiaCode;
        result.StatutoryRateSetId   = rates.Id;
        result.StatutoryRateSetName = rates.Name;
        result.EpfEmployeeRate      = employee.PfOptOut ? 0 : rates.PfEmployeeRate;
        result.EpfEmployerRate      = employee.PfOptOut ? 0 : rates.PfEmployerRate;
        result.EpfAmount            = s.PfEmployee;
        result.EpfEmployerAmount    = s.PfEmployer;
        result.SocsoAmount          = s.EsiEmployee;
        result.SocsoEmployerAmount  = s.EsiEmployer;
        result.EisAmount            = s.ProfessionalTax;
        result.EisEmployerAmount    = 0;
        result.TaxAmount            = s.Tds;
        result.PfWages              = employee.PfOptOut ? null : s.PfWages;
        result.EpsWages             = employee.PfOptOut ? null : s.EpsWages;
        result.EpsEmployerAmount    = employee.PfOptOut ? null : s.EpsEmployer;
        result.EsiWages             = s.EsiWages;
        result.LopDeduction         = result.UnpaidLeaveDeduction;

        result.TotalDeductions = result.UnpaidLeaveDeduction + result.EpfAmount + result.SocsoAmount
                               + result.EisAmount + result.TaxAmount + result.ManualDeductions;
        result.NetSalary = result.GrossIncome - result.TotalDeductions;
    }

    public async Task<PayrollEligibilityResult> CheckEligibilityAsync(int employeeId, int month, int year)
    {
        var result = new PayrollEligibilityResult();
        var startDate = new DateTime(year, month, 1);
        var endDate = startDate.AddMonths(1).AddDays(-1);

        // Check if payroll already exists — warn but don't block (admin can regenerate)
        var existingPayroll = await _db.Payrolls
            .AnyAsync(p => p.EmployeeId == employeeId && p.Month == month && p.Year == year);

        if (existingPayroll)
        {
            result.Warnings.Add($"Payroll already exists for {new DateTime(year, month, 1):MMMM yyyy}. Generating will create a new record.");
        }

        // Check attendance periods (find periods that overlap with the month)
        var attendancePeriods = await _db.AttendancePeriods
            .Where(ap => ap.EmployeeId == employeeId
                      && ap.StartDate <= endDate
                      && ap.EndDate >= startDate)
            .ToListAsync();

        result.TotalAttendancePeriods = attendancePeriods.Count;
        result.ApprovedAttendancePeriods = attendancePeriods.Count(ap => ap.Status == "Approved");
        result.PendingAttendancePeriods = attendancePeriods.Count(ap => ap.Status == "Submitted");
        var draftAttendancePeriods = attendancePeriods.Count(ap => ap.Status == "Draft");
        var rejectedAttendancePeriods = attendancePeriods.Count(ap => ap.Status == "Rejected");

        if (result.TotalAttendancePeriods == 0)
        {
            result.Errors.Add("No attendance records found for this month. Please create and approve attendance before generating payroll.");
        }
        else if (result.ApprovedAttendancePeriods == 0)
        {
            // Has attendance but none approved
            if (result.PendingAttendancePeriods > 0)
            {
                result.Errors.Add($"Attendance not approved yet. Please go to 'Attendance Approval' page and approve {result.PendingAttendancePeriods} pending attendance period(s) before generating payroll.");
            }
            else if (draftAttendancePeriods > 0)
            {
                result.Errors.Add($"{draftAttendancePeriods} attendance period(s) are still in Draft status. Employee must submit them, then admin should approve in 'Attendance Approval' page.");
            }
            else if (rejectedAttendancePeriods > 0)
            {
                result.Errors.Add($"All {rejectedAttendancePeriods} attendance period(s) were rejected. Please review and resubmit attendance before generating payroll.");
            }
            else
            {
                result.Errors.Add("No approved attendance found. Please go to 'Attendance Approval' page to approve attendance before generating payroll.");
            }
        }
        else if (result.ApprovedAttendancePeriods < result.TotalAttendancePeriods)
        {
            // Has some approved but not all
            if (result.PendingAttendancePeriods > 0)
            {
                result.Errors.Add($"{result.PendingAttendancePeriods} attendance period(s) still pending approval. Please approve all attendance in 'Attendance Approval' page before generating payroll. ({result.ApprovedAttendancePeriods}/{result.TotalAttendancePeriods} approved)");
            }
            else
            {
                var unapprovedCount = result.TotalAttendancePeriods - result.ApprovedAttendancePeriods;
                result.Errors.Add($"{unapprovedCount} attendance period(s) not yet approved. Please approve all attendance before generating payroll. ({result.ApprovedAttendancePeriods}/{result.TotalAttendancePeriods} approved)");
            }
        }

        // Check leave requests
        var leaveRequests = await _db.LeaveRequests
            .Where(lr => lr.EmployeeId == employeeId
                      && lr.StartDate <= endDate
                      && lr.EndDate >= startDate)
            .ToListAsync();

        result.TotalLeaveRequests = leaveRequests.Count;
        result.PendingLeaveRequests = leaveRequests.Count(lr => lr.Status == "Pending");

        if (result.PendingLeaveRequests > 0)
        {
            result.Warnings.Add($"{result.PendingLeaveRequests} leave request(s) still pending - may affect calculation");
        }

        // India: the India rate set (the starting rates are saved the first time) — never the Malaysian one
        if (await IsIndiaAsync())
        {
            await IndiaPayroll.RatesForMonthAsync(_db, month, year);
        }
        else if (await StatutoryRates.ForMonthAsync(_db, month, year) is null)
        {
            result.Errors.Add($"No statutory rates (EPF, SOCSO, EIS, PCB) apply to {startDate:MMMM yyyy}. Add a rate set under Master → Statutory Rates that starts on or before this month.");
        }

        result.IsEligible = result.Errors.Count == 0;
        return result;
    }

    public async Task<PayrollCalculationResult> CalculatePayrollAsync(int employeeId, int month, int year)
    {
        var startDate = new DateTime(year, month, 1);
        var endDate = startDate.AddMonths(1).AddDays(-1);

        // Get employee details
        var employee = await _db.Employees.FindAsync(employeeId)
            ?? throw new KeyNotFoundException($"Employee {employeeId} not found");

        var result = new PayrollCalculationResult
        {
            EmployeeId = employeeId,
            EmployeeName = employee.Name,
            Month = month,
            Year = year,
            BasicSalary = employee.Salary
        };

        // Total calendar days in the month — used as divisor for daily rate
        var totalCalendarDays = DateTime.DaysInMonth(year, month);

        // ── Proration for new joiners ─────────────────────────────────────────────
        // If the employee's join date falls within this payroll month, salary is
        // prorated: ProratedSalary = FullSalary × (paidDays / totalCalendarDays)
        // "paidDays" = calendar days from join date to end of month (inclusive).
        var monthStart = new DateTime(year, month, 1);
        var monthEnd   = new DateTime(year, month, totalCalendarDays);
        result.TotalMonthDays = totalCalendarDays;

        if (employee.JoinDate.Year == year
            && employee.JoinDate.Month == month
            && employee.JoinDate.Day > 1)
        {
            var joinDay     = employee.JoinDate.Day;
            var paidDays    = totalCalendarDays - joinDay + 1;   // join day is inclusive
            var prorated    = Math.Round(employee.Salary * paidDays / totalCalendarDays, 2);

            result.IsProrated     = true;
            result.ProratedDays   = paidDays;
            result.ProratedSalary = prorated;
            result.BasicSalary    = prorated;   // downstream calculations use prorated salary
        }
        else
        {
            result.IsProrated     = false;
            result.ProratedDays   = totalCalendarDays;
            result.ProratedSalary = employee.Salary;
        }

        // Fetch public holidays for this month (national + any state)
        var publicHolidayDates = await _db.PublicHolidays
            .Where(h => h.Year == year && h.Date.Month == month)
            .Select(h => h.Date.Date)
            .ToListAsync();
        var publicHolidaySet = publicHolidayDates.ToHashSet();

        // Working days = weekdays excluding public holidays (for attendance tracking / ExpectedHours);
        // India: Monday to Saturday
        var india = await IsIndiaAsync();
        _saturdayWorks = india;
        var workingDays = 0;
        for (var date = startDate; date <= endDate; date = date.AddDays(1))
        {
            if (IsWorkday(date)
                && !publicHolidaySet.Contains(date.Date))
            {
                workingDays++;
            }
        }
        result.WorkingDays = workingDays;
        result.ExpectedHours = workingDays * STANDARD_HOURS_PER_DAY;

        // Daily rate = BasicSalary / total calendar days in month
        // Public holidays are paid — employees are not penalised for them
        result.DailyRate = employee.Salary / totalCalendarDays;

        // Get approved attendance periods (find periods that overlap with the month)
        var attendancePeriods = await _db.AttendancePeriods
            .Include(ap => ap.Days)
            .Where(ap => ap.EmployeeId == employeeId
                      && ap.StartDate <= endDate
                      && ap.EndDate >= startDate
                      && ap.Status == "Approved")
            .ToListAsync();

        // Calculate total hours worked
        decimal totalHours = 0;
        foreach (var period in attendancePeriods)
        {
            var hoursInPeriod = period.Days.Sum(d => d.Hours);
            totalHours += hoursInPeriod;

            result.AttendancePeriods.Add(new AttendancePeriodSummary
            {
                Id = period.Id,
                StartDate = period.StartDate,
                EndDate = period.EndDate,
                HoursWorked = hoursInPeriod,
                Status = period.Status
            });
        }
        result.AttendanceHours = totalHours;

        // Get leave requests (approved and pending)
        var leaveRequests = await _db.LeaveRequests
            .Include(lr => lr.LeaveType)
            .Where(lr => lr.EmployeeId == employeeId
                      && lr.StartDate <= endDate
                      && lr.EndDate >= startDate
                      && lr.Status != "Rejected" && lr.Status != "Cancelled")
            .ToListAsync();

        // Calculate paid and unpaid leave days
        int paidLeaveDays = 0;
        int unpaidLeaveDays = 0;

        foreach (var leave in leaveRequests)
        {
            var isPaid = leave.LeaveType.Code != "UL"; // UL = Unpaid Leave
            var leaveDaysInMonth = CalculateLeaveDaysInMonth(leave.StartDate, leave.EndDate, startDate, endDate, publicHolidaySet);

            if (isPaid)
            {
                paidLeaveDays += (int)Math.Ceiling(leaveDaysInMonth);
            }
            else
            {
                unpaidLeaveDays += (int)Math.Ceiling(leaveDaysInMonth);
            }

            result.LeaveRequests.Add(new LeaveRequestSummary
            {
                Id = leave.Id,
                LeaveType = leave.LeaveType.Name,
                LeaveTypeCode = leave.LeaveType.Code,
                StartDate = leave.StartDate,
                EndDate = leave.EndDate,
                TotalDays = leaveDaysInMonth,
                IsPaid = isPaid,
                DeductionAmount = 0 // Calculated below
            });
        }

        result.PaidLeaveDays = paidLeaveDays;
        result.UnpaidLeaveDays = unpaidLeaveDays;

        // Hourly rate derived from daily rate (kept for attendance-based calculations)
        result.HourlyRate = result.DailyRate / STANDARD_HOURS_PER_DAY;

        // Unpaid leave deduction = number of unpaid days × daily rate
        // (salary / total calendar days — public holidays are paid, so no deduction for them)
        result.UnpaidLeaveDeduction = unpaidLeaveDays * result.DailyRate;

        // Update leave request deductions
        foreach (var leaveSummary in result.LeaveRequests)
        {
            if (!leaveSummary.IsPaid)
            {
                leaveSummary.DeductionAmount = leaveSummary.TotalDays * result.DailyRate;
            }
        }

        // Calculate salary components
        result.Allowances = 0; // Can be added manually via adjustments
        result.ManualDeductions = 0; // Can be added manually via adjustments
        result.GrossIncome = result.BasicSalary + result.Allowances;

        if (india)
        {
            await ApplyIndiaAsync(result, employee, month, year);
            return result;
        }

        // Statutory deductions, using the rates in force for this month
        var rates = await StatutoryRates.ForMonthAsync(_db, month, year)
            ?? throw new InvalidOperationException(
                $"No statutory rates (EPF, SOCSO, EIS, PCB) apply to {startDate:MMMM yyyy}. " +
                "Add a rate set under Master → Statutory Rates that starts on or before this month.");

        var stat = StatutoryCalculator.Calculate(rates, result.BasicSalary,
                       employee.EpfEmployeeRateOverride, employee.EpfEmployerRateOverride);

        result.StatutoryRateSetId   = rates.Id;
        result.StatutoryRateSetName = rates.Name;
        result.EpfEmployeeRate      = stat.EpfEmployeeRate;
        result.EpfEmployerRate      = stat.EpfEmployerRate;
        result.EpfAmount            = stat.EpfEmployee;
        result.SocsoAmount          = stat.SocsoEmployee;
        result.EisAmount            = stat.EisEmployee;
        result.TaxAmount            = stat.Pcb;
        result.EpfEmployerAmount    = stat.EpfEmployer;
        result.SocsoEmployerAmount  = stat.SocsoEmployer;
        result.EisEmployerAmount    = stat.EisEmployer;

        result.TotalDeductions = result.UnpaidLeaveDeduction
                               + result.EpfAmount
                               + result.SocsoAmount
                               + result.EisAmount
                               + result.TaxAmount
                               + result.ManualDeductions;

        result.NetSalary = result.GrossIncome - result.TotalDeductions;

        return result;
    }

    private decimal CalculateLeaveDaysInMonth(DateTime leaveStart, DateTime leaveEnd,
        DateTime monthStart, DateTime monthEnd, HashSet<DateTime> publicHolidaySet)
    {
        var overlapStart = leaveStart > monthStart ? leaveStart : monthStart;
        var overlapEnd   = leaveEnd   < monthEnd   ? leaveEnd   : monthEnd;

        if (overlapStart > overlapEnd) return 0;

        // Count weekdays that are NOT public holidays
        // (a leave day on a public holiday doesn't consume a leave day)
        decimal days = 0;
        for (var date = overlapStart; date <= overlapEnd; date = date.AddDays(1))
        {
            if (IsWorkday(date)
                && !publicHolidaySet.Contains(date.Date))
            {
                days++;
            }
        }
        return days;
    }

    public async Task<Payroll> GeneratePayrollAsync(int employeeId, int month, int year, int createdById)
    {
        // Check eligibility first
        var eligibility = await CheckEligibilityAsync(employeeId, month, year);
        if (!eligibility.IsEligible)
        {
            throw new InvalidOperationException(
                $"Employee not eligible for payroll: {string.Join(", ", eligibility.Errors)}"
            );
        }

        // Calculate payroll
        var calculation = await CalculatePayrollAsync(employeeId, month, year);

        // Create payroll record
        var proratedNote = calculation.IsProrated
            ? $" | PRORATED: paid {calculation.ProratedDays}/{calculation.TotalMonthDays} days ({(calculation.StatutoryCountry == Countries.IndiaCode ? "Rs." : "RM")} {calculation.ProratedSalary:F2})"
            : string.Empty;

        var payroll = new Payroll
        {
            EmployeeId = employeeId,
            Month = month,
            Year = year,
            BasicSalary = calculation.BasicSalary,
            Allowances = calculation.Allowances,
            Deductions = calculation.UnpaidLeaveDeduction + calculation.ManualDeductions,
            EpfAmount = calculation.EpfAmount,
            SocsoAmount = calculation.SocsoAmount,
            EisAmount = calculation.EisAmount,
            TaxAmount = calculation.TaxAmount,
            EpfEmployerAmount = calculation.EpfEmployerAmount,
            SocsoEmployerAmount = calculation.SocsoEmployerAmount,
            EisEmployerAmount = calculation.EisEmployerAmount,
            StatutoryRateSetId = calculation.StatutoryRateSetId,
            StatutoryRateSetName = calculation.StatutoryRateSetName,
            EpfEmployeeRate = calculation.EpfEmployeeRate,
            StatutoryCountry = calculation.StatutoryCountry,
            PfWages = calculation.PfWages,
            EpsWages = calculation.EpsWages,
            EpsEmployerAmount = calculation.EpsEmployerAmount,
            EsiWages = calculation.EsiWages,
            LopDeduction = calculation.LopDeduction,
            EpfEmployerRate = calculation.EpfEmployerRate,
            GrossIncome = calculation.GrossIncome,
            NetSalary = calculation.NetSalary,
            Status = "Draft",
            AttendanceHours = calculation.AttendanceHours,
            ExpectedHours = calculation.ExpectedHours,
            PaidLeaveDays = calculation.PaidLeaveDays,
            UnpaidLeaveDays = calculation.UnpaidLeaveDays,
            IsProrated = calculation.IsProrated,
            ProratedDays = calculation.IsProrated ? calculation.ProratedDays : null,
            TotalMonthDays = calculation.TotalMonthDays,
            ProratedSalary = calculation.IsProrated ? calculation.ProratedSalary : null,
            GeneratedOn = DateTime.UtcNow,
            Remarks = $"Auto-generated from {calculation.AttendancePeriods.Count} attendance period(s) and {calculation.LeaveRequests.Count} leave request(s){proratedNote}"
        };

        // If a payroll already exists for this month, remove it before inserting the new one
        // (unique constraint on EmployeeId+Month+Year)
        var existing = await _db.Payrolls
            .Include(p => p.AttendancePeriods)
            .Include(p => p.LeaveRequests)
            .Include(p => p.Adjustments)
            .FirstOrDefaultAsync(p => p.EmployeeId == employeeId && p.Month == month && p.Year == year);

        if (existing != null)
        {
            _db.PayrollAttendancePeriods.RemoveRange(existing.AttendancePeriods);
            _db.PayrollLeaveRequests.RemoveRange(existing.LeaveRequests);
            _db.PayrollAdjustments.RemoveRange(existing.Adjustments);
            _db.Payrolls.Remove(existing);
            await _db.SaveChangesAsync();
        }

        _db.Payrolls.Add(payroll);
        await _db.SaveChangesAsync();

        // Link attendance periods
        foreach (var ap in calculation.AttendancePeriods)
        {
            _db.PayrollAttendancePeriods.Add(new PayrollAttendancePeriod
            {
                PayrollId = payroll.Id,
                AttendancePeriodId = ap.Id,
                HoursWorked = ap.HoursWorked
            });
        }

        // Link leave requests
        foreach (var lr in calculation.LeaveRequests)
        {
            _db.PayrollLeaveRequests.Add(new PayrollLeaveRequest
            {
                PayrollId = payroll.Id,
                LeaveRequestId = lr.Id,
                LeaveDays = lr.TotalDays,
                IsPaid = lr.IsPaid,
                DeductionAmount = lr.DeductionAmount
            });
        }

        await _db.SaveChangesAsync();

        return payroll;
    }

    public async Task<BulkPayrollGenerationResult> GenerateBulkPayrollAsync(
        List<int> employeeIds, int month, int year, int createdById)
    {
        var result = new BulkPayrollGenerationResult();

        foreach (var employeeId in employeeIds)
        {
            try
            {
                var payroll = await GeneratePayrollAsync(employeeId, month, year, createdById);
                result.GeneratedPayrollIds.Add(payroll.Id);
                result.SuccessCount++;
            }
            catch (Exception ex)
            {
                var employee = await _db.Employees.FindAsync(employeeId);
                result.Errors.Add(new PayrollGenerationError
                {
                    EmployeeId = employeeId,
                    EmployeeName = employee?.Name ?? $"ID {employeeId}",
                    ErrorMessage = ex.Message
                });
                result.FailureCount++;
            }
        }

        return result;
    }

    public async Task<Payroll> ApprovePayrollAsync(int payrollId, int approvedById, string? remarks = null)
    {
        var payroll = await _db.Payrolls.FindAsync(payrollId)
            ?? throw new KeyNotFoundException($"Payroll {payrollId} not found");

        if (payroll.Status == "Approved" || payroll.Status == "Processed")
        {
            throw new InvalidOperationException($"Payroll is already {payroll.Status}");
        }

        payroll.Status = "Approved";
        payroll.ApprovedBy = approvedById;
        payroll.ApprovedOn = DateTime.UtcNow;

        if (!string.IsNullOrWhiteSpace(remarks))
        {
            payroll.Remarks = (payroll.Remarks ?? "") + $"\nApproval: {remarks}";
        }

        await _db.SaveChangesAsync();
        return payroll;
    }

    public async Task<Payroll> RejectPayrollAsync(int payrollId, int rejectedById, string reason)
    {
        var payroll = await _db.Payrolls.FindAsync(payrollId)
            ?? throw new KeyNotFoundException($"Payroll {payrollId} not found");

        if (payroll.Status == "Processed")
        {
            throw new InvalidOperationException("Cannot reject a processed payroll");
        }

        payroll.Status = "Rejected";
        payroll.Remarks = (payroll.Remarks ?? "") + $"\nRejected by User {rejectedById}: {reason}";

        await _db.SaveChangesAsync();
        return payroll;
    }

    public async Task<Payroll> ProcessPayrollAsync(int payrollId, int processedById)
    {
        var payroll = await _db.Payrolls.FindAsync(payrollId)
            ?? throw new KeyNotFoundException($"Payroll {payrollId} not found");

        if (payroll.Status != "Approved")
        {
            throw new InvalidOperationException("Only approved payrolls can be processed");
        }

        payroll.Status = "Processed";
        payroll.ProcessedBy = processedById;
        payroll.ProcessedOn = DateTime.UtcNow;

        await _db.SaveChangesAsync();
        return payroll;
    }
}
