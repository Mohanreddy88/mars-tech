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
    /// <summary>Youngest age for admission (years, on the school's today). Web: MIN_ADMISSION_AGE.</summary>
    public const int MinAdmissionAge = 3;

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

    /// <summary>The SecretBox purpose for staff Aadhaar numbers.</summary>
    public const string StaffAadhaarPurpose = "staff-aadhaar";

    // ── Cheques ─────────────────────────────────────────────────────

    /// <summary>The number printed on an Indian (CTS-2010) cheque has exactly 6 digits.</summary>
    public static bool IsValidChequeNo(string? s) => s?.Trim() is { Length: 6 } n && n.All(c => c is >= '0' and <= '9');

    public const string ChequeNoError = "Enter the cheque number: the 6 digits printed at the bottom left of the cheque.";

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
        // Classes typed by hand ("UKG-A") have no Standard saved: read it (and the section) from the name
        var next = NextStandard(KnownStandard(from));
        if (next == null) return null;
        var candidates = classes.Where(c => c.IsActive && c.Id != from.Id && KnownStandard(c) == next).ToList();
        var section = SectionOf(from);
        return candidates.FirstOrDefault(c => SectionOf(c) == section && c.Medium == from.Medium)
            ?? candidates.FirstOrDefault(c => SectionOf(c) == section)
            ?? (candidates.Count == 1 ? candidates[0] : null);
    }

    /// <summary>The class's standard as written in <see cref="StandardClasses.India"/> ("ukg-a" → "UKG"), or null.</summary>
    internal static string? KnownStandard(SchoolClass c)
    {
        var s = StandardOf(c).Trim();
        return StandardClasses.India.FirstOrDefault(x => string.Equals(x, s, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Two sections of one class (6th-A and 6th-B, in the same branch): children may move between them during the year.</summary>
    public static bool IsSameStandard(SchoolClass a, SchoolClass b) =>
        a.BranchId == b.BranchId && string.Equals(StandardOf(a).Trim(), StandardOf(b).Trim(), StringComparison.OrdinalIgnoreCase);

    /// <summary>"6th-B" → "B" (the saved section first).</summary>
    internal static string? SectionOf(SchoolClass c) =>
        (c.Section ?? (c.Standard == null && c.Name.LastIndexOf('-') is > 0 and var i ? c.Name[(i + 1)..] : null))?.Trim().ToUpperInvariant();

    // ── Words (certificates) ────────────────────────────────────────

    private static readonly string[] Ones =
    {
        "Zero", "One", "Two", "Three", "Four", "Five", "Six", "Seven", "Eight", "Nine", "Ten", "Eleven", "Twelve",
        "Thirteen", "Fourteen", "Fifteen", "Sixteen", "Seventeen", "Eighteen", "Nineteen"
    };
    private static readonly string[] Tens = { "", "", "Twenty", "Thirty", "Forty", "Fifty", "Sixty", "Seventy", "Eighty", "Ninety" };
    private static readonly string[] OrdinalOnes =
    {
        "", "First", "Second", "Third", "Fourth", "Fifth", "Sixth", "Seventh", "Eighth", "Ninth", "Tenth", "Eleventh",
        "Twelfth", "Thirteenth", "Fourteenth", "Fifteenth", "Sixteenth", "Seventeenth", "Eighteenth", "Nineteenth"
    };

    /// <summary>0–9999 in words: 2019 → "Two Thousand Nineteen".</summary>
    public static string NumberInWords(int n)
    {
        if (n < 20) return Ones[n];
        if (n < 100) return Tens[n / 10] + (n % 10 > 0 ? " " + Ones[n % 10] : "");
        if (n < 1000) return Ones[n / 100] + " Hundred" + (n % 100 > 0 ? " " + NumberInWords(n % 100) : "");
        return NumberInWords(n / 1000) + " Thousand" + (n % 1000 > 0 ? " " + NumberInWords(n % 1000) : "");
    }

    /// <summary>1–31 as an ordinal: 21 → "Twenty First".</summary>
    public static string OrdinalInWords(int n) =>
        n < 20 ? OrdinalOnes[n]
        : n % 10 == 0 ? Tens[n / 10][..^1] + "ieth"
        : Tens[n / 10] + " " + OrdinalOnes[n % 10];

    /// <summary>15 Jun 2019 → "Fifteenth June Two Thousand Nineteen" (as written on a TC).</summary>
    public static string DateInWords(DateTime d) =>
        $"{OrdinalInWords(d.Day)} {d.ToString("MMMM", System.Globalization.CultureInfo.InvariantCulture)} {NumberInWords(d.Year)}";

    /// <summary>"6th" → "Sixth", "LKG" → "Lower Kindergarten (LKG)"; anything else as it is.</summary>
    public static string StandardInWords(string? standard)
    {
        if (string.IsNullOrWhiteSpace(standard)) return "";
        var s = standard.Trim();
        var digits = new string(s.TakeWhile(char.IsDigit).ToArray());
        if (digits.Length > 0 && int.TryParse(digits, out var n) && n is >= 1 and <= 12) return OrdinalOnes[n];
        return s.ToUpperInvariant() switch
        {
            "LKG" => "Lower Kindergarten (LKG)",
            "UKG" => "Upper Kindergarten (UKG)",
            _ => s
        };
    }

    /// <summary>The standard part of a class name: "6th-B" → "6th"; a class with its own standard uses that.</summary>
    public static string StandardOf(SchoolClass? c) =>
        c == null ? "" : c.Standard ?? (c.Name.LastIndexOf('-') is > 0 and var i ? c.Name[..i] : c.Name);

    // ── UDISE+ ──────────────────────────────────────────────────────

    /// <summary>UDISE+ social category: OC → General, BC-A … BC-E → OBC, SC, ST.</summary>
    public static string? UdiseCategory(string? category) => category switch
    {
        null or "" => null,
        "OC" => "General",
        "SC" => "SC",
        "ST" => "ST",
        _ when category.StartsWith("BC") => "OBC",
        _ => category
    };

    /// <summary>UDISE+ minority group from the religion (Hindu / other → none).</summary>
    public static string? UdiseMinority(string? religion) =>
        religion is "Muslim" or "Christian" or "Sikh" or "Buddhist" or "Parsi" or "Jain" ? religion : null;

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
    public static async Task<string> TakeAdmissionNoAsync(HrmsDbContext db, CompanySettings settings, int? branchId = null)
    {
        var (number, n, branch) = await NextAdmissionNoAsync(db, settings, branchId);
        if (branch != null) branch.AdmissionNoNext = n + 1;
        else settings.AdmissionNoNext = n + 1;
        return number;
    }

    /// <summary>The admission number the next child would get (nothing is changed): shown read-only on the New admission form.</summary>
    public static async Task<string> PeekAdmissionNoAsync(HrmsDbContext db, CompanySettings settings, int? branchId = null)
        => (await NextAdmissionNoAsync(db, settings, branchId)).number;

    /// <summary>The next free number; branch is set when a branch with a short code counts its own numbers.</summary>
    private static async Task<(string number, int n, Branch? branch)> NextAdmissionNoAsync(HrmsDbContext db, CompanySettings settings, int? branchId)
    {
        // School groups: a branch with a short code counts its own numbers ("HYD-" + prefix + number)
        var branch = branchId == null ? null : await db.Branches.FirstOrDefaultAsync(b => b.Id == branchId);
        var code = BranchNumbers.Code(branch);
        var prefix = code + (settings.AdmissionNoPrefix ?? "");
        var n = Math.Max(1, code.Length > 0 ? branch!.AdmissionNoNext : settings.AdmissionNoNext);
        // Every branch's numbers count (the request may be limited to one branch)
        var used = (await db.Students.IgnoreQueryFilters().Where(s => s.AdmissionNo != null && s.AdmissionNo.StartsWith(prefix))
            .Select(s => s.AdmissionNo!).ToListAsync()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        while (used.Contains(prefix + n)) n++;
        return (prefix + n, n, code.Length > 0 ? branch : null);
    }
}
