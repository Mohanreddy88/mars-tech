using HrmsApi.Data;
using HrmsApi.Models;
using HrmsApi.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace HrmsApi.Controllers;

/// <summary>
/// The school admin's dashboard (web Dashboard and mobile Home when school features are on), in one call:
/// today at a glance, what needs the admin, fees, attendance, the latest exam (India) and the side panel.
/// Dates follow the company's own clock (<see cref="SchoolClock"/>).
/// </summary>
[ApiController]
[Route("api/school/dashboard")]
[Authorize(Roles = UserAccess.Admin)]
[RequiresSchoolFeatures]
[BranchAdminAllowed]   // school groups: branch admins use this (data limited to their branch)
public class SchoolDashboardController : ControllerBase
{
    private readonly HrmsDbContext _db;
    private readonly ICompanySettingsService _settings;

    public SchoolDashboardController(HrmsDbContext db, ICompanySettingsService settings)
    {
        _db = db; _settings = settings;
    }

    /// <summary>GET /api/school/dashboard</summary>
    [HttpGet]
    public async Task<IActionResult> Get()
    {
        var today = SchoolClock.Today;
        var monthStart = new DateTime(today.Year, today.Month, 1);
        var settings = await _settings.GetAsync();
        var india = Countries.For(settings.Country).Code == Countries.IndiaCode;

        var classes = await _db.SchoolClasses.AsNoTracking().Where(c => c.IsActive)
            .OrderBy(c => c.SortOrder).ThenBy(c => c.Name).Select(c => new { c.Id, c.Name }).ToListAsync();
        var className = classes.ToDictionary(c => c.Id, c => c.Name);
        var students = await _db.Students.AsNoTracking().Where(s => s.IsActive)
            .Select(s => new { s.Id, s.FullName, s.ClassId, s.DateOfBirth, s.JoinedOn, s.CreatedAt, s.BranchId }).ToListAsync();
        var studentIds = students.Select(s => s.Id).ToList();
        string ClassOf(int? id) => id != null && className.TryGetValue(id.Value, out var n) ? n : "No class";

        // ── Today: children ──
        var todayAtt = await _db.StudentAttendance.AsNoTracking()
            .Where(a => a.Date == today && studentIds.Contains(a.StudentId))
            .Select(a => new { a.StudentId, a.Status, a.AbsenceReason, a.IsLate }).ToListAsync();
        var presentIds = todayAtt.Where(a => a.Status == StudentAttendance.Present).Select(a => a.StudentId).ToHashSet();
        var absentRows = todayAtt.Where(a => a.Status == StudentAttendance.Absent).ToList();

        var absenceNotes = await _db.ParentNotes.AsNoTracking()
            .Where(n => n.Kind == ParentNote.Absence && n.CancelledAt == null && n.FromDate <= today && n.ToDate >= today)
            .Select(n => new { n.StudentId, n.Message, n.SeenAt }).ToListAsync();
        var noteFor = absenceNotes.GroupBy(n => n.StudentId).ToDictionary(g => g.Key, g => g.First().Message);

        var byStudent = students.ToDictionary(s => s.Id);
        var absentToday = absentRows
            .Where(a => byStudent.ContainsKey(a.StudentId))
            .Select(a => new
            {
                studentId = a.StudentId,
                name = byStudent[a.StudentId].FullName,
                className = ClassOf(byStudent[a.StudentId].ClassId),
                reason = a.AbsenceReason ?? (noteFor.TryGetValue(a.StudentId, out var m) ? m : null)
            })
            .OrderBy(a => a.className).ThenBy(a => a.name).Take(30).ToList();

        var todayByClass = classes.Select(c =>
        {
            var ids = students.Where(s => s.ClassId == c.Id).Select(s => s.Id).ToList();
            return new { classId = c.Id, className = c.Name, total = ids.Count, present = ids.Count(presentIds.Contains) };
        }).Where(c => c.total > 0).ToList();

        // ── Today: staff ──
        // School groups: staff of the branch picked at the top (or every branch)
        var branch = _db.BranchFilter;
        var activeStaff = await _db.Employees.CountAsync(e => e.IsActive && (branch == null || e.BranchId == branch));
        var staffPresent = await _db.Attendances.CountAsync(a => a.Date == today && (a.Status == "Present" || a.Status == "HalfDay") && (branch == null || a.Employee.BranchId == branch));
        var staffOnLeave = await _db.LeaveRequests.CountAsync(l => l.Status == "Approved" && l.StartDate <= today && l.EndDate >= today && (branch == null || l.Employee.BranchId == branch));

        // ── Fees ──
        var invoices = _db.FeeInvoices.AsNoTracking().Where(i => i.Status != FeeInvoice.Void);
        var billedThisMonth = await invoices.Where(i => i.Year == today.Year && i.Month == today.Month).SumAsync(i => (decimal?)i.Total) ?? 0;
        var collectedThisMonth = await _db.FeePayments.AsNoTracking()
            .Where(p => p.PaidOn >= monthStart && p.PaidOn < monthStart.AddMonths(1)).SumAsync(p => (decimal?)p.Amount) ?? 0;
        var overdueRows = await invoices
            .Where(i => i.Status != FeeInvoice.Paid && i.DueDate < today && i.Total > i.AmountPaid)
            .Select(i => new { i.StudentId, Balance = i.Total - i.AmountPaid })
            .ToListAsync();
        var topOverdue = overdueRows.GroupBy(r => r.StudentId)
            .Select(g => new { g.Key, amount = g.Sum(r => r.Balance), invoices = g.Count() })
            .OrderByDescending(g => g.amount).Take(10)
            .Select(g => new
            {
                studentId = g.Key,
                name = byStudent.TryGetValue(g.Key, out var s) ? s.FullName : "Former student",
                className = byStudent.TryGetValue(g.Key, out var s2) ? ClassOf(s2.ClassId) : "",
                g.amount,
                g.invoices
            }).ToList();

        // Months of the current academic year (India) or the last 12 months
        var year = await _db.AcademicYears.AsNoTracking().FirstOrDefaultAsync(y => y.IsCurrent);
        var firstMonth = year != null && year.StartDate <= today
            ? new DateTime(year.StartDate.Year, year.StartDate.Month, 1)
            : monthStart.AddMonths(-11);
        var months = new List<DateTime>();
        for (var m = firstMonth; m <= monthStart && months.Count < 12; m = m.AddMonths(1)) months.Add(m);
        var fromYm = firstMonth.Year * 100 + firstMonth.Month;
        var billedByMonth = await invoices
            .Where(i => i.Year * 100 + i.Month >= fromYm)
            .GroupBy(i => new { i.Year, i.Month })
            .Select(g => new { g.Key.Year, g.Key.Month, Total = g.Sum(i => i.Total) }).ToListAsync();
        var paidByMonth = await _db.FeePayments.AsNoTracking()
            .Where(p => p.PaidOn >= firstMonth)
            .GroupBy(p => new { p.PaidOn.Year, p.PaidOn.Month })
            .Select(g => new { g.Key.Year, g.Key.Month, Total = g.Sum(p => p.Amount) }).ToListAsync();
        var feeMonths = months.Select(m => new
        {
            month = $"{m:yyyy-MM}",
            billed = billedByMonth.Where(b => b.Year == m.Year && b.Month == m.Month).Sum(b => b.Total),
            collected = paidByMonth.Where(b => b.Year == m.Year && b.Month == m.Month).Sum(b => b.Total)
        }).ToList();

        // Collection % by class over the same months
        var classFees = await invoices
            .Where(i => i.Year * 100 + i.Month >= fromYm && i.Student.ClassId != null)
            .GroupBy(i => i.Student.ClassId!.Value)
            .Select(g => new { ClassId = g.Key, Billed = g.Sum(i => i.Total), Paid = g.Sum(i => i.AmountPaid) }).ToListAsync();
        var feesByClass = classFees.Where(c => className.ContainsKey(c.ClassId) && c.Billed > 0)
            .Select(c => new { classId = c.ClassId, className = className[c.ClassId], billed = c.Billed, paid = c.Paid,
                percent = Math.Round(c.Paid * 100 / c.Billed, 1) })
            .OrderBy(c => c.percent).ToList();

        // ── Attendance: the last 30 days the school took attendance ──
        var from30 = today.AddDays(-30);
        var trend = (await _db.StudentAttendance.AsNoTracking()
                .Where(a => a.Date > from30 && a.Date <= today)
                .GroupBy(a => a.Date)
                .Select(g => new { Date = g.Key, Present = g.Count(a => a.Status == StudentAttendance.Present), Marked = g.Count() })
                .ToListAsync())
            .OrderBy(d => d.Date)
            .Select(d => new { date = $"{d.Date:yyyy-MM-dd}", d.Present, d.Marked,
                percent = students.Count == 0 ? 0 : Math.Round(d.Present * 100m / students.Count, 1) })
            .ToList();

        // ── Needs you ──
        var needs = new
        {
            feeClaims = await _db.FeePaymentClaims.CountAsync(c => c.Status == FeePaymentClaim.Pending),
            pickupPeople = await _db.PickupPeople.CountAsync(p => p.Status == PickupPerson.Pending),
            leaveRequests = await _db.LeaveRequests.CountAsync(l => l.Status == "Pending" && (branch == null || l.Employee.BranchId == branch)),
            absenceNotesUnseen = absenceNotes.Count(n => n.SeenAt == null),
            absenceNotesToday = absenceNotes.Count
        };

        // ── Side panel ──
        bool BirthdayToday(DateTime? dob) => dob != null && dob.Value.Month == today.Month &&
            (dob.Value.Day == today.Day || (dob.Value.Day == 29 && dob.Value.Month == 2 && today.Day == 28 && !DateTime.IsLeapYear(today.Year)));
        var staffBirthdays = (await _db.Employees.AsNoTracking().Where(e => e.IsActive && e.DateOfBirth != null && (branch == null || e.BranchId == branch))
                .Select(e => new { e.Name, e.DateOfBirth }).ToListAsync())
            .Where(e => BirthdayToday(e.DateOfBirth)).Select(e => new { name = e.Name, kind = "Staff" });
        var birthdays = students.Where(s => BirthdayToday(s.DateOfBirth))
            .Select(s => new { name = s.FullName, kind = ClassOf(s.ClassId) })
            .Concat(staffBirthdays).Take(15).ToList();
        var holidays = await _db.PublicHolidays.AsNoTracking().Where(h => h.Date >= today)
            .OrderBy(h => h.Date).Take(4).Select(h => new { h.Name, date = h.Date }).ToListAsync();
        var announcements = await _db.Announcements.AsNoTracking().OrderByDescending(a => a.CreatedAt).Take(3)
            .Select(a => new { a.Id, a.Title, a.CreatedAt, a.CreatedByName }).ToListAsync();

        // ── Dashboard tiles: today's receipts, admissions this year, notices this month ──
        var todayPayments = await _db.FeePayments.AsNoTracking()
            .Where(p => p.PaidOn >= today && p.PaidOn < today.AddDays(1)).Select(p => p.Amount).ToListAsync();
        var admissionsFrom = year != null && year.StartDate <= today ? year.StartDate : new DateTime(today.Year, 1, 1);
        var noticesThisMonth = await _db.Announcements.CountAsync(a => a.CreatedAt >= monthStart);

        return Ok(new
        {
            today = $"{today:yyyy-MM-dd}",
            academicYear = year?.Name,
            classes = classes.Count,
            collectedToday = todayPayments.Sum(),
            receiptsToday = todayPayments.Count,
            admissionsThisYear = students.Count(s => (s.JoinedOn ?? s.CreatedAt) >= admissionsFrom),
            admissionsFrom = $"{admissionsFrom:yyyy-MM-dd}",
            noticesThisMonth,
            students = new
            {
                total = students.Count,
                newThisMonth = students.Count(s => (s.JoinedOn ?? s.CreatedAt) >= monthStart),
                present = presentIds.Count,
                absent = absentRows.Count,
                late = todayAtt.Count(a => a.IsLate),
                marked = todayAtt.Count
            },
            staff = new { total = activeStaff, present = staffPresent, onLeave = staffOnLeave },
            fees = new
            {
                billedThisMonth, collectedThisMonth,
                overdue = overdueRows.Sum(r => r.Balance),
                overdueStudents = overdueRows.Select(r => r.StudentId).Distinct().Count(),
                months = feeMonths, byClass = feesByClass, topOverdue
            },
            attendance = new { trend, byClass = todayByClass, absentToday },
            needs,
            exams = india ? await LatestExamAsync(students.ToDictionary(s => s.Id, s => (s.FullName, s.ClassId)), className) : null,
            birthdays, holidays, announcements,
            // School groups, head office on "All branches": the branches side by side (null otherwise)
            branches = await CompareBranchesAsync(today, monthStart, fromYm, students.Select(s => (s.Id, s.BranchId)).ToList(), presentIds, india)
        });
    }

