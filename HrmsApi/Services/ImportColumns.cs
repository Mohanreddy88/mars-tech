using System.Globalization;
using System.Text.RegularExpressions;
using ClosedXML.Excel;
using HrmsApi.Models;

namespace HrmsApi.Services;

/// <summary>What the office chose on the import screen (everything optional: nothing chosen = matched automatically).</summary>
public sealed class ImportChoices
{
    /// <summary>The sheet to read (null = the one that looks most like a student list).</summary>
    public string? Sheet { get; set; }
    /// <summary>Column number → our field ("" = don't import). When given, only these columns are read.</summary>
    public Dictionary<int, string>? Columns { get; set; }
    /// <summary>A class as written in the file (<see cref="ImportClass.Key"/>) → our class.</summary>
    public Dictionary<string, int>? Classes { get; set; }
}

/// <summary>One column of the uploaded file and the field it fills.</summary>
public sealed class ImportColumn
{
    public int Col { get; set; }
    public string Letter { get; set; } = "";
    public string Heading { get; set; } = "";
    public List<string> Samples { get; set; } = new();
    /// <summary>One of <see cref="ImportColumns.Fields"/>, or null = not imported.</summary>
    public string? Field { get; set; }
    /// <summary>Matched by a guess (a mobile that doesn't say whose, or only by its data): the office should look.</summary>
    public bool Check { get; set; }
}

/// <summary>A class as written in the file, and the school's class it goes to.</summary>
public sealed class ImportClass
{
    public string Key { get; set; } = "";
    public string Label { get; set; } = "";
    public int Count { get; set; }
    public int? ClassId { get; set; }
    /// <summary>Not in the school yet: the standard and section it could be created with.</summary>
    public string? Standard { get; set; }
    public string? Section { get; set; }
}

/// <summary>
/// Import from Excel: other schools' files have other headings ("Name", "DOB", "Std") and often a title
/// above them. Finds the heading row, matches each column by its heading, then by its data, and reads
/// values written their way ("VI" + "A", "GENERAL", "140 - TELUGU - Telugu", "O+ve", "NA").
/// </summary>
public static class ImportColumns
{
    /// <summary>Every field a column can fill: the template's, plus ones only other schools' files have.</summary>
    public static readonly string[] Fields = AdmissionImport.Columns.Select(c => c.TrimEnd('*'))
        .SelectMany(c => c switch
        {
            "Student Name" => new[] { c, "Surname" },
            "Class" => new[] { c, "Section" },
            "Father's Mobile" => new[] { c, "Father's Email" },
            _ => new[] { c }
        }).ToArray();

    private const int HeadingRows = 20;   // the headings are looked for in the first rows

