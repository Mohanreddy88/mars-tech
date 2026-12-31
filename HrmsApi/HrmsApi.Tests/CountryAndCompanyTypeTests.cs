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
/// Country (currency, time, phone) and company type (which menus). Existing companies must behave
/// exactly as before: Malaysia, "Both", school switch in the admin's hands.
/// </summary>
public class CountryAndCompanyTypeTests
{
    [Fact]
    public void New_settings_default_to_Malaysia_and_Both()
    {
        var s = new CompanySettings();
        s.Country.Should().Be("MY");
        s.CompanyType.Should().Be(CompanyTypes.Both);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("XX")]
    [InlineData("my")]
    public void Unknown_or_empty_country_is_Malaysia(string? code)
    {
        var c = Countries.For(code);
        c.Code.Should().Be("MY");
        c.CurrencySymbol.Should().Be("RM");
        c.UtcOffset.Should().Be(TimeSpan.FromHours(8));
    }

    [Fact]
    public void India_uses_rupees_india_time_and_plus91()
    {
        var c = Countries.For("IN");
        c.CurrencyCode.Should().Be("INR");
        c.CurrencySymbol.Should().Be("₹");
        c.UtcOffset.Should().Be(new TimeSpan(5, 30, 0));
        c.PhoneCode.Should().Be("91");
    }

    [Theory]
    [InlineData(null, "Both")]
    [InlineData("", "Both")]
    [InlineData("Other", "Both")]
    [InlineData("School", "School")]
    [InlineData("Company", "Company")]
    public void Company_type_is_normalised(string? stored, string expected) =>
        CompanyTypes.Normalize(stored).Should().Be(expected);

    [Fact]
    public void Types_fix_the_school_switch_except_Both()
    {
        CompanyTypes.ForcedSchoolFeatures(CompanyTypes.Company).Should().BeFalse();
        CompanyTypes.ForcedSchoolFeatures(CompanyTypes.School).Should().BeTrue();
        CompanyTypes.ForcedSchoolFeatures(CompanyTypes.Both).Should().BeNull();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Both_admin_can_still_switch_school_features(bool start)
    {
        var db = Db(CompanyTypes.Both, start);
        var r = await School(db).UpdateSettings(new SchoolSettingsRequest { Enabled = !start });
        r.Should().BeOfType<OkObjectResult>();
        db.CompanySettings.Single().SchoolFeaturesEnabled.Should().Be(!start);
    }

    [Theory]
    [InlineData("School", true)]
    [InlineData("Company", false)]
    public async Task Fixed_types_refuse_a_change_but_accept_the_same_value(string type, bool fixedValue)
    {
        var db = Db(type, fixedValue);
        (await School(db).UpdateSettings(new SchoolSettingsRequest { Enabled = !fixedValue }))
            .Should().BeOfType<BadRequestObjectResult>();
        db.CompanySettings.Single().SchoolFeaturesEnabled.Should().Be(fixedValue);

        (await School(db).UpdateSettings(new SchoolSettingsRequest { Enabled = fixedValue }))
            .Should().BeOfType<OkObjectResult>();
    }

    [Theory]
    [InlineData("MY")]
    [InlineData(null)]
    [InlineData("")]
    public void Malaysia_school_menu_is_exactly_the_old_menu(string? country)
    {
        SchoolMenu.ForAdmin(country).Select(i => $"{i.Key}:{i.Label}").Should().Equal(
            "classes:Classes", "timetable:Timetable", "registrations:Registrations", "pickup-people:Pick-up People",
            "attendance:Attendance & Reports", "announcements:Announcements", "stories:Stories",
            "messages:Messages", "fees:Fees");   // Banners moved to Master
        SchoolMenu.ForTeacher(country).Select(i => $"{i.Key}:{i.Label}").Should().Equal(
            "my-class:My Class", "attendance:Attendance & Reports", "timetable:Class Timetable",
            "messages:Messages", "announcements:Announcements", "stories:Stories");
    }

    [Fact]
    public void India_school_menu_uses_indian_names()
    {
        var admin = SchoolMenu.ForAdmin("IN");
        admin.Single(i => i.Key == "registrations").Label.Should().Be("Admission");
        admin.Single(i => i.Key == "classes").Label.Should().Be("Classes");
        admin.Should().NotContain(i => i.Key == "pickup-people");
        admin.Take(4).Select(i => i.Key).Should().Equal("academic-year", "enquiries", "registrations", "classes");
        SchoolMenu.ForTeacher("IN").Should().Contain(i => i.Key == "my-class");
    }

    [Theory]
    [InlineData("MY", "Registrations")]
    [InlineData("IN", "Admission")]
    public async Task School_me_returns_the_country_menu(string country, string registrationsLabel)
    {
        var db = Db(CompanyTypes.School, true);
        db.CompanySettings.Single().Country = country;
        db.Users.Add(new User { Id = 1, Username = "admin", Email = "a@test", Role = "Admin" });
        db.SaveChanges();

        var ok = (await School(db).Me()).Should().BeOfType<OkObjectResult>().Subject;
        var menu = (IEnumerable<SchoolMenuItem>)ok.Value!.GetType().GetProperty("menu")!.GetValue(ok.Value)!;
        menu.Single(i => i.Key == "registrations").Label.Should().Be(registrationsLabel);
    }

    [Fact]
    public void Standard_indian_classes_in_order_with_sections()
    {
        StandardClasses.Names("UKG", "2nd", new[] { "B", "A" })
            .Should().Equal("UKG-A", "UKG-B", "1st-A", "1st-B", "2nd-A", "2nd-B");
        StandardClasses.Names("1st", "3rd", Array.Empty<string>()).Should().Equal("1st", "2nd", "3rd");
        StandardClasses.Names("5th", "1st", new[] { "A" }).Should().BeEmpty();
        StandardClasses.Names("Grade 1", "3rd", new[] { "A" }).Should().BeEmpty();
    }

    private static HrmsDbContext Db(string type, bool school)
    {
        var db = new HrmsDbContext(new DbContextOptionsBuilder<HrmsDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        db.CompanySettings.Add(new CompanySettings { Id = 1, LegalName = "Test", CompanyType = type, SchoolFeaturesEnabled = school });
        db.SaveChanges();
        return db;
    }

    private static SchoolController School(HrmsDbContext db) => new(db, new Settings(db), new NoAudit())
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

    private sealed class Settings(HrmsDbContext db) : ICompanySettingsService
    {
        public Task<CompanySettings> GetAsync() => db.CompanySettings.FirstAsync();
    }
}
