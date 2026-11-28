using HrmsApi.Data;
using HrmsApi.Models;
using Microsoft.EntityFrameworkCore;

namespace HrmsApi.Services;

/// <summary>
/// Admission rules for Indian schools (Telangana first): the choices on the admission form,
/// checks for Aadhaar / PEN / APAAR / PIN, academic years and the class a child is promoted to.
/// Malaysian companies never reach this code.
/// </summary>
public static class IndiaSchool
{
    /// <summary>Telangana's social categories (BC groups A–E as in Telangana / Andhra Pradesh).</summary>
    public static readonly string[] Categories = { "OC", "BC-A", "BC-B", "BC-C", "BC-D", "BC-E", "SC", "ST" };

    public static readonly string[] Religions = { "Hindu", "Muslim", "Christian", "Sikh", "Buddhist", "Jain", "Parsi", "Other" };

    public static readonly string[] BloodGroups = { "A+", "A-", "B+", "B-", "AB+", "AB-", "O+", "O-" };

    public static readonly string[] Mediums = { "English", "Telugu", "Urdu", "Hindi" };

    /// <summary>Suggestions; the office can type another.</summary>
    public static readonly string[] MotherTongues = { "Telugu", "Urdu", "Hindi", "English", "Lambadi", "Tamil", "Kannada", "Marathi", "Odia", "Bengali" };

    /// <summary>Disabilities (as UDISE+ groups them) for a child with special needs.</summary>
    public static readonly string[] CwsnTypes =
    {
        "Blindness", "Low vision", "Hearing impairment", "Speech and language disability", "Locomotor disability",
        "Intellectual disability", "Specific learning disability", "Autism spectrum disorder", "Cerebral palsy",
        "Mental illness", "Multiple disabilities", "Other"
    };

    public const string Telangana = "Telangana";

    /// <summary>The 33 districts of Telangana.</summary>
    public static readonly string[] TelanganaDistricts =
    {
        "Adilabad", "Bhadradri Kothagudem", "Hanumakonda", "Hyderabad", "Jagtial", "Jangaon",
        "Jayashankar Bhupalpally", "Jogulamba Gadwal", "Kamareddy", "Karimnagar", "Khammam",
        "Komaram Bheem Asifabad", "Mahabubabad", "Mahabubnagar", "Mancherial", "Medak",
        "Medchal-Malkajgiri", "Mulugu", "Nagarkurnool", "Nalgonda", "Narayanpet", "Nirmal", "Nizamabad",
        "Peddapalli", "Rajanna Sircilla", "Ranga Reddy", "Sangareddy", "Siddipet", "Suryapet",
        "Vikarabad", "Wanaparthy", "Warangal", "Yadadri Bhuvanagiri"
    };

    public static readonly string[] DocumentTypes =
    {
        "Birth certificate", "Aadhaar card", "Transfer certificate", "Caste certificate", "Income certificate",
        "Study / bonafide certificate", "Report card", "Photo", "Other"
    };

    // ── Number checks ───────────────────────────────────────────────

    public static string Digits(string? s) => new((s ?? "").Where(char.IsDigit).ToArray());

    /// <summary>
    /// A 12-digit Aadhaar number: doesn't start with 0 or 1 and its last digit is the Verhoeff
    /// check digit (catches almost every mistyped digit or swapped pair).
    /// </summary>
    public static bool IsValidAadhaar(string? input)
    {
        var d = Digits(input);
        if (d.Length != 12 || d[0] is '0' or '1' || (input ?? "").Any(c => !char.IsDigit(c) && c != ' ' && c != '-')) return false;
        return Verhoeff(d);
    }

    private static readonly int[,] VD =
    {
        {0,1,2,3,4,5,6,7,8,9},{1,2,3,4,0,6,7,8,9,5},{2,3,4,0,1,7,8,9,5,6},{3,4,0,1,2,8,9,5,6,7},
        {4,0,1,2,3,9,5,6,7,8},{5,9,8,7,6,0,4,3,2,1},{6,5,9,8,7,1,0,4,3,2},{7,6,5,9,8,2,1,0,4,3},
        {8,7,6,5,9,3,2,1,0,4},{9,8,7,6,5,4,3,2,1,0}
    };
    private static readonly int[,] VP =
    {
        {0,1,2,3,4,5,6,7,8,9},{1,5,7,6,2,8,3,0,9,4},{5,8,0,3,7,9,6,1,4,2},{8,9,1,6,0,4,3,5,2,7},
        {9,4,5,3,1,2,6,8,7,0},{4,2,8,6,5,7,3,9,0,1},{2,7,9,3,8,0,6,4,1,5},{7,0,4,6,9,1,3,2,5,8}
    };

    private static bool Verhoeff(string digits)
    {
        var c = 0;
        for (var i = 0; i < digits.Length; i++)
            c = VD[c, VP[i % 8, digits[digits.Length - 1 - i] - '0']];
        return c == 0;
    }

    /// <summary>"XXXX XXXX 1234".</summary>
    public static string MaskAadhaar(string? last4) => string.IsNullOrEmpty(last4) ? "" : "XXXX XXXX " + last4;

