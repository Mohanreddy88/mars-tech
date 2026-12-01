using System.Globalization;
using ClosedXML.Excel;
using HrmsApi.Data;
using HrmsApi.Models;
using Microsoft.EntityFrameworkCore;

namespace HrmsApi.Services;

/// <summary>One row of the admission Excel file, checked: what will be saved, or why it can't be.</summary>
public sealed class ImportRow
{
    public int RowNo { get; set; }
    public string FullName { get; set; } = "";
    public string? AdmissionNo { get; set; }
    public DateTime? DateOfBirth { get; set; }
    public string? Gender { get; set; }
    public int? ClassId { get; set; }
    public string? ClassName { get; set; }
    public DateTime? JoinedOn { get; set; }
    public ImportParent? Father { get; set; }
    public ImportParent? Mother { get; set; }
    public AdmissionDetailsRequest Admission { get; set; } = new();
    public List<string> Errors { get; set; } = new();
    /// <summary>Saved anyway, but worth a look (e.g. "father already on the list: linked").</summary>
    public List<string> Notes { get; set; } = new();
    public bool Ok => Errors.Count == 0;
}

public sealed class ImportParent
{
    public string FullName { get; set; } = "";
    public string? Phone { get; set; }
    public string? Occupation { get; set; }
    /// <summary>An existing parent (same relationship and mobile) the child is linked to instead of adding one.</summary>
    public int? ExistingId { get; set; }
}

/// <summary>
/// Admission → Import from Excel (India): the template (with drop-down lists), reading and checking
/// a filled file (the same checks as the admission form), and adding the good rows — children,
/// their admission details, and fathers / mothers (a parent already on the list with the same
/// mobile is linked, so brothers and sisters share parents).
/// </summary>
public static class AdmissionImport
{
    public const int MaxRows = 2000;

    /// <summary>Columns in template order; "*" = required. Files are read by heading, so the order may change.</summary>
    public static readonly string[] Columns =
    {
        "Student Name*", "Class*", "Gender", "Date of Birth", "Admission No", "Date of Admission",
        "Father's Name", "Father's Mobile", "Father's Occupation", "Mother's Name", "Mother's Mobile", "Mother's Occupation",
        "Religion", "Category", "Sub-caste", "EWS", "Mother Tongue", "Blood Group", "Aadhaar", "PEN", "APAAR ID", "Child Info ID",
        "Identification Mark 1", "Identification Mark 2", "CWSN", "Class Admitted To", "Previous School", "Previous Class",
        "TC No", "Address", "Village / Town", "Mandal", "District", "State", "PIN"
    };

