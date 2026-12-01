using HrmsApi.Data;
using HrmsApi.Models;
using Microsoft.EntityFrameworkCore;

namespace HrmsApi.Services;

/// <summary>
/// The staff work week (Company Settings → Work week): Monday–Friday or Monday–Saturday. Sunday is
/// always off. Unset = the country's default: India Monday–Saturday, Malaysia Monday–Friday, so
/// Malaysian companies behave exactly as before. Used by payroll working days, leave day counts,
/// timesheets and attendance. (School days for children follow SchoolClock, not this.)
/// </summary>
public static class WorkWeek
{
    public const string MonFri = "MonFri";
    public const string MonSat = "MonSat";

    public static bool SaturdayWorks(CompanySettings? s) =>
        s?.SaturdayWorkday ?? Countries.For(s?.Country).Code == Countries.IndiaCode;

    public static string Code(CompanySettings? s) => SaturdayWorks(s) ? MonSat : MonFri;

    public static async Task<bool> SaturdayWorksAsync(HrmsDbContext db) =>
        SaturdayWorks(await db.CompanySettings.AsNoTracking().FirstOrDefaultAsync());

    public static bool IsWorkday(DateTime date, bool saturdayWorks) =>
        date.DayOfWeek != DayOfWeek.Sunday && (date.DayOfWeek != DayOfWeek.Saturday || saturdayWorks);

    public static bool IsWeekend(DateTime date, bool saturdayWorks) => !IsWorkday(date, saturdayWorks);
}
