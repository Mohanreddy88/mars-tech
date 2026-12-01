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
        rows[2].Errors.Should().Contain(e => e.Contains("Gender")).And.Contain(e => e.Contains("Date of Birth"));
        rows[3].Errors.Should().Contain(e => e.Contains("Father's Mobile"));
        rows[4].Errors.Should().Contain(e => e.Contains("Aadhaar"));
        rows[5].Errors.Should().Contain(e => e.Contains("already on the list"));
        rows[6].Ok.Should().BeTrue();
        rows[7].Errors.Should().Contain(e => e.Contains("twice in the file"));
    }

    [Fact]
    public async Task A_file_without_the_headings_is_refused()
    {
        var (_, error) = await AdmissionImport.ReadAsync(Setup(), File(new[] { "Name", "Std" }, new object?[] { "A", "B" }));
        error.Should().Contain("Student Name");
        var (_, notExcel) = await AdmissionImport.ReadAsync(Setup(), new MemoryStream("name,class"u8.ToArray()));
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
