using System.Security.Claims;
using FluentAssertions;
using HrmsApi.Controllers;
using HrmsApi.Data;
using HrmsApi.Models;
using HrmsApi.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace HrmsApi.Tests;

/// <summary>
/// Exams and progress reports (India): grades from the scale, totals, GPA, rank with ties, absent
/// subjects, incomplete results, several exams added up; marks entry rules (maximum, locked exam,
/// class teacher only for their class); progress cards and hall tickets as PDFs; the date sheet (copied
/// to several classes, clashes, dates outside the exam, clean-up) and its PDF.
/// Class 6th-A: Telugu, Maths. Children: Anika (1), Varun (2), Charan (3). Teacher Ms Rao (employee 7) teaches 6th-A.
/// </summary>
public class ExamsTests
{
    private const int ClassA = 1, ClassB = 2, Telugu = 1, Maths = 2, FA1 = 1, SA1 = 2;

    private static HrmsDbContext Setup()
    {
        var db = new HrmsDbContext(new DbContextOptionsBuilder<HrmsDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        db.CompanySettings.Add(new CompanySettings { Id = 1, LegalName = "Sri Vidya School", SchoolFeaturesEnabled = true, Country = "IN" });
        db.Users.AddRange(new User { Id = 1, Username = "admin", Email = "admin@school.test", Role = "Admin", IsActive = true },
            new User { Id = 2, Username = "rao", Email = "rao@school.test", Role = "Employee", IsActive = true });
        db.Employees.Add(new Employee { Id = 7, Name = "Ms Rao", Email = "rao@school.test", IsActive = true });
        db.SchoolClasses.AddRange(new SchoolClass { Id = ClassA, Name = "6th-A", ClassTeacherId = 7 }, new SchoolClass { Id = ClassB, Name = "6th-B" });
        db.Students.AddRange(new Student { Id = 1, FullName = "Anika", ClassId = ClassA }, new Student { Id = 2, FullName = "Varun", ClassId = ClassA },
            new Student { Id = 3, FullName = "Charan", ClassId = ClassA }, new Student { Id = 4, FullName = "Other", ClassId = ClassB });
        db.Subjects.AddRange(new Subject { Id = Telugu, Name = "Telugu", SortOrder = 1 }, new Subject { Id = Maths, Name = "Mathematics", SortOrder = 2 });
        db.ClassSubjects.AddRange(new ClassSubject { ClassId = ClassA, SubjectId = Telugu }, new ClassSubject { ClassId = ClassA, SubjectId = Maths });
        db.AcademicYears.Add(new AcademicYear { Id = 1, Name = "2026-27", StartDate = new(2026, 4, 1), EndDate = new(2027, 3, 31), IsCurrent = true });
        db.Exams.AddRange(new Exam { Id = FA1, AcademicYearId = 1, Name = "FA-1", MaxMarks = 50, SortOrder = 1 },
            new Exam { Id = SA1, AcademicYearId = 1, Name = "SA-1", Kind = Exam.Summative, MaxMarks = 100, SortOrder = 2 });
        db.ExamClasses.AddRange(new ExamClass { ExamId = FA1, ClassId = ClassA }, new ExamClass { ExamId = SA1, ClassId = ClassA });
        db.SaveChanges();
        return db;
    }

    private static ExamsController Exams(HrmsDbContext db, int userId = 1) =>
        new(db, new Settings(db), new NoAudit())
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    User = new ClaimsPrincipal(new ClaimsIdentity(new[]
                    {
                        new Claim(ClaimTypes.NameIdentifier, userId.ToString()),
                        new Claim(ClaimTypes.Role, userId == 1 ? "Admin" : "Employee")
                    }, "test"))
                }
            }
        };

    private static Task<IActionResult> Enter(HrmsDbContext db, int exam, int subject, params (int student, decimal? marks, bool absent)[] rows) =>
        Exams(db).SaveMarks(exam, new MarksRequest
        {
            ClassId = ClassA, SubjectId = subject,
            Rows = rows.Select(r => new MarkRow { StudentId = r.student, Marks = r.marks, Absent = r.absent }).ToList()
        });

    private static List<StudentResult> Results(IActionResult r) =>
        (List<StudentResult>)((OkObjectResult)r).Value!.GetType().GetProperty("results")!.GetValue(((OkObjectResult)r).Value)!;

    private static string? Message(IActionResult r) =>
        (r as ObjectResult)?.Value?.GetType().GetProperty("message")?.GetValue((r as ObjectResult)!.Value) as string;

    [Fact]
    public async Task Results_have_grades_gpa_and_rank_with_ties()
    {
        var db = Setup();
        await Enter(db, FA1, Telugu, (1, 46, false), (2, 40, false), (3, 40, false));
        await Enter(db, FA1, Maths, (1, 48, false), (2, 30, false), (3, 30, false));

        var results = Results(await Exams(db).Results(FA1, ClassA));
        var anika = results.Single(r => r.FullName == "Anika");
        anika.Total.Should().Be(94);
        anika.Percent.Should().Be(94);
        anika.Grade.Should().Be("A1");
        anika.Subjects.Select(s => s.Grade).Should().Equal("A1", "A1");    // 92%, 96%
        anika.Gpa.Should().Be(10);
        anika.Rank.Should().Be(1);

        var varun = results.Single(r => r.FullName == "Varun");
        varun.Subjects.Select(s => s.Grade).Should().Equal("B1", "C1");    // 80% (A2 starts at 81), 60% (B2 starts at 61)
        varun.Gpa.Should().Be(7);                                          // (8 + 6) / 2
        results.Single(r => r.FullName == "Charan").Rank.Should().Be(2);   // same marks as Varun
        varun.Rank.Should().Be(2);
    }

    [Fact]
    public async Task Hall_ticket_list_shows_whole_year_fees_and_given_children_leave_it()
    {
        var db = Setup();
        db.FeeInvoices.AddRange(
            new FeeInvoice { Id = 1, StudentId = 1, InvoiceNo = "I1", Total = 5000, AmountPaid = 5000, Status = FeeInvoice.Paid },
            // Varun pays term-wise: term 1 paid, term 2 part paid
            new FeeInvoice { Id = 2, StudentId = 2, InvoiceNo = "I2", Total = 5000, AmountPaid = 5000, Status = FeeInvoice.Paid, StudentFeePlanId = 1, TermNo = 1 },
            new FeeInvoice { Id = 3, StudentId = 2, InvoiceNo = "I3", Total = 3000, AmountPaid = 1000, Status = FeeInvoice.Partial, StudentFeePlanId = 1, TermNo = 2 },
            new FeeInvoice { Id = 4, StudentId = 2, InvoiceNo = "I4", Total = 900, Status = FeeInvoice.Void });
        db.StudentFeePlans.Add(new StudentFeePlan { Id = 1, StudentId = 2, AcademicYearId = db.Exams.Single(e => e.Id == SA1).AcademicYearId });
        db.SaveChanges();

        dynamic Row(IActionResult r, int id)
        {
            var list = (System.Collections.IEnumerable)((OkObjectResult)r).Value!.GetType().GetProperty("students")!.GetValue(((OkObjectResult)r).Value)!;
            return list.Cast<object>().Single(x => (int)x.GetType().GetProperty("studentId")!.GetValue(x)! == id);
        }
        object? P(object row, string name) => row.GetType().GetProperty(name)!.GetValue(row);

        var list = await Exams(db).HallTicketList(SA1, ClassA);
        (P(Row(list, 1), "feesTotal"), P(Row(list, 1), "feesDue")).Should().Be((5000m, 0m));     // fully paid
        (P(Row(list, 2), "feesTotal"), P(Row(list, 2), "feesDue")).Should().Be((8000m, 2000m));  // outstanding; void ignored
        P(Row(list, 3), "feesTotal").Should().Be(0m);                                            // no fees set
        // Term-wise: what is still due in each term ("paid till Term 1" = term 1 cleared)
        var terms = ((IEnumerable<object>)P(Row(list, 2), "termDues")!).Select(t => ((int)P(t, "TermNo")!, (decimal)P(t, "Due")!));
        terms.Should().Equal((1, 0m), (2, 2000m));
        P(Row(list, 2), "oneTimeDue").Should().Be(0m);
        ((IEnumerable<object>)P(Row(list, 1), "termDues")!).Should().BeEmpty();
        P(Row(list, 1), "ticketCode").Should().BeNull();

        // Give Anika her ticket: a PDF, and a code that stays the same on a reprint
        var pdf = (FileContentResult)await Exams(db).IssueHallTickets(SA1, new IssueHallTicketsRequest { ClassId = ClassA, StudentIds = new() { 1 } });
        pdf.ContentType.Should().Be("application/pdf");
        var code = db.HallTicketIssues.Single().Code;
        code.Should().MatchRegex("^[A-Z2-9]{6}$");
        await Exams(db).IssueHallTickets(SA1, new IssueHallTicketsRequest { ClassId = ClassA, StudentIds = new() { 1, 2 } });
        db.HallTicketIssues.Count().Should().Be(2);
        db.HallTicketIssues.Single(x => x.StudentId == 1).Code.Should().Be(code);
        P(Row(await Exams(db).HallTicketList(SA1, ClassA), 1), "ticketCode").Should().Be(code);

        // Not in the class → refused; taken back → back on the list
        Message(await Exams(db).IssueHallTickets(SA1, new IssueHallTicketsRequest { ClassId = ClassA, StudentIds = new() { 4 } })).Should().Contain("not in this class");
        await Exams(db).CancelHallTicket(SA1, 1);
        P(Row(await Exams(db).HallTicketList(SA1, ClassA), 1), "ticketCode").Should().BeNull();
    }

    [Fact]
    public async Task Empty_marks_list_is_a_pdf_or_an_excel_sheet()
    {
        var db = Setup();
        var pdf = (FileContentResult)await Exams(db).BlankMarks(SA1, ClassA, Maths, null);
        pdf.ContentType.Should().Be("application/pdf");
        pdf.FileDownloadName.Should().Contain("Mathematics");
        var xlsx = (FileContentResult)await Exams(db).BlankMarks(SA1, ClassA, null, "xlsx");
        using var wb = new ClosedXML.Excel.XLWorkbook(new MemoryStream(xlsx.FileContents));
        var ws = wb.Worksheet(1);
        ws.Cell(3, 4).GetString().Should().StartWith("Telugu");
        ws.Cell(4, 3).GetString().Should().Be("Anika");
        ws.Cell(4, 4).GetString().Should().BeEmpty();
        // A class teacher of another class can't
        (await Exams(db, userId: 2).BlankMarks(SA1, ClassB, null, null)).Should().BeOfType<ForbidResult>();
    }

    [Fact]
    public void Grades_follow_the_scale_boundaries()
    {
        var scale = ExamResults.TelanganaScale.Select(t => new GradeBand { Grade = t.grade, MinPercent = t.min, GradePoint = t.gp })
            .OrderByDescending(b => b.MinPercent).ToList();
        string G(decimal p) => ExamResults.BandFor(scale, p)!.Grade;
        (G(100), G(91), G(90.99m), G(81), G(80), G(61), G(41), G(40), G(35), G(34.99m), G(0))
            .Should().Be(("A1", "A1", "A2", "A2", "B1", "B2", "C2", "D1", "D1", "D2", "D2"));
    }

    [Fact]
    public async Task Equal_percentages_share_a_rank_and_absent_counts_as_zero()
    {
        var db = Setup();
        await Enter(db, FA1, Telugu, (1, 40, false), (2, 40, false), (3, null, true));
        await Enter(db, FA1, Maths, (1, 40, false), (2, 40, false), (3, 50, false));

        var results = Results(await Exams(db).Results(FA1, ClassA));
        results.Single(r => r.FullName == "Anika").Rank.Should().Be(1);
        results.Single(r => r.FullName == "Varun").Rank.Should().Be(1);
        var charan = results.Single(r => r.FullName == "Charan");
        charan.Subjects[0].Grade.Should().Be("AB");
        charan.Percent.Should().Be(50);
        charan.Rank.Should().Be(3);
    }

    [Fact]
    public async Task A_result_is_not_final_until_every_subject_has_marks()
    {
        var db = Setup();
        await Enter(db, FA1, Telugu, (1, 40, false));
        var anika = Results(await Exams(db).Results(FA1, ClassA)).Single(r => r.FullName == "Anika");
        anika.Complete.Should().BeFalse();
        anika.Percent.Should().BeNull();
        anika.Rank.Should().BeNull();
    }

    [Fact]
    public async Task Marks_are_checked_against_the_maximum_and_a_locked_exam()
    {
        var db = Setup();
        Message(await Enter(db, FA1, Telugu, (1, 51, false))).Should().Contain("between 0 and 50");
        Message(await Enter(db, FA1, Telugu, (4, 10, false))).Should().Contain("not in this class");

        await Enter(db, FA1, Telugu, (1, 45, false));
        await Enter(db, FA1, Telugu, (1, null, false));                     // emptied: removed
        db.ExamMarks.Should().BeEmpty();

        db.Exams.Single(e => e.Id == FA1).IsLocked = true;
        db.SaveChanges();
        Message(await Enter(db, FA1, Telugu, (1, 45, false))).Should().Contain("locked");
    }

    [Fact]
    public async Task A_class_teacher_enters_marks_only_for_their_class()
    {
        var db = Setup();
        db.ExamClasses.Add(new ExamClass { ExamId = FA1, ClassId = ClassB });
        db.ClassSubjects.Add(new ClassSubject { ClassId = ClassB, SubjectId = Telugu });
        db.SaveChanges();

        var own = await Exams(db, userId: 2).SaveMarks(FA1, new MarksRequest { ClassId = ClassA, SubjectId = Telugu,
            Rows = new() { new MarkRow { StudentId = 1, Marks = 30 } } });
        own.Should().BeOfType<OkObjectResult>();

        var other = await Exams(db, userId: 2).SaveMarks(FA1, new MarksRequest { ClassId = ClassB, SubjectId = Telugu,
            Rows = new() { new MarkRow { StudentId = 4, Marks = 30 } } });
        other.Should().BeOfType<ForbidResult>();
    }

    [Fact]
    public async Task Several_exams_add_up_for_the_annual_result()
    {
        var db = Setup();
        await Enter(db, FA1, Telugu, (1, 50, false));
        await Enter(db, FA1, Maths, (1, 25, false));
        await Enter(db, SA1, Telugu, (1, 90, false));
        await Enter(db, SA1, Maths, (1, 60, false));

        var scale = await ExamResults.ScaleAsync(db);
        var exams = db.Exams.OrderBy(e => e.SortOrder).ToList();
        var r = ExamResults.Calculate(new[] { (1, "Anika", (string?)null, (int?)null, (string?)null) }, db.Subjects.OrderBy(s => s.SortOrder).ToList(),
            exams, db.ExamMarks.ToList(), scale).Single();
        r.Subjects[0].Marks.Should().Be(140);       // Telugu 50 + 90 of 150
        r.Subjects[0].MaxMarks.Should().Be(150);
        r.Total.Should().Be(225);
        r.MaxTotal.Should().Be(300);
        r.Percent.Should().Be(75);
        r.Grade.Should().Be("B1");
    }

    [Fact]
    public async Task Progress_cards_annual_cards_and_hall_tickets_are_pdfs()
    {
        var db = Setup();
        await Enter(db, FA1, Telugu, (1, 46, false), (2, 40, false), (3, null, true));
        await Enter(db, FA1, Maths, (1, 48, false), (2, 30, false), (3, 20, false));
        await Exams(db).SaveRemarks(FA1, new RemarksRequest { ClassId = ClassA, Rows = new() { new RemarkRow { StudentId = 1, Remark = "Excellent work" } } });

        foreach (var result in new[]
        {
            await Exams(db).ProgressCards(FA1, ClassA, null),
            await Exams(db).ProgressCards(FA1, ClassA, 1),
            await Exams(db).AnnualCards(ClassA, null),
            await Exams(db).HallTickets(SA1, ClassA, null),
        })
            ((FileContentResult)result).FileContents.Take(4).Should().Equal("%PDF"u8.ToArray());
    }

    [Fact]
    public async Task Cards_print_the_father_else_the_mother_else_a_guardian_with_the_right_label()
    {
        var db = Setup();
        db.Parents.AddRange(new Parent { Id = 1, FullName = "Ravi", Relationship = "Father" }, new Parent { Id = 2, FullName = "Lata", Relationship = "Mother" },
            new Parent { Id = 3, FullName = "Sunita", Relationship = "Mother" }, new Parent { Id = 4, FullName = "Uncle Raju", Relationship = "Guardian" });
        db.StudentParents.AddRange(new StudentParent { StudentId = 1, ParentId = 2 }, new StudentParent { StudentId = 1, ParentId = 1 },   // both parents
            new StudentParent { StudentId = 2, ParentId = 3 },                                                                           // single mother
            new StudentParent { StudentId = 3, ParentId = 4 });                                                                          // guardian only
        db.SaveChanges();

        var p = await ExamResults.CardParentsAsync(db, new[] { 1, 2, 3 });
        p[1].Should().Be(new CardParent("Father", "Ravi"));
        p[2].Should().Be(new CardParent("Mother", "Sunita"));
        p[3].Should().Be(new CardParent("Guardian", "Uncle Raju"));
    }

    [Fact]
    public async Task Annual_card_uses_the_latest_remark_the_teacher_wrote()
    {
        var db = Setup();
        await Exams(db).SaveRemarks(FA1, new RemarksRequest { ClassId = ClassA, Rows = new() {
            new RemarkRow { StudentId = 1, Remark = "Good start" }, new RemarkRow { StudentId = 2, Remark = "Needs practice" } } });
        await Exams(db).SaveRemarks(SA1, new RemarksRequest { ClassId = ClassA, Rows = new() { new RemarkRow { StudentId = 1, Remark = "Excellent all year" } } });

        var r = await ExamResults.LatestRemarksAsync(db, db.Exams.OrderBy(e => e.SortOrder).ToList());
        r[1].Should().Be("Excellent all year");   // SA-1 is later than FA-1
        r[2].Should().Be("Needs practice");       // only FA-1 has one
        r.Should().NotContainKey(3);              // none written: the card shows the grade's word
    }

    // ── Date sheet ──

    /// <summary>SA-1 runs 2–10 March 2027; 6th-B also sits it and takes only Telugu.</summary>
    private static HrmsDbContext SetupDateSheet()
    {
        var db = Setup();
        var sa1 = db.Exams.Find(SA1)!;
        sa1.StartDate = new(2027, 3, 2); sa1.EndDate = new(2027, 3, 10);
        db.ExamClasses.Add(new ExamClass { ExamId = SA1, ClassId = ClassB });
        db.ClassSubjects.Add(new ClassSubject { ClassId = ClassB, SubjectId = Telugu });
        db.SaveChanges();
        return db;
    }

    private static ScheduleRow Paper(int subject, int day, string? start = "09:30", string? end = "12:30") =>
        new() { SubjectId = subject, Date = new DateTime(2027, 3, day), StartTime = start, EndTime = end };

    private static Task<IActionResult> SaveSheet(HrmsDbContext db, int[] classes, params ScheduleRow[] rows) =>
        Exams(db).SaveSchedule(SA1, new ScheduleRequest { ClassIds = classes.ToList(), Rows = rows.ToList() });

    private static readonly byte[] Png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==");

    [Fact]
    public async Task Date_sheet_is_copied_to_other_classes_skipping_subjects_they_dont_take()
    {
        var db = SetupDateSheet();
        var r = await SaveSheet(db, new[] { ClassA, ClassB }, Paper(Telugu, 2), Paper(Maths, 3, "09:30", null));
        r.Should().BeOfType<OkObjectResult>();
        db.ExamSchedules.Count(x => x.ClassId == ClassA).Should().Be(2);
        db.ExamSchedules.Single(x => x.ClassId == ClassB).SubjectId.Should().Be(Telugu);   // 6th-B doesn't take Maths
        ((OkObjectResult)r).Value!.GetType().GetProperty("skipped")!.GetValue(((OkObjectResult)r).Value).Should().Be(1);
        db.ExamSchedules.Single(x => x.ClassId == ClassA && x.SubjectId == Maths).EndTime.Should().BeNull();

        // Saving again with no date for Maths takes it off (6th-A only)
        await SaveSheet(db, new[] { ClassA }, Paper(Telugu, 4));
        db.ExamSchedules.Where(x => x.ClassId == ClassA).Select(x => x.SubjectId).Should().Equal(Telugu);
        db.ExamSchedules.Single(x => x.ClassId == ClassA).Date.Should().Be(new DateTime(2027, 3, 4));
        db.ExamSchedules.Single(x => x.ClassId == ClassB).Date.Should().Be(new DateTime(2027, 3, 2));   // untouched
    }

    [Fact]
    public async Task Date_sheet_rejects_clashes_bad_times_and_days_outside_the_exam()
    {
        var db = SetupDateSheet();
        Message(await SaveSheet(db, new[] { ClassA }, Paper(Telugu, 2, null, null), Paper(Maths, 2, null, null)))
            .Should().Contain("both on 02-03-2027");
        Message(await SaveSheet(db, new[] { ClassA }, Paper(Telugu, 2, "09:00", "11:00"), Paper(Maths, 2, "10:30", "12:00")))
            .Should().Contain("overlap");
        Message(await SaveSheet(db, new[] { ClassA }, Paper(Telugu, 2, "12:00", "11:00"))).Should().Contain("after the start");
        Message(await SaveSheet(db, new[] { ClassA }, Paper(Telugu, 2, null, "11:00"))).Should().Contain("start time");
        Message(await SaveSheet(db, new[] { ClassA }, Paper(Telugu, 2, "9.30", null))).Should().Contain("hh:mm");
        Message(await SaveSheet(db, new[] { ClassA }, Paper(Telugu, 12))).Should().Contain("choose a date in between");
        Message(await SaveSheet(db, new[] { ClassB, 99 })).Should().Contain("doesn't sit");
        db.ExamSchedules.Should().BeEmpty();

        // Morning and afternoon papers on one day are fine
        (await SaveSheet(db, new[] { ClassA }, Paper(Telugu, 2, "09:00", "11:00"), Paper(Maths, 2, "11:00", "13:00"))).Should().BeOfType<OkObjectResult>();
    }

    [Fact]
    public async Task Date_sheet_rows_go_with_the_class_or_subject_and_hold_the_exam_days()
    {
        var db = SetupDateSheet();
        await SaveSheet(db, new[] { ClassA, ClassB }, Paper(Telugu, 2), Paper(Maths, 3));

        // The exam's days can't be moved away from papers already set
        var sa1 = await db.Exams.AsNoTracking().FirstAsync(e => e.Id == SA1);
        var move = new ExamRequest { Name = "SA-1", Kind = Exam.Summative, MaxMarks = 100, StartDate = new(2027, 3, 3), EndDate = sa1.EndDate,
            ClassIds = new() { ClassA, ClassB }, Centre = "  Main block ", ReportingTime = "08:30", Instructions = "Bring the hall ticket.\r\nNo phones." };
        Message(await Exams(db).UpdateExam(SA1, move)).Should().Contain("outside these days");
        move.StartDate = sa1.StartDate;
        (await Exams(db).UpdateExam(SA1, move)).Should().BeOfType<OkObjectResult>();
        var saved = await db.Exams.AsNoTracking().FirstAsync(e => e.Id == SA1);
        saved.Centre.Should().Be("Main block");
        saved.ReportingTime.Should().Be(new TimeSpan(8, 30, 0));
        saved.Instructions.Should().Be("Bring the hall ticket.\nNo phones.");
        move.ReportingTime = "8:30 am";
        Message(await Exams(db).UpdateExam(SA1, move)).Should().Contain("hh:mm");

        // 6th-B no longer sits SA-1: its papers go
        move.ReportingTime = "08:30";
        move.ClassIds = new() { ClassA };
        await Exams(db).UpdateExam(SA1, move);
        db.ExamSchedules.Should().OnlyContain(x => x.ClassId == ClassA);

        // 6th-A no longer takes Maths: its Maths paper goes
        await Exams(db).UpdateSubject(Maths, new SubjectRequest { Name = "Mathematics", ClassIds = new() });
        db.ExamSchedules.Select(x => x.SubjectId).Should().Equal(Telugu);

        // Deleting Telugu (no marks) takes its papers too
        (await Exams(db).DeleteSubject(Telugu)).Should().BeOfType<NoContentResult>();
        db.ExamSchedules.Should().BeEmpty();
    }

    [Fact]
    public async Task Date_sheet_and_hall_tickets_print_with_many_papers_rules_and_signatures()
    {
        var db = SetupDateSheet();
        // A crowded ticket: 12 subjects, long rules, a signature and a seal
        for (var i = 3; i <= 12; i++)
        {
            db.Subjects.Add(new Subject { Id = i, Name = $"Subject number {i} with a long name", SortOrder = i });
            db.ClassSubjects.Add(new ClassSubject { ClassId = ClassA, SubjectId = i });
        }
        var sa1 = db.Exams.Find(SA1)!;
        sa1.EndDate = new(2027, 3, 20);
        sa1.Centre = "Main block, Hyderabad"; sa1.ReportingTime = new(8, 30, 0);
        sa1.Instructions = string.Join("\n", Enumerable.Range(1, 8).Select(i => $"Rule {i}: " + new string('x', 120)));
        var company = db.CompanySettings.First();
        company.PrincipalSignatureData = Png; company.SchoolSealData = Png;
        db.SaveChanges();

        // No dates yet: the date sheet asks for them
        Message(await Exams(db).DateSheet(SA1, null)).Should().Contain("No dates are set");

        await SaveSheet(db, new[] { ClassA }, Enumerable.Range(1, 12).Select(i => Paper(i, i + 2)).ToArray());
        await SaveSheet(db, new[] { ClassB }, Paper(Telugu, 2));

        foreach (var result in new[]
        {
            await Exams(db).DateSheet(SA1, null),
            await Exams(db).DateSheet(SA1, ClassB),
            await Exams(db).HallTickets(SA1, ClassA, null),
            await Exams(db).HallTickets(SA1, ClassA, 2),
            await Exams(db).ProgressCards(SA1, ClassA, 1),
        })
            ((FileContentResult)result).FileContents.Take(4).Should().Equal("%PDF"u8.ToArray());
        ((FileContentResult)await Exams(db).HallTickets(SA1, ClassA, 2)).FileDownloadName.Should().Contain("Varun");
        Message(await Exams(db).HallTickets(SA1, ClassA, 4)).Should().Contain("not in this class");
        // A class teacher may print their own class's date sheet, not the whole school's
        (await Exams(db, userId: 2).DateSheet(SA1, ClassA)).Should().BeOfType<FileContentResult>();
        (await Exams(db, userId: 2).DateSheet(SA1, null)).Should().BeOfType<ForbidResult>();
    }

    [Fact]
    public void Papers_are_printed_in_date_order_with_unset_ones_last()
    {
        var papers = ExamPaper.InOrder(new[]
        {
            new ExamPaper("English", null, null, null),
            new ExamPaper("Maths", new(2027, 3, 4), new(9, 30, 0), new(12, 30, 0)),
            new ExamPaper("Telugu", new(2027, 3, 2), new(14, 0, 0), null),
            new ExamPaper("Hindi", new(2027, 3, 2), new(9, 30, 0), null),
        });
        papers.Select(p => p.Subject).Should().Equal("Hindi", "Telugu", "Maths", "English");
        papers[2].TimeText.Should().Be("9:30 AM – 12:30 PM");
        papers[1].TimeText.Should().Be("2:00 PM");
        papers[0].DayText.Should().Be("Tuesday");
    }

    [Fact]
    public async Task Signature_and_seal_accept_only_small_images()
    {
        var db = Setup();
        static IFormFile File(byte[] bytes) => new FormFile(new MemoryStream(bytes), 0, bytes.Length, "file", "sign.png");

        Message(await Exams(db).UploadSignature("signature", File("not an image"u8.ToArray()))).Should().Contain("PNG or JPEG");
        Message(await Exams(db).UploadSignature("signature", File(new byte[CompanySettings.MaxSignatureBytes + 1]))).Should().Contain("300 KB");
        (await Exams(db).UploadSignature("logo", File(Png))).Should().BeOfType<NotFoundResult>();
        (await Exams(db).UploadSignature("seal", File(Png))).Should().BeOfType<OkResult>();
        db.CompanySettings.First().SchoolSealData.Should().Equal(Png);
        db.CompanySettings.First().PrincipalSignatureData.Should().BeNull();
        ((FileContentResult)await Exams(db).SignatureImage("seal")).ContentType.Should().Be("image/png");

        await Exams(db).DeleteSignature("seal");
        db.CompanySettings.First().SchoolSealData.Should().BeNull();
    }

    [Fact]
    public async Task Standard_subjects_and_exams_are_set_up_once()
    {
        var db = Setup();
        await Exams(db).StandardSubjects(new StandardSubjectsRequest { Names = new() { "Telugu", "English", "Hindi" } });
        db.Subjects.Select(s => s.Name).Should().BeEquivalentTo(new[] { "Telugu", "Mathematics", "English", "Hindi" });
        db.ClassSubjects.Count(c => c.Subject.Name == "English").Should().Be(2);    // every active class

        await Exams(db).StandardExams();
        db.Exams.Select(e => e.Name).Should().BeEquivalentTo(new[] { "FA-1", "SA-1", "FA-2", "FA-3", "FA-4", "SA-2" });
        db.Exams.Single(e => e.Name == "SA-2").MaxMarks.Should().Be(100);
    }

    [Fact]
    public void Only_india_has_exams_in_the_menu()
    {
        SchoolMenu.ForAdmin("IN").Should().Contain(i => i.Key == "exams").And.Contain(i => i.Key == "marks");
        SchoolMenu.ForTeacher("IN").Should().Contain(i => i.Key == "marks");
        SchoolMenu.ForAdmin("MY").Should().NotContain(i => i.Key == "exams" || i.Key == "marks");
    }

    private sealed class NoAudit : IAuditService
    {
        public Task LogAsync(string action, string entityType, string? entityId, string description, string username,
            int? userId = null, string? oldValues = null, string? newValues = null, string? ipAddress = null) => Task.CompletedTask;
    }

    private sealed class Settings(HrmsDbContext db) : ICompanySettingsService
    {
        public Task<CompanySettings> GetAsync() => db.CompanySettings.FirstAsync();
    }
}