    private static string Key(string heading) => new string(heading.Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();

    // ── Template ────────────────────────────────────────────────────

    public static byte[] Template(IReadOnlyList<string> classNames, string schoolName)
    {
        using var wb = new XLWorkbook();
        var ws = wb.AddWorksheet("Students");
        var lists = wb.AddWorksheet("Lists");
        var help = wb.AddWorksheet("Instructions");

        for (var c = 0; c < Columns.Length; c++)
        {
            var cell = ws.Cell(1, c + 1);
            cell.Value = Columns[c];
            cell.Style.Font.Bold = true;
            cell.Style.Fill.BackgroundColor = Columns[c].EndsWith('*') ? XLColor.FromHtml("#FDE7C8") : XLColor.FromHtml("#E8EEF7");
            ws.Column(c + 1).Width = Math.Max(14, Columns[c].Length + 4);
            // Text columns, so mobiles, Aadhaar, PEN and admission numbers keep their digits
            if (Columns[c] is not ("Date of Birth" or "Date of Admission")) ws.Column(c + 1).Style.NumberFormat.Format = "@";
        }
        ws.Cell(1, 1).Style.NumberFormat.Format = "@";
        ws.SheetView.FreezeRows(1);
        foreach (var dateCol in new[] { "Date of Birth", "Date of Admission" })
            ws.Column(Array.IndexOf(Columns, dateCol) + 1).Style.DateFormat.Format = "dd-mm-yyyy";

        // Drop-down lists (on the hidden "Lists" sheet)
        void List(string column, IReadOnlyList<string> values, int listCol)
        {
            lists.Cell(1, listCol).Value = column;
            for (var i = 0; i < values.Count; i++) lists.Cell(i + 2, listCol).Value = values[i];
            if (values.Count == 0) return;
            var col = Array.IndexOf(Columns, column) + 1;
            var range = lists.Range(2, listCol, values.Count + 1, listCol);
            var dv = ws.Range(2, col, MaxRows + 1, col).CreateDataValidation();
            dv.List(range, true);
            dv.IgnoreBlanks = true;
            dv.ShowErrorMessage = column is not ("Mother Tongue" or "Class Admitted To");
        }
        List("Class*", classNames, 1);
        List("Gender", new[] { "Boy", "Girl" }, 2);
        List("Religion", IndiaSchool.Religions, 3);
        List("Category", IndiaSchool.Categories, 4);
        List("EWS", new[] { "Yes", "No" }, 5);
        List("Mother Tongue", IndiaSchool.MotherTongues, 6);
        List("Blood Group", IndiaSchool.BloodGroups, 7);
        List("CWSN", IndiaSchool.CwsnTypes, 8);
        List("District", IndiaSchool.TelanganaDistricts, 9);
        List("Class Admitted To", StandardClasses.India, 10);
        lists.Hide();

        string[] lines =
        {
            $"{schoolName} — admission import",
            "",
            "1. Fill one child per row on the \"Students\" sheet, from row 2. Keep the headings in row 1.",
            "2. Required: Student Name and Class (choose the class from the list — it must exist under School → Classes & Sections).",
            "3. Dates: 15-06-2019 (day-month-year) or an Excel date.",
            "4. Mobiles: 10 digits, e.g. 9876543210. A father or mother already on the list with the same mobile is linked, not added again —",
            "   so give brothers and sisters the same parents' mobiles.",
            "5. Aadhaar: 12 digits (checked). PEN: 11 digits. APAAR ID: 12 digits. PIN: 6 digits.",
            "6. Admission No: leave empty to give the next number automatically (when switched on under Admission → Settings).",
            "7. Category: OC, BC-A, BC-B, BC-C, BC-D, BC-E, SC or ST. EWS: Yes or No.",
            "8. Upload the file under School → Admission → Import from Excel. You see every row checked before anything is saved;",
            "   rows with problems are skipped, so you can correct them and import the file again (rows already added are refused as duplicates).",
        };
        for (var i = 0; i < lines.Length; i++) help.Cell(i + 1, 1).Value = lines[i];
        help.Cell(1, 1).Style.Font.Bold = true;
        help.Cell(1, 1).Style.Font.FontSize = 14;
        help.Column(1).Width = 130;

        using var stream = new MemoryStream();
        wb.SaveAs(stream);
        return stream.ToArray();
    }

    // ── Reading and checking ────────────────────────────────────────

    /// <summary>Reads the first sheet with a "Student Name" heading. Returns the rows, or a problem with the whole file.</summary>
    public static async Task<(List<ImportRow> rows, string? fileError)> ReadAsync(HrmsDbContext db, Stream file)
    {
        XLWorkbook wb;
        try { wb = new XLWorkbook(file); }
        catch { return (new(), "This isn't an Excel file (.xlsx). Download the template and fill that."); }
        using var _ = wb;

        IXLWorksheet? ws = null;
        Dictionary<string, int> cols = new();
        foreach (var sheet in wb.Worksheets)
        {
            var header = sheet.Row(1).CellsUsed().ToDictionary(c => Key(c.GetString()), c => c.Address.ColumnNumber);
            if (header.ContainsKey(Key("Student Name"))) { ws = sheet; cols = header; break; }
        }
        if (ws == null) return (new(), "No \"Student Name\" heading found in row 1. Use the template.");
        if (!cols.ContainsKey(Key("Class"))) return (new(), "No \"Class\" heading found in row 1. Use the template.");

        var lastRow = ws.LastRowUsed()?.RowNumber() ?? 1;
        if (lastRow - 1 > MaxRows) return (new(), $"The file has more than {MaxRows} rows. Split it into smaller files.");

        // What's already in the school, to find unknown classes and duplicates
        var classes = await db.SchoolClasses.AsNoTracking().Select(c => new { c.Id, c.Name }).ToListAsync();
        string ClassKey(string s) => new string(s.Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();
        var classByKey = classes.GroupBy(c => ClassKey(c.Name)).ToDictionary(g => g.Key, g => g.First());
        var existing = await db.Students.AsNoTracking().Select(s => new { s.FullName, s.DateOfBirth, s.AdmissionNo }).ToListAsync();
        var usedAdmissionNos = existing.Where(s => s.AdmissionNo != null).Select(s => s.AdmissionNo!).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var usedPens = (await db.StudentAdmissions.AsNoTracking().Where(a => a.Pen != null).Select(a => a.Pen!).ToListAsync()).ToHashSet();
        var usedApaar = (await db.StudentAdmissions.AsNoTracking().Where(a => a.ApaarId != null).Select(a => a.ApaarId!).ToListAsync()).ToHashSet();
        var parents = await db.Parents.AsNoTracking().Where(p => p.Phone != null)
            .Select(p => new { p.Id, p.Phone, p.Relationship, p.FullName }).ToListAsync();

        var rows = new List<ImportRow>();
        var seenAdmissionNos = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seenChildren = new HashSet<string>();
        var seenPens = new HashSet<string>();
        var seenApaar = new HashSet<string>();

        for (var r = 2; r <= lastRow; r++)
        {
            var xr = ws.Row(r);
            string? Get(string heading) => cols.TryGetValue(Key(heading), out var c) ? Text(xr.Cell(c)) : null;
            DateTime? GetDate(string heading, ImportRow row)
            {
                if (!cols.TryGetValue(Key(heading), out var c)) return null;
                var cell = xr.Cell(c);
                if (cell.IsEmpty()) return null;
                var d = ReadDate(cell);
                if (d == null) row.Errors.Add($"{heading}: write the date as 15-06-2019.");
                return d;
            }

            if (Columns.All(h => string.IsNullOrWhiteSpace(Get(h.TrimEnd('*'))))) continue;   // empty row

            var row = new ImportRow { RowNo = r, FullName = Get("Student Name") ?? "" };
            if (row.FullName.Length == 0) row.Errors.Add("Student Name is empty.");
            else if (row.FullName.Length > 150) row.Errors.Add("Student Name is longer than 150 characters.");

            // Class
            var className = Get("Class");
            if (string.IsNullOrEmpty(className)) row.Errors.Add("Class is empty.");
            else if (classByKey.TryGetValue(ClassKey(className), out var cls)) { row.ClassId = cls.Id; row.ClassName = cls.Name; }
            else { row.ClassName = className; row.Errors.Add($"Class \"{className}\" doesn't exist. Add it under Classes & Sections or correct the name."); }

            // Gender, dates
            var gender = Get("Gender")?.ToLowerInvariant();
            row.Gender = gender switch
            {
                null or "" => null,
                "boy" or "male" or "m" or "b" => "Boy",
                "girl" or "female" or "f" or "g" => "Girl",
                _ => null
            };
            if (!string.IsNullOrEmpty(gender) && row.Gender == null) row.Errors.Add("Gender: write Boy or Girl.");
            row.DateOfBirth = GetDate("Date of Birth", row);
            if (row.DateOfBirth > SchoolClock.Today) row.Errors.Add("Date of Birth is in the future.");
            row.JoinedOn = GetDate("Date of Admission", row);

            // Admission number
            row.AdmissionNo = Get("Admission No");
            if (row.AdmissionNo is { Length: > 30 }) row.Errors.Add("Admission No is longer than 30 characters.");
            else if (row.AdmissionNo != null)
            {
                if (usedAdmissionNos.Contains(row.AdmissionNo)) row.Errors.Add($"Admission No {row.AdmissionNo} is already used.");
                else if (!seenAdmissionNos.Add(row.AdmissionNo)) row.Errors.Add($"Admission No {row.AdmissionNo} is twice in the file.");
            }

            // Same child already on the list, or twice in the file
            if (row.FullName.Length > 0)
            {
                var name = row.FullName.ToLowerInvariant();
                if (existing.Any(s => s.FullName.ToLower() == name && (row.DateOfBirth == null || s.DateOfBirth == null || s.DateOfBirth == row.DateOfBirth)))
                    row.Errors.Add($"{row.FullName}{(row.DateOfBirth != null ? $" (born {row.DateOfBirth:dd-MM-yyyy})" : "")} is already on the list.");
                else if (!seenChildren.Add($"{name}|{row.DateOfBirth:yyyyMMdd}"))
                    row.Errors.Add($"{row.FullName} is twice in the file.");
            }

            // Parents
            row.Father = ReadParent(row, "Father", Get("Father's Name"), Get("Father's Mobile"), Get("Father's Occupation"));
            row.Mother = ReadParent(row, "Mother", Get("Mother's Name"), Get("Mother's Mobile"), Get("Mother's Occupation"));
            foreach (var (p, rel) in new[] { (row.Father, "Father"), (row.Mother, "Mother") })
            {
                if (p?.Phone == null) continue;
                var match = parents.FirstOrDefault(x => x.Phone == p.Phone && x.Relationship == rel);
                if (match != null)
                {
                    p.ExistingId = match.Id;
                    row.Notes.Add($"{rel} {match.FullName} ({p.Phone}) is already on the list: linked.");
                }
            }

            // Admission details: the same checks as the admission form
            var ews = Get("EWS")?.ToLowerInvariant();
            if (ews is not (null or "" or "yes" or "no" or "y" or "n")) row.Errors.Add("EWS: write Yes or No.");
            row.Admission = new AdmissionDetailsRequest
            {
                Religion = Match(Get("Religion"), IndiaSchool.Religions),
                Category = Match(Get("Category"), IndiaSchool.Categories),
                SubCaste = Get("Sub-caste"),
                IsEws = ews is "yes" or "y",
                MotherTongue = Get("Mother Tongue"),
                BloodGroup = Match(Get("Blood Group")?.Replace(" ", "").Replace("ve", "", StringComparison.OrdinalIgnoreCase), IndiaSchool.BloodGroups),
                Nationality = Get("Nationality") ?? "Indian",
                Aadhaar = Get("Aadhaar"),
                Pen = Get("PEN"),
                ApaarId = Get("APAAR ID"),
                ChildInfoId = Get("Child Info ID"),
                IdentificationMark1 = Get("Identification Mark 1"),
                IdentificationMark2 = Get("Identification Mark 2"),
                Cwsn = Get("CWSN")?.ToLowerInvariant() is "no" or "none" ? null : Match(Get("CWSN"), IndiaSchool.CwsnTypes),
                AdmittedClass = Get("Class Admitted To") ?? row.ClassName,
                PreviousSchool = Get("Previous School"),
                PreviousClass = Get("Previous Class"),
                PreviousTcNo = Get("TC No"),
                AddressLine = Get("Address"),
                Village = Get("Village / Town"),
                Mandal = Get("Mandal"),
                District = Match(Get("District"), IndiaSchool.TelanganaDistricts),
                State = Get("State") ?? IndiaSchool.Telangana,
                PinCode = Get("PIN"),
            };
            if (AdmissionForm.Validate(row.Admission) is { } problem)
                row.Errors.Add((string)problem.GetType().GetProperty("message")!.GetValue(problem)!);
            var tooLong = TooLong(row.Admission);
            if (tooLong != null) row.Errors.Add(tooLong);

            var pen = IndiaSchool.Digits(row.Admission.Pen);
            if (pen.Length > 0 && (usedPens.Contains(pen) || !seenPens.Add(pen))) row.Errors.Add($"PEN {pen} is already on another child.");
            var apaar = IndiaSchool.Digits(row.Admission.ApaarId);
            if (apaar.Length > 0 && (usedApaar.Contains(apaar) || !seenApaar.Add(apaar))) row.Errors.Add($"APAAR ID {apaar} is already on another child.");

            rows.Add(row);
        }
        if (rows.Count == 0) return (rows, "The file has no children in it (fill from row 2).");
        return (rows, null);
    }

    private static ImportParent? ReadParent(ImportRow row, string rel, string? name, string? mobile, string? occupation)
    {
        if (string.IsNullOrEmpty(name) && string.IsNullOrEmpty(mobile)) return null;
        if (string.IsNullOrEmpty(name)) { row.Errors.Add($"{rel}'s Mobile is given without the {rel.ToLower()}'s name."); return null; }
        if (name.Length > 150) row.Errors.Add($"{rel}'s Name is longer than 150 characters.");
        if (occupation is { Length: > 100 }) row.Errors.Add($"{rel}'s Occupation is longer than 100 characters.");
        var (phone, error) = IndianMobile(mobile);
        if (error != null) row.Errors.Add($"{rel}'s Mobile: {error}");
        return new ImportParent { FullName = name, Phone = phone, Occupation = occupation };
    }

    /// <summary>9876543210 / 09876543210 / +91 98765 43210 → +919876543210; a number with another "+" code is kept.</summary>
    public static (string? phone, string? error) IndianMobile(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return (null, null);
        var t = input.Trim();
        if (t.StartsWith('+') && !t.StartsWith("+91")) return PhoneNumbers.Normalize(t);
        var d = IndiaSchool.Digits(t);
        if (d.Length == 12 && d.StartsWith("91")) d = d[2..];
        else if (d.Length == 11 && d.StartsWith('0')) d = d[1..];
        return d.Length == 10 && d[0] != '0' && t.All(c => char.IsDigit(c) || " -+()".Contains(c))
            ? ("+91" + d, null)
            : (null, "write the 10-digit number, e.g. 9876543210.");
    }

    /// <summary>The list value with the right spelling ("bc-a" → "BC-A"); anything else is passed on to be refused.</summary>
    private static string? Match(string? value, IEnumerable<string> list) =>
        value == null ? null : list.FirstOrDefault(v => string.Equals(v, value, StringComparison.OrdinalIgnoreCase)) ?? value;

    private static string? TooLong(AdmissionDetailsRequest a)
    {
        foreach (var (v, max, label) in new (string?, int, string)[]
        {
            (a.SubCaste, 60, "Sub-caste"), (a.MotherTongue, 30, "Mother Tongue"), (a.Nationality, 30, "Nationality"),
            (a.ChildInfoId, 20, "Child Info ID"), (a.IdentificationMark1, 150, "Identification Mark 1"),
            (a.IdentificationMark2, 150, "Identification Mark 2"), (a.AdmittedClass, 50, "Class Admitted To"),
            (a.PreviousSchool, 200, "Previous School"), (a.PreviousClass, 50, "Previous Class"), (a.PreviousTcNo, 30, "TC No"),
            (a.AddressLine, 250, "Address"), (a.Village, 100, "Village / Town"), (a.Mandal, 100, "Mandal"),
            (a.District, 100, "District"), (a.State, 60, "State"), (a.Aadhaar, 20, "Aadhaar"), (a.Pen, 20, "PEN"), (a.ApaarId, 20, "APAAR ID")
        })
            if (v is { } s && s.Length > max) return $"{label} is longer than {max} characters.";
        return null;
    }

    /// <summary>The cell as trimmed text (numbers without ".0" or exponent), null when empty.</summary>
    private static string? Text(IXLCell cell)
    {
        if (cell.IsEmpty()) return null;
        string s;
        if (cell.Value.IsNumber) s = cell.Value.GetNumber().ToString("0.##########", CultureInfo.InvariantCulture);
        else if (cell.Value.IsDateTime) s = cell.Value.GetDateTime().ToString("dd-MM-yyyy", CultureInfo.InvariantCulture);
        else s = cell.GetString();
        s = s.Trim();
        return s.Length == 0 ? null : s;
    }

    private static readonly string[] DateFormats =
        { "d-M-yyyy", "d/M/yyyy", "d.M.yyyy", "yyyy-M-d", "d-MMM-yyyy", "d MMM yyyy", "d-M-yy", "d/M/yy" };

    private static DateTime? ReadDate(IXLCell cell)
    {
        if (cell.Value.IsDateTime) return cell.Value.GetDateTime().Date;
        if (cell.Value.IsNumber)
        {
            var n = cell.Value.GetNumber();
            return n is > 1 and < 80000 ? DateTime.FromOADate(n).Date : null;   // a date typed as an Excel serial number
        }
        var s = cell.GetString().Trim();
        return DateTime.TryParseExact(s, DateFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d.Date : null;
    }

    // ── Adding the good rows ────────────────────────────────────────

    /// <summary>
    /// Adds every row without errors (one save, so all or nothing), with admission numbers when the
    /// school gives them automatically. Returns the new children's ids.
    /// </summary>
    public static async Task<List<int>> ImportAsync(HrmsDbContext db, IReadOnlyList<ImportRow> rows, CompanySettings settings, string serverSecret)
    {
        var good = rows.Where(r => r.Ok).ToList();
        if (good.Count == 0) return new();

        // Automatic admission numbers: the next free ones, counting numbers in this file too
        // School groups: a branch with a short code counts its own numbers ("HYD-…")
        var branch = db.BranchFilter == null ? null : await db.Branches.FirstOrDefaultAsync(b => b.Id == db.BranchFilter);
        var code = BranchNumbers.Code(branch);
        var prefix = code + (settings.AdmissionNoPrefix ?? "");
        var next = Math.Max(1, code.Length > 0 ? branch!.AdmissionNoNext : settings.AdmissionNoNext);
        var auto = settings.AdmissionNoAuto && Countries.For(settings.Country).Code == Countries.IndiaCode;
        var used = auto
            ? (await db.Students.IgnoreQueryFilters().Where(s => s.AdmissionNo != null).Select(s => s.AdmissionNo!).ToListAsync())
                .Concat(good.Where(r => r.AdmissionNo != null).Select(r => r.AdmissionNo!)).ToHashSet(StringComparer.OrdinalIgnoreCase)
            : new HashSet<string>();

        var parentIds = good.SelectMany(r => new[] { r.Father?.ExistingId, r.Mother?.ExistingId }).Where(i => i != null).Select(i => i!.Value).Distinct().ToList();
        var existingParents = await db.Parents.Where(p => parentIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id);
        // New parents met again later in the file (same relationship and mobile): one record
        var newParents = new Dictionary<string, Parent>();

        var students = new List<Student>();
        foreach (var r in good)
        {
            var admissionNo = r.AdmissionNo;
            if (admissionNo == null && auto)
            {
                while (used.Contains(prefix + next)) next++;
                admissionNo = prefix + next;
                used.Add(admissionNo);
                next++;
            }
            var s = new Student
            {
                FullName = r.FullName, AdmissionNo = admissionNo, DateOfBirth = r.DateOfBirth, Gender = r.Gender,
                ClassId = r.ClassId, JoinedOn = r.JoinedOn, SessionType = Student.FullDay
            };
            db.Students.Add(s);
            var a = new StudentAdmission { Student = s };
            AdmissionForm.Apply(a, r.Admission, serverSecret);
            db.StudentAdmissions.Add(a);

            foreach (var (p, rel) in new[] { (r.Father, "Father"), (r.Mother, "Mother") })
            {
                if (p == null) continue;
                Parent parent;
                if (p.ExistingId != null) parent = existingParents[p.ExistingId.Value];
                else if (p.Phone != null && newParents.TryGetValue($"{rel}|{p.Phone}", out var again)) parent = again;
                else
                {
                    parent = new Parent { FullName = p.FullName, Phone = p.Phone, Relationship = rel, Occupation = p.Occupation };
                    db.Parents.Add(parent);
                    if (p.Phone != null) newParents[$"{rel}|{p.Phone}"] = parent;
                }
                if (parent.Occupation == null && p.Occupation != null) parent.Occupation = p.Occupation;
                db.StudentParents.Add(new StudentParent { Student = s, Parent = parent });
            }
            students.Add(s);
        }
        if (auto && code.Length > 0) branch!.AdmissionNoNext = next;
        else if (auto) settings.AdmissionNoNext = next;
        await db.SaveChangesAsync();

        var ids = students.Select(s => s.Id).ToList();
        await IndiaSchool.SyncCurrentEnrolmentsAsync(db, ids);
        return ids;
    }
}
