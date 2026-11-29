using FluentAssertions;
using HrmsApi.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace HrmsApi.Tests;

/// <summary>
/// The Super Admin portal has no company database: the clock step must not even create the company
/// settings service there (doing so failed every /api/platform request on UAT, 2026-11-29).
/// </summary>
public class SchoolClockMiddlewareTests
{
    private sealed class NoCompanySettings : ICompanySettingsService
    {
        public NoCompanySettings() =>
            throw new InvalidOperationException("No company selected for this request — company data is not available here.");
        public Task<HrmsApi.Models.CompanySettings> GetAsync() => throw new NotSupportedException();
    }

    private static async Task<bool> RunAsync(string path)
    {
        var services = new ServiceCollection().AddScoped<ICompanySettingsService, NoCompanySettings>().BuildServiceProvider();
        var ctx = new DefaultHttpContext { RequestServices = services };
        ctx.Request.Path = path;
        var reached = false;
        await new SchoolClockMiddleware(_ => { reached = true; return Task.CompletedTask; })
            .InvokeAsync(ctx, NullLogger<SchoolClockMiddleware>.Instance);
        return reached;
    }

    [Fact]
    public async Task Super_admin_requests_never_touch_company_data() =>
        (await RunAsync("/api/platform/tenants")).Should().BeTrue();

    [Fact]
    public async Task A_company_request_without_settings_still_goes_through() =>
        (await RunAsync("/api/employees")).Should().BeTrue();
}
