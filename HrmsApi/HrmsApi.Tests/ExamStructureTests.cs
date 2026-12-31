using System.Security.Claims;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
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
/// The exam structure: co-curricular grades (school's own letters, closed when locked / published, on the card and for
/// parents), weights of the yearly result, subject teachers entering only their own subjects, copying last year's exams.
/// Class V-A: Asiya (1), Bhanu (2); class teacher Rao (user 2). Khan (user 3) takes "Maths" and "Sports" there in the timetable.
/// </summary>
public class ExamStructureTests
{
    private const int ClassA = 1, ClassB = 2, Telugu = 1, Maths = 2, FA1 = 1, SA1 = 2, Art = 1, Sports = 2, Asiya = 1, Bhanu = 2;

    private static HrmsDbContext Setup()
    {
        QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community;
        var db = new HrmsDbContext(new DbContextOptionsBuilder<HrmsDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        db.CompanySettings.Add(new CompanySettings { Id = 1, LegalName = "KT School", SchoolFeaturesEnabled = true, Country = "IN" });
        db.Users.AddRange(new User { Id = 1, Username = "admin", Email = "admin@school.test", Role = "Admin", IsActive = true },
            new User { Id = 2, Username = "rao", Email = "rao@school.test", Role = "Employee", IsActive = true },
            new User { Id = 3, Username = "khan", Email = "khan@school.test", Role = "Employee", IsActive = true },
            new User { Id = 4, Username = "driver", Email = "driver@school.test", Role = "Employee", IsActive = true },
            new User { Id = 10, Username = "asiya.p", Email = "a@p.test", Role = "Parent", IsActive = true });
        db.Employees.AddRange(new Employee { Id = 7, Name = "Ms Rao", Email = "rao@school.test", IsActive = true },
            new Employee { Id = 8, Name = "Mr Khan", Email = "khan@school.test", IsActive = true },
            new Employee { Id = 9, Name = "Driver", Email = "driver@school.test", IsActive = true });
        db.SchoolClasses.AddRange(new SchoolClass { Id = ClassA, Name = "V-A", ClassTeacherId = 7 }, new SchoolClass { Id = ClassB, Name = "V-B" });
        db.Students.AddRange(new Student { Id = Asiya, FullName = "Asiya", ClassId = ClassA }, new Student { Id = Bhanu, FullName = "Bhanu", ClassId = ClassA });
        db.Parents.Add(new Parent { Id = 1, FullName = "Asiya's father", UserId = 10 });
        db.StudentParents.Add(new StudentParent { StudentId = Asiya, ParentId = 1 });
        db.Subjects.AddRange(new Subject { Id = Telugu, Name = "Telugu", SortOrder = 1 }, new Subject { Id = Maths, Name = "Mathematics", SortOrder = 2 });
        foreach (var c in new[] { ClassA, ClassB })
            db.ClassSubjects.AddRange(new ClassSubject { ClassId = c, SubjectId = Telugu }, new ClassSubject { ClassId = c, SubjectId = Maths });
        db.AcademicYears.Add(new AcademicYear { Id = 1, Name = "2026-27", StartDate = new(2026, 4, 1), EndDate = new(2027, 3, 31), IsCurrent = true });
        db.Exams.AddRange(new Exam { Id = FA1, AcademicYearId = 1, Name = "FA-1", MaxMarks = 50, SortOrder = 1 },
            new Exam { Id = SA1, AcademicYearId = 1, Name = "SA-1", Kind = Exam.Summative, MaxMarks = 100, SortOrder = 2 });
        foreach (var e in new[] { FA1, SA1 }) foreach (var c in new[] { ClassA, ClassB }) db.ExamClasses.Add(new ExamClass { ExamId = e, ClassId = c });
        db.ExamAreas.AddRange(new ExamArea { Id = Art, Name = "Art", SortOrder = 1 }, new ExamArea { Id = Sports, Name = "Sports", SortOrder = 2 });
        db.TimetableSlots.AddRange(Slot("Maths"), Slot("Sports"), Slot("Karate"));
        db.SaveChanges();
        return db;
    }

    private static TimetableSlot Slot(string subject) => new() { ClassId = ClassA, Subject = subject, TeacherEmployeeId = 8 };

    private static ExamsController As(HrmsDbContext db, int userId, string role = "Employee") => new(db, new Settings(db), new NoAudit())
    {
        ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, $"{userId}"), new Claim(ClaimTypes.Role, role) }, "test"))
            }
        }
    };
    private static ExamsController Admin(HrmsDbContext db) => As(db, 1, "Admin");
    private static ExamsController Khan(HrmsDbContext db) => As(db, 3);

    private static JsonElement Json(IActionResult r) => JsonSerializer.SerializeToElement(((OkObjectResult)r).Value,
        new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
    private static string? Message(IActionResult r) =>
        (r as ObjectResult)?.Value?.GetType().GetProperty("message")?.GetValue((r as ObjectResult)!.Value) as string;

    private static void Marks(HrmsDbContext db, int exam, int student, decimal telugu, decimal maths)
    {
        db.ExamMarks.AddRange(new ExamMark { ExamId = exam, StudentId = student, SubjectId = Telugu, Marks = telugu },
            new ExamMark { ExamId = exam, StudentId = student, SubjectId = Maths, Marks = maths });
        db.SaveChanges();
    }
    private static Task<IActionResult> Grade(ExamsController c, int area, string? grade, int student = Asiya, int exam = FA1) =>
        c.SaveAreaGrades(exam, new AreaGradesRequest { ClassId = ClassA, Cells = new() { new() { StudentId = student, AreaId = area, Grade = grade } } });
    private static Task<IActionResult> Weights(HrmsDbContext db, params decimal?[] percents) =>
        Admin(db).SaveWeights(new WeightsRequest { Rows = db.Exams.OrderBy(e => e.SortOrder).Select(e => e.Id).ToList()
            .Select((id, i) => new WeightRow { ExamId = id, Percent = percents[i] }).ToList() });

    // ── Co-curricular grades ──

    [Fact]
    public async Task Area_grades_are_saved_changed_and_removed()
    {
        var db = Setup();
        (await Grade(As(db, 2), Art, "a+")).Should().BeOfType<OkObjectResult>();
        db.ExamAreaGrades.Single().Should().BeEquivalentTo(new { Grade = "A+", EnteredBy = "Ms Rao", AreaId = Art });
        await Grade(As(db, 2), Art, "B");
        db.ExamAreaGrades.Single().Grade.Should().Be("B");
        Json(await Admin(db).GetAreaGrades(FA1, ClassA)).GetProperty("students")[0].GetProperty("grades")[0].GetProperty("grade").GetString().Should().Be("B");
        await Grade(As(db, 2), Art, null);
        db.ExamAreaGrades.Should().BeEmpty();
        Message(await Grade(As(db, 2), Art, "Z")).Should().Contain("A+, A, B, C, D");
    }

    [Fact]
    public async Task Area_grades_are_closed_when_locked_or_published()
    {
        var db = Setup();
        Marks(db, FA1, Asiya, 40, 40);
        await Admin(db).Publish(FA1, new PublishRequest { ClassId = ClassA });
        Message(await Grade(Admin(db), Art, "A")).Should().Contain("published");
        db.Exams.Find(SA1)!.IsLocked = true; db.SaveChanges();
        Message(await Grade(Admin(db), Art, "A", exam: SA1)).Should().Contain("locked");
        db.ExamAreaGrades.Should().BeEmpty();
    }

    [Fact]
    public async Task Parents_see_the_grades_with_the_published_result_and_marks_dont_change()
    {
        var db = Setup();
        Marks(db, FA1, Asiya, 45, 40);
        await Grade(Admin(db), Sports, "A"); await Grade(Admin(db), Art, "A+");
        await Admin(db).Publish(FA1, new PublishRequest { ClassId = ClassA });
        var result = Json(await As(db, 10, "Parent").MyResults(Asiya)).GetProperty("exams")[0].GetProperty("result");
        result.GetProperty("areas").EnumerateArray().Select(a => a.GetProperty("area").GetString() + " " + a.GetProperty("grade").GetString())
            .Should().Equal("Art A+", "Sports A");
        result.GetProperty("total").GetDecimal().Should().Be(85);
        (await As(db, 10, "Parent").GetAreaGrades(FA1, ClassA)).Should().BeOfType<ForbidResult>();
    }

    [Fact]
    public async Task Areas_with_grades_can_only_be_switched_off()
    {
        var db = Setup();
        await Grade(Admin(db), Art, "A");
        AreasRequest Req(params AreaRow[] rows) => new() { Areas = rows.ToList(), Scale = new() { "O", "E", "S" } };
        Message(await Admin(db).SaveAreas(Req(new AreaRow { Id = Sports, Name = "Sports" }))).Should().Contain("Art has grades");
        (await Admin(db).SaveAreas(Req(new AreaRow { Id = 0, Name = "Behaviour" }, new AreaRow { Id = Art, Name = "Art & craft", IsActive = false })))
            .Should().BeOfType<OkResult>();
        db.ExamAreas.OrderBy(a => a.SortOrder).Select(a => a.Name).Should().Equal("Behaviour", "Art & craft");
        db.CompanySettings.Single().ExamAreaScale.Should().Be("O,E,S");
        Message(await Admin(db).SaveAreas(new AreasRequest { Areas = new(), Scale = new() { "A", "a" } })).Should().Contain("only once");
    }

    // ── Weights ──

    [Fact]
    public async Task Without_weights_the_yearly_result_adds_up_the_marks()
    {
        var db = Setup();
        Marks(db, FA1, Asiya, 50, 50); Marks(db, SA1, Asiya, 40, 40);
        var r = Json(await Admin(db).AnnualResults(ClassA));
        r.GetProperty("exams")[0].GetProperty("share").ValueKind.Should().Be(JsonValueKind.Null);
        r.GetProperty("results")[0].GetProperty("percent").GetDecimal().Should().Be(60);   // 90 of 150 in each
    }

    [Fact]
    public async Task Weights_make_the_yearly_result()
    {
        var db = Setup();
        db.Subjects.Find(Maths)!.MaxPercent = 50;   // half paper: 25 in FA-1, 50 in SA-1
        Marks(db, FA1, Asiya, 50, 25); Marks(db, SA1, Asiya, 40, 20);
        (await Weights(db, 20, 80)).Should().BeOfType<OkResult>();
        var asiya = Json(await Admin(db).AnnualResults(ClassA)).GetProperty("results")[0];
        // 100% × 20 + 40% × 80 = 52%
        asiya.GetProperty("percent").GetDecimal().Should().Be(52);
        asiya.GetProperty("subjects")[0].GetProperty("marks").GetDecimal().Should().Be(52);
        asiya.GetProperty("subjects")[0].GetProperty("maxMarks").GetDecimal().Should().Be(100);
        asiya.GetProperty("subjects")[1].GetProperty("marks").GetDecimal().Should().Be(26);
        asiya.GetProperty("subjects")[1].GetProperty("maxMarks").GetDecimal().Should().Be(50);
        // Bhanu has no marks yet: no result, no rank
        Json(await Admin(db).AnnualResults(ClassA)).GetProperty("results")[1].GetProperty("complete").GetBoolean().Should().BeFalse();
    }

    [Fact]
    public async Task An_exam_without_weight_is_not_needed_and_missing_exams_are_shared_out()
    {
        var db = Setup();
        db.Exams.Add(new Exam { Id = 3, AcademicYearId = 1, Name = "Unit test", MaxMarks = 20, SortOrder = 3, Classes = { new ExamClass { ClassId = ClassA } } });
        db.Exams.Add(new Exam { Id = 4, AcademicYearId = 1, Name = "SA-2", MaxMarks = 100, SortOrder = 4, Classes = { new ExamClass { ClassId = ClassB } } });
        db.SaveChanges();
        Marks(db, FA1, Asiya, 50, 50); Marks(db, SA1, Asiya, 50, 50);
        (await Weights(db, 20, 30, 0, 50)).Should().BeOfType<OkResult>();
        // V-A doesn't sit SA-2: 20 and 30 become 40% and 60%; the unit test isn't entered and doesn't count
        var r = Json(await Admin(db).AnnualResults(ClassA));
        r.GetProperty("exams").EnumerateArray().Select(e => e.GetProperty("share").GetDecimal()).Should().Equal(40, 60, 0);
        r.GetProperty("results")[0].GetProperty("percent").GetDecimal().Should().Be(70);
        // One exam's own result is not touched by weights
        ((List<StudentResult>)((OkObjectResult)await Admin(db).Results(SA1, ClassA)).Value!.GetType().GetProperty("results")!
            .GetValue(((OkObjectResult)await Admin(db).Results(SA1, ClassA)).Value)!)[0].Percent.Should().Be(50);
    }

    [Fact]
    public async Task Weights_must_be_100_or_all_empty()
    {
        var db = Setup();
        Message(await Weights(db, 20, 70)).Should().Contain("90%");
        db.Exams.Should().OnlyContain(e => e.WeightPercent == null);
        await Weights(db, 20, 80);
        (await Weights(db, null, null)).Should().BeOfType<OkResult>();
        db.Exams.Should().OnlyContain(e => e.WeightPercent == null);
        Message(await Admin(db).SaveWeights(new WeightsRequest { Rows = new() { new() { ExamId = FA1, Percent = 100 } } })).Should().Contain("Reload");
    }

    // ── Subject teachers ──

    [Fact]
    public async Task A_subject_teacher_gets_only_their_subjects()
    {
        var db = Setup();
        var mine = Json(await Khan(db).Mine());
        mine.GetProperty("classes").EnumerateArray().Select(c => c.GetProperty("name").GetString()).Should().Equal("V-A");
        mine.GetProperty("classes")[0].GetProperty("full").GetBoolean().Should().BeFalse();
        mine.GetProperty("subjects").EnumerateArray().Select(s => s.GetProperty("name").GetString()).Should().Equal("Mathematics");   // "Maths" in the timetable
        mine.GetProperty("unmatched").EnumerateArray().Select(s => s.GetString()).Should().Equal("Karate (V-A)");
        var grid = Json(await Khan(db).GetGrid(FA1, ClassA));
        grid.GetProperty("full").GetBoolean().Should().BeFalse();
        grid.GetProperty("subjects").GetArrayLength().Should().Be(1);
        grid.GetProperty("students")[0].GetProperty("cells").GetArrayLength().Should().Be(1);
    }

    [Fact]
    public async Task A_subject_teacher_saves_only_their_subjects()
    {
        var db = Setup();
        MarksRequest One(int subject, int cls = ClassA) => new() { ClassId = cls, SubjectId = subject, Rows = new() { new() { StudentId = Asiya, Marks = 30 } } };
        (await Khan(db).SaveMarks(FA1, One(Maths))).Should().BeOfType<OkObjectResult>();
        (await Khan(db).SaveMarks(FA1, One(Telugu))).Should().BeOfType<ForbidResult>();
        (await Khan(db).SaveMarks(FA1, One(Maths, ClassB))).Should().BeOfType<ForbidResult>();
        (await Khan(db).GetMarks(FA1, ClassA, Telugu)).Should().BeOfType<ForbidResult>();
        GridMarksRequest Grid(int subject) => new() { ClassId = ClassA, Cells = new() { new() { StudentId = Bhanu, SubjectId = subject, Marks = 20 } } };
        (await Khan(db).SaveGrid(FA1, Grid(Maths))).Should().BeOfType<OkObjectResult>();
        (await Khan(db).SaveGrid(FA1, Grid(Telugu))).Should().BeOfType<ForbidResult>();
        (await Khan(db).SaveGrid(FA1, new GridMarksRequest { ClassId = ClassA, Attendance = new() { new() { StudentId = Asiya, WorkingDays = 10, PresentDays = 9 } } }))
            .Should().BeOfType<ForbidResult>();
        db.ExamMarks.Should().OnlyContain(m => m.SubjectId == Maths).And.HaveCount(2);
        db.ExamAttendances.Should().BeEmpty();
        (await Grade(Khan(db), Sports, "A")).Should().BeOfType<OkObjectResult>();
        (await Grade(Khan(db), Art, "A")).Should().BeOfType<ForbidResult>();
    }

    [Fact]
    public async Task A_subject_teacher_has_no_results_remarks_or_cards()
    {
        var db = Setup();
        Marks(db, FA1, Asiya, 40, 40);
        (await Khan(db).Results(FA1, ClassA)).Should().BeOfType<ForbidResult>();
        (await Khan(db).AnnualResults(ClassA)).Should().BeOfType<ForbidResult>();
        (await Khan(db).AnnualCards(ClassA, null)).Should().BeOfType<ForbidResult>();
        (await Khan(db).ProgressCards(FA1, ClassA, null)).Should().BeOfType<ForbidResult>();
        (await Khan(db).ResultsExcel(FA1, ClassA)).Should().BeOfType<ForbidResult>();
        (await Khan(db).SaveRemarks(FA1, new RemarksRequest { ClassId = ClassA })).Should().BeOfType<ForbidResult>();
        // Someone who teaches nothing, a parent, and a teacher whose periods were taken away
        (await As(db, 4).Mine()).Should().BeOfType<ForbidResult>();
        (await As(db, 4).GetGrid(FA1, ClassA)).Should().BeOfType<ForbidResult>();
        (await As(db, 10, "Parent").GetGrid(FA1, ClassA)).Should().BeOfType<ForbidResult>();
        foreach (var s in db.TimetableSlots) s.RemovedOn = SchoolClock.Today;
        db.SaveChanges();
        (await Khan(db).GetGrid(FA1, ClassA)).Should().BeOfType<ForbidResult>();
    }

    [Theory]
    [InlineData("Maths", "Mathematics", true)]
    [InlineData(" social  science ", "Social Studies", true)]
    [InlineData("P.E.", "Physical Education", true)]
    [InlineData("English Grammar", "English", false)]
    [InlineData("Science", "Social Science", false)]
    [InlineData("", "", false)]
    [InlineData("-", ".", false)]
    public void Subject_names_match_whole_or_by_the_usual_short_form(string a, string b, bool same) => SubjectNames.Same(a, b).Should().Be(same);

    // ── Copy last year ──

    [Fact]
    public async Task Last_years_exams_are_copied_without_days_and_marks()
    {
        var db = Setup();
        Marks(db, FA1, Asiya, 40, 40);
        db.Exams.Find(FA1)!.StartDate = new(2026, 7, 1); db.Exams.Find(SA1)!.InternalPercent = 20;
        db.SaveChanges();
        await Weights(db, 20, 80);
        db.SchoolClasses.Find(ClassB)!.IsActive = false;
        db.AcademicYears.Find(1)!.IsCurrent = false;
        db.AcademicYears.Add(new AcademicYear { Id = 2, Name = "2027-28", StartDate = new(2027, 4, 1), EndDate = new(2028, 3, 31), IsCurrent = true });
        db.SaveChanges();

        var offer = Json(await Admin(db).Setup()).GetProperty("copyFrom");
        offer.GetProperty("year").GetString().Should().Be("2026-27");
        offer.GetProperty("names").GetArrayLength().Should().Be(2);
        Json(await Admin(db).CopyPrevious()).GetProperty("added").GetInt32().Should().Be(2);
        var copies = db.Exams.Include(e => e.Classes).Where(e => e.AcademicYearId == 2).OrderBy(e => e.SortOrder).ToList();
        copies.Select(e => (e.Name, e.MaxMarks, e.InternalPercent, e.WeightPercent)).Should().Equal(("FA-1", 50m, 0, 20m), ("SA-1", 100m, 20, 80m));
        copies.Should().OnlyContain(e => e.StartDate == null && !e.IsLocked);
        copies[0].Classes.Select(c => c.ClassId).Should().Equal(ClassA);
        db.ExamMarks.Should().OnlyContain(m => m.ExamId == FA1);

        // Again: nothing to add
        Json(await Admin(db).CopyPrevious()).GetProperty("added").GetInt32().Should().Be(0);
        Json(await Admin(db).Setup()).GetProperty("copyFrom").ValueKind.Should().Be(JsonValueKind.Null);
    }

    [Fact]
    public async Task Copying_next_to_other_exams_never_leaves_half_the_weights()
    {
        var db = Setup();
        await Weights(db, 20, 80);
        db.AcademicYears.Find(1)!.IsCurrent = false;
        db.AcademicYears.Add(new AcademicYear { Id = 2, Name = "2027-28", StartDate = new(2027, 4, 1), EndDate = new(2028, 3, 31), IsCurrent = true });
        db.Exams.Add(new Exam { Id = 9, AcademicYearId = 2, Name = "fa-1", MaxMarks = 25, SortOrder = 1 });
        db.SaveChanges();
        Json(await Admin(db).CopyPrevious()).GetProperty("added").GetInt32().Should().Be(1);
        db.Exams.Where(e => e.AcademicYearId == 2).Sum(e => e.WeightPercent).Should().Be(100);
        db.Exams.Find(9)!.MaxMarks.Should().Be(25);
    }

    // ── Cards ──

    /// <summary>However full, a child's card stays on one A4 page.</summary>
    [Theory]
    [InlineData(11, 8, false)]
    [InlineData(6, 12, false)]
    [InlineData(11, 12, true)]
    public void Progress_cards_stay_on_one_page(int subjects, int areas, bool annual)
    {
        QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community;
        var company = new CompanySettings { LegalName = "Sri Vidya High School", Address = "12-3-45, Main Road, Kukatpally", Phone = "04012345678" };
        StudentResult Result(decimal max) => new(1, "Asiya Begum", "SV-102", 4, "Girl",
            Enumerable.Range(1, subjects).Select(i => new SubjectResult(i, $"Subject number {i}", max, max * 0.8m, false, 80, "B1", 8)).ToList(),
            max * 0.8m * subjects, max * subjects, 80, "B1", 8, true, 1, "A hard-working child who takes part in everything and helps others.", true,
            Enumerable.Range(1, areas).Select(i => new AreaGrade(i, i % 2 == 0 ? "Work education" : "Behaviour", "A+")).ToList());
        var exams = Enumerable.Range(1, 6).Select(i => ($"FA-{i}", Result(50))).ToList();
        var card = new ProgressCard(Result(100), "V", new CardParent("Father", "Mohammed Khan"), new AttendanceSummary(200, 180), annual ? exams : null,
            new CardChild(new DateTime(2016, 5, 1), "Girl", "Flat 101, Sai Residency, Kukatpally, Hyderabad, Telangana - 500072"),
            exams.Select(e => new ChartBar(e.Item1, 8, true)).ToList());
        var scale = ExamResults.TelanganaScale.Select(t => new GradeBand { Grade = t.grade, MinPercent = t.min, GradePoint = t.gp, Remark = t.remark }).ToList();
        var pdf = ExamsPdf.ProgressCards(company, annual ? "Annual 2026-27" : "FA-1", "2026-27", new[] { card }, scale,
            annual ? null : new Exam { Name = "FA-1" }, "A", 35, annual ? new[] { 5m, 5, 40, 5, 5, 40 } : null);
        var dir = Environment.GetEnvironmentVariable("EXAM_CARDS_DIR");
        if (dir != null) File.WriteAllBytes(Path.Combine(dir, $"card-{subjects}-{areas}-{annual}.pdf"), pdf);
        Regex.Matches(Encoding.Latin1.GetString(pdf), @"/Type\s*/Page\b").Count.Should().Be(1);
    }

    /// <summary>The chart: short exam names, a bar with P / F for each finished exam, only a dash for the next one.</summary>
    [Fact]
    public void Progress_chart_shows_finished_exams_and_the_next_one()
    {
        QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community;
        var bars = new[] { new ChartBar("FA-1", 3.0m, false), new ChartBar("FA-2", 7.7m, true), new ChartBar("Summative-1", 5.7m, false), new ChartBar("FA-3", null, null) };
        var svg = ExamsPdf.ChartSvg(200, 200, bars, 10, 3.5m);
        svg.Should().NotContain("<text", "text inside the picture disappears on a server without fonts");
        Regex.Matches(svg, "fill=\"#EA580C\"").Count.Should().Be(2, "two exams with a failed subject");
        Regex.Matches(svg, "fill=\"#1E3A8A\"").Count.Should().Be(2, "one passed exam: its bar and its chip");
        bars.Select(b => ExamsPdf.ChartLabel(b.Label)).Should().Equal("F1", "F2", "S1", "F3");
        ExamsPdf.ChartLabel("Quarterly").Should().Be("Quarterly");

        var dir = Environment.GetEnvironmentVariable("EXAM_CARDS_DIR");
        if (dir == null) return;
        SubjectResult Row(int id, string name, decimal max, decimal fa, decimal sa, string grade, decimal gp, bool failed = false) =>
            new(id, name, max, fa + sa, false, (fa + sa) * 100 / max, grade, gp, failed, true, fa, sa, max * 0.2m, max * 0.8m);
        var result = new StudentResult(1, "Ananya Reddy", "770", 3, "Girl", new()
        {
            Row(1, "Telugu-1st", 100, 9, 47, "C1", 6), Row(2, "Hindi-2nd", 100, 9.5m, 71, "B1", 8), Row(3, "English", 100, 6.5m, 69, "B1", 8),
            Row(4, "Maths", 100, 3.5m, 26, "D2", 3, true), Row(5, "Phy.Sci", 50, 3, 12, "D2", 3, true), Row(6, "Bio.Sci", 50, 4.3m, 25, "C1", 6),
            Row(7, "Social", 100, 8.5m, 49, "C1", 6)
        }, 343.3m, 600, 57.2m, "C1", 5.7m, true, 1, null, false);
        var scale = ExamResults.TelanganaScale.Select(t => new GradeBand { Grade = t.grade, MinPercent = t.min, GradePoint = t.gp, Remark = t.remark }).ToList();
        foreach (var (file, chart) in new[] { ("design", bars), ("last-exam", bars[..3]) })
            File.WriteAllBytes(Path.Combine(dir, $"{file}.pdf"), ExamsPdf.ProgressCards(new CompanySettings { LegalName = "Sri Vidya High School" }, "Summative-1", "2026-27",
                new[] { new ProgressCard(result, "X-Class", new CardParent("Father", "Suresh Reddy"), new AttendanceSummary(80, 45), null,
                    new CardChild(new DateTime(2010, 4, 4), "Girl", null), chart) }, scale,
                new Exam { Name = "SA-1", Kind = Exam.Summative, InternalPercent = 20 }, "A", 35));
    }

    private sealed class NoAudit : IAuditService
    {
        public Task LogAsync(string action, string entityType, string? entityId, string description, string username,
            int? userId = null, string? oldValues = null, string? newValues = null, string? ipAddress = null) => Task.CompletedTask;
    }

    private sealed class Settings : ICompanySettingsService
    {
        private readonly HrmsDbContext _db;
        public Settings(HrmsDbContext db) => _db = db;
        public Task<CompanySettings> GetAsync() => _db.CompanySettings.FirstAsync();
    }
}