    /// <summary>"1234 5678 9012".</summary>
    public static string FormatAadhaar(string digits) =>
        digits.Length == 12 ? $"{digits[..4]} {digits[4..8]} {digits[8..]}" : digits;

    public static bool IsValidPen(string? s) => s is { Length: 11 } && s.All(char.IsDigit);
    public static bool IsValidApaar(string? s) => s is { Length: 12 } && s.All(char.IsDigit);
    public static bool IsValidPin(string? s) => s is { Length: 6 } && s.All(char.IsDigit) && s[0] != '0';

    /// <summary>The SecretBox purpose for Aadhaar numbers.</summary>
    public const string AadhaarPurpose = "student-aadhaar";

    // ── Academic years ──────────────────────────────────────────────

    /// <summary>"2026-27" for the year starting in 2026.</summary>
    public static string YearName(int startYear) => $"{startYear}-{(startYear + 1) % 100:00}";

    /// <summary>The usual dates of the year starting in <paramref name="startYear"/>: from the 1st of the
    /// country's start month (India: April) to the day before the next year starts.</summary>
    public static (DateTime start, DateTime end) YearDates(int startYear, int startMonth)
    {
        var start = new DateTime(startYear, startMonth, 1);
        return (start, start.AddYears(1).AddDays(-1));
    }

    /// <summary>The start year of the academic year <paramref name="day"/> falls in.</summary>
    public static int StartYearOf(DateTime day, int startMonth) => day.Month >= startMonth ? day.Year : day.Year - 1;

    // ── Classes ─────────────────────────────────────────────────────

    /// <summary>"6th" + "B" → "6th-B"; no section → "6th".</summary>
    public static string ClassName(string standard, string? section) =>
        string.IsNullOrWhiteSpace(section) ? standard : $"{standard}-{section.Trim()}";

    /// <summary>The standard after this one ("UKG" → "1st"); null for 12th or an unknown standard.</summary>
    public static string? NextStandard(string? standard)
    {
        var i = Array.IndexOf(StandardClasses.India, standard);
        return i < 0 || i == StandardClasses.India.Length - 1 ? null : StandardClasses.India[i + 1];
    }

    /// <summary>
    /// The class children of <paramref name="from"/> normally go to next year: the next standard with
    /// the same section and medium (or the only class of the next standard). Null = choose by hand.
    /// </summary>
    public static SchoolClass? SuggestNextClass(SchoolClass from, IReadOnlyCollection<SchoolClass> classes)
    {
        var next = NextStandard(from.Standard);
        if (next == null) return null;
        var candidates = classes.Where(c => c.IsActive && c.Standard == next).ToList();
        return candidates.FirstOrDefault(c => c.Section == from.Section && c.Medium == from.Medium)
            ?? candidates.FirstOrDefault(c => c.Section == from.Section)
            ?? (candidates.Count == 1 ? candidates[0] : null);
    }

    // ── Enrolments ──────────────────────────────────────────────────

    /// <summary>
    /// Keeps the current academic year's record of these children in step with their class now
    /// (Student.ClassId): adds a record for a new child, moves it when the class changes. Does
    /// nothing while the school has no academic year (every Malaysian company).
    /// </summary>
    public static async Task SyncCurrentEnrolmentsAsync(HrmsDbContext db, IReadOnlyCollection<int> studentIds)
    {
        var year = await db.AcademicYears.AsNoTracking().FirstOrDefaultAsync(y => y.IsCurrent);
        if (year == null || studentIds.Count == 0) return;
        var students = await db.Students.Where(s => studentIds.Contains(s.Id)).Select(s => new { s.Id, s.ClassId, s.IsActive }).ToListAsync();
        var rows = await db.StudentEnrolments.Where(e => e.AcademicYearId == year.Id && studentIds.Contains(e.StudentId)).ToListAsync();
        foreach (var s in students)
        {
            var row = rows.FirstOrDefault(r => r.StudentId == s.Id);
            if (row == null)
            {
                if (s.IsActive)
                    db.StudentEnrolments.Add(new StudentEnrolment { StudentId = s.Id, AcademicYearId = year.Id, ClassId = s.ClassId });
            }
            else if (row.ClassId != s.ClassId)
            {
                row.ClassId = s.ClassId;
                row.RollNo = null;   // a new class gives a new roll number
            }
        }
        await db.SaveChangesAsync();
    }

    // ── Admission numbers ───────────────────────────────────────────

    /// <summary>
    /// The next free admission number (prefix + number, skipping numbers already used) and moves the
    /// counter past it. The caller saves the change.
    /// </summary>
    public static async Task<string> TakeAdmissionNoAsync(HrmsDbContext db, CompanySettings settings)
    {
        var prefix = settings.AdmissionNoPrefix ?? "";
        var n = Math.Max(1, settings.AdmissionNoNext);
        var used = (await db.Students.Where(s => s.AdmissionNo != null && s.AdmissionNo.StartsWith(prefix))
            .Select(s => s.AdmissionNo!).ToListAsync()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        while (used.Contains(prefix + n)) n++;
        settings.AdmissionNoNext = n + 1;
        return prefix + n;
    }
}
