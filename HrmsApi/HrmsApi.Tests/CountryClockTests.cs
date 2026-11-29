using FluentAssertions;
using HrmsApi.Data;
using HrmsApi.Hubs;
using HrmsApi.Models;
using HrmsApi.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace HrmsApi.Tests;

/// <summary>
/// The school clock follows the company's country: India is UTC+5:30 (2½ hours behind Malaysia) and
/// teaches on Saturdays. The automatic attendance steps run on the school's own time.
/// </summary>
public class CountryClockTests
{
    [Fact]
    public void India_and_malaysia_clocks_and_school_days()
    {
        SchoolClock.UseCountry("IN");
        SchoolClock.Offset.Should().Be(new TimeSpan(5, 30, 0));
        SchoolClock.IsSchoolWeekday(new DateTime(2026, 11, 28)).Should().BeTrue();    // Saturday
        SchoolClock.IsSchoolWeekday(new DateTime(2026, 11, 29)).Should().BeFalse();   // Sunday

        SchoolClock.UseCountry("MY");
        SchoolClock.Offset.Should().Be(TimeSpan.FromHours(8));
        SchoolClock.IsSchoolWeekday(new DateTime(2026, 11, 28)).Should().BeFalse();

        SchoolClock.UseCountry(null);                                                 // unknown → Malaysia, as before
        SchoolClock.Country.Code.Should().Be("MY");
    }

    [Fact]
    public async Task The_middleware_sets_the_companys_clock_for_the_request()
    {
        var db = Db("IN");
        TimeSpan? seen = null;
        var mw = new SchoolClockMiddleware(_ => { seen = SchoolClock.Offset; return Task.CompletedTask; });
        var services = new Microsoft.Extensions.DependencyInjection.ServiceCollection();
        Microsoft.Extensions.DependencyInjection.ServiceCollectionServiceExtensions.AddSingleton<ICompanySettingsService>(services, new Settings(db));
        var ctx = new DefaultHttpContext { RequestServices = Microsoft.Extensions.DependencyInjection.ServiceCollectionContainerBuilderExtensions.BuildServiceProvider(services) };
        ctx.Request.Path = "/api/school/me";
        await mw.InvokeAsync(ctx, NullLogger<SchoolClockMiddleware>.Instance);
        seen.Should().Be(new TimeSpan(5, 30, 0));
    }

    // ── Automatic attendance on India time ──

    private static HrmsDbContext Db(string country)
    {
        var db = new HrmsDbContext(new DbContextOptionsBuilder<HrmsDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        db.CompanySettings.Add(new CompanySettings { Id = 1, LegalName = "Sri Vidya", Country = country, SchoolFeaturesEnabled = true, SchoolAutoAttendance = true });
        db.Students.AddRange(new Student { Id = 1, FullName = "Lasya" }, new Student { Id = 2, FullName = "Arjun" });
        db.SaveChanges();
        return db;
    }

    /// <summary>A day the school is taking attendance: Arjun checked in at 8:10 school time.</summary>
    private static void CheckIn(HrmsDbContext db, DateTime day, TimeSpan offset)
    {
        db.StudentAttendance.Add(new StudentAttendance { StudentId = 2, Date = day, Status = StudentAttendance.Present,
            CheckInAt = DateTime.SpecifyKind(day.AddHours(8).AddMinutes(10) - offset, DateTimeKind.Utc), CheckInBy = "Ms Rao" });
        db.SaveChanges();
    }

    private static Task Run(HrmsDbContext db, DateTime utc) => SchoolDayAutomation.RunAsync(db, new NoPush(), new Live(), utc);

    [Fact]
    public async Task An_indian_school_isnt_marked_absent_on_malaysian_time()
    {
        var monday = new DateTime(2026, 11, 23);
        var ist = new TimeSpan(5, 30, 0);
        var db = Db("IN");
        CheckIn(db, monday, ist);

        // 8:00 in India is 10:30 in Malaysia: past "absent after 9:30" on Malaysian time, not on Indian time
        await Run(db, DateTime.SpecifyKind(monday.AddHours(8) - ist, DateTimeKind.Utc));
        db.StudentAttendance.Should().NotContain(a => a.StudentId == 1);

        await Run(db, DateTime.SpecifyKind(monday.AddHours(9).AddMinutes(31) - ist, DateTimeKind.Utc));
        db.StudentAttendance.Single(a => a.StudentId == 1).Status.Should().Be(StudentAttendance.Absent);
    }

    [Fact]
    public async Task Saturday_is_a_school_day_in_india_but_not_in_malaysia()
    {
        var saturday = new DateTime(2026, 11, 28);
        foreach (var (country, offset, expectAbsent) in new[] { ("IN", new TimeSpan(5, 30, 0), true), ("MY", TimeSpan.FromHours(8), false) })
        {
            var db = Db(country);
            CheckIn(db, saturday, offset);
            await Run(db, DateTime.SpecifyKind(saturday.AddHours(9).AddMinutes(45) - offset, DateTimeKind.Utc));
            db.StudentAttendance.Any(a => a.StudentId == 1 && a.Status == StudentAttendance.Absent).Should().Be(expectAbsent, country);
        }
    }

    private sealed class Settings(HrmsDbContext db) : ICompanySettingsService
    {
        public Task<CompanySettings> GetAsync() => db.CompanySettings.FirstAsync();
    }

    private sealed class NoPush : IPushService
    {
        public bool Enabled => false;
        public Task SendToUsersAsync(HrmsDbContext db, IReadOnlyCollection<int> userIds, string title, string body, string type, string? link = null) => Task.CompletedTask;
    }

    private sealed class Live : IChatNotifier
    {
        public Task SendAsync(IEnumerable<int> userIds, string eventName, object payload) => Task.CompletedTask;
    }
}