    public static string Key(string? s) => new string((s ?? "").Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();

    // ── Headings ────────────────────────────────────────────────────

    private static readonly Dictionary<string, string> Exact = BuildExact();

    private static Dictionary<string, string> BuildExact()
    {
        var d = Fields.ToDictionary(Key, f => f);
        void Add(string field, params string[] names) { foreach (var n in names) d[Key(n)] = field; }
        Add("Student Name", "Name", "Name of Student", "Name of the Student", "Student's Name", "Students Name", "Student Full Name", "Full Name",
            "Pupil Name", "Name of the Pupil", "Child Name", "Name of the Child", "Candidate Name", "First Name", "Student", "Student First Name");
        Add("Surname", "Last Name", "Student Surname", "Student Last Name", "Family Name");
        Add("Class", "Std", "Standard", "Grade", "Class Name", "Present Class", "Current Class", "Class Studying", "Studying Class", "Class & Section", "Class/Sec", "Class-Section");
        Add("Section", "Sec", "Class Section", "Section Name", "Div", "Division");
        Add("Gender", "Sex", "Boy/Girl", "Male/Female", "M/F", "Student Gender");
        Add("Date of Birth", "DOB", "D.O.B", "Birth Date", "Birthdate", "Student DOB");
        Add("Admission No", "Adm No", "Admn No", "Admission Number", "Adm Number", "Admission No.", "Ad No", "Admission ID", "GR No");
        Add("Date of Admission", "Admission Date", "DOA", "Date of Joining", "Joining Date", "DOJ", "Adm Date", "Joined On");
        Add("Father's Name", "Father", "Father Name", "Name of the Father", "Father/Guardian Name", "Parent Name", "Parents Name", "Name of the Parent");
        Add("Mother's Name", "Mother", "Mother Name", "Name of the Mother");
        Add("Category", "Social Category", "Caste Category", "Community", "Social Group", "Reservation Category");
        Add("Sub-caste", "Caste", "Sub Caste", "Caste Name");
        Add("Blood Group", "Blood Grp", "Blood", "BG");
        Add("PEN", "PEN No", "PEN Number", "Permanent Education Number", "Student PEN", "Permanent Education No");
        Add("APAAR ID", "APAAR", "APAAR No", "APAAR Number");
        Add("Child Info ID", "Child ID", "Child Info", "Childinfo No");
        Add("Identification Mark 1", "Identification Marks", "Identification Mark", "Moles", "Mole 1");
        Add("Identification Mark 2", "Mole 2");
        Add("Mother Tongue", "Mothertongue", "Mother Tongue of the Student", "Home Language");
        Add("CWSN", "Disability", "Type of Disability", "Impairment Type");
        Add("Class Admitted To", "Admitted Class", "Class of Admission", "Admission Class", "Class at Admission");
        Add("Previous School", "Previous School Name", "Last School", "Last School Attended", "Previous School Attended");
        Add("Previous Class", "Last Class", "Last Class Studied", "Previous Class Studied");
        Add("TC No", "TC Number", "Transfer Certificate No");
        Add("Address", "Residential Address", "Permanent Address", "Present Address", "House Address", "Full Address");
        Add("Village / Town", "Village", "Town", "City", "Village/Ward", "Habitation");
        Add("PIN", "Pincode", "Pin Code", "Postal Code", "Zip", "Zip Code");
        return d;
    }

    /// <summary>The field for a heading: known names first (sure), then words in it. "guess" = the office should look.</summary>
    internal static (string? field, bool guess) ByHeading(string heading)
    {
        // "Date of Birth (dd/mm/yyyy)" is "Date of Birth"
        foreach (var k in new[] { Key(heading), Key(Regex.Replace(heading, @"\(.*?\)", "")) })
            if (Exact.TryGetValue(k, out var f)) return (f, false);

        var key = Key(heading);
        bool Has(params string[] words) => words.Any(key.Contains);
        if (key.Length == 0 || NotOurs(key)) return (null, false);
        var phone = Has("mobile", "phone", "whatsapp", "cellno", "contactno", "contactnumber") || key == "contact";
        var aadhaar = Has("aadhaar", "aadhar", "adhaar", "adhar");

        foreach (var (word, who) in new[] { ("father", "Father's"), ("mother", "Mother's") })
        {
            if (!key.Contains(word)) continue;
            if (phone) return ($"{who} Mobile", false);
            if (Has("email")) return who == "Father's" ? ("Father's Email", false) : (null, false);
            if (Has("occupation", "profession")) return ($"{who} Occupation", false);
            return !aadhaar && Has("name") ? ($"{who} Name", false) : (null, false);
        }
        if (Has("guardian")) return (null, false);
        if (phone) return (Has("alternat", "second", "other", "emergency") ? "Mother's Mobile" : "Father's Mobile", true);
        if (Has("email")) return ("Father's Email", true);
        if (Has("student", "pupil", "child") && Has("name")) return ("Student Name", aadhaar);
        if (aadhaar && !Has("name", "enrol")) return ("Aadhaar", false);
        if (Has("dateofbirth", "birthdate")) return ("Date of Birth", false);
        if (Has("bloodgroup")) return ("Blood Group", false);
        if (Has("mothertongue")) return ("Mother Tongue", false);
        return (null, false);
    }

    /// <summary>Columns about something else, never matched by a word in the heading or by the data.</summary>
    private static bool NotOurs(string key) =>
        new[] { "status", "validation", "verif", "inword", "username", "schoolname", "schoolcode", "udise" }.Any(key.Contains)
        || (key.Contains("father") && key.Contains("mother"));

    /// <summary>The heading row: the one with the most headings we know. Null = nothing like a list on this sheet.</summary>
    internal static (int row, int score)? FindHeadings(IXLWorksheet ws)
    {
        (int row, int score)? best = null;
        var last = Math.Min(HeadingRows, ws.LastRowUsed()?.RowNumber() ?? 0);
        int? firstText = null;
        for (var r = 1; r <= last; r++)
        {
            var texts = ws.Row(r).CellsUsed().Select(c => Text(c)).Where(t => t != null).Select(t => t!).ToList();
            var fields = texts.Select(t => ByHeading(t).field).Where(f => f != null).Distinct().ToList();
            var score = fields.Count + (fields.Contains("Student Name") ? 1 : 0);
            if (fields.Count >= 2 && score > (best?.score ?? 0)) best = (r, score);
            if (firstText == null && texts.Count >= 3 && texts.All(t => !t.Any(char.IsDigit))) firstText = r;
        }
        // Headings in words we don't know: the first row of texts; the data and the office decide
        return best ?? (firstText != null ? (firstText.Value, 0) : null);
    }

    // ── Matching the columns ────────────────────────────────────────

    public static List<ImportColumn> Match(IXLWorksheet ws, int headingRow, int lastRow)
    {
        var columns = new List<ImportColumn>();
        var values = new Dictionary<int, List<string>>();
        var lastCol = ws.LastColumnUsed()?.ColumnNumber() ?? 0;
        for (var c = 1; c <= Math.Min(lastCol, 200); c++)
        {
            var heading = Text(ws.Cell(headingRow, c)) ?? "";
            var list = new List<string>();
            for (var r = headingRow + 1; r <= lastRow && list.Count < 200; r++)
                if (Text(ws.Cell(r, c)) is { } v) list.Add(v);
            if (heading.Length == 0 && list.Count == 0) continue;
            values[c] = list;
            columns.Add(new ImportColumn
            {
                Col = c, Letter = ws.Column(c).ColumnLetter(), Heading = heading,
                Samples = list.Distinct().Take(3).Select(Masked).ToList()
            });
        }

        var used = new HashSet<string>();
        void Take(ImportColumn c, string field, bool check) { if (used.Add(field)) { c.Field = field; c.Check = check; } }

        var byHeading = columns.Select(c => (c, m: ByHeading(c.Heading))).Where(x => x.m.field != null).ToList();
        foreach (var (c, m) in byHeading.Where(x => !x.m.guess)) Take(c, m.field!, false);
        foreach (var (c, m) in byHeading.Where(x => x.m.guess))
        {
            // "Mobile No." next to a father's mobile: perhaps the mother's
            var field = m.field == "Father's Mobile" && used.Contains(m.field) ? "Mother's Mobile" : m.field!;
            Take(c, field, true);
        }
        foreach (var c in columns.Where(c => c.Field == null))
        {
            var key = Key(c.Heading);
            if (NotOurs(key) || key.Contains("father") || key.Contains("mother") || key.Contains("guardian")) continue;
            if (ByData(values[c.Col], used) is { } field) Take(c, field, true);
        }
        return columns;
    }

    /// <summary>The field a column's values belong to, when nearly all of them have its shape.</summary>
    private static string? ByData(List<string> v, HashSet<string> used)
    {
        if (v.Count == 0) return null;
        bool Most(Func<string, bool> test) => v.Count(test) >= Math.Max(1, v.Count * 0.8);
        var varied = v.Distinct().Count() > v.Count / 2;   // not one code repeated on every row
        (string field, Func<bool> fits)[] shapes =
        {
            ("Aadhaar",         () => varied && Most(x => IndiaSchool.IsValidAadhaar(x) || IsMaskedAadhaar(x))),
            ("Father's Mobile", () => varied && Most(x => Regex.IsMatch(IndiaSchool.Digits(x), "^(91|0)?[6-9][0-9]{9}$") && !x.Any(char.IsLetter))),
            ("PEN",             () => varied && Most(IndiaSchool.IsValidPen)),
            ("Gender",          () => Most(x => Gender(x) != null)),
            ("Blood Group",     () => Most(x => BloodGroup(x) != null)),
            ("Date of Birth",   () => Most(x => ParseDate(x, false) is { } d && d < SchoolClock.Today.AddYears(-2) && d > SchoolClock.Today.AddYears(-25))),
            ("Religion",        () => Most(x => Religion(x) != null)),
            ("Category",        () => Most(x => Category(x) != null || Key(x) is "obc" or "bc")),
            ("PIN",             () => Most(x => Regex.IsMatch(x, "^5[0-9]{5}$"))),
        };
        foreach (var (field, fits) in shapes)
            if (!used.Contains(field) && fits()) return field;
        return null;
    }

    private static string Masked(string s)
    {
        var digits = IndiaSchool.Digits(s);
        if (digits.Length == 12 && !s.Any(char.IsLetter)) return IndiaSchool.MaskAadhaar(digits[^4..]);
        return s.Length > 60 ? s[..60] + "…" : s;
    }

    // ── Values ──────────────────────────────────────────────────────

    private static readonly HashSet<string> Nothing = new(StringComparer.OrdinalIgnoreCase)
        { "NA", "N/A", "N.A", "N.A.", "NIL", "NULL", "-", "--", "---", ".", "Not Available", "Not Applicable", "#N/A" };

    /// <summary>The cell as trimmed text (numbers without ".0" or exponent); null when empty or "NA".</summary>
    public static string? Text(IXLCell cell)
    {
        if (cell.IsEmpty()) return null;
        XLCellValue v;
        try { v = cell.Value; } catch { v = cell.CachedValue; }   // a formula we can't work out: what Excel saved
        if (v.IsError || v.IsBlank) return null;
        var s = v.IsNumber ? v.GetNumber().ToString("0.##########", CultureInfo.InvariantCulture)
            : v.IsDateTime ? v.GetDateTime().ToString("dd-MM-yyyy", CultureInfo.InvariantCulture)
            : v.ToString(CultureInfo.InvariantCulture);
        s = Regex.Replace(s, @"\s+", " ").Trim();
        return s.Length == 0 || Nothing.Contains(s) ? null : s;
    }

    public static bool IsMaskedAadhaar(string s) => Regex.IsMatch(s.Replace(" ", ""), @"^[*xX]{4,8}[0-9]{4}$");

    private static readonly string[] DayFirst =
        { "d-M-yyyy", "d/M/yyyy", "d.M.yyyy", "yyyy-M-d", "yyyy/M/d", "d-MMM-yyyy", "d MMM yyyy", "d MMMM yyyy", "d/MMM/yyyy", "d-MMM-yy", "d-M-yy", "d/M/yy", "d.M.yy" };
    private static readonly string[] MonthFirst = { "M/d/yyyy", "M-d-yyyy", "M/d/yy", "M-d-yy" };

    public static DateTime? ParseDate(string s, bool monthFirst)
    {
        s = Regex.Replace(s.Trim(), @"[ T]\d{1,2}:\d{2}.*$", "");
        return DateTime.TryParseExact(s, monthFirst ? MonthFirst.Concat(DayFirst).ToArray() : DayFirst,
            CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d.Date : null;
    }

    /// <summary>American dates (12/31/2018): some value only fits month-first and none only fits day-first.</summary>
    public static bool IsMonthFirst(IEnumerable<string> values)
    {
        var pairs = values.Select(v => Regex.Match(v, @"^(\d{1,2})[/-](\d{1,2})[/-]\d{2,4}")).Where(m => m.Success)
            .Select(m => (a: int.Parse(m.Groups[1].Value), b: int.Parse(m.Groups[2].Value))).ToList();
        return pairs.Any(p => p.b > 12) && pairs.All(p => p.a <= 12);
    }

    public static string? Gender(string? s) => Key(s) switch
    {
        "boy" or "male" or "m" or "b" or "1male" => "Boy",
        "girl" or "female" or "f" or "g" or "2female" => "Girl",
        _ => null
    };

    /// <summary>"O+ve", "o positive", "B +" → "O+", "B+".</summary>
    public static string? BloodGroup(string? s)
    {
        var m = Regex.Match((s ?? "").ToUpperInvariant().Replace(" ", ""), @"^(AB|A|B|O|0)\(?(\+|-|POSITIVE|NEGATIVE|POS|NEG)(VE)?\)?$");
        if (!m.Success) return null;
        return (m.Groups[1].Value == "0" ? "O" : m.Groups[1].Value) + (m.Groups[2].Value is "+" or "POSITIVE" or "POS" ? "+" : "-");
    }

    /// <summary>"GENERAL" / "1-General" → "OC", "BC_B" / "bcb" → "BC-B"; null when it doesn't say ("OBC" has no group).</summary>
    public static string? Category(string? s)
    {
        var k = Key(s).TrimStart('0', '1', '2', '3', '4', '5', '6', '7', '8', '9');
        if (k is "general" or "gen" or "oc" or "open" or "ur" or "unreserved" or "opencategory") return "OC";
        if (k is "scheduledcaste") return "SC";
        if (k is "scheduledtribe") return "ST";
        if (k.StartsWith("obc")) k = k[1..];
        return IndiaSchool.Categories.FirstOrDefault(c => Key(c) == k);
    }

    public static string? Religion(string? s)
    {
        var k = Key(s).TrimStart('0', '1', '2', '3', '4', '5', '6', '7', '8', '9');
        return k switch
        {
            "" => null,
            "hinduism" or "hindhu" or "hindus" => "Hindu",
            "islam" or "muslims" or "moslem" => "Muslim",
            "christianity" or "christians" => "Christian",
            "sikhism" => "Sikh", "buddhism" => "Buddhist", "jainism" => "Jain",
            _ => IndiaSchool.Religions.FirstOrDefault(r => Key(r) == k)
        };
    }

    /// <summary>"140 - TELUGU - Telugu" → "Telugu"; "50 - HINDI - Lamani/Lambadi/Labani" → "Lambadi".</summary>
    public static string? MotherTongue(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        var last = Regex.Split(s, @"\s+-\s+").Last().Trim();
        var known = IndiaSchool.MotherTongues.FirstOrDefault(m => last.Split('/', ',', ' ').Any(p => string.Equals(p.Trim(), m, StringComparison.OrdinalIgnoreCase)));
        return known ?? CultureInfo.InvariantCulture.TextInfo.ToTitleCase(last.ToLowerInvariant());
    }

    // ── Classes ─────────────────────────────────────────────────────

    private static readonly string[] Roman = { "I", "II", "III", "IV", "V", "VI", "VII", "VIII", "IX", "X", "XI", "XII" };
    private static readonly string[] Words = { "FIRST", "SECOND", "THIRD", "FOURTH", "FIFTH", "SIXTH", "SEVENTH", "EIGHTH", "NINTH", "TENTH", "ELEVENTH", "TWELFTH" };
    private static readonly Regex ClassPattern = new(
        @"^(?<n>1[0-2]|0?[1-9]|VIII|VII|VI|IV|IX|V|III|II|I|XII|XI|X|FIRST|SECOND|THIRD|FOURTH|FIFTH|SIXTH|SEVENTH|EIGHTH|NINTH|TENTH|ELEVENTH|TWELFTH)(ST|ND|RD|TH)?(CLASS|STD|STANDARD|GRADE)?(SECTION|SEC)?(?<s>[A-Z])?$");
    private static readonly Regex PrePattern = new(
        @"^(?<n>PLAYGROUP|PLAYSCHOOL|PLAY|PG|NURSERY|NUR|LOWERKG|UPPERKG|LKG|UKG|KG1|KG2|PP1|PP2)(CLASS)?(SECTION|SEC)?(?<s>[A-Z])?$");

    /// <summary>"VI" + "A", "Class 6-A", "6th A", "L.K.G" → our standard and section; null standard = not a usual class name.</summary>
    public static (string? standard, string? section) ParseClass(string raw, string? section)
    {
        var k = Regex.Replace(raw.ToUpperInvariant(), "[^A-Z0-9]", "");
        k = Regex.Replace(k, "^(CLASS|STD|STANDARD|GRADE)", "");
        string? standard = null;
        var m = PrePattern.Match(k);
        if (m.Success)
            standard = m.Groups["n"].Value switch
            {
                "PLAYGROUP" or "PLAYSCHOOL" or "PLAY" or "PG" => "Play",
                "NURSERY" or "NUR" => "Nursery",
                "LOWERKG" or "LKG" or "KG1" or "PP1" => "LKG",
                _ => "UKG"
            };
        else if ((m = ClassPattern.Match(k)).Success)
        {
            var n = m.Groups["n"].Value;
            var i = int.TryParse(n, out var number) ? number : Math.Max(Array.IndexOf(Roman, n), Array.IndexOf(Words, n)) + 1;
            standard = StandardClasses.India[3 + i];   // Play, Nursery, LKG, UKG, 1st …
        }
        var own = m.Success && m.Groups["s"].Success ? m.Groups["s"].Value : null;
        section = string.IsNullOrWhiteSpace(section) ? own : Regex.Replace(section.Trim().ToUpperInvariant(), @"^(SECTION|SEC)[\s.-]*", "");
        return (standard, string.IsNullOrEmpty(section) ? null : section);
    }

    // ── Parents ─────────────────────────────────────────────────────

    /// <summary>
    /// Two spellings of one person ("SUMAN KORE" / "Kore Suman", "Swathi" / "Swathi R"). A mobile alone isn't
    /// enough: a list may have the driver's or the office's number on several families.
    /// </summary>
    public static bool SamePerson(string a, string b)
    {
        static string[] Parts(string s) => Regex.Split(s.ToLowerInvariant(), "[^a-z]+").Where(p => p.Length > 0).ToArray();
        var (pa, pb) = (Parts(a), Parts(b));
        var (ja, jb) = (string.Concat(pa), string.Concat(pb));
        if (ja.Length == 0 || jb.Length == 0) return string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);
        if (Close(ja, jb)) return true;
        // Every full word (not initials) of the shorter name is in the longer one
        var (small, big) = pa.Count(p => p.Length > 2) <= pb.Count(p => p.Length > 2) ? (pa, pb) : (pb, pa);
        var words = small.Where(p => p.Length > 2).ToList();
        return words.Count > 0 && words.All(w => big.Any(x => Close(w, x)));
    }

    /// <summary>At most one letter in five different.</summary>
    private static bool Close(string a, string b)
    {
        var prev = Enumerable.Range(0, b.Length + 1).ToArray();
        for (var i = 1; i <= a.Length; i++)
        {
            var row = new int[b.Length + 1];
            row[0] = i;
            for (var j = 1; j <= b.Length; j++)
                row[j] = Math.Min(Math.Min(row[j - 1], prev[j]) + 1, prev[j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
            prev = row;
        }
        return prev[b.Length] <= Math.Max(a.Length, b.Length) / 5;
    }
}
