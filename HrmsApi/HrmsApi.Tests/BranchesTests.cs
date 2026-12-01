using System.Reflection;
using System.Security.Claims;
using FluentAssertions;
using HrmsApi.Controllers;
using HrmsApi.Data;
using HrmsApi.Models;
using HrmsApi.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace HrmsApi.Tests;

/// <summary>
/// School groups: branches at one web address. A branch-limited request sees only its branch;
/// branch admins can't open HR / payroll / shared settings; teachers and parents are not limited.
/// </summary>
public class BranchesTests
{
    private readonly string _dbName = Guid.NewGuid().ToString();

    private HrmsDbContext Db(int? branchFilter = null)
    {
        var db = new HrmsDbContext(new DbContextOptionsBuilder<HrmsDbContext>().UseInMemoryDatabase(_dbName).Options)
        { BranchFilter = branchFilter };
        return db;
    }

    /// <summary>Two branches (1 Hyderabad, 2 Warangal), a class and child in each, and an invoice each.</summary>
    private void SeedTwoBranches()
    {
        using var db = Db();
        db.Branches.AddRange(new Branch { Id = 1, Name = "Hyderabad" }, new Branch { Id = 2, Name = "Warangal" });
        db.SchoolClasses.AddRange(new SchoolClass { Id = 1, Name = "LKG-A", BranchId = 1 }, new SchoolClass { Id = 2, Name = "LKG-A", BranchId = 2 });
        db.Students.AddRange(new Student { Id = 1, FullName = "Asha", ClassId = 1, BranchId = 1 },
                             new Student { Id = 2, FullName = "Ravi", ClassId = 2, BranchId = 2 });
        db.Parents.AddRange(new Parent { Id = 1, FullName = "Asha's mother" }, new Parent { Id = 2, FullName = "Ravi's mother" },
                            new Parent { Id = 3, FullName = "Both" });
        db.StudentParents.AddRange(new StudentParent { StudentId = 1, ParentId = 1 }, new StudentParent { StudentId = 2, ParentId = 2 },
                                   new StudentParent { StudentId = 1, ParentId = 3 }, new StudentParent { StudentId = 2, ParentId = 3 });
        db.FeeInvoices.AddRange(
            new FeeInvoice { Id = 1, InvoiceNo = "INV-1", StudentId = 1, Year = 2026, Month = 6, Total = 100 },
            new FeeInvoice { Id = 2, InvoiceNo = "INV-2", StudentId = 2, Year = 2026, Month = 6, Total = 200 });
        db.SaveChanges();
    }

    [Fact]
    public void A_branch_limited_request_sees_only_its_branch()
    {
        SeedTwoBranches();

        using var hyd = Db(branchFilter: 1);
        hyd.SchoolClasses.Select(c => c.Id).Should().Equal(1);
        hyd.Students.Select(s => s.FullName).Should().Equal("Asha");
        hyd.FeeInvoices.Sum(i => i.Total).Should().Be(100);
        // Parents with a child here (the one with children in both branches too), not the other branch's
        hyd.Parents.Select(p => p.FullName).Should().BeEquivalentTo("Asha's mother", "Both");

        using var all = Db();
        all.Students.Count().Should().Be(2);
        all.FeeInvoices.Sum(i => i.Total).Should().Be(300);
    }

    [Fact]
    public void New_things_go_into_the_requests_branch_and_children_follow_their_class()
    {
        SeedTwoBranches();
        using (var hyd = Db(branchFilter: 1))
        {
            hyd.SchoolClasses.Add(new SchoolClass { Id = 3, Name = "UKG-A", BranchId = 2 });   // a client can't put it in Warangal
            hyd.Employees.Add(new Employee { Id = 1, Name = "Lakshmi", Email = "l@x", EmployeeCode = "E1", BranchId = 2 });
            hyd.Announcements.Add(new Announcement { Id = 1, Title = "Holiday", Body = "-" });
            hyd.SaveChanges();
        }
        using (var all = Db())
        {
            all.SchoolClasses.Single(c => c.Id == 3).BranchId.Should().Be(1);
            all.Employees.Single().BranchId.Should().Be(1);
            all.Announcements.Single().BranchId.Should().Be(1);

            // The head office moves a child to Warangal's class: the child's branch follows
            all.Students.Single(s => s.Id == 1).ClassId = 2;
            all.SaveChanges();
            all.Students.Single(s => s.Id == 1).BranchId.Should().Be(2);
        }
        using (var hyd = Db(branchFilter: 1))
        {
            // …and a branch-limited request can't move its staff to another branch
            var e = hyd.Employees.Single();
            e.BranchId = 2;
            hyd.SaveChanges();
        }
        using (var all = Db()) all.Employees.Single().BranchId.Should().Be(1);
    }

