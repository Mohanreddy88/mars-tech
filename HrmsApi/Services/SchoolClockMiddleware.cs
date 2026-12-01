namespace HrmsApi.Services;

/// <summary>
/// Sets <see cref="SchoolClock"/> to the company's country for the request (after the company is
/// known from the host name), so "today", school times and dates follow the company's own clock.
/// The Super Admin portal and anything that fails here keep the default (Malaysia).
/// </summary>
public class SchoolClockMiddleware
{
    private readonly RequestDelegate _next;

    public SchoolClockMiddleware(RequestDelegate next) => _next = next;

    public async Task InvokeAsync(HttpContext context, ILogger<SchoolClockMiddleware> logger)
    {
        var path = context.Request.Path;
        if (path.StartsWithSegments("/api") && !path.StartsWithSegments("/api/platform"))
        {
            // Resolved here, not as a parameter: creating it opens the company's database, which the
            // Super Admin portal (admin.<domain>, no company) doesn't have — that would fail every request there.
            try { SchoolClock.UseCountry((await context.RequestServices.GetRequiredService<ICompanySettingsService>().GetAsync()).Country); }
            catch (Exception ex) { logger.LogDebug(ex, "Company clock not set for {Path}", path); }
        }
        await _next(context);
    }
}