    /// <summary>
    /// School groups: each branch side by side for the head office on "All branches" — children,
    /// present today, staff, fees this month, collection over the session, overdue, attendance over
    /// the last 30 days and (India) the latest exam's pass %. Null for one branch or a branch view.
    /// </summary>
    private async Task<object?> CompareBranchesAsync(DateTime today, DateTime monthStart, int fromYm,
        List<(int Id, int? BranchId)> students, HashSet<int> presentIds, bool india)
    {
        if (_db.BranchFilter != null) return null;
        var branches = await _db.Branches.AsNoTracking().Where(b => b.IsActive)
            .OrderBy(b => b.SortOrder).ThenBy(b => b.Name).Select(b => new { b.Id, b.Name }).ToListAsync();
        if (branches.Count < 2) return null;

        var inv = _db.FeeInvoices.AsNoTracking().Where(i => i.Status != FeeInvoice.Void);
        var billed = await inv.Where(i => i.Year == today.Year && i.Month == today.Month)
            .GroupBy(i => i.Student.BranchId).Select(g => new { g.Key, Total = g.Sum(i => i.Total) }).ToListAsync();
        var paid = await _db.FeePayments.AsNoTracking().Where(p => p.PaidOn >= monthStart && p.PaidOn < monthStart.AddMonths(1))
            .GroupBy(p => p.Invoice.Student.BranchId).Select(g => new { g.Key, Total = g.Sum(p => p.Amount) }).ToListAsync();
        var session = await inv.Where(i => i.Year * 100 + i.Month >= fromYm)
            .GroupBy(i => i.Student.BranchId).Select(g => new { g.Key, Billed = g.Sum(i => i.Total), Paid = g.Sum(i => i.AmountPaid) }).ToListAsync();
        var overdue = await inv.Where(i => i.Status != FeeInvoice.Paid && i.DueDate < today && i.Total > i.AmountPaid)
            .GroupBy(i => i.Student.BranchId).Select(g => new { g.Key, Total = g.Sum(i => i.Total - i.AmountPaid) }).ToListAsync();
        var staff = await _db.Employees.Where(e => e.IsActive && e.BranchId != null)
            .GroupBy(e => e.BranchId).Select(g => new { g.Key, Count = g.Count() }).ToListAsync();
        var from30 = today.AddDays(-30);
        var attendance = await _db.StudentAttendance.AsNoTracking().Where(a => a.Date > from30 && a.Date <= today)
            .GroupBy(a => a.Student.BranchId)
            .Select(g => new { g.Key, Present = g.Count(a => a.Status == StudentAttendance.Present), Marked = g.Count() }).ToListAsync();

        // India: pass % of the latest exam with marks, per branch
        var pass = new Dictionary<int, decimal>();
        string? examName = null;
        if (india)
        {
            var examId = await _db.ExamMarks.AsNoTracking().OrderByDescending(m => m.UpdatedAt).Select(m => (int?)m.ExamId).FirstOrDefaultAsync();
            var exam = examId == null ? null : await _db.Exams.AsNoTracking().FirstOrDefaultAsync(e => e.Id == examId);
            if (exam is { MaxMarks: > 0 })
            {
                examName = exam.Name;
                var scale = await ExamResults.ScaleAsync(_db);
                var passMark = (await _settings.GetAsync()).ExamPassPercent;   // the school's pass mark (35% by default)
                var branchOf = students.ToDictionary(s => s.Id, s => s.BranchId);
                var percents = (await _db.ExamMarks.AsNoTracking().Where(m => m.ExamId == exam.Id && !m.IsAbsent && m.Marks != null)
                        .Select(m => new { m.StudentId, Marks = m.Marks!.Value, Max = exam.MaxMarks * m.Subject.MaxPercent / 100m }).ToListAsync())
                    .Where(m => branchOf.ContainsKey(m.StudentId))
                    .GroupBy(m => m.StudentId)
                    .Select(g => (Branch: branchOf[g.Key], Percent: g.Sum(m => m.Marks) * 100 / g.Sum(m => m.Max)));
                foreach (var g in percents.Where(p => p.Branch != null).GroupBy(p => p.Branch!.Value))
                    pass[g.Key] = Math.Round(g.Count(p => p.Percent >= passMark) * 100m / g.Count(), 1);
            }
        }

        static decimal? Pct(decimal part, decimal whole) => whole > 0 ? Math.Round(part * 100 / whole, 1) : null;
        return new
        {
            examName,
            rows = branches.Select(b =>
            {
                var s = session.FirstOrDefault(x => x.Key == b.Id);
                var a = attendance.FirstOrDefault(x => x.Key == b.Id);
                return new
                {
                    branchId = b.Id,
                    name = b.Name,
                    students = students.Count(x => x.BranchId == b.Id),
                    presentToday = students.Count(x => x.BranchId == b.Id && presentIds.Contains(x.Id)),
                    staff = staff.FirstOrDefault(x => x.Key == b.Id)?.Count ?? 0,
                    billedThisMonth = billed.FirstOrDefault(x => x.Key == b.Id)?.Total ?? 0,
                    collectedThisMonth = paid.FirstOrDefault(x => x.Key == b.Id)?.Total ?? 0,
                    collectionPercent = s == null ? null : Pct(s.Paid, s.Billed),
                    overdue = overdue.FirstOrDefault(x => x.Key == b.Id)?.Total ?? 0,
                    attendancePercent = a == null ? null : Pct(a.Present, a.Marked),
                    examPassPercent = pass.TryGetValue(b.Id, out var p) ? p : (decimal?)null
                };
            }).ToList()
        };
    }