    [Fact]
    public async Task The_first_branch_takes_everything_that_has_no_branch_yet()
    {
        using (var db = Db())
        {
            db.SchoolClasses.Add(new SchoolClass { Id = 1, Name = "N1" });
            db.Students.Add(new Student { Id = 1, FullName = "Old child", ClassId = 1 });
            db.Employees.Add(new Employee { Id = 1, Name = "Old teacher", Email = "t@x", EmployeeCode = "E1" });
            db.SaveChanges();
        }
        using (var db = Db())
        {
            var ok = await Branches(db, new BranchScope()).Create(new BranchRequest { Name = "Main", Code = "main" });
            ok.Should().BeOfType<OkObjectResult>();
        }
        using (var db = Db())
        {
            var main = db.Branches.Single();
            main.Code.Should().Be("MAIN");
            db.SchoolClasses.Single().BranchId.Should().Be(main.Id);
            db.Students.Single().BranchId.Should().Be(main.Id);
            db.Employees.Single().BranchId.Should().Be(main.Id);

            // A second branch takes nothing, and names must be unique
            await Branches(db, new BranchScope()).Create(new BranchRequest { Name = "Warangal" });
            (await Branches(db, new BranchScope()).Create(new BranchRequest { Name = "warangal" })).Should().BeOfType<BadRequestObjectResult>();
            db.Students.Single().BranchId.Should().Be(main.Id);

            // A branch in use can't be deleted
            (await Branches(db, new BranchScope()).Delete(main.Id)).Should().BeOfType<BadRequestObjectResult>();
        }
    }

