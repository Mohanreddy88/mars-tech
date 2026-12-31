using System.Text.RegularExpressions;
using HrmsApi.Data;
using HrmsApi.Models;
using Microsoft.EntityFrameworkCore;

namespace HrmsApi.Services;

/// <summary>
/// The wording of a school's own certificates: text with fields in square brackets. [Student], [Class]… are filled in
/// from the child; any other name, e.g. [Event], is a box the office fills in when giving the certificate.
/// </summary>
public static partial class CertificateWording
{
    [GeneratedRegex(@"\[([^\[\]]{1,40})\]")]
    private static partial Regex Field();

    /// <summary>Fields filled in by themselves (the names the office sees).</summary>
    public static readonly string[] Known =
        { "Student", "Son/daughter of", "Father", "Mother", "Class", "Year", "Admission no", "Date of birth", "He/she", "His/her", "School", "Date" };
    public const int MaxBlanks = 5;

    private static string? KnownName(string name) => Known.FirstOrDefault(k => k.Equals(name.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>The boxes the office fills in, in the order of the text.</summary>
    public static List<string> Blanks(string? body) =>
        Field().Matches(body ?? "").Select(m => m.Groups[1].Value.Trim()).Where(n => n.Length > 0 && KnownName(n) == null).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>What the child's own fields say; a field with nothing on record is null.</summary>
    public static Dictionary<string, string?> KnownValues(CertificateDetails d, string year, string school, DateTime date)
    {
        bool? boy = CertificatesPdf.IsBoy(d.Gender);
        var parent = d.Father ?? d.Mother;
        return new(StringComparer.OrdinalIgnoreCase)
        {
            ["Student"] = d.FullName.ToUpperInvariant(),
            ["Son/daughter of"] = parent == null ? null : $"{boy switch { true => "son", false => "daughter", _ => "child" }} of {parent}",
            ["Father"] = d.Father, ["Mother"] = d.Mother, ["Class"] = d.ClassName, ["Year"] = year, ["Admission no"] = d.AdmissionNo,
            ["Date of birth"] = d.DateOfBirth?.ToString("dd-MM-yyyy"), ["School"] = school, ["Date"] = date.ToString("dd-MM-yyyy"),
            ["He/she"] = boy switch { true => "he", false => "she", _ => "the student" }, ["His/her"] = boy switch { true => "his", false => "her", _ => "the student's" }
        };
    }

    /// <summary>The first field of the text that has no value for this child ("Date of birth"), or null.</summary>
    public static string? Missing(string body, IReadOnlyDictionary<string, string?> values) =>
        Field().Matches(body).Select(m => m.Groups[1].Value.Trim()).FirstOrDefault(n => n.Length > 0 && string.IsNullOrWhiteSpace(values.GetValueOrDefault(n)));

    /// <summary>The text in pieces; the filled-in values are bold, except small words like "his". "he" starts a sentence as "He".</summary>
    public static List<(string Text, bool Bold)> Pieces(string body, IReadOnlyDictionary<string, string?> values)
    {
        var list = new List<(string, bool)>();
        var at = 0;
        foreach (Match m in Field().Matches(body))
        {
            var name = m.Groups[1].Value.Trim();
            var before = body[at..m.Index];
            if (before.Length > 0) list.Add((before, false));
            at = m.Index + m.Length;
            var value = values.GetValueOrDefault(name) ?? "";
            var word = KnownName(name) is "He/she" or "His/her";
            var sofar = body[..m.Index].TrimEnd();
            if (word && value.Length > 0 && (sofar.Length == 0 || sofar[^1] is '.' or '!' or '?')) value = char.ToUpperInvariant(value[0]) + value[1..];
            if (value.Length > 0) list.Add((value, !word));
        }
        if (at < body.Length) list.Add((body[at..], false));
        return list;
    }

    // ── Kinds of certificates and their numbers ─────────────────────

    private static CertificateKind BuiltIn(string type, string name, string code) => new() { Type = type, Name = name, NumberPattern = $"{code}/[YEAR]/[NO]" };

    /// <summary>Every kind besides the TC: the four that come with the app (as the school changed them), then its own.</summary>
    public static async Task<List<CertificateKind>> KindsAsync(HrmsDbContext db)
    {
        var saved = await db.CertificateKinds.AsNoTracking().OrderBy(k => k.Id).ToListAsync();
        var builtIn = new[]
        {
            BuiltIn(IssuedCertificate.Bonafide, "Bonafide", "BON"), BuiltIn(IssuedCertificate.Conduct, "Conduct", "CON"),
            BuiltIn(IssuedCertificate.FeePaid, "Fee paid", "FEE"), BuiltIn(IssuedCertificate.BirthDate, "Date of birth", "DOB")
        };
        return builtIn.Select(b => saved.FirstOrDefault(s => s.Type == b.Type) ?? b).Concat(saved.Where(s => s.IsOwn)).ToList();
    }

    /// <summary>"BON/[YEAR]/[NO]" → "BON/2026-27/001"; [YY] = "26-27".</summary>
    public static string Number(CertificateKind k, string year, int seq) =>
        k.NumberPattern.Replace("[YEAR]", year).Replace("[YY]", year.Length == 7 ? year[2..] : year).Replace("[NO]", seq.ToString().PadLeft(k.Digits, '0'));

    /// <summary>The place of the next certificate in this year's series (all branches together).</summary>
    public static async Task<int> NextSeqAsync(HrmsDbContext db, CertificateKind k, string year)
    {
        var last = await db.IssuedCertificates.IgnoreQueryFilters().Where(c => c.Type == k.Type && c.YearName == year).MaxAsync(c => (int?)c.Seq) ?? 0;
        return Math.Max(last + 1, k.StartYear == year ? k.StartNo ?? 1 : 1);
    }

    /// <summary>What is wrong with a number style, or null.</summary>
    public static string? PatternProblem(string pattern)
    {
        int Count(string x) => pattern.Split(x).Length - 1;
        if (Count("[NO]") != 1) return "The number style needs [NO] once: the place of the running number.";
        if (Count("[YEAR]") + Count("[YY]") != 1) return "The number style needs [YEAR] or [YY] once: numbers start again every year.";
        return pattern.Replace("[NO]", "").Replace("[YEAR]", "").Replace("[YY]", "").IndexOfAny(new[] { '[', ']' }) >= 0 ? "Only [YEAR], [YY] and [NO] can be used in the number style." : null;
    }
}
