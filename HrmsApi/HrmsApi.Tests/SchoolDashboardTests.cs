using System.Security.Claims;
using System.Text.Json;
using FluentAssertions;
using HrmsApi.Controllers;
using HrmsApi.Data;
using HrmsApi.Models;
using HrmsApi.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace HrmsApi.Tests;

/// <summary>The school admin dashboard: today, needs-you counts, fees, attendance and the latest exam.</summary>
public class SchoolDashboardTests
{
    [Fact]
    public async Task Dashboard_adds_up_today_fees_and_the_latest_exam()
    {
        var db = Db("IN");
        var today = SchoolClock.Today;
        db.SchoolClasses.AddRange(new SchoolClass { Id = 1, Name = "1st-A" }, new SchoolClass { Id = 2, Name = "2nd-A" });
        db.Students.AddRange(
            new Student { Id = 1, FullName = "Asha", ClassId = 1 },
            new Student { Id = 2, FullName = "Ravi", ClassId = 1 },
            new Student { Id = 3, FullName = "Meena", ClassId = 2 },
            new Student { Id = 4, FullName = "Left", ClassId = 2, IsActive = false });
        db.StudentAttendance.AddRange(
            new StudentAttendance { StudentId = 1, Date = today, Status = StudentAttendance.Present, CheckInAt = DateTime.UtcNow },
            new StudentAttendance { StudentId = 2, Date = today, Status = StudentAttendance.Absent, AbsenceReason = "Fever" });
        db.FeeInvoices.Add(new FeeInvoice
        {
            Id = 1, InvoiceNo = "INV-1", StudentId = 1, Year = today.Year, Month = today.Month,
            IssueDate = today.AddDays(-10), DueDate = today.AddDays(-1), Total = 100, AmountPaid = 40, Status = FeeInvoice.Partial
        });
        db.FeePayments.Add(new FeePayment { InvoiceId = 1, ReceiptNo = "R-1", Amount = 40, PaidOn = today });
        db.FeePaymentClaims.Add(new FeePaymentClaim { InvoiceId = 1, Amount = 60, PaidOn = today, Status = FeePaymentClaim.Pending });
        db.PickupPeople.Add(new PickupPerson { StudentId = 1, FullName = "Uncle", Relationship = "Uncle" });

        db.AcademicYears.Add(new AcademicYear { Id = 1, Name = "2026-27", StartDate = today.AddMonths(-2), EndDate = today.AddMonths(9), IsCurrent = true });
        db.Subjects.Add(new Subject { Id = 1, Name = "Maths" });
        db.Exams.Add(new Exam { Id = 1, AcademicYearId = 1, Name = "FA-1", MaxMarks = 100 });
        db.ExamMarks.AddRange(
            new ExamMark { ExamId = 1, StudentId = 1, SubjectId = 1, Marks = 90 },
            new ExamMark { ExamId = 1, StudentId = 2, SubjectId = 1, Marks = 30 });
        db.SaveChanges();

        var json = await Get(db);

        var students = json.GetProperty("students");
        students.GetProperty("total").GetInt32().Should().Be(3);          // the student who left isn't counted
        students.GetProperty("present").GetInt32().Should().Be(1);
        students.GetProperty("absent").GetInt32().Should().Be(1);

        var absent = json.GetProperty("attendance").GetProperty("absentToday")[0];
        absent.GetProperty("name").GetString().Should().Be("Ravi");
        absent.GetProperty("reason").GetString().Should().Be("Fever");

        var fees = json.GetProperty("fees");
        fees.GetProperty("billedThisMonth").GetDecimal().Should().Be(100);
        fees.GetProperty("collectedThisMonth").GetDecimal().Should().Be(40);
        fees.GetProperty("overdue").GetDecimal().Should().Be(60);
        fees.GetProperty("topOverdue")[0].GetProperty("name").GetString().Should().Be("Asha");
        fees.GetProperty("byClass")[0].GetProperty("percent").GetDecimal().Should().Be(40);

        var needs = json.GetProperty("needs");
        needs.GetProperty("feeClaims").GetInt32().Should().Be(1);
        needs.GetProperty("pickupPeople").GetInt32().Should().Be(1);

        var exams = json.GetProperty("exams");
        exams.GetProperty("examName").GetString().Should().Be("FA-1");
        exams.GetProperty("passPercent").GetDecimal().Should().Be(50);    // 90% passes, 30% is under D (35%)
        exams.GetProperty("top")[0].GetProperty("name").GetString().Should().Be("Asha");
        exams.GetProperty("weakSubjects")[0].GetProperty("subject").GetString().Should().Be("Maths");
    }

    [Fact]
    public async Task Malaysian_school_has_no_exam_section()
    {
        var db = Db("MY");
        (await Get(db)).GetProperty("exams").ValueKind.Should().Be(JsonValueKind.Null);
    }

    private static async Task<JsonElement> Get(HrmsDbContext db)
    {
        var ctl = new SchoolDashboardController(db, new Settings(db))
        {
            ControllerContext = new()
            {
                HttpContext = new DefaultHttpContext
                {
                    User = new ClaimsPrincipal(new ClaimsIdentity(new[]
                        { new Claim(ClaimTypes.NameIdentifier, "1"), new Claim(ClaimTypes.Role, "Admin") }, "test"))
                }
            }
        };
        var ok = (await ctl.Get()).Should().BeOfType<OkObjectResult>().Subject;
        return JsonSerializer.SerializeToElement(ok.Value, new JsonSerializerOptions(JsonSerializerDefaults.Web));
    }

    private static HrmsDbContext Db(string country)
    {
        var db = new HrmsDbContext(new DbContextOptionsBuilder<HrmsDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        db.CompanySettings.Add(new CompanySettings
            { Id = 1, LegalName = "Test", CompanyType = CompanyTypes.School, SchoolFeaturesEnabled = true, Country = country });
        db.SaveChanges();
        return db;
    }

    private sealed class Settings(HrmsDbContext db) : ICompanySettingsService
    {
        public Task<CompanySettings> GetAsync() => db.CompanySettings.FirstAsync();
    }
}
