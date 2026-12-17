using System.Globalization;
using System.Text.Json;

namespace HrmsApi.Services;

/// <summary>
/// What could be read from a child's previous-school Transfer Certificate. Empty / unreadable fields
/// are null; choice fields (gender, religion, category, mother tongue) only hold a value from our lists.
/// </summary>
public sealed class TcReadResult
{
    public string? StudentName { get; set; }
    public string? FatherName { get; set; }
    public string? MotherName { get; set; }
    /// <summary>yyyy-MM-dd</summary>
    public string? DateOfBirth { get; set; }
    /// <summary>"Boy" or "Girl".</summary>
    public string? Gender { get; set; }
    public string? Religion { get; set; }
    public string? Category { get; set; }
    public string? SubCaste { get; set; }
    public string? Nationality { get; set; }
    public string? MotherTongue { get; set; }
    public string? IdentificationMark1 { get; set; }
    public string? IdentificationMark2 { get; set; }
    public string? Pen { get; set; }
    public string? ApaarId { get; set; }
    public string? PreviousSchool { get; set; }
    public string? PreviousClass { get; set; }
    public string? PreviousTcNo { get; set; }
    /// <summary>yyyy-MM-dd</summary>
    public string? PreviousTcDate { get; set; }
    /// <summary>The child's admission number at the old school (shown to the office; not saved).</summary>
    public string? OldAdmissionNo { get; set; }
    /// <summary>Last day at the old school (yyyy-MM-dd; shown to the office; not saved).</summary>
    public string? LeavingDate { get; set; }
    /// <summary>How many fields were found.</summary>
    public int Found { get; set; }
}

/// <summary>
/// New admission → "Read previous TC": the AI reads a photo or PDF of the old school's TC (any state's
/// format, printed or handwritten, English or Telugu) and fills the admission form. The office checks
/// every filled field before saving. Nothing here is stored: the form is saved as usual.
/// </summary>
public static class TcReader
{
    private static readonly string[] Fields =
    {
        "studentName", "fatherName", "motherName", "dateOfBirth", "gender", "religion", "category", "subCaste",
        "nationality", "motherTongue", "identificationMark1", "identificationMark2", "pen", "apaarId",
        "previousSchool", "previousClass", "previousTcNo", "previousTcDate", "oldAdmissionNo", "leavingDate"
    };

    /// <summary>Every field is a string ("" when not on the TC), so the answer always has the same shape.</summary>
    public static Dictionary<string, JsonElement> Schema()
    {
        var props = Fields.ToDictionary(f => f, _ => (object)new { type = "string" });
        return new Dictionary<string, JsonElement>
        {
            ["type"] = JsonSerializer.SerializeToElement("object"),
            ["properties"] = JsonSerializer.SerializeToElement(props),
            ["required"] = JsonSerializer.SerializeToElement(Fields),
            ["additionalProperties"] = JsonSerializer.SerializeToElement(false),
        };
    }

    public static string Instruction() => $"""
        This is a Transfer Certificate (TC) — also called School Leaving Certificate or Record Sheet — issued by an
        Indian school for a pupil who left it. It may be printed or handwritten, in English, Telugu, Hindi or Urdu,
        and may be a photo taken at an angle. Read it and fill every field from what is written on it.

        Rules:
        - Use "" for anything that is not on the TC or that you cannot read with confidence. Never guess.
        - Names in English letters as written (transliterate Telugu/Hindi/Urdu names), in Title Case.
        - dateOfBirth, previousTcDate (the TC's issue date) and leavingDate as yyyy-MM-dd. Indian TCs write dates
          day first (15-06-2015 = 15 June 2015). If the date of birth is only in words, convert it.
        - gender: "Boy" or "Girl" (Male/M = Boy, Female/F = Girl), else "".
        - religion: one of {string.Join(", ", IndiaSchool.Religions)}, else "".
        - category (social category / caste group): one of {string.Join(", ", IndiaSchool.Categories)}
          ("OBC"/"BC" without a group letter → ""; "General"/"OC"/"FC" → "OC"), else "".
        - subCaste: the caste name as written, if any.
        - motherTongue: one of {string.Join(", ", IndiaSchool.MotherTongues)}, else "".
        - nationality: e.g. "Indian".
        - identificationMark1/2: the marks of identification (moles, scars).
        - pen: the 11-digit Permanent Education Number, digits only. apaarId: the 12-digit APAAR ID, digits only.
        - previousSchool: the name (and place) of the school that issued this TC.
        - previousClass: the class the pupil was studying in when leaving, e.g. "5th" or "UKG".
        - previousTcNo: the TC's serial / certificate number. oldAdmissionNo: the pupil's admission number there.
        - Do not read Aadhaar numbers or any other ID numbers into any field.
        """;

    /// <summary>The AI's JSON → checked values (dates real and not in the future, choices from our lists).</summary>
    public static TcReadResult Parse(string json, DateTime today)
    {
        using var doc = JsonDocument.Parse(json);
        string? S(string name, int max)
        {
            if (!doc.RootElement.TryGetProperty(name, out var v) || v.ValueKind != JsonValueKind.String) return null;
            var t = string.Join(' ', (v.GetString() ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
            return t.Length == 0 ? null : t.Length > max ? t[..max] : t;
        }
        string? Pick(string name, IEnumerable<string> allowed)
        {
            var v = S(name, 50);
            return v == null ? null : allowed.FirstOrDefault(a => string.Equals(a, v, StringComparison.OrdinalIgnoreCase));
        }
        string? Date(string name)
        {
            var v = S(name, 20);
            return v != null && DateTime.TryParseExact(v, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
                   && d.Year > 1900 && d.Date <= today.Date ? d.ToString("yyyy-MM-dd") : null;
        }
        string? Digits(string name, int length)
        {
            var d = IndiaSchool.Digits(S(name, 40));
            return d.Length == length ? d : null;
        }

        var r = new TcReadResult
        {
            StudentName = S("studentName", 150), FatherName = S("fatherName", 150), MotherName = S("motherName", 150),
            DateOfBirth = Date("dateOfBirth"), Gender = Pick("gender", new[] { "Boy", "Girl" }),
            Religion = Pick("religion", IndiaSchool.Religions), Category = Pick("category", IndiaSchool.Categories),
            SubCaste = S("subCaste", 100), Nationality = S("nationality", 50), MotherTongue = Pick("motherTongue", IndiaSchool.MotherTongues),
            IdentificationMark1 = S("identificationMark1", 200), IdentificationMark2 = S("identificationMark2", 200),
            Pen = Digits("pen", 11), ApaarId = Digits("apaarId", 12),
            PreviousSchool = S("previousSchool", 200), PreviousClass = S("previousClass", 50), PreviousTcNo = S("previousTcNo", 30),
            PreviousTcDate = Date("previousTcDate"), OldAdmissionNo = S("oldAdmissionNo", 30), LeavingDate = Date("leavingDate")
        };
        r.Found = typeof(TcReadResult).GetProperties().Count(p => p.PropertyType == typeof(string) && p.GetValue(r) != null);
        return r;
    }
}