    [Fact]
    public async Task A_branch_admin_sees_only_their_own_branch_in_the_list()
    {
        SeedTwoBranches();
        using var db = Db(branchFilter: 2);
        var ok = (await Branches(db, new BranchScope { BranchId = 2, IsBranchAdmin = true }).Get()).Should().BeOfType<OkObjectResult>().Subject;
        var json = System.Text.Json.JsonSerializer.SerializeToElement(ok.Value, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));
        json.GetProperty("isBranchAdmin").GetBoolean().Should().BeTrue();
        json.GetProperty("branches").EnumerateArray().Select(b => b.GetProperty("name").GetString()).Should().Equal("Warangal");
    }

    [Fact]
    public async Task Fees_for_one_branch_go_only_to_its_children()
    {
        SeedTwoBranches();
        using (var db = Db())
        {
            db.FeeInvoices.RemoveRange(db.FeeInvoices);
            db.FeeHeads.AddRange(
                new FeeHead { Id = 1, Name = "Tuition", Amount = 4000, BranchId = 1 },
                new FeeHead { Id = 2, Name = "Tuition", Amount = 3000, BranchId = 2 },
                new FeeHead { Id = 3, Name = "Exam fee", Amount = 100 });   // every branch
            db.SaveChanges();
            await FeeHeadGenerator.GenerateAsync(db, new[] { (2026, 6) }, new DateTime(2026, 6, 1), "test");
        }
        using (var db = Db())
        {
            var totals = db.FeeInvoices.ToDictionary(i => i.StudentId, i => i.Total);
            totals[1].Should().Be(4100);   // Hyderabad tuition + exam fee
            totals[2].Should().Be(3100);   // Warangal tuition + exam fee
        }
    }

    [Fact]
    public async Task Each_branch_with_a_code_numbers_its_own_invoices()
    {
        SeedTwoBranches();
        using (var db = Db())
        {
            db.FeeInvoices.RemoveRange(db.FeeInvoices);
            db.Branches.Find(1)!.Code = "HYD";   // Warangal has no code: plain numbers
            db.Students.Add(new Student { Id = 3, FullName = "Meena", ClassId = 1, BranchId = 1 });
            db.FeeHeads.Add(new FeeHead { Id = 1, Name = "Tuition", Amount = 1000 });
            db.SaveChanges();
        }
        // Run from a Warangal-only request: numbering must still see Hyderabad's invoices
        using (var wgl = Db(branchFilter: 2))
            await FeeHeadGenerator.GenerateAsync(wgl, new[] { (2026, 6) }, new DateTime(2026, 6, 1), "test");
        using (var hyd = Db(branchFilter: 1))
            await FeeHeadGenerator.GenerateAsync(hyd, new[] { (2026, 6) }, new DateTime(2026, 6, 1), "test");

        using var all = Db();
        all.FeeInvoices.OrderBy(i => i.InvoiceNo).Select(i => i.InvoiceNo)
            .Should().Equal("HYD-INV-202606-0001", "HYD-INV-202606-0002", "INV-202606-0001");
    }

    [Fact]
    public async Task Admission_numbers_count_per_branch_with_a_code()
    {
        using var db = Db();
        db.Branches.AddRange(new Branch { Id = 1, Name = "Hyderabad", Code = "HYD", AdmissionNoNext = 5 }, new Branch { Id = 2, Name = "Warangal" });
        db.Students.Add(new Student { Id = 1, FullName = "Old", AdmissionNo = "HYD-A5", BranchId = 1 });   // already used
        var settings = new CompanySettings { Id = 1, LegalName = "Group", AdmissionNoPrefix = "A", AdmissionNoNext = 40 };
        db.CompanySettings.Add(settings);
        db.SaveChanges();

        (await IndiaSchool.TakeAdmissionNoAsync(db, settings, 1)).Should().Be("HYD-A6");
        (await IndiaSchool.TakeAdmissionNoAsync(db, settings, 2)).Should().Be("A40");   // no code: the school's counter
        db.Branches.Find(1)!.AdmissionNoNext.Should().Be(7);
        settings.AdmissionNoNext.Should().Be(41);
    }

    [Fact]
    public async Task Invoices_and_receipts_show_the_childs_branch()
    {
        SeedTwoBranches();
        using var db = Db();
        db.Branches.Find(2)!.Address = "Station Road, Warangal";
        db.SaveChanges();
        var company = new CompanySettings { LegalName = "Demo Public School", Address = "Head office, Hyderabad", Phone = "040-1" };
        var header = await BranchNumbers.DocumentHeaderAsync(db, company, 2);
        header.LegalName.Should().Be("Demo Public School — Warangal");
        header.Address.Should().Be("Station Road, Warangal");
        header.Phone.Should().Be("040-1");   // the branch has no phone: the school's
        company.LegalName.Should().Be("Demo Public School");   // the saved settings are untouched
    }

    [Fact]
    public async Task The_head_office_sees_the_branches_side_by_side()
    {
        SeedTwoBranches();
        var today = SchoolClock.Today;
        using (var db = Db())
        {
            db.CompanySettings.Add(new CompanySettings { Id = 1, LegalName = "Group", CompanyType = CompanyTypes.School, SchoolFeaturesEnabled = true });
            foreach (var i in db.FeeInvoices) { i.Year = today.Year; i.Month = today.Month; i.DueDate = today.AddDays(-1); }
            db.FeePayments.Add(new FeePayment { InvoiceId = 1, ReceiptNo = "R1", Amount = 100, PaidOn = today });
            db.FeeInvoices.Find(1)!.AmountPaid = 100;
            db.FeeInvoices.Find(1)!.Status = FeeInvoice.Paid;
            db.StudentAttendance.Add(new StudentAttendance { StudentId = 1, Date = today, Status = StudentAttendance.Present });
            db.Employees.Add(new Employee { Id = 1, Name = "T", Email = "t@x", EmployeeCode = "E1", BranchId = 2 });
            db.SaveChanges();
        }

        var all = await DashboardJson(Db());
        var rows = all.GetProperty("branches").GetProperty("rows").EnumerateArray().ToList();
        rows.Select(r => r.GetProperty("name").GetString()).Should().Equal("Hyderabad", "Warangal");
        rows[0].GetProperty("presentToday").GetInt32().Should().Be(1);
        rows[0].GetProperty("collectionPercent").GetDecimal().Should().Be(100);
        rows[1].GetProperty("overdue").GetDecimal().Should().Be(200);
        rows[1].GetProperty("staff").GetInt32().Should().Be(1);

        // A branch view (or a branch admin) has no comparison
        (await DashboardJson(Db(branchFilter: 1))).GetProperty("branches").ValueKind.Should().Be(System.Text.Json.JsonValueKind.Null);
    }

    [Fact]
    public void Staff_reports_follow_the_branch_picked_but_payroll_runs_do_not()
    {
        using (var db = Db())
        {
            db.Branches.AddRange(new Branch { Id = 1, Name = "Hyderabad" }, new Branch { Id = 2, Name = "Warangal" });
            db.Employees.AddRange(new Employee { Id = 1, Name = "A", Email = "a@x", EmployeeCode = "E1", BranchId = 1 },
                                  new Employee { Id = 2, Name = "B", Email = "b@x", EmployeeCode = "E2", BranchId = 2 });
            db.Payrolls.AddRange(new Payroll { Id = 1, EmployeeId = 1, Month = 6, Year = 2026 }, new Payroll { Id = 2, EmployeeId = 2, Month = 6, Year = 2026 });
            db.SaveChanges();
        }
        using var picked = Db(branchFilter: 1);
        picked.Employees.Count().Should().Be(2);   // payroll runs, leave, HR pages: every employee
        picked.StaffBranchFilter = picked.BranchFilter;   // what [StaffFollowsBranch] does on the report pages
        picked.Employees.Select(e => e.Name).Should().Equal("A");
        picked.Payrolls.Select(p => p.EmployeeId).Should().Equal(1);
        typeof(ReportsController).IsDefined(typeof(StaffFollowsBranchAttribute), false).Should().BeTrue();
        typeof(PayrollController).IsDefined(typeof(StaffFollowsBranchAttribute), false).Should().BeFalse();
        typeof(IndiaReturnsController).IsDefined(typeof(StaffFollowsBranchAttribute), false).Should().BeFalse();
    }

    private static async Task<System.Text.Json.JsonElement> DashboardJson(HrmsDbContext db)
    {
        var ctl = new SchoolDashboardController(db, new FirstSettings(db));
        var ok = (await ctl.Get()).Should().BeOfType<OkObjectResult>().Subject;
        return System.Text.Json.JsonSerializer.SerializeToElement(ok.Value, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));
    }

    private sealed class FirstSettings(HrmsDbContext db) : ICompanySettingsService
    {
        public Task<CompanySettings> GetAsync() => db.CompanySettings.FirstAsync();
    }

    [Theory]
    [InlineData(typeof(SchoolController), nameof(SchoolController.GetClasses), true)]
    [InlineData(typeof(SchoolController), nameof(SchoolController.UpdateSettings), false)]   // head office only
    [InlineData(typeof(PayrollController), nameof(PayrollController.GetAll), false)]          // HR: not marked
    [InlineData(typeof(UsersController), nameof(UsersController.GetAll), false)]
    [InlineData(typeof(EmployeesController), nameof(EmployeesController.GetAll), true)]
    public async Task Branch_admins_reach_only_the_school_and_staff_pages(Type controller, string method, bool allowed)
    {
        var services = new ServiceCollection().AddScoped<BranchScope>().BuildServiceProvider();
        var http = new DefaultHttpContext { RequestServices = services.CreateScope().ServiceProvider };
        http.RequestServices.GetRequiredService<BranchScope>().IsBranchAdmin = true;
        var action = new ControllerActionDescriptor
        {
            ControllerTypeInfo = controller.GetTypeInfo(),
            MethodInfo = controller.GetMethods().First(m => m.Name == method)
        };
        var ctx = new ActionExecutingContext(new ActionContext(http, new RouteData(), action),
            new List<IFilterMetadata>(), new Dictionary<string, object?>(), new object());
        var ran = false;
        await new BranchAdminGateFilter().OnActionExecutionAsync(ctx, () =>
        {
            ran = true;
            return Task.FromResult(new ActionExecutedContext(ctx, new List<IFilterMetadata>(), new object()));
        });
        ran.Should().Be(allowed);
        if (!allowed) ctx.Result.Should().BeOfType<ObjectResult>().Which.StatusCode.Should().Be(403);
    }

    [Theory]
    [InlineData(null, "2", 2, false)]   // head office picks Warangal in the header
    [InlineData(null, null, null, false)]   // head office, all branches
    [InlineData(1, "2", 1, true)]       // a branch admin can't pick another branch
    [InlineData(null, "99", null, false)]   // a branch that doesn't exist is ignored
    public async Task The_branch_comes_from_the_login_then_the_header(int? userBranch, string? header, int? expected, bool branchAdmin)
    {
        SeedTwoBranches();
        using (var db = Db())
        {
            db.Users.Add(new User { Id = 7, Username = "admin", Email = "a@x", Role = "Admin", BranchId = userBranch });
            db.SaveChanges();
        }
        var services = new ServiceCollection()
            .AddScoped(_ => Db())
            .AddScoped<BranchScope>()
            .BuildServiceProvider();
        var http = new DefaultHttpContext { RequestServices = services.CreateScope().ServiceProvider };
        http.Request.Path = "/api/school/classes";
        if (header != null) http.Request.Headers[BranchScope.Header] = header;
        http.User = new ClaimsPrincipal(new ClaimsIdentity(new[]
            { new Claim(ClaimTypes.NameIdentifier, "7"), new Claim(ClaimTypes.Role, "Admin") }, "test"));

        await new BranchScopeMiddleware(_ => Task.CompletedTask).InvokeAsync(http, NullLogger<BranchScopeMiddleware>.Instance);

        var scope = http.RequestServices.GetRequiredService<BranchScope>();
        scope.BranchId.Should().Be(expected);
        scope.IsBranchAdmin.Should().Be(branchAdmin);
        http.RequestServices.GetRequiredService<HrmsDbContext>().BranchFilter.Should().Be(expected);
    }

    private static BranchesController Branches(HrmsDbContext db, BranchScope scope) => new(db, new NoAudit(), scope)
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

    private sealed class NoAudit : IAuditService
    {
        public Task LogAsync(string action, string entityType, string? entityId, string description, string username,
            int? userId = null, string? oldValues = null, string? newValues = null, string? ipAddress = null) => Task.CompletedTask;
    }
}