    /// <summary>
    /// The latest exam that has marks: pass %, average per class, the spread of grades, the top 5
    /// children and the weakest subjects. Pass = the school's pass mark (CompanySettings.ExamPassPercent, 35% by default).
    /// </summary>
    private async Task<object?> LatestExamAsync(Dictionary<int, (string Name, int? ClassId)> students, Dictionary<int, string> className)
    {
        var examId = await _db.ExamMarks.AsNoTracking()
            .OrderByDescending(m => m.UpdatedAt).Select(m => (int?)m.ExamId).FirstOrDefaultAsync();
        if (examId == null) return new { hasMarks = false };

        var exam = await _db.Exams.AsNoTracking().FirstAsync(e => e.Id == examId);
        var marks = await _db.ExamMarks.AsNoTracking().Where(m => m.ExamId == examId && !m.IsAbsent && m.Marks != null)
            .Select(m => new { m.StudentId, m.SubjectId, Marks = m.Marks!.Value, Subject = m.Subject.Name,
                Max = exam.MaxMarks * m.Subject.MaxPercent / 100m }).ToListAsync();
        if (marks.Count == 0 || exam.MaxMarks <= 0) return new { hasMarks = false };

        var scale = await ExamResults.ScaleAsync(_db);
        var passMark = (await _settings.GetAsync()).ExamPassPercent;   // the school's pass mark (35% by default)

        var perStudent = marks.Where(m => students.ContainsKey(m.StudentId)).GroupBy(m => m.StudentId)
            .Select(g => new
            {
                StudentId = g.Key,
                students[g.Key].Name,
                students[g.Key].ClassId,
                Percent = Math.Round(g.Sum(m => m.Marks) * 100 / g.Sum(m => m.Max), 1)
            }).ToList();
        if (perStudent.Count == 0) return new { hasMarks = false };

        string ClassOf(int? id) => id != null && className.TryGetValue(id.Value, out var n) ? n : "No class";
        return new
        {
            hasMarks = true,
            examId = exam.Id,
            examName = exam.Name,
            students = perStudent.Count,
            passPercent = Math.Round(perStudent.Count(s => s.Percent >= passMark) * 100m / perStudent.Count, 1),
            average = Math.Round(perStudent.Average(s => s.Percent), 1),
            passMark,
            byClass = perStudent.GroupBy(s => s.ClassId)
                .Select(g => new { className = ClassOf(g.Key), average = Math.Round(g.Average(s => s.Percent), 1), students = g.Count() })
                .OrderByDescending(c => c.average).ToList(),
            grades = scale.Select(b => new
            {
                grade = b.Grade,
                count = perStudent.Count(s => ExamResults.BandFor(scale, s.Percent)?.Grade == b.Grade)
            }).ToList(),
            top = perStudent.OrderByDescending(s => s.Percent).Take(5)
                .Select(s => new { studentId = s.StudentId, name = s.Name, className = ClassOf(s.ClassId), percent = s.Percent }).ToList(),
            weakSubjects = marks.GroupBy(m => m.Subject)
                .Select(g => new { subject = g.Key, average = Math.Round(g.Sum(m => m.Marks) * 100 / g.Sum(m => m.Max), 1) })
                .OrderBy(s => s.average).Take(3).ToList()
        };
    }
}
