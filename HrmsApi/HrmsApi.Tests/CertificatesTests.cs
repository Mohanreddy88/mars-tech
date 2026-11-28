using System.Security.Claims;
using ClosedXML.Excel;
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
/// India Step 3: Transfer Certificate (issue, one valid TC per child, duplicate, cancel), bonafide
/// certificate, ID cards and the UDISE+ export; dates and classes in words.
/// </summary>
public class CertificatesTests
{
    private const string Key = "unit-test-secret-key-0123456789-abcdefghij";

    private static HrmsDbContext Setup()
    {
        var db = new HrmsDbContext(new DbContextOptionsBuilder<HrmsDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        db.Users.Add(new User { Id = 1, Username = "admin", Email = "admin@school.test", Role = "Admin", IsActive = true });
        db.CompanySettings.Add(new CompanySettings { Id = 1, LegalName = "Sri Vidya School", Address = "Kukatpally, Hyderabad",
            SchoolFeaturesEnabled = true, Country = "IN", SchoolUdiseCode = "36290100101" });
        db.SchoolClasses.Add(new SchoolClass { Id = 6, Name = "6th-B", Standard = "6th", Section = "B", Medium = "English" });
        db.Students.Add(new Student { Id = 1, FullName = "Lasya Reddy", Gender = "Girl", ClassId = 6, AdmissionNo = "SVS/1001",
            DateOfBirth = new DateTime(2014, 6, 15), JoinedOn = new DateTime(2019, 6, 12) });
        db.StudentAdmissions.Add(new StudentAdmission { StudentId = 1, Category = "BC-B", Religion = "Hindu", BloodGroup = "O+",
            IdentificationMark1 = "A mole on the right cheek", AadhaarEncrypted = SecretBox.Encrypt("999941057058", Key, IndiaSchool.AadhaarPurpose), AadhaarLast4 = "7058" });
        db.Parents.Add(new Parent { Id = 1, FullName = "Ravi Reddy", Relationship = "Father", Phone = "+919876543210" });
        db.StudentParents.Add(new StudentParent { StudentId = 1, ParentId = 1 });
        db.SaveChanges();
        return db;
    }

    private static AdmissionController Admission(HrmsDbContext db) =>
        new(db, new Settings(db), new NoAudit(), null!,
            new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Jwt:Key"] = Key }).Build())
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    User = new ClaimsPrincipal(new ClaimsIdentity(new[]
                        { new Claim(ClaimTypes.NameIdentifier, "1"), new Claim(ClaimTypes.Name, "admin"), new Claim(ClaimTypes.Role, "Admin") }, "test"))
                }
            }
        };

    private static TcRequest Tc(string no = "1") => new()
    {
        TcNo = no, IssueDate = new DateTime(2026, 11, 20), LeavingDate = new DateTime(2026, 11, 15), ClassAtLeaving = "6th",
        Promotion = "Yes", Reason = "Parents moved to Warangal"
    };

    private static string? Message(IActionResult r) =>
        (r as ObjectResult)?.Value?.GetType().GetProperty("message")?.GetValue((r as ObjectResult)!.Value) as string;

    [Theory]
    [InlineData(2014, 6, 15, "Fifteenth June Two Thousand Fourteen")]
    [InlineData(2009, 1, 1, "First January Two Thousand Nine")]
    [InlineData(2020, 3, 20, "Twentieth March Two Thousand Twenty")]
    [InlineData(1999, 12, 31, "Thirty First December One Thousand Nine Hundred Ninety Nine")]
    public void Dates_in_words(int y, int m, int d, string words) =>
        IndiaSchool.DateInWords(new DateTime(y, m, d)).Should().Be(words);

    [Fact]
    public void Classes_in_words_and_udise_categories()
    {
        IndiaSchool.StandardInWords("6th").Should().Be("Sixth");
        IndiaSchool.StandardInWords("12th").Should().Be("Twelfth");
        IndiaSchool.StandardInWords("UKG").Should().Be("Upper Kindergarten (UKG)");
        IndiaSchool.StandardOf(new SchoolClass { Name = "7th-C" }).Should().Be("7th");
        IndiaSchool.UdiseCategory("BC-D").Should().Be("OBC");
        IndiaSchool.UdiseCategory("OC").Should().Be("General");
        IndiaSchool.UdiseMinority("Hindu").Should().BeNull();
        IndiaSchool.UdiseMinority("Muslim").Should().Be("Muslim");
    }

    [Fact]
    public async Task Issuing_a_tc_marks_the_child_as_left_and_only_one_valid_tc_is_allowed()
    {
        var db = Setup();
        var r = await Admission(db).IssueTc(1, Tc());
        r.Should().BeOfType<OkObjectResult>();

        var s = db.Students.AsNoTracking().Single();
        s.IsActive.Should().BeFalse();
        var a = db.StudentAdmissions.AsNoTracking().Single();
        (a.LeftOn, a.LeavingReason).Should().Be((new DateTime(2026, 11, 15), "Parents moved to Warangal"));

        Message(await Admission(db).IssueTc(1, Tc("2"))).Should().Contain("already has a TC");

        // Cancelled: a new one can be issued, and the number moves on
        var tcId = db.TransferCertificates.Single().Id;
        await Admission(db).CancelTc(tcId, new CancelTcRequest { Reason = "Wrong leaving date" });
        var info = (OkObjectResult)await Admission(db).GetTc(1);
        info.Value!.GetType().GetProperty("suggestedTcNo")!.GetValue(info.Value).Should().Be("2");
        Message(await Admission(db).IssueTc(1, Tc("1"))).Should().Contain("already used");
        (await Admission(db).IssueTc(1, Tc("2"))).Should().BeOfType<OkObjectResult>();
    }

    [Fact]
    public async Task Tc_dates_are_checked()
    {
        var db = Setup();
        var bad = Tc(); bad.LeavingDate = new DateTime(2026, 11, 25);
        Message(await Admission(db).IssueTc(1, bad)).Should().Contain("after the issue date");
        var early = Tc(); early.LeavingDate = new DateTime(2018, 1, 1); early.IssueDate = new DateTime(2018, 1, 2);
        Message(await Admission(db).IssueTc(1, early)).Should().Contain("before the date of admission");
    }

    [Fact]
    public async Task Tc_bonafide_and_id_cards_are_pdfs()
    {
        var db = Setup();
        await Admission(db).IssueTc(1, Tc());
        var tcId = db.TransferCertificates.Single().Id;

        foreach (var result in new[]
        {
            await Admission(db).TcPdf(tcId, duplicate: true),
            await Admission(db).Bonafide(1, "passport application"),
        })
        {
            var file = result.Should().BeOfType<FileContentResult>().Subject;
            file.ContentType.Should().Be("application/pdf");
            file.FileContents.Take(4).Should().Equal("%PDF"u8.ToArray());
        }

        // ID cards are for active children: the child has left now, so put another in the class
        db.Students.Add(new Student { Id = 2, FullName = "Varun Rao", Gender = "Boy", ClassId = 6 });
        db.ProfilePhotos.Add(new ProfilePhoto { StudentId = 2, ContentType = "image/png", Data = new byte[] { 1, 2, 3 } });   // damaged picture
        db.SaveChanges();
        var cards = (FileContentResult)await Admission(db).IdCards(6);
        cards.FileContents.Take(4).Should().Equal("%PDF"u8.ToArray());
    }

    [Fact]
    public void Id_cards_fill_several_pages()
    {
        var company = new CompanySettings { LegalName = "Sri Vidya School" };
        var kids = Enumerable.Range(1, 23).Select(i => new CertificateChild(
            new Student { Id = i, FullName = $"Child {i}" }, null, null, "Father", null, "+919876543210", i, null)).ToList();
        var pdf = CertificatesPdf.IdCards(company, kids, "2026-27");
        pdf.Take(4).Should().Equal("%PDF"u8.ToArray());
    }

    [Fact]
    public async Task Udise_export_masks_aadhaar_unless_asked()
    {
        var db = Setup();
        string Aadhaar(FileContentResult f)
        {
            using var wb = new XLWorkbook(new MemoryStream(f.FileContents));
            var ws = wb.Worksheet(1);
            var col = ws.Row(4).CellsUsed().First(c => c.GetString() == "Aadhaar Number").Address.ColumnNumber;
            ws.Cell(5, ws.Row(4).CellsUsed().First(c => c.GetString() == "Social Category").Address.ColumnNumber).GetString().Should().Be("OBC");
            return ws.Cell(5, col).GetString();
        }
        Aadhaar((FileContentResult)await Admission(db).Udise()).Should().Be("XXXX XXXX 7058");
        Aadhaar((FileContentResult)await Admission(db).Udise(fullAadhaar: true)).Should().Be("999941057058");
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
