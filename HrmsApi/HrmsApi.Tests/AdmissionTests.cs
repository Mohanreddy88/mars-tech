using System.Security.Claims;
using FluentAssertions;
using HrmsApi.Controllers;
using HrmsApi.Data;
using HrmsApi.Models;
using HrmsApi.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace HrmsApi.Tests;

/// <summary>
/// India admission (Step 1): admission form checks (Aadhaar, PEN, APAAR, PIN, Telangana districts),
/// Aadhaar kept encrypted, automatic admission numbers, classes with standard / section, academic
/// years, roll numbers and year-end promotion. Malaysian companies ignore the admission details.
/// </summary>
public class AdmissionTests
{
    // Aadhaar numbers with a correct Verhoeff check digit (UIDAI test numbers)
    private const string ValidAadhaar = "9999 4105 7058";
    private const string Key = "unit-test-secret-key-0123456789-abcdefghij";

    private static HrmsDbContext Setup(string country = "IN")
    {
        var db = new HrmsDbContext(new DbContextOptionsBuilder<HrmsDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        db.Users.Add(new User { Id = 1, Username = "admin", Email = "admin@school.test", Role = "Admin", IsActive = true });
        db.CompanySettings.Add(new CompanySettings { Id = 1, LegalName = "Sri Vidya School", SchoolFeaturesEnabled = true, Country = country });
        db.SaveChanges();
        return db;
    }

    private static IConfiguration Config() =>
        new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Jwt:Key"] = Key }).Build();

    private static ControllerContext AdminContext() => new()
    {
        HttpContext = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity(new[]
                { new Claim(ClaimTypes.NameIdentifier, "1"), new Claim(ClaimTypes.Role, "Admin") }, "test"))
        }
    };

    private static SchoolController School(HrmsDbContext db) =>
        new(db, new Settings(db), new NoAudit(), Config()) { ControllerContext = AdminContext() };

    private static AdmissionController Admission(HrmsDbContext db) =>
        new(db, new Settings(db), new NoAudit(), null!, Config()) { ControllerContext = AdminContext() };

    private static StudentRequest Child(string name, AdmissionDetailsRequest? admission = null, int? classId = null) => new()
    {
        FullName = name, DateOfBirth = new DateTime(2018, 6, 1), Gender = "Girl", ClassId = classId, Admission = admission
    };

    private static string? Message(IActionResult r) =>
        (r as ObjectResult)?.Value?.GetType().GetProperty("message")?.GetValue((r as ObjectResult)!.Value) as string;

    // ── Checks ──────────────────────────────────────────────────────

    [Theory]
    [InlineData("9999 4105 7058", true)]
    [InlineData("999971658847", true)]
    [InlineData("9999 4105 7059", false)]   // wrong check digit
    [InlineData("9999 1405 7058", false)]   // two digits swapped
    [InlineData("1234 5678 9012", false)]   // can't start with 1
    [InlineData("99994105705", false)]      // 11 digits
    [InlineData("9999-4105-705A", false)]
    public void Aadhaar_needs_12_digits_and_a_correct_check_digit(string number, bool valid) =>
        IndiaSchool.IsValidAadhaar(number).Should().Be(valid);

    [Fact]
    public void Admission_form_checks_pen_apaar_pin_and_district()
    {
        AdmissionForm.Validate(new AdmissionDetailsRequest { Pen = "1234567890" }).Should().NotBeNull();        // 10 digits
        AdmissionForm.Validate(new AdmissionDetailsRequest { Pen = "12345678901" }).Should().BeNull();
        AdmissionForm.Validate(new AdmissionDetailsRequest { ApaarId = "12345678901X" }).Should().NotBeNull();
        AdmissionForm.Validate(new AdmissionDetailsRequest { PinCode = "050001" }).Should().NotBeNull();
        AdmissionForm.Validate(new AdmissionDetailsRequest { PinCode = "500001" }).Should().BeNull();
        AdmissionForm.Validate(new AdmissionDetailsRequest { Category = "OBC" }).Should().NotBeNull();          // not a Telangana category
        AdmissionForm.Validate(new AdmissionDetailsRequest { Category = "BC-B" }).Should().BeNull();
        AdmissionForm.Validate(new AdmissionDetailsRequest { District = "Pune" }).Should().NotBeNull();
        AdmissionForm.Validate(new AdmissionDetailsRequest { District = "Medchal-Malkajgiri" }).Should().BeNull();
        AdmissionForm.Validate(new AdmissionDetailsRequest { State = "Maharashtra", District = "Pune" }).Should().BeNull();
        IndiaSchool.TelanganaDistricts.Should().HaveCount(33);
    }

    // ── Saving a child with the admission form ──────────────────────

    [Fact]
    public async Task Aadhaar_is_stored_encrypted_and_shown_masked()
    {
        var db = Setup();
        var r = await School(db).CreateStudent(Child("Lasya Reddy", new AdmissionDetailsRequest
        {
            Aadhaar = ValidAadhaar, Category = "OC", Religion = "Hindu", MotherTongue = "Telugu", Pen = "12345678901",
            District = "Hyderabad", PinCode = "500032", IdentificationMark1 = "A mole on the right cheek"
        }));
        r.Should().BeOfType<OkObjectResult>();

        var a = db.StudentAdmissions.Single();
        a.AadhaarLast4.Should().Be("7058");
        a.AadhaarEncrypted.Should().NotContain("999941057058");
        SecretBox.TryDecrypt(a.AadhaarEncrypted, Key, IndiaSchool.AadhaarPurpose).Should().Be("999941057058");

        var details = (AdmissionDetailsDto)((OkObjectResult)await Admission(db).GetDetails(a.StudentId)).Value!;
        details.AadhaarMasked.Should().Be("XXXX XXXX 7058");
        details.Category.Should().Be("OC");

        var shown = (OkObjectResult)await Admission(db).ShowAadhaar(a.StudentId);
        shown.Value!.GetType().GetProperty("aadhaar")!.GetValue(shown.Value).Should().Be("9999 4105 7058");
    }

    [Fact]
    public async Task Editing_without_an_aadhaar_keeps_it_and_empty_removes_it()
    {
        var db = Setup();
        await School(db).CreateStudent(Child("Lasya Reddy", new AdmissionDetailsRequest { Aadhaar = ValidAadhaar }));
        var id = db.Students.Single().Id;

        await School(db).UpdateStudent(id, Child("Lasya Reddy", new AdmissionDetailsRequest { Aadhaar = null, Religion = "Hindu" }));
        db.StudentAdmissions.AsNoTracking().Single().AadhaarLast4.Should().Be("7058");

        await School(db).UpdateStudent(id, Child("Lasya Reddy", new AdmissionDetailsRequest { Aadhaar = "" }));
        db.StudentAdmissions.AsNoTracking().Single().AadhaarEncrypted.Should().BeNull();
    }

    [Fact]
    public async Task A_wrong_aadhaar_or_a_pen_already_used_is_refused()
    {
        var db = Setup();
        Message(await School(db).CreateStudent(Child("A", new AdmissionDetailsRequest { Aadhaar = "9999 4105 7059" })))
            .Should().Contain("Aadhaar");
        await School(db).CreateStudent(Child("B", new AdmissionDetailsRequest { Pen = "12345678901" }));
        Message(await School(db).CreateStudent(Child("C", new AdmissionDetailsRequest { Pen = "12345678901" })))
            .Should().Contain("already on another child");
    }

    [Fact]
    public async Task Malaysian_companies_ignore_the_admission_details()
    {
        var db = Setup("MY");
        var r = await School(db).CreateStudent(Child("Aisyah", new AdmissionDetailsRequest { Aadhaar = "not checked" }));
        r.Should().BeOfType<OkObjectResult>();
        db.StudentAdmissions.Should().BeEmpty();
    }

    [Fact]
    public async Task Automatic_admission_numbers_skip_numbers_already_used()
    {
        var db = Setup();
        var s = db.CompanySettings.Single();
        s.AdmissionNoAuto = true; s.AdmissionNoPrefix = "SVS/"; s.AdmissionNoNext = 1001;
        db.Students.Add(new Student { FullName = "Old", AdmissionNo = "SVS/1001" });
        db.SaveChanges();

        await School(db).CreateStudent(Child("Lasya"));
        var varun = Child("Varun");
        varun.AdmissionNo = "MANUAL-7";           // sent by the browser: ignored, the counter decides
        await School(db).CreateStudent(varun);
        await School(db).CreateStudent(Child("Tanvi"));

        db.Students.Single(x => x.FullName == "Lasya").AdmissionNo.Should().Be("SVS/1002");
        db.Students.Single(x => x.FullName == "Varun").AdmissionNo.Should().Be("SVS/1003");
        db.Students.Single(x => x.FullName == "Tanvi").AdmissionNo.Should().Be("SVS/1004");
        db.CompanySettings.Single().AdmissionNoNext.Should().Be(1005);
    }

    [Fact]
    public async Task Admin_can_correct_an_automatic_admission_number_later()
    {
        var db = Setup();
        var s = db.CompanySettings.Single();
        s.AdmissionNoAuto = true; s.AdmissionNoPrefix = "SVS/"; s.AdmissionNoNext = 10;
        db.SaveChanges();

        var peek = await IndiaSchool.PeekAdmissionNoAsync(db, s);
        peek.Should().Be("SVS/10");
        db.CompanySettings.Single().AdmissionNoNext.Should().Be(10);   // a preview changes nothing

        await School(db).CreateStudent(Child("Lasya"));
        var lasya = db.Students.Single(x => x.FullName == "Lasya");
        lasya.AdmissionNo.Should().Be("SVS/10");

        var edit = Child("Lasya");
        edit.AdmissionNo = "SVS/0010-A";
        (await School(db).UpdateStudent(lasya.Id, edit)).Should().BeOfType<OkObjectResult>();
        db.Students.Single(x => x.FullName == "Lasya").AdmissionNo.Should().Be("SVS/0010-A");
    }

    // ── Reading the previous school's TC ────────────────────────────

    private sealed class TcAi(string? json) : IAssistantAi
    {
        public bool HasServerKey => true;
        public string Model => "test-model";
        public string? LastMediaType { get; private set; }
        public Task<string?> CheckKeyAsync(string apiKey, CancellationToken ct) => Task.FromResult<string?>(null);
        public Task<AiAnswer?> AnswerAsync(string? companyKey, AssistantTools tools, string system, IReadOnlyList<ChatTurn> history,
            string question, CancellationToken ct) => Task.FromResult<AiAnswer?>(null);
        public Task<AiExtract?> ExtractAsync(string? companyKey, byte[] file, string mediaType, string instruction,
            Dictionary<string, System.Text.Json.JsonElement> schema, CancellationToken ct)
        {
            LastMediaType = mediaType;
            return Task.FromResult<AiExtract?>(new AiExtract(json, 1000, 200));
        }
    }

    private static IFormFile Jpeg() =>
        new FormFile(new MemoryStream(new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 1, 2, 3 }), 0, 7, "file", "tc.jpg");

    [Fact]
    public void Tc_reading_keeps_only_real_dates_and_values_from_our_lists()
    {
        var r = TcReader.Parse("""
            { "studentName": "  Lasya   Reddy ", "fatherName": "Ravi Reddy", "motherName": "", "dateOfBirth": "2015-06-15",
              "gender": "girl", "religion": "Hindu", "category": "BC-D", "subCaste": "", "nationality": "Indian",
              "motherTongue": "Klingon", "identificationMark1": "A mole on the left cheek", "identificationMark2": "",
              "pen": "1234 5678 901", "apaarId": "123", "previousSchool": "ZPHS Kondapur", "previousClass": "5th",
              "previousTcNo": "TC/245", "previousTcDate": "2031-01-01", "oldAdmissionNo": "", "leavingDate": "2026-04-23" }
            """, new DateTime(2026, 6, 1));
        r.StudentName.Should().Be("Lasya Reddy");
        r.MotherName.Should().BeNull();
        r.DateOfBirth.Should().Be("2015-06-15");
        r.Gender.Should().Be("Girl");
        r.Category.Should().Be("BC-D");
        r.MotherTongue.Should().BeNull();          // not one of our choices
        r.Pen.Should().Be("12345678901");
        r.ApaarId.Should().BeNull();               // not 12 digits
        r.PreviousTcDate.Should().BeNull();        // in the future
        r.LeavingDate.Should().Be("2026-04-23");
        r.Found.Should().Be(13);
    }

    [Fact]
    public async Task Reading_a_tc_needs_the_ai_switched_on()
    {
        var db = Setup();
        var r = await Admission(db).ReadTc(Jpeg(), new TcAi("{}"));
        r.Should().BeOfType<BadRequestObjectResult>();
        Message(r).Should().Contain("Connect AI");
    }

    [Fact]
    public async Task Reading_a_tc_returns_the_fields_and_logs_the_ai_use()
    {
        var db = Setup();
        db.CompanySettings.Single().AssistantAiEnabled = true;
        db.SaveChanges();
        var ai = new TcAi("""{ "studentName": "Varun", "previousSchool": "Little Flower School", "previousClass": "UKG" }""");

        var r = await Admission(db).ReadTc(Jpeg(), ai);

        var read = (r as OkObjectResult)!.Value.Should().BeOfType<TcReadResult>().Subject;
        read.StudentName.Should().Be("Varun");
        read.PreviousSchool.Should().Be("Little Flower School");
        read.Found.Should().Be(3);
        ai.LastMediaType.Should().Be("image/jpeg");
        db.BotAiUsageLog.Single().Succeeded.Should().BeTrue();
    }

    // ── Classes ─────────────────────────────────────────────────────

    [Fact]
    public async Task Standard_classes_get_standard_section_and_medium()
    {
        var db = Setup();
        await School(db).CreateStandardClasses(new StandardClassesRequest { From = "UKG", To = "1st", Sections = new() { "A", "B" }, Medium = "English" });
        var c = db.SchoolClasses.Single(x => x.Name == "1st-B");
        (c.Standard, c.Section, c.Medium).Should().Be(("1st", "B", "English"));

        var ukgA = db.SchoolClasses.Single(x => x.Name == "UKG-A");
        IndiaSchool.SuggestNextClass(ukgA, db.SchoolClasses.ToList())!.Name.Should().Be("1st-A");
        IndiaSchool.SuggestNextClass(c, db.SchoolClasses.ToList()).Should().BeNull();   // no 2nd class yet
    }

    [Fact]
    public async Task Class_name_defaults_to_standard_and_section()
    {
        var db = Setup();
        var r = await School(db).CreateClass(new SchoolClassRequest { Standard = "6th", Section = "c", Medium = "Telugu" });
        r.Should().BeOfType<OkObjectResult>();
        var c = db.SchoolClasses.Single();
        (c.Name, c.Section, c.Medium).Should().Be(("6th-C", "C", "Telugu"));
    }

    // ── Academic years, roll numbers, promotion ─────────────────────

    private static async Task<(HrmsDbContext db, int ukg, int first)> SchoolWithChildren()
    {
        var db = Setup();
        db.SchoolClasses.AddRange(
            new SchoolClass { Id = 10, Name = "UKG-A", Standard = "UKG", Section = "A" },
            new SchoolClass { Id = 11, Name = "1st-A", Standard = "1st", Section = "A" });
        db.Students.AddRange(
            new Student { Id = 1, FullName = "Varun", Gender = "Boy", ClassId = 10, AdmissionNo = "12" },
            new Student { Id = 2, FullName = "Anika", Gender = "Girl", ClassId = 10, AdmissionNo = "9" },
            new Student { Id = 3, FullName = "Charan", Gender = "Boy", ClassId = 10, AdmissionNo = "10" },
            new Student { Id = 4, FullName = "Old Boy", Gender = "Boy", ClassId = 10, IsActive = false });
        db.SaveChanges();
        await Admission(db).CreateYear(new AcademicYearRequest { Name = "2026-27", StartDate = new(2026, 4, 1), EndDate = new(2027, 3, 31) });
        return (db, 10, 11);
    }

    [Fact]
    public async Task The_first_year_is_current_and_puts_every_active_child_on_it()
    {
        var (db, ukg, _) = await SchoolWithChildren();
        db.AcademicYears.Single().IsCurrent.Should().BeTrue();
        db.StudentEnrolments.Select(e => e.StudentId).Should().BeEquivalentTo(new[] { 1, 2, 3 });
        db.StudentEnrolments.Should().OnlyContain(e => e.ClassId == ukg);

        // Overlapping dates are refused
        Message(await Admission(db).CreateYear(new AcademicYearRequest { Name = "x", StartDate = new(2027, 1, 1), EndDate = new(2027, 12, 31) }))
            .Should().Contain("overlap");
    }

    [Fact]
    public async Task Roll_numbers_by_name_admission_no_or_girls_first()
    {
        var (db, ukg, _) = await SchoolWithChildren();
        int Roll(int id) => db.StudentEnrolments.AsNoTracking().Single(e => e.StudentId == id).RollNo!.Value;

        await Admission(db).AssignRollNumbers(ukg, new RollNumbersRequest { Order = "name" });
        (Roll(2), Roll(3), Roll(1)).Should().Be((1, 2, 3));                 // Anika, Charan, Varun

        await Admission(db).AssignRollNumbers(ukg, new RollNumbersRequest { Order = "admissionNo" });
        (Roll(2), Roll(3), Roll(1)).Should().Be((1, 2, 3));                 // 9, 10, 12 (as numbers)

        await Admission(db).AssignRollNumbers(ukg, new RollNumbersRequest { Order = "boysFirst" });
        (Roll(3), Roll(1), Roll(2)).Should().Be((1, 2, 3));                 // Charan, Varun, then Anika

        // The child list shows them in roll-number order
        var list = (List<StudentDto>)((OkObjectResult)await School(db).GetStudents(ukg)).Value!;
        list.Select(s => s.RollNo).Should().Equal(1, 2, 3);
    }

    [Fact]
    public async Task Promote_whole_school_moves_undecided_children_up_and_leaves_decided_ones()
    {
        var (db, ukg, first) = await SchoolWithChildren();
        db.SchoolClasses.Add(new SchoolClass { Id = 12, Name = "10th-A", Standard = "10th", Section = "A" });
        db.Students.Add(new Student { Id = 5, FullName = "Senior", Gender = "Girl", ClassId = 12 });
        db.SaveChanges();
        await Admission(db).CreateYear(new AcademicYearRequest { Name = "2027-28", StartDate = new(2027, 4, 1), EndDate = new(2028, 3, 31) });
        var next = db.AcademicYears.Single(y => y.Name == "2027-28").Id;

        // Charan is kept back by hand first
        await Admission(db).Promote(new PromotionRequest { ClassId = ukg, Rows = new() { new PromotionRow { StudentId = 3, Action = "Detain" } } });

        var r = (OkObjectResult)await Admission(db).PromoteAll();
        r.Value!.GetType().GetProperty("promoted")!.GetValue(r.Value).Should().Be(2);          // Varun, Anika
        ((List<string>)r.Value!.GetType().GetProperty("skipped")!.GetValue(r.Value)!).Should().Contain("10th-A");   // next is 11th: no class

        db.StudentEnrolments.AsNoTracking().Where(e => e.AcademicYearId == next).ToDictionary(e => e.StudentId, e => e.ClassId)
            .Should().BeEquivalentTo(new Dictionary<int, int?> { [1] = first, [2] = first, [3] = ukg });

        // Nothing left to do: a second run changes nothing
        var again = (OkObjectResult)await Admission(db).PromoteAll();
        again.Value!.GetType().GetProperty("promoted")!.GetValue(again.Value).Should().Be(0);
    }

    [Fact]
    public void Next_class_is_found_from_the_name_when_no_standard_is_saved()
    {
        var classes = new List<SchoolClass>
        {
            new() { Id = 1, Name = "LKG-B" }, new() { Id = 2, Name = "UKG-A" }, new() { Id = 3, Name = "ukg-b" },
            new() { Id = 4, Name = "1st", Standard = "1st" }, new() { Id = 5, Name = "Sunflowers" }
        };
        IndiaSchool.SuggestNextClass(classes[0], classes)!.Id.Should().Be(3);   // LKG-B → UKG-B (same section)
        IndiaSchool.SuggestNextClass(classes[1], classes)!.Id.Should().Be(4);   // UKG-A → the only 1st
        IndiaSchool.SuggestNextClass(classes[4], classes).Should().BeNull();    // not a known standard
    }

    [Fact]
    public async Task Promotion_moves_children_when_the_next_year_becomes_current()
    {
        var (db, ukg, first) = await SchoolWithChildren();
        await Admission(db).CreateYear(new AcademicYearRequest { Name = "2027-28", StartDate = new(2027, 4, 1), EndDate = new(2028, 3, 31) });
        var next = db.AcademicYears.Single(y => y.Name == "2027-28").Id;

        var r = await Admission(db).Promote(new PromotionRequest
        {
            ClassId = ukg, ToClassId = first,
            Rows = new()
            {
                new PromotionRow { StudentId = 1, Action = "Promote" },
                new PromotionRow { StudentId = 2, Action = "Detain" },
                new PromotionRow { StudentId = 3, Action = "Leave", LeavingReason = "Moved to Warangal" }
            }
        });
        r.Should().BeOfType<OkObjectResult>();

        // Nothing moves until the new year starts; the child who left is no longer active
        db.Students.AsNoTracking().Single(s => s.Id == 1).ClassId.Should().Be(ukg);
        db.Students.AsNoTracking().Single(s => s.Id == 3).IsActive.Should().BeFalse();
        db.StudentAdmissions.Single(a => a.StudentId == 3).LeavingReason.Should().Be("Moved to Warangal");

        await Admission(db).MakeCurrent(next);
        db.AcademicYears.Single(y => y.IsCurrent).Name.Should().Be("2027-28");
        db.Students.AsNoTracking().Single(s => s.Id == 1).ClassId.Should().Be(first);   // promoted
        db.Students.AsNoTracking().Single(s => s.Id == 2).ClassId.Should().Be(ukg);     // kept back
        db.StudentEnrolments.Where(e => e.AcademicYearId == next).Select(e => e.StudentId).Should().BeEquivalentTo(new[] { 1, 2 });
        var old = db.StudentEnrolments.Where(e => e.AcademicYearId != next).ToDictionary(e => e.StudentId, e => e.Status);
        old.Should().BeEquivalentTo(new Dictionary<int, string>
            { [1] = StudentEnrolment.Promoted, [2] = StudentEnrolment.Detained, [3] = StudentEnrolment.Left });
    }

    [Fact]
    public async Task Promotion_needs_the_next_year_and_a_different_class()
    {
        var (db, ukg, _) = await SchoolWithChildren();
        Message(await Admission(db).Promote(new PromotionRequest { ClassId = ukg, ToClassId = 11, Rows = new() { new PromotionRow { StudentId = 1 } } }))
            .Should().Contain("next academic year");

        await Admission(db).CreateYear(new AcademicYearRequest { Name = "2027-28", StartDate = new(2027, 4, 1), EndDate = new(2028, 3, 31) });
        Message(await Admission(db).Promote(new PromotionRequest { ClassId = ukg, ToClassId = ukg, Rows = new() { new PromotionRow { StudentId = 1 } } }))
            .Should().Contain("another class");
    }

    [Fact]
    public async Task Changing_a_childs_class_moves_the_current_year_record()
    {
        var (db, _, first) = await SchoolWithChildren();
        await School(db).UpdateStudent(1, new StudentRequest { FullName = "Varun", Gender = "Boy", ClassId = first, AdmissionNo = "12", ClassChangeReason = "Entered in the wrong class" });
        db.StudentEnrolments.AsNoTracking().Single(e => e.StudentId == 1).ClassId.Should().Be(first);
    }

    [Fact]
    public async Task During_the_year_a_child_only_changes_section()
    {
        var (db, ukg, first) = await SchoolWithChildren();
        var r = await School(db).UpdateStudent(1, new StudentRequest { FullName = "Varun", Gender = "Boy", ClassId = first, AdmissionNo = "12" });
        Message(r).Should().Contain("Promotion");
        Message(await Admission(db).ChangeSection(new ChangeSectionRequest { StudentIds = new() { 1 }, ClassId = first })).Should().Contain("Promotion");

        var from = db.SchoolClasses.Single(c => c.Id == ukg);
        var other = new SchoolClass { Name = IndiaSchool.StandardOf(from) + "-Z", BranchId = from.BranchId };
        db.SchoolClasses.Add(other);
        db.SaveChanges();
        var ids = db.Students.Where(s => s.ClassId == ukg && s.IsActive).Select(s => s.Id).ToList();
        (await Admission(db).ChangeSection(new ChangeSectionRequest { StudentIds = ids, ClassId = other.Id })).Should().BeOfType<OkObjectResult>();
        db.Students.Where(s => ids.Contains(s.Id)).Should().OnlyContain(s => s.ClassId == other.Id);
        db.StudentEnrolments.AsNoTracking().Where(e => ids.Contains(e.StudentId)).Should().OnlyContain(e => e.ClassId == other.Id && e.RollNo == null);
    }

    // ── Documents and menu ──────────────────────────────────────────

    [Fact]
    public void Documents_are_recognised_by_their_content()
    {
        AdmissionController.DetectDocument("%PDF-1.7"u8.ToArray())!.Value.ext.Should().Be(".pdf");
        AdmissionController.DetectDocument(new byte[] { 0xFF, 0xD8, 0xFF, 0xE0 })!.Value.ext.Should().Be(".jpg");
        AdmissionController.DetectDocument("<html>"u8.ToArray()).Should().BeNull();
    }

    [Fact]
    public void Only_india_has_the_academic_year_page()
    {
        SchoolMenu.ForAdmin("IN").Should().Contain(i => i.Key == "academic-year");
        SchoolMenu.ForAdmin("MY").Should().NotContain(i => i.Key == "academic-year");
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
