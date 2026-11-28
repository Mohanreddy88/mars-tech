namespace HrmsApi.Services;

/// <summary>
/// What changes with the company's country (CompanySettings.Country): currency, local time,
/// phone prefix. Malaysia is the default — every company created before countries existed is "MY"
/// and behaves exactly as before. Payroll rules per country come later; until then only
/// Malaysian payroll exists.
/// </summary>
public sealed record CountryProfile(
    string Code,           // ISO 3166 alpha-2: "MY", "IN"
    string Name,
    string CurrencyCode,   // ISO 4217: "MYR", "INR"
    string CurrencySymbol, // shown before amounts: "RM", "₹"
    bool   SymbolSpace,    // "RM 1,234.00" vs "₹1,234.00"
    string NumberLocale,   // digit grouping: en-US 1,234,567.00 / en-IN 12,34,567.00
    TimeSpan UtcOffset,    // neither country has daylight saving
    string TimeZone,       // IANA name, for clients
    string PhoneCode,      // without "+"
    int AcademicYearStartMonth,  // school year: Malaysia January, India April (session April–March)
    bool SaturdaySchool);        // schools teach on Saturdays (India) — Malaysia: Monday to Friday

public static class Countries
{
    public const string MalaysiaCode = "MY";
    public const string IndiaCode    = "IN";

    public static readonly CountryProfile Malaysia = new(
        MalaysiaCode, "Malaysia", "MYR", "RM", true, "en-US",
        TimeSpan.FromHours(8), "Asia/Kuala_Lumpur", "60", 1, false);

    public static readonly CountryProfile India = new(
        IndiaCode, "India", "INR", "₹", false, "en-IN",
        new TimeSpan(5, 30, 0), "Asia/Kolkata", "91", 4, true);

    public static readonly IReadOnlyList<CountryProfile> All = new[] { Malaysia, India };

    public static bool IsKnown(string? code) => All.Any(c => c.Code == code?.Trim().ToUpperInvariant());

    private static readonly System.Globalization.NumberFormatInfo WesternGroups =
        System.Globalization.CultureInfo.InvariantCulture.NumberFormat;
    private static readonly System.Globalization.NumberFormatInfo IndianGroups = MakeIndianGroups();
    private static System.Globalization.NumberFormatInfo MakeIndianGroups()
    {
        var f = (System.Globalization.NumberFormatInfo)System.Globalization.CultureInfo.InvariantCulture.NumberFormat.Clone();
        f.NumberGroupSizes = new[] { 3, 2 };   // 12,34,567.00 (doesn't depend on the server's culture data)
        return f;
    }

    /// <summary>
    /// "RM 1,234.00" / "₹12,34,567.00". <paramref name="forPdf"/>: "Rs. 12,34,567.00", because PDF fonts on
    /// the server may not have the ₹ sign. Negative amounts: "- RM 50.00".
    /// </summary>
    public static string Money(this CountryProfile c, decimal value, bool forPdf = false)
    {
        var digits = Math.Abs(value).ToString("#,##0.00", c.Code == IndiaCode ? IndianGroups : WesternGroups);
        var symbol = forPdf && c.Code == IndiaCode ? "Rs." : c.CurrencySymbol;
        var space = c.SymbolSpace || symbol == "Rs." ? " " : "";
        return (value < 0 ? "- " : "") + symbol + space + digits;
    }

    /// <summary>The profile for a stored code; anything unknown or empty is Malaysia.</summary>
    public static CountryProfile For(string? code) =>
        All.FirstOrDefault(c => c.Code == code?.Trim().ToUpperInvariant()) ?? Malaysia;
}

/// <summary>
/// Which menus a company sees (CompanySettings.CompanyType). "Both" is the default and the old
/// behaviour: HR & payroll, plus the School menu when school features are switched on.
/// </summary>
public static class CompanyTypes
{
    public const string Company = "Company"; // HR & payroll only, school features off
    public const string School  = "School";  // school menus first, staff HR & payroll after them
    public const string Both    = "Both";

    public static readonly string[] All = { Both, Company, School };

    public static bool IsKnown(string? type) => All.Contains(type);

    /// <summary>The stored type; anything unknown or empty is "Both".</summary>
    public static string Normalize(string? type) => IsKnown(type) ? type! : Both;

    /// <summary>Whether the company's admin may switch school features on/off themselves.</summary>
    public static bool AdminControlsSchoolSwitch(string? type) => Normalize(type) == Both;

    /// <summary>The school switch a type forces (null = left as it is).</summary>
    public static bool? ForcedSchoolFeatures(string? type) => Normalize(type) switch
    {
        Company => false,
        School  => true,
        _       => null
    };
}
