using ClosedXML.Excel;
using FluentAssertions;
using HrmsApi.Data;
using HrmsApi.Models;
using HrmsApi.Services;
using Microsoft.EntityFrameworkCore;

namespace HrmsApi.Tests;

/// <summary>
/// Admission → Import from Excel (India): the template, reading rows by heading, the same checks as
/// the admission form, duplicates, parents shared by brothers and sisters, automatic admission numbers.
/// </summary>
public class AdmissionImportTests
{
    private const string Key = "unit-test-secret-key-0123456789-abcdefghij";

    private static HrmsDbContext Setup()
    {
        var db = new HrmsDbContext(new DbContextOptionsBuilder<HrmsDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        db.CompanySettings.Add(new CompanySettings { Id = 1, LegalName = "Sri Vidya School", SchoolFeaturesEnabled = true, Country = "IN" });
        db.SchoolClasses.AddRange(new SchoolClass { Id = 1, Name = "LKG-A" }, new SchoolClass { Id = 2, Name = "1st-A" });
        db.SaveChanges();
        return db;
    }

    /// <summary>An .xlsx with these headings in row 1 and these rows below.</summary>
    private static MemoryStream File(string[] headings, params object?[][] rows)
    {
        using var wb = new XLWorkbook();
        var ws = wb.AddWorksheet("Students");
        for (var c = 0; c < headings.Length; c++) ws.Cell(1, c + 1).Value = headings[c];
        for (var r = 0; r < rows.Length; r++)
            for (var c = 0; c < rows[r].Length; c++)
                ws.Cell(r + 2, c + 1).Value = rows[r][c] switch
                {
                    null => Blank.Value,
                    DateTime d => d,
                    double n => n,
                    var v => v.ToString()
                };
        var ms = new MemoryStream();
        wb.SaveAs(ms);
        ms.Position = 0;
        return ms;
    }

    private static readonly string[] Basic = { "Student Name*", "Class*", "Gender", "Date of Birth", "Father's Name", "Father's Mobile", "Mother's Name", "Mother's Mobile", "Aadhaar", "Category" };

    [Fact]
    public async Task Good_rows_are_read_with_dates_mobiles_and_classes()
    {
        var db = Setup();
        var (rows, error) = await AdmissionImport.ReadAsync(db, File(Basic,
            new object?[] { "Lasya Reddy", "lkg a", "Girl", "15-06-2021", "Ravi Reddy", "98765 43210", "Swathi", "09123456780", "9999 4105 7058", "bc-b" },
            new object?[] { "Varun Rao", "1st-A", "M", new DateTime(2019, 3, 2), "Kiran Rao", 9000000001d, null, null, null, null }));

        error.Should().BeNull();
        rows.Should().HaveCount(2).And.OnlyContain(r => r.Ok);
        var lasya = rows[0];
        (lasya.ClassId, lasya.Gender, lasya.DateOfBirth).Should().Be((1, "Girl", new DateTime(2021, 6, 15)));
        lasya.Father!.Phone.Should().Be("+919876543210");
        lasya.Mother!.Phone.Should().Be("+919123456780");
        lasya.Admission.Category.Should().Be("BC-B");
        rows[1].Gender.Should().Be("Boy");
        rows[1].Father!.Phone.Should().Be("+919000000001");   // a number cell
    }

    [Fact]
    public async Task Problems_are_listed_per_row()
    {
        var db = Setup();
        db.Students.Add(new Student { FullName = "Old Child", DateOfBirth = new DateTime(2020, 1, 1) });
        db.SaveChanges();

        var (rows, _) = await AdmissionImport.ReadAsync(db, File(Basic,
            new object?[] { "", "LKG-A" },
            new object?[] { "Asha", "UKG-Z" },
            new object?[] { "Ravi", "LKG-A", "Other", "31-02-2020" },
            new object?[] { "Tej", "LKG-A", null, null, "Father", "12345" },
            new object?[] { "Mani", "LKG-A", null, null, null, null, null, null, "9999 4105 7059" },
            new object?[] { "Old Child", "LKG-A", null, "01-01-2020" },
            new object?[] { "Twin", "LKG-A", null, "01-01-2021" },
            new object?[] { "Twin", "LKG-A", null, "01-01-2021" }));

        rows[0].Errors.Should().Contain(e => e.Contains("Student Name is empty"));
        rows[1].Errors.Should().Contain(e => e.Contains("UKG-Z") && e.Contains("doesn't exist"));
        // Values that can't be used don't stop the child: left empty, with a warning
        rows.Skip(2).Take(3).Should().OnlyContain(r => r.Ok);
        rows[2].Warnings.Should().Contain(e => e.Contains("Gender")).And.Contain(e => e.Contains("Date of Birth"));
        rows[3].Warnings.Should().Contain(e => e.Contains("Father's Mobile"));
        rows[4].Warnings.Should().Contain(e => e.Contains("Aadhaar"));
        rows[4].Admission.Aadhaar.Should().BeNull();
        rows[5].Errors.Should().Contain(e => e.Contains("already on the list"));
        rows[6].Ok.Should().BeTrue();
        rows[7].Errors.Should().Contain(e => e.Contains("twice in the file"));
    }

    [Fact]
    public async Task A_file_without_the_headings_is_refused()
    {
        var (_, error) = await AdmissionImport.ReadAsync(Setup(), File(new[] { "Item", "Price" }, new object?[] { "A", "B" }));
        error.Should().Contain("No student list");
        var (_, notExcel) = await AdmissionImport.ReadAsync(Setup(), new MemoryStream("%PDF-1.7"u8.ToArray()));
        notExcel.Should().Contain("Excel");
    }

    [Fact]
    public async Task Import_adds_children_details_and_shares_parents_between_siblings()
    {
        var db = Setup();
        db.Parents.Add(new Parent { Id = 50, FullName = "Swathi", Relationship = "Mother", Phone = "+919123456780" });
        db.SaveChanges();

        var (rows, _) = await AdmissionImport.ReadAsync(db, File(Basic,
            new object?[] { "Lasya Reddy", "LKG-A", "Girl", "15-06-2021", "Ravi Reddy", "9876543210", "Swathi R", "9123456780", "9999 4105 7058", "OC" },
            new object?[] { "Arjun Reddy", "1st-A", "Boy", "02-03-2019", "Ravi Reddy", "9876543210", "Swathi R", "9123456780" },
            new object?[] { "Bad Row", "Nope" }));
        rows[0].Notes.Should().Contain(n => n.Contains("already on the list: linked"));

        var ids = await AdmissionImport.ImportAsync(db, rows, db.CompanySettings.Single(), Key);

        ids.Should().HaveCount(2);
        db.Students.Should().HaveCount(2);
        // One new father for both children; the mother already on the list is linked, not added again
        db.Parents.Count(p => p.Relationship == "Father").Should().Be(1);
        db.Parents.Count(p => p.Relationship == "Mother").Should().Be(1);
        db.StudentParents.Count(sp => sp.ParentId == 50).Should().Be(2);

        var a = db.StudentAdmissions.Single(x => x.AadhaarLast4 != null);
        SecretBox.TryDecrypt(a.AadhaarEncrypted, Key, IndiaSchool.AadhaarPurpose).Should().Be("999941057058");
        a.Category.Should().Be("OC");
        a.AdmittedClass.Should().Be("LKG-A");
    }

    /// <summary>A government-portal style list: a title above the headings, other names, class and section apart.</summary>
    [Fact]
    public async Task Another_schools_file_is_understood()
    {
        var db = Setup();
        var (rows, error) = await AdmissionImport.ReadAsync(db, File(new[] { "36230000000_Students Detail (2024-25)" },
            new object?[] { "Class", "Section", "DOB", "Name", "Gender", "Mother Name", "Father Name", "AADHAAR No.", "Pincode", "Mobile No.",
                "Mother Tongue", "Social Category", "Highest Education Level of Mother/Father/Legal Guardian", "AADHAAR Validation Status" },
            new object?[] { "I", "A", "05/12/2018", "ASHA RAO", "Female", "LATHA", "SURESH RAO", "********4320", "500070", "9876543210", "140 - TELUGU - Telugu", "GENERAL", "4", "Not Defined" },
            new object?[] { "I", "A", "06/12/2016", "VIJAY RAO", "Male", "LATHA", "RAO SURESH", "NA", "500070", "9876543210", "50 - HINDI - Lamani/Lambadi/Labani", "OBC", "4", "Not Defined" },
            new object?[] { "I", "A", "07/12/2018", "IMRAN", "Male", "SANA", "KAREEM", "NA", "500070", "9876543210", "144 - URDU - Urdu", "ST", "4", "Not Defined" }));

        error.Should().BeNull();
        rows.Should().HaveCount(3).And.OnlyContain(r => r.Ok && r.ClassId == 2);
        (rows[0].FullName, rows[0].Gender, rows[0].DateOfBirth).Should().Be(("ASHA RAO", "Girl", new DateTime(2018, 12, 5)));
        (rows[0].Admission.Category, rows[0].Admission.MotherTongue, rows[0].Admission.Aadhaar, rows[0].Admission.PinCode).Should().Be(("OC", "Telugu", null, "500070"));
        rows[1].Admission.MotherTongue.Should().Be("Lambadi");
        rows[1].Admission.Category.Should().BeNull();
        rows[1].Warnings.Should().Contain(w => w.Contains("BC group"));

        await AdmissionImport.ImportAsync(db, rows, db.CompanySettings.Single(), Key);
        // Brother and sister share both parents; another family on the same mobile stays apart
        db.Parents.Count(p => p.Relationship == "Father").Should().Be(2);
        db.Parents.Count(p => p.Relationship == "Mother").Should().Be(2);
        db.Parents.Single(p => p.FullName == "KAREEM").Phone.Should().BeNull();
        db.Students.Single(s => s.FullName == "IMRAN").Notes.Should().Contain("+919876543210");
    }

    [Fact]
    public async Task Unknown_headings_are_matched_by_data_or_chosen_by_the_office()
    {
        var db = Setup();
        MemoryStream Csv() => new("Learner,Level,Kind,Ph\nAsha,Sun,F,9876543210\nVijay,Sun,M,9876543211\n"u8.ToArray());
        var f = await AdmissionImport.ReadFileAsync(db, Csv(), null);
        f.Error.Should().Contain("student's name");
        f.Columns.Select(c => c.Field).Should().Equal(null, null, "Gender", "Father's Mobile");
        f.Columns[3].Check.Should().BeTrue();

        var choices = new ImportChoices { Columns = new() { [1] = "Student Name", [2] = "Class", [3] = "Gender" } };
        f = await AdmissionImport.ReadFileAsync(db, Csv(), choices);
        f.Error.Should().BeNull();
        f.Rows.Should().OnlyContain(r => !r.Ok);
        choices.Classes = new() { [f.Classes.Single().Key] = 1 };
        f = await AdmissionImport.ReadFileAsync(db, Csv(), choices);
        f.Rows.Should().HaveCount(2).And.OnlyContain(r => r.Ok && r.ClassId == 1);
    }

    [Theory]
    [InlineData("VI", "A", "6th", "A")]
    [InlineData("Class 6-B", null, "6th", "B")]
    [InlineData("10th C", null, "10th", "C")]
    [InlineData("IX", null, "9th", null)]
    [InlineData("L.K.G", "Sec B", "LKG", "B")]
    [InlineData("First", null, "1st", null)]
    [InlineData("Sunflower", null, null, null)]
    public void Class_names_are_read(string raw, string? sec, string? standard, string? section) =>
        ImportColumns.ParseClass(raw, sec).Should().Be((standard, section));

    [Theory]
    [InlineData("SUMAN KORE", "Kore Suman", true)]
    [InlineData("Swathi", "Swathi R", true)]
    [InlineData("VENKATESH", "VENKATESHAM", true)]
    [InlineData("Ravi Reddy", "Kiran Reddy", false)]
    [InlineData("SURESH", "KAREEM", false)]
    public void Two_spellings_of_one_parent(string a, string b, bool same) => ImportColumns.SamePerson(a, b).Should().Be(same);

    [Fact]
    public async Task Import_gives_automatic_admission_numbers_in_order()
    {
        var db = Setup();
        var s = db.CompanySettings.Single();
        s.AdmissionNoAuto = true; s.AdmissionNoPrefix = "SVS/"; s.AdmissionNoNext = 7;
        db.Students.Add(new Student { FullName = "Old", AdmissionNo = "SVS/8" });
        db.SaveChanges();

        var headings = new[] { "Student Name", "Class", "Admission No" };
        var (rows, _) = await AdmissionImport.ReadAsync(db, File(headings,
            new object?[] { "A", "LKG-A" }, new object?[] { "B", "LKG-A", "SVS/9" }, new object?[] { "C", "LKG-A" }));
        await AdmissionImport.ImportAsync(db, rows, s, Key);

        db.Students.Single(x => x.FullName == "A").AdmissionNo.Should().Be("SVS/7");
        db.Students.Single(x => x.FullName == "B").AdmissionNo.Should().Be("SVS/9");
        db.Students.Single(x => x.FullName == "C").AdmissionNo.Should().Be("SVS/10");   // 8 and 9 are taken
        s.AdmissionNoNext.Should().Be(11);
    }

    [Fact]
    public async Task The_template_reads_back_as_an_empty_file_with_the_classes_listed()
    {
        var bytes = AdmissionImport.Template(new[] { "LKG-A", "1st-A" }, "Sri Vidya School");
        using var wb = new XLWorkbook(new MemoryStream(bytes));
        wb.Worksheet("Students").Cell(1, 1).GetString().Should().Be("Student Name*");
        wb.Worksheet("Lists").Cell(3, 1).GetString().Should().Be("1st-A");

        var (_, error) = await AdmissionImport.ReadAsync(Setup(), new MemoryStream(bytes));
        error.Should().Contain("no children");
    }
}
