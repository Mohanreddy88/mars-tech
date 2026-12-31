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

    private static CertificatesController Certs(HrmsDbContext db) =>
        new(db, new Settings(db), new NoAudit()) { ControllerContext = Admission(db).ControllerContext };

    private static CertificateRequest Bona(string? purpose, params int[] ids) =>
        new() { Purpose = purpose, Rows = ids.Select(i => new CertificateRequestRow { StudentId = i }).ToList() };

    private static object? Get(IActionResult r, string name) =>
        ((ObjectResult)r).Value!.GetType().GetProperty(name)!.GetValue(((ObjectResult)r).Value);

    private static void AddClassmates(HrmsDbContext db)
    {
        db.AcademicYears.Add(new AcademicYear { Id = 1, Name = "2025-26", StartDate = new DateTime(2025, 6, 12), EndDate = new DateTime(2026, 4, 23) });
        db.AcademicYears.Add(new AcademicYear { Id = 2, Name = "2026-27", StartDate = new DateTime(2026, 6, 12), EndDate = new DateTime(2027, 4, 23), IsCurrent = true });
        db.Students.Add(new Student { Id = 2, FullName = "Varun Rao", Gender = "Boy", ClassId = 6 });
        db.Students.Add(new Student { Id = 3, FullName = "Anil Kumar", Gender = "Boy", ClassId = 6 });
        db.StudentEnrolments.Add(new StudentEnrolment { StudentId = 2, AcademicYearId = 2, ClassId = 6 });
        db.FeeInvoices.Add(new FeeInvoice { StudentId = 3, Status = FeeInvoice.Partial, Total = 5000, AmountPaid = 2000 });
        db.SaveChanges();
    }

    private static BulkTcRequest Bulk(string first, params int[] ids) => new()
    {
        FirstNo = first, IssueDate = new DateTime(2026, 11, 20), LeavingDate = new DateTime(2026, 11, 15), Promotion = "Yes", Conduct = "Good",
        Reason = "Completed the course", Rows = ids.Select(i => new BulkTcRow { StudentId = i }).ToList()
    };

    [Fact]
    public async Task Many_tcs_get_numbers_in_order_and_fees_paid_from_the_invoices()
    {
        var db = Setup(); AddClassmates(db);
        db.TransferCertificates.Add(new TransferCertificate { TcNo = "TC/100", StudentId = 1, IsCancelled = true, IssueDate = new DateTime(2025, 7, 1) });
        db.SaveChanges();
        Get(await Certs(db).GetTc(1), "suggestedTcNo").Should().Be("TC/101");

        var req = Bulk("TC/099", 2, 3, 1);
        req.Rows![1].Conduct = "Satisfactory";
        req.Rows[2].LeavingDate = new DateTime(2026, 10, 1);
        (await Certs(db).IssueTcs(req)).Should().BeOfType<OkObjectResult>();

        var tcs = db.TransferCertificates.AsNoTracking().Where(t => !t.IsCancelled).OrderBy(t => t.Id).ToList();
        tcs.Select(t => (t.StudentId, t.TcNo, t.FeesPaid, t.Conduct)).Should().Equal(
            (2, "TC/099", true, "Good"), (3, "TC/101", false, "Satisfactory"), (1, "TC/102", true, "Good"));
        tcs.Select(t => t.ClassAtLeaving).Should().OnlyContain(c => c == "6th");
        db.Students.AsNoTracking().Should().OnlyContain(s => !s.IsActive);
        db.StudentAdmissions.AsNoTracking().Single(a => a.StudentId == 1).LeftOn.Should().Be(new DateTime(2026, 10, 1));
        db.StudentEnrolments.AsNoTracking().Single().Status.Should().Be(StudentEnrolment.Left);
        ((FileContentResult)await Certs(db).Pdf("TC", string.Join(',', tcs.Select(t => t.Id)))).FileContents.Take(4).Should().Equal("%PDF"u8.ToArray());
    }

    [Fact]
    public async Task Many_tcs_are_all_or_none()
    {
        var db = Setup(); AddClassmates(db);
        await Certs(db).IssueTc(1, Tc());
        var r = await Certs(db).IssueTcs(Bulk("2", 1, 2));
        Message(r).Should().Contain("No TC was issued");
        db.TransferCertificates.Should().HaveCount(1);
        db.Students.AsNoTracking().Single(s => s.Id == 2).IsActive.Should().BeTrue();
        Message(await Certs(db).IssueTcs(Bulk("ABC", 2))).Should().Contain("must end with a number");
        Message(await Certs(db).IssueTcs(Bulk("5"))).Should().Contain("Tick the students");
    }

    [Fact]
    public async Task Bonafides_are_numbered_per_year_and_keep_what_was_printed()
    {
        var db = Setup(); AddClassmates(db);
        db.IssuedCertificates.Add(new IssuedCertificate { YearName = "2025-26", Seq = 40, Number = "BON/2025-26/040", StudentId = 2, Details = "{}" });
        db.SaveChanges();
        var req = Bona("scholarship", 1, 2);
        req.Rows![1].Purpose = "passport";
        (await Certs(db).Issue("Bonafide", req)).Should().BeOfType<OkObjectResult>();
        await Certs(db).Issue("Bonafide", Bona(null, 3));

        var list = db.IssuedCertificates.AsNoTracking().Where(c => c.YearName == "2026-27").OrderBy(c => c.Seq).ToList();
        list.Select(c => (c.Number, c.Purpose)).Should().Equal(("BON/2026-27/001", "scholarship"), ("BON/2026-27/002", "passport"), ("BON/2026-27/003", null));

        // The name is corrected later: the certificate still says what was printed; no Aadhaar in it
        db.Students.Single(s => s.Id == 1).FullName = "Lasya R";
        db.SaveChanges();
        var kept = CertificateDetails.Read(list[0].Details)!;
        (kept.FullName, kept.Father, kept.ClassName).Should().Be(("Lasya Reddy", "Ravi Reddy", "6th-B"));
        list[0].Details.Should().NotContain("7058");

        // Cancelled: the number stays used
        await Certs(db).Cancel("Bonafide", list[2].Id, new CancelCertificateRequest { Reason = "Wrong student" });
        await Certs(db).Issue("Bonafide", Bona(null, 3));
        db.IssuedCertificates.AsNoTracking().OrderBy(c => c.Id).Last().Number.Should().Be("BON/2026-27/004");
        Message(await Certs(db).Cancel("Bonafide", list[0].Id, new CancelCertificateRequest())).Should().Contain("why");

        var old = Bona(null, 1); old.IssueDate = new DateTime(2026, 5, 1);
        Message(await Certs(db).Issue("Bonafide", old)).Should().Contain("2026-27");
    }

    [Fact]
    public async Task List_is_by_year_with_filters_and_a_register()
    {
        var db = Setup(); AddClassmates(db);
        TransferCertificate Old(string no, DateTime on) => new() { TcNo = no, StudentId = 3, IssueDate = on, LeavingDate = on, ClassAtLeaving = "5th", IsCancelled = true, CancelReason = "x" };
        db.TransferCertificates.AddRange(Old("1", new DateTime(2025, 7, 1)), Old("2", new DateTime(2026, 5, 10)));   // the holidays belong to 2025-26
        db.SaveChanges();
        await Certs(db).IssueTc(1, Tc("3"));
        await Certs(db).Issue("Bonafide", Bona(null, 2));

        async Task<List<string>> Numbers(CertificateFilter f) =>
            ((IEnumerable<CertificateRow>)Get(await Certs(db).List(f), "rows")!).Select(r => r.Number).OrderBy(n => n).ToList();
        (await Numbers(new() { YearId = 1 })).Should().Equal("1", "2");
        (await Numbers(new() { YearId = 2 })).Should().Equal("3", "BON/2026-27/001");
        (await Numbers(new())).Should().HaveCount(4);
        (await Numbers(new() { YearId = 2, Type = "TC" })).Should().Equal("3");
        (await Numbers(new() { Status = "Cancelled" })).Should().Equal("1", "2");
        (await Numbers(new() { Q = "varun" })).Should().Equal("BON/2026-27/001");
        (await Numbers(new() { ClassName = "6th-B" })).Should().Equal("BON/2026-27/001");

        ((FileContentResult)await Certs(db).Register(new() { YearId = 2 })).FileContents.Take(4).Should().Equal("%PDF"u8.ToArray());
        using var wb = new XLWorkbook(new MemoryStream(((FileContentResult)await Certs(db).Register(new(), "xlsx")).FileContents));
        wb.Worksheet(1).CellsUsed().Select(c => c.GetString()).Should().Contain("BON/2026-27/001");
    }

    [Fact]
    public async Task Students_to_choose_show_fees_books_and_tcs()
    {
        var db = Setup(); AddClassmates(db);
        await Certs(db).IssueTc(1, Tc());
        var rows = ((System.Collections.IEnumerable)Get(await Certs(db).Students(6, null, left: true), "rows")!).Cast<object>().ToList();
        object? V(object row, string p) => row.GetType().GetProperty(p)!.GetValue(row);
        rows.Select(r => (V(r, "FullName"), V(r, "feesDue"), V(r, "tcNo"))).Should().Equal(("Anil Kumar", 3000m, null), ("Lasya Reddy", 0m, "1"), ("Varun Rao", 0m, null));
        ((System.Collections.IEnumerable)Get(await Certs(db).Students(6, null), "rows")!).Cast<object>().Should().HaveCount(2);
        var found = (System.Collections.IEnumerable)((OkObjectResult)await Certs(db).Find("9876")).Value!;
        found.Cast<object>().Should().ContainSingle();
    }

    [Fact]
    public async Task Conduct_and_birth_certificates_check_each_student()
    {
        var db = Setup(); AddClassmates(db);
        var conduct = Bona(null, 1, 2);
        Message(await Certs(db).Issue("Conduct", conduct)).Should().Contain("No certificate was issued");
        conduct.Conduct = "Good"; conduct.Rows![1].Conduct = "Excellent";
        (await Certs(db).Issue("conduct", conduct)).Should().BeOfType<OkObjectResult>();
        db.IssuedCertificates.AsNoTracking().OrderBy(c => c.Id).AsEnumerable().Select(c => (c.Number, CertificateDetails.Read(c.Details)!.Conduct))
            .Should().Equal(("CON/2026-27/001", "Good"), ("CON/2026-27/002", "Excellent"));

        // Varun has no date of birth: nobody gets one
        Message(await Certs(db).Issue("BirthDate", Bona(null, 1, 2))).Should().Contain("No certificate was issued");
        Message(await Certs(db).Issue("BirthDate", Bona(null, 2))).Should().Contain("Varun Rao: has no date of birth");
        db.IssuedCertificates.Count(c => c.Type == "BirthDate").Should().Be(0);
        Get(await Certs(db).Issue("BirthDate", Bona(null, 1)), "first").Should().Be("DOB/2026-27/001");
        await Certs(db).Invoking(x => x.Issue("Sports", Bona(null, 1))).Should().ThrowAsync<KeyNotFoundException>();
    }

    [Fact]
    public async Task Fee_certificate_counts_school_fees_of_the_year_once()
    {
        var db = Setup(); AddClassmates(db);
        db.StudentFeePlans.Add(new StudentFeePlan { Id = 7, StudentId = 1, AcademicYearId = 2 });
        void Pay(string? category, decimal amount, DateTime on, string no, string method = "Cash", int? receipt = null, int? plan = 7, string? title = null) =>
            db.FeePayments.Add(new FeePayment { Amount = amount, PaidOn = on, ReceiptNo = no, Method = method, FeeReceiptId = receipt,
                Invoice = new FeeInvoice { StudentId = 1, InvoiceNo = no, Category = category, Title = title, Year = on.Year, Month = on.Month, StudentFeePlanId = plan, Status = FeeInvoice.Paid, Total = amount, AmountPaid = amount } });
        db.FeeReceipts.Add(new FeeReceipt { Id = 50, ReceiptNo = "RCT-1", StudentId = 1, PaidOn = new DateTime(2026, 6, 1) });
        db.FeeReceipts.Add(new FeeReceipt { Id = 51, ReceiptNo = "RCT-TEST", StudentId = 1, PaidOn = new DateTime(2026, 7, 1) });
        db.OnlinePayments.Add(new OnlinePayment { StudentId = 1, FeeReceiptId = 51, TestMode = true });
        Pay(FeeCategory.Tuition, 30000, new DateTime(2026, 3, 20), "A");                       // before 1 April: last financial year, this academic year
        Pay(FeeCategory.Tuition, 20000, new DateTime(2026, 6, 1), "RCT-1/1", receipt: 50);
        Pay(FeeCategory.Transport, 5000, new DateTime(2026, 6, 1), "RCT-1/2", "Advance", 50);   // advance used counts when it pays a fee
        Pay(FeeCategory.Tuition, 999, new DateTime(2026, 7, 1), "T", receipt: 51);              // Razorpay test money
        Pay(FeeCategory.Deposit, 10000, new DateTime(2026, 6, 1), "D");
        Pay(FeeCategory.Library, 300, new DateTime(2026, 6, 1), "L", plan: null);
        Pay(FeeCategory.Store, 400, new DateTime(2026, 6, 1), "S", plan: null);
        db.SaveChanges();

        async Task<CertificateFees> Fees(string period)
        {
            var req = Bona("income tax", 1); req.Period = period; req.IssueDate = new DateTime(2020, 1, 1);   // the date sent is ignored: always today
            (await Certs(db).Issue("FeePaid", req)).Should().BeOfType<OkObjectResult>();
            var cert = db.IssuedCertificates.AsNoTracking().OrderBy(c => c.Id).Last();
            cert.IssueDate.Should().Be(SchoolClock.Today);
            return CertificateDetails.Read(cert.Details)!.Fees!;
        }
        var fy = await Fees("FY2026");
        fy.Lines.Should().Equal(new CertificateFeeLine("Tuition fee", 20000), new CertificateFeeLine("Transport fee", 5000));
        (fy.Total, fy.Period).Should().Be((25000m, "financial year 2026-27"));
        fy.Receipts.Should().Equal("RCT-1");
        (await Fees("FY2025")).Total.Should().Be(30000);
        (await Fees("AY2")).Total.Should().Be(55000);

        var none = Bona(null, 1, 2); none.Period = "FY2026";
        Message(await Certs(db).Issue("FeePaid", none)).Should().Contain("No certificate was issued");
        none.Period = "FY1990";
        Message(await Certs(db).Issue("FeePaid", none)).Should().Contain("Choose the year");

        var row = ((System.Collections.IEnumerable)Get(await Certs(db).Students(null, "1", period: "FY2026"), "rows")!).Cast<object>().Single();
        (row.GetType().GetProperty("feesPaid")!.GetValue(row), row.GetType().GetProperty("tuitionPaid")!.GetValue(row)).Should().Be((25000m, 20000m));
        ((FileContentResult)await Certs(db).Pdf("FeePaid", "1,2,3")).FileContents.Take(4).Should().Equal("%PDF"u8.ToArray());
        ((FileContentResult)await Certs(db).Register(new() { Type = "FeePaid" })).FileDownloadName.Should().Be("Fee-paid-Register-All.pdf");
    }

    private static CertificateKindRequest Sports() => new()
    {
        Name = "Sports", Title = "Certificate of achievement", Landscape = true, SignLeft = "Sports teacher", NumberPattern = "SPT/[YEAR]/[NO]",
        Body = "This is to certify that [Student], [son/daughter of], of class [Class] won [Position] in [Event]. [He/she] was [his/her] team's captain."
    };

    [Fact]
    public async Task Own_certificates_fill_in_the_wording_per_student()
    {
        var db = Setup(); AddClassmates(db);
        Get(await Certs(db).AddKind(Sports()), "Type").Should().Be("Own1");
        CertificateWording.Blanks(db.CertificateKinds.Single().Body).Should().Equal("Position", "Event");

        var req = Bona(null, 1);
        req.Values = new() { ["event"] = "Kho-Kho" };
        Message(await Certs(db).Issue("Own1", req)).Should().Contain("fill in \"Position\"");
        req.Rows![0].Values = new() { ["Position"] = "first prize" };
        Get(await Certs(db).Issue("Own1", req), "first").Should().Be("SPT/2026-27/001");
        // Varun has no parents on record: nobody gets one
        var two = Bona(null, 1, 2); two.Values = new() { ["Event"] = "Chess", ["Position"] = "second prize" };
        Message(await Certs(db).Issue("Own1", two)).Should().Contain("No certificate was issued");

        // The wording changes later: the one given still says the same
        var changed = Sports(); changed.Body = "[Student] took part."; changed.Name = "Sports day";
        await Certs(db).SaveKind("Own1", changed);
        var own = CertificateDetails.Read(db.IssuedCertificates.AsNoTracking().Single().Details)!.Own!;
        string.Concat(own.Pieces().Select(p => p.Text)).Should().Be(
            "This is to certify that LASYA REDDY, daughter of Ravi Reddy, of class 6th-B won first prize in Kho-Kho. She was her team's captain.");
        own.Pieces().Where(p => p.Bold).Select(p => p.Text).Should().Equal("LASYA REDDY", "daughter of Ravi Reddy", "6th-B", "first prize", "Kho-Kho");

        ((IEnumerable<CertificateRow>)Get(await Certs(db).List(new()), "rows")!).Single().TypeName.Should().Be("Sports day");
        ((FileContentResult)await Certs(db).Pdf("Own1", $"{db.IssuedCertificates.Single().Id}", duplicate: true)).FileContents.Take(4).Should().Equal("%PDF"u8.ToArray());
        Message(await Certs(db).DeleteKind("Own1")).Should().Contain("already given");
        changed.IsActive = false; await Certs(db).SaveKind("Own1", changed);
        Message(await Certs(db).Issue("Own1", Bona(null, 1))).Should().Contain("switched off");
    }

    [Fact]
    public async Task Own_certificate_wording_and_names_are_checked()
    {
        var db = Setup();
        async Task<string?> Try(Action<CertificateKindRequest> change) { var r = Sports(); change(r); return Message(await Certs(db).AddKind(r)); }
        (await Try(r => r.Name = "bonafide")).Should().Contain("already a certificate");
        (await Try(r => r.Body = "Well done")).Should().Contain("[Student]");
        (await Try(r => r.Body = "[Student] [a] [b] [c] [d] [e] [f]")).Should().Contain("At most 5");
        (await Try(r => r.NumberPattern = "SPT/[NO]")).Should().Contain("[YEAR]");
        (await Try(r => r.NumberPattern = "bon/[YY]/[NO]")).Should().Contain("\"Bonafide\" already uses");
        (await Try(r => r.NumberPattern = "S/[YEAR]/[NO]/[X]")).Should().Contain("Only");
        db.CertificateKinds.Should().BeEmpty();
        // A name Excel wouldn't take, and long text on both layouts
        (await Try(r => { r.Name = "Sports / Merit"; r.Body = "[Student] " + new string('x', 700).Replace("xxxxx", "good "); })).Should().BeNull();
        ((FileContentResult)await Certs(db).Register(new() { Type = "Own1" }, "xlsx")).FileDownloadName.Should().Be("Sports---Merit-Register-All.xlsx");
        var preview = Sports();
        foreach (var wide in new[] { true, false }) { preview.Landscape = wide; (await Certs(db).PreviewKind(preview)).Should().BeOfType<FileContentResult>(); }
        (await Certs(db).DeleteKind("Own1")).Should().BeOfType<NoContentResult>();
    }

    [Fact]
    public async Task Number_style_and_next_number_can_be_changed()
    {
        var db = Setup(); AddClassmates(db);
        await Certs(db).Issue("Bonafide", Bona(null, 1));
        var style = new CertificateKindRequest { NumberPattern = "SVS/B/[YY]/[NO]", Digits = 4, NextNo = 46 };   // 45 were given on paper
        (await Certs(db).SaveKind("Bonafide", style)).Should().BeOfType<OkObjectResult>();
        Get(await Certs(db).Issue("Bonafide", Bona(null, 1, 2)), "last").Should().Be("SVS/B/26-27/0047");
        var old = Sports(); old.NumberPattern = "BON/[YEAR]/[NO]";   // free now, but on a certificate
        Message(await Certs(db).AddKind(old)).Should().Contain("BON/2026-27/001 is already on another certificate");
        style.NextNo = 47;
        Message(await Certs(db).SaveKind("Bonafide", style)).Should().Contain("up to 47 are already used");
        db.IssuedCertificates.AsNoTracking().OrderBy(c => c.Id).First().Number.Should().Be("BON/2026-27/001");
        // Another kind keeps its own series; next year starts from 1 again
        Get(await Certs(db).Issue("Conduct", new CertificateRequest { Conduct = "Good", Rows = Bona(null, 1).Rows }), "first").Should().Be("CON/2026-27/001");
        (await CertificateWording.NextSeqAsync(db, db.CertificateKinds.Single(), "2027-28")).Should().Be(1);
        (await Certs(db).Kinds()).Should().BeOfType<OkObjectResult>();
    }

    private static System.Text.Json.JsonElement Json(IActionResult r) =>
        System.Text.Json.JsonSerializer.SerializeToElement(((ObjectResult)r).Value, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));
    private static int Pages(IActionResult r) =>
        System.Text.RegularExpressions.Regex.Matches(System.Text.Encoding.Latin1.GetString(((FileContentResult)r).FileContents), @"/Type\s*/Page\b").Count;

    [Fact]
    public async Task Certificates_are_checked_and_edited_before_they_are_given()
    {
        var db = Setup(); AddClassmates(db);
        var req = Bona("passport", 1, 2); req.Mode = "draft";
        var draft = Json(await Certs(db).Issue("Bonafide", req));
        draft.GetProperty("first").GetString().Should().Be("BON/2026-27/001");
        var text = draft.GetProperty("rows")[0].GetProperty("text");
        text.GetProperty("text").GetString().Should().StartWith("This is to certify that *LASYA REDDY*, *daughter of Ravi Reddy*, is a bonafide student of this school, studying in *6th-B* during the academic year *2026-27*. Her date of birth");
        text.GetProperty("after").GetString().Should().Be("This certificate is issued on request for the purpose of *passport*.");
        // Varun has no parents or date of birth on record: those parts aren't there
        draft.GetProperty("rows")[1].GetProperty("text").GetProperty("text").GetString().Should().Be(
            "This is to certify that *VARUN RAO* is a bonafide student of this school, studying in *6th-B* during the academic year *2026-27*. To the best of our knowledge, the student's conduct is good.");

        // One text for all
        req.Common = "[Student], [Son/daughter of], of [Class] is known to us. Mother: [Mother].";
        var all = Json(await Certs(db).Issue("Bonafide", req)).GetProperty("rows");
        all[1].GetProperty("text").GetProperty("text").GetString().Should().Be("*VARUN RAO*, of *6th-B* is known to us. Mother: *______*.");
        all[1].GetProperty("missing").EnumerateArray().Select(x => x.GetString()).Should().Equal("Son/daughter of", "Mother");
        req.Common = "[Studnt] is known";
        Message(await Certs(db).Issue("Bonafide", req)).Should().Contain("[Studnt]");
        req.Mode = "preview"; req.Common = null;
        Pages(await Certs(db).Issue("Bonafide", req)).Should().Be(2);
        db.IssuedCertificates.Should().BeEmpty();

        // Finalized with the text as typed; an empty one is refused
        req.Mode = null; req.Rows![0].Text = new CertificateText { Text = " " };
        Message(await Certs(db).Issue("Bonafide", req)).Should().Contain("No certificate was issued");
        req.Rows[0].Text = new CertificateText { Title = "Bonafide certificate", Text = "*Lasya* studies here.", ShowTable = false };
        (await Certs(db).Issue("Bonafide", req)).Should().BeOfType<OkObjectResult>();
        var first = db.IssuedCertificates.AsNoTracking().OrderBy(c => c.Id).First();
        CertificateDetails.Read(first.Details)!.Print.Should().Be(new CertificateText { Title = "Bonafide certificate", Text = "*Lasya* studies here.", ShowTable = false });

        // Correcting: the same text again, then the new one takes the place of the old one
        var fix = new CertificateRequest { CorrectsId = first.Id, Mode = "draft", Rows = Bona(null, 1).Rows };
        Json(await Certs(db).Issue("Bonafide", fix)).GetProperty("rows")[0].GetProperty("text").GetProperty("text").GetString().Should().Be("*Lasya* studies here.");
        fix.Fresh = true;
        Json(await Certs(db).Issue("Bonafide", fix)).GetProperty("rows")[0].GetProperty("text").GetProperty("text").GetString().Should().Contain("LASYA REDDY");
        fix.Fresh = false; fix.Mode = null;
        Get(await Certs(db).Issue("Bonafide", fix), "first").Should().Be("BON/2026-27/003");
        db.IssuedCertificates.AsNoTracking().Single(c => c.Id == first.Id).CancelReason.Should().Be("Corrected: see BON/2026-27/003");
        db.IssuedCertificates.AsNoTracking().OrderBy(c => c.Id).Last().Purpose.Should().Be("passport");
        Message(await Certs(db).Issue("Bonafide", fix)).Should().Contain("already cancelled");
    }

    [Fact]
    public async Task Fees_can_be_left_out_but_not_changed()
    {
        var db = Setup(); AddClassmates(db);
        db.StudentFeePlans.Add(new StudentFeePlan { Id = 7, StudentId = 1, AcademicYearId = 2 });
        void Pay(string category, int? term, decimal amount, string no) => db.FeePayments.Add(new FeePayment { Amount = amount, PaidOn = new DateTime(2026, 6, 20), ReceiptNo = no,
            Invoice = new FeeInvoice { StudentId = 1, InvoiceNo = no, Category = category, TermNo = term, Title = $"{category} fee{(term == null ? "" : $" — Term {term}")} (2026-27)", Year = 2026, Month = 6, StudentFeePlanId = 7, Status = FeeInvoice.Paid, Total = amount, AmountPaid = amount } });
        Pay(FeeCategory.Tuition, 1, 20000, "R1"); Pay(FeeCategory.Tuition, 2, 15000, "R2"); Pay(FeeCategory.Transport, 1, 5000, "R3");
        db.SaveChanges();

        var req = Bona(null, 1); req.Period = "FY2026"; req.Mode = "draft";
        Json(await Certs(db).Issue("FeePaid", req)).GetProperty("rows")[0].GetProperty("fees").EnumerateArray().Select(f => (f.GetProperty("name").GetString(), f.GetProperty("amount").GetDecimal()))
            .Should().Equal(("Tuition fee: Term 1 (2026-27)", 20000m), ("Tuition fee: Term 2 (2026-27)", 15000m), ("Transport fee: Term 1 (2026-27)", 5000m));
        req.Mode = null; req.Rows![0].Removed = new() { "Transport fee|Term 1 (2026-27)", "Tuition fee|Term 2 (2026-27)" };
        req.Rows[0].FeesTotal = 40000;
        Message(await Certs(db).Issue("FeePaid", req)).Should().Contain("have changed");
        req.Rows[0].FeesTotal = 20000;
        (await Certs(db).Issue("FeePaid", req)).Should().BeOfType<OkObjectResult>();
        var fees = CertificateDetails.Read(db.IssuedCertificates.AsNoTracking().Single().Details)!.Fees!;
        fees.Lines.Should().Equal(new CertificateFeeLine("Tuition fee: Term 1 (2026-27)", 20000));
        fees.Receipts.Should().Equal("R1");
        // Correcting keeps what was left out
        var fix = new CertificateRequest { CorrectsId = 1, Mode = "draft", Rows = Bona(null, 1).Rows };
        Json(await Certs(db).Issue("FeePaid", fix)).GetProperty("rows")[0].GetProperty("removed").GetArrayLength().Should().Be(2);

        req.Rows[0].FeesTotal = null; req.Rows[0].Removed!.Add("Tuition fee|Term 1 (2026-27)");
        Message(await Certs(db).Issue("FeePaid", req)).Should().Contain("at least one fee");
    }

    [Fact]
    public async Task Tc_lines_can_be_edited_and_it_is_one_page()
    {
        var db = Setup(); AddClassmates(db);
        var req = Tc("7"); req.Mode = "draft"; req.Remarks = string.Concat(Enumerable.Repeat("long remark ", 24)).Trim();
        var lines = Json(await Certs(db).IssueTc(1, req)).GetProperty("rows")[0].GetProperty("lines").EnumerateArray().Select(l => l.GetProperty("value").GetString()).ToList();
        lines.Should().HaveCount(21);
        req.Mode = "preview";
        Pages(await Certs(db).IssueTc(1, req)).Should().Be(1);
        db.TransferCertificates.Should().BeEmpty();
        db.Students.AsNoTracking().Single(s => s.Id == 1).IsActive.Should().BeTrue();

        req.Mode = null; req.Lines = lines;
        lines[2] = "Late Ravi Reddy"; lines[16] = "Father transferred"; lines[13] = "No"; lines[15] = "10-11-2026";
        (await Certs(db).IssueTc(1, req)).Should().BeOfType<OkObjectResult>();
        var tc = db.TransferCertificates.AsNoTracking().Single();
        (tc.Reason, tc.FeesPaid, tc.LeavingDate).Should().Be(("Father transferred", false, new DateTime(2026, 11, 10)));
        CertificateDetails.Read(tc.Details)!.TcLines![2].Value.Should().Be("Late Ravi Reddy");
        db.StudentAdmissions.AsNoTracking().Single(a => a.StudentId == 1).LeftOn.Should().Be(new DateTime(2026, 11, 10));

        // Correcting: next number, today, the old lines; the old TC is cancelled
        var fix = new TcRequest { CorrectsId = tc.Id, Mode = "draft" };
        var again = Json(await Certs(db).IssueTc(1, fix)).GetProperty("rows")[0];
        (again.GetProperty("number").GetString(), again.GetProperty("lines")[2].GetProperty("value").GetString()).Should().Be(("8", "Late Ravi Reddy"));
        (await Certs(db).IssueTc(1, new TcRequest { CorrectsId = tc.Id })).Should().BeOfType<OkObjectResult>();
        db.TransferCertificates.AsNoTracking().Single(t => !t.IsCancelled).TcNo.Should().Be("8");
        db.TransferCertificates.AsNoTracking().Single(t => t.IsCancelled).CancelReason.Should().Be("Corrected: see TC 8");
    }

    [Fact]
    public void Tc_numbers_keep_their_style()
    {
        Certificates.TcNumbers("045", 2, new HashSet<string>()).Should().Equal("045", "046");
        Certificates.TcNumbers("99", 2, new HashSet<string>()).Should().Equal("99", "100");
        Certificates.TcNumbers("TC-A", 1, new HashSet<string>()).Should().BeNull();
        SchoolMenu.ForAdmin("IN").Should().Contain(i => i.Key == "certificates");
        SchoolMenu.ForAdmin("MY").Should().NotContain(i => i.Key == "certificates");
    }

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
        var r = await Certs(db).IssueTc(1, Tc());
        r.Should().BeOfType<OkObjectResult>();

        var s = db.Students.AsNoTracking().Single();
        s.IsActive.Should().BeFalse();
        var a = db.StudentAdmissions.AsNoTracking().Single();
        (a.LeftOn, a.LeavingReason).Should().Be((new DateTime(2026, 11, 15), "Parents moved to Warangal"));

        Message(await Certs(db).IssueTc(1, Tc("2"))).Should().Contain("already has a TC");

        // Cancelled: a new one can be issued, and the number moves on
        var tcId = db.TransferCertificates.Single().Id;
        await Certs(db).Cancel("TC", tcId, new CancelCertificateRequest { Reason = "Wrong leaving date" });
        var info = (OkObjectResult)await Certs(db).GetTc(1);
        info.Value!.GetType().GetProperty("suggestedTcNo")!.GetValue(info.Value).Should().Be("2");
        Message(await Certs(db).IssueTc(1, Tc("1"))).Should().Contain("already used");
        (await Certs(db).IssueTc(1, Tc("2"))).Should().BeOfType<OkObjectResult>();
    }

    [Fact]
    public async Task Tc_dates_are_checked()
    {
        var db = Setup();
        var bad = Tc(); bad.LeavingDate = new DateTime(2026, 11, 25);
        Message(await Certs(db).IssueTc(1, bad)).Should().Contain("after the issue date");
        var early = Tc(); early.LeavingDate = new DateTime(2018, 1, 1); early.IssueDate = new DateTime(2018, 1, 2);
        Message(await Certs(db).IssueTc(1, early)).Should().Contain("before the date of admission");
    }

    [Fact]
    public async Task Tc_bonafide_and_id_cards_are_pdfs()
    {
        var db = Setup();
        await Certs(db).IssueTc(1, Tc());
        var tcId = db.TransferCertificates.Single().Id;
        await Certs(db).Issue("Bonafide", Bona("passport application", 1));

        foreach (var result in new[]
        {
            await Certs(db).Pdf("TC", $"{tcId}", duplicate: true),
            await Certs(db).Pdf("Bonafide", $"{db.IssuedCertificates.Single().Id}"),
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
