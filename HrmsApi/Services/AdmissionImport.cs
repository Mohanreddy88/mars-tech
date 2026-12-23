using System.ComponentModel.DataAnnotations;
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
    /// <summary>Values that couldn't be used: the child is still added, with these left empty to fill in later.</summary>
    public List<string> Warnings { get; set; } = new();
    /// <summary>The class as written in the file (<see cref="ImportClass.Key"/>).</summary>
    public string ClassKey { get; set; } = "";
    /// <summary>Kept on the child's record, e.g. a mobile that already belongs to another family.</summary>
    public string? StudentNotes { get; set; }
    public bool Ok => Errors.Count == 0;
}

public sealed class ImportParent
{
    public string FullName { get; set; } = "";
    public string? Phone { get; set; }
    public string? Occupation { get; set; }
    public string? Email { get; set; }
    /// <summary>An existing parent (same relationship and mobile) the child is linked to instead of adding one.</summary>
    public int? ExistingId { get; set; }
}

/// <summary>A file as read: how its columns and classes were understood, and its rows.</summary>
public sealed class ImportFile
{
    public string? Error { get; set; }
    public List<string> Sheets { get; set; } = new();
    public string? Sheet { get; set; }
    public int HeadingRow { get; set; }
    public List<ImportColumn> Columns { get; set; } = new();
    public List<ImportClass> Classes { get; set; } = new();
    public List<ImportRow> Rows { get; set; } = new();
}

/// <summary>
/// Admission → Import from Excel (India): the template (with drop-down lists), reading and checking
/// a filled file (the same checks as the admission form), and adding the good rows — children,
/// their admission details, and fathers / mothers (a parent already on the list with the same
/// mobile is linked, so brothers and sisters share parents). Other schools' own files are read too
/// (<see cref="ImportColumns"/>): what the file has is taken, the rest is filled in by the office later.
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
            "2. Required: Student Name and Class (choose the class from the list — it must exist under School → Classes).",
            "3. Dates: 15-06-2019 (day-month-year) or an Excel date.",
            "4. Mobiles: 10 digits, e.g. 9876543210. A father or mother already on the list with the same mobile is linked, not added again —",
            "   so give brothers and sisters the same parents' mobiles.",
            "5. Aadhaar: 12 digits (checked). PEN: 11 digits. APAAR ID: 12 digits. PIN: 6 digits.",
            "6. Admission No: leave empty to give the next number automatically (when switched on under Admission → Settings).",
            "7. Category: OC, BC-A, BC-B, BC-C, BC-D, BC-E, SC or ST. EWS: Yes or No.",
            "8. Upload the file under School → Admission → Import from Excel. You see every row checked before anything is saved;",
            "   rows with problems are skipped, so you can correct them and import the file again (rows already added are refused as duplicates).",
            "9. Another school's own Excel can be uploaded as it is: its columns are matched to ours and you can correct them on the screen.",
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

    /// <summary>Reads a file with everything matched automatically. Returns the rows, or a problem with the whole file.</summary>
    public static async Task<(List<ImportRow> rows, string? fileError)> ReadAsync(HrmsDbContext db, Stream file)
    {
        var f = await ReadFileAsync(db, file, null);
        return (f.Rows, f.Error);
    }

    /// <summary>
    /// Reads the student list in the file: finds the headings, matches the columns and classes (or uses the
    /// office's choices) and checks every row. Only a missing name or class, or a child already on the list,
    /// stops a row; any other value that can't be used is left empty with a warning.
    /// </summary>
    public static async Task<ImportFile> ReadFileAsync(HrmsDbContext db, Stream file, ImportChoices? choices)
    {
        var result = new ImportFile();
        ImportFile Fail(string error) { result.Error = error; return result; }

        using var wb = ImportWorkbook.Open(file);
        if (wb == null) return Fail("This isn't an Excel or CSV file we can read. Open it in Excel and save it as .xlsx.");

        // The sheet that looks most like a student list, unless the office picked one
        var sheets = wb.Worksheets.Where(w => w.Visibility == XLWorksheetVisibility.Visible && w.LastRowUsed() != null).ToList();
        result.Sheets = sheets.Select(w => w.Name).ToList();
        var candidates = sheets.Where(w => choices?.Sheet == null || w.Name == choices.Sheet)
            .Select(w => (ws: w, head: ImportColumns.FindHeadings(w))).Where(x => x.head != null).ToList();
        if (candidates.Count == 0) return Fail("No student list found: the file needs a row of headings, e.g. Name, Class, Date of Birth.");
        var (ws, head) = candidates.OrderByDescending(x => x.head!.Value.score).First();
        result.Sheet = ws.Name;
        var headingRow = result.HeadingRow = head!.Value.row;

        var lastRow = ws.LastRowUsed()!.RowNumber();
        if (lastRow - headingRow > MaxRows) return Fail($"The file has more than {MaxRows} rows. Split it into smaller files.");

        result.Columns = ImportColumns.Match(ws, headingRow, lastRow);
        if (choices?.Columns != null)
        {
            foreach (var c in result.Columns)
            {
                var guess = c.Field;
                c.Field = choices.Columns.TryGetValue(c.Col, out var f) && ImportColumns.Fields.Contains(f) ? f : null;
                c.Check = c.Check && c.Field == guess;
            }
            var twice = result.Columns.Where(c => c.Field != null).GroupBy(c => c.Field).FirstOrDefault(g => g.Count() > 1);
            if (twice != null)
                return Fail($"Two columns are set to {twice.Key} ({string.Join(" and ", twice.Select(c => c.Letter))}). Choose it for one of them only.");
        }
        var cols = result.Columns.Where(c => c.Field != null).ToDictionary(c => c.Field!, c => c.Col);
        // The office can still choose the columns: the screen shows them with this message
        if (!cols.ContainsKey("Student Name")) return Fail("Choose which column has the student's name.");

        // What's already in the school, to find unknown classes and duplicates
        var classes = await db.SchoolClasses.AsNoTracking().Where(c => c.IsActive).ToListAsync();
        var existing = await db.Students.AsNoTracking().Select(s => new { s.FullName, s.DateOfBirth, s.AdmissionNo }).ToListAsync();
        var usedAdmissionNos = existing.Where(s => s.AdmissionNo != null).Select(s => s.AdmissionNo!).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var usedPens = (await db.StudentAdmissions.AsNoTracking().Where(a => a.Pen != null).Select(a => a.Pen!).ToListAsync()).ToHashSet();
        var usedApaar = (await db.StudentAdmissions.AsNoTracking().Where(a => a.ApaarId != null).Select(a => a.ApaarId!).ToListAsync()).ToHashSet();
        var usedEmails = (await db.Parents.AsNoTracking().Where(p => p.Email != null).Select(p => p.Email!).ToListAsync()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        // Whose mobile is it? One mobile belongs to one parent (as under School → Parents)
        var owners = new Dictionary<string, Owner>();
        foreach (var p in await db.Parents.AsNoTracking().Where(p => p.Phone != null)
                     .Select(p => new { p.Id, p.Phone, p.Relationship, p.FullName }).ToListAsync())
            owners.TryAdd(PhoneNumbers.Key(p.Phone)!, new Owner(p.Relationship, p.FullName, p.Id, 0));

        string? Cell(int r, string field) => cols.TryGetValue(field, out var c) ? ImportColumns.Text(ws.Cell(r, c)) : null;
        bool MonthFirst(string field) => cols.ContainsKey(field) && ImportColumns.IsMonthFirst(
            Enumerable.Range(headingRow + 1, lastRow - headingRow).Select(r => Cell(r, field)).Where(v => v != null).Select(v => v!));
        var monthFirst = new[] { "Date of Birth", "Date of Admission" }.ToDictionary(f => f, MonthFirst);

        var rows = result.Rows;
        var found = new Dictionary<string, ImportClass>();
        var seenAdmissionNos = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seenChildren = new HashSet<string>();
        var seenPens = new HashSet<string>();
        var seenApaar = new HashSet<string>();

        for (var r = headingRow + 1; r <= lastRow; r++)
        {
            string? Get(string field) => Cell(r, field);
            if (cols.Keys.All(f => Get(f) == null)) continue;   // empty row

            var name = string.Join(" ", new[] { Get("Student Name"), Get("Surname") }.Where(x => x != null));
            var row = new ImportRow { RowNo = r, FullName = name };
            if (row.FullName.Length == 0) row.Errors.Add("Student Name is empty.");
            else if (row.FullName.Length > 150) row.Errors.Add("Student Name is longer than 150 characters.");

            DateTime? GetDate(string field)
            {
                if (!cols.TryGetValue(field, out var c)) return null;
                var text = Get(field);
                if (text == null) return null;
                var d = ReadDate(ws.Cell(r, c), text, monthFirst[field]);
                if (d == null) row.Warnings.Add($"{field} \"{Short(text)}\" isn't a date: left empty.");
                return d;
            }

            // Class: as the office chose, the same name, or the same standard and section ("VI" + "A" → "6th-A")
            string? rawClass = Get("Class"), rawSection = Get("Section");
            if (rawClass == null) row.Errors.Add("Class is empty.");
            else
            {
                row.ClassKey = ImportColumns.Key(rawClass) + "|" + ImportColumns.Key(rawSection);
                if (!found.TryGetValue(row.ClassKey, out var cls))
                {
                    var (standard, section) = ImportColumns.ParseClass(rawClass, rawSection);
                    cls = new ImportClass
                    {
                        Key = row.ClassKey, Label = rawSection == null ? rawClass : $"{rawClass} - {rawSection}",
                        ClassId = choices?.Classes != null && choices.Classes.TryGetValue(row.ClassKey, out var chosen) && classes.Any(c => c.Id == chosen)
                            ? chosen : FindClass(classes, rawClass, rawSection, standard, section)
                    };
                    if (cls.ClassId == null && standard != null && !classes.Any(c => SameClass(c, standard, section)))
                        (cls.Standard, cls.Section) = (standard, section is { Length: > 10 } ? null : section);
                    found[row.ClassKey] = cls;
                }
                cls.Count++;
                row.ClassId = cls.ClassId;
                row.ClassName = classes.FirstOrDefault(c => c.Id == cls.ClassId)?.Name ?? cls.Label;
                if (row.ClassId == null) row.Errors.Add($"Class \"{cls.Label}\" doesn't exist. Choose the class for it, or add it under Classes.");
            }

            // Gender, dates
            var gender = Get("Gender");
            row.Gender = ImportColumns.Gender(gender);
            if (gender != null && row.Gender == null) row.Warnings.Add($"Gender \"{Short(gender)}\" isn't Boy or Girl: left empty.");
            row.DateOfBirth = GetDate("Date of Birth");
            if (row.DateOfBirth > SchoolClock.Today) { row.DateOfBirth = null; row.Warnings.Add("Date of Birth is in the future: left empty."); }
            row.JoinedOn = GetDate("Date of Admission");

            // Admission number
            row.AdmissionNo = Get("Admission No");
            if (row.AdmissionNo is { Length: > 30 }) row.Errors.Add("Admission No is longer than 30 characters.");
            else if (row.AdmissionNo != null)
            {
                if (usedAdmissionNos.Contains(row.AdmissionNo)) row.Errors.Add($"Admission No {row.AdmissionNo} is already used.");
                else if (!seenAdmissionNos.Add(row.AdmissionNo)) row.Errors.Add($"Admission No {row.AdmissionNo} is twice in the file.");
            }

            // Same child already on the list, or twice in the file (no date of birth: told apart by class and father)
            if (row.FullName.Length > 0)
            {
                var lower = row.FullName.ToLowerInvariant();
                if (existing.Any(s => s.FullName.ToLowerInvariant() == lower && (row.DateOfBirth == null || s.DateOfBirth == null || s.DateOfBirth == row.DateOfBirth)))
                    row.Errors.Add($"{row.FullName}{(row.DateOfBirth != null ? $" (born {row.DateOfBirth:dd-MM-yyyy})" : "")} is already on the list.");
                else if (!seenChildren.Add(row.DateOfBirth != null ? $"{lower}|{row.DateOfBirth:yyyyMMdd}" : $"{lower}||{row.ClassKey}|{ImportColumns.Key(Get("Father's Name"))}"))
                    row.Errors.Add($"{row.FullName} is twice in the file.");
            }

            ReadAdmission(row, Get);
            var pen = IndiaSchool.Digits(row.Admission.Pen);
            if (pen.Length > 0 && (usedPens.Contains(pen) || !seenPens.Add(pen))) row.Errors.Add($"PEN {pen} is already on another child.");
            var apaar = IndiaSchool.Digits(row.Admission.ApaarId);
            if (apaar.Length > 0 && (usedApaar.Contains(apaar) || !seenApaar.Add(apaar))) row.Errors.Add($"APAAR ID {apaar} is already on another child.");

            // Parents
            row.Father = ReadParent(row, "Father", Get("Father's Name"), Get("Father's Mobile"), Get("Father's Occupation"));
            row.Mother = ReadParent(row, "Mother", Get("Mother's Name"), Get("Mother's Mobile"), Get("Mother's Occupation"));
            foreach (var (p, rel) in new[] { (row.Father, "Father"), (row.Mother, "Mother") })
                if (p?.Phone != null) CheckOwner(row, p, rel, owners);
            if (Get("Father's Email") is { } email && row.Father is { ExistingId: null } father)
            {
                if (email.Length > 100 || !new EmailAddressAttribute().IsValid(email) || !email.Contains('.')) row.Warnings.Add($"Email \"{Short(email)}\" isn't valid: left empty.");
                else if (!usedEmails.Contains(email)) { father.Email = email; if (row.Ok) usedEmails.Add(email); }
            }

            rows.Add(row);
        }
        result.Classes = found.Values.ToList();
        if (rows.Count == 0) return Fail("The file has no children in it.");
        return result;
    }

    private sealed record Owner(string Relationship, string FullName, int? ParentId, int RowNo);

    /// <summary>
    /// The mobile already belongs to someone: the same parent (another child of theirs) is linked; anyone else
    /// keeps their name without the mobile, which is noted on the child for the office to sort out.
    /// </summary>
    private static void CheckOwner(ImportRow row, ImportParent p, string rel, Dictionary<string, Owner> owners)
    {
        var key = PhoneNumbers.Key(p.Phone)!;
        if (!owners.TryGetValue(key, out var owner))
        {
            if (row.Ok) owners[key] = new Owner(rel, p.FullName, null, row.RowNo);
            return;
        }
        if (owner.Relationship == rel && ImportColumns.SamePerson(owner.FullName, p.FullName))
        {
            p.ExistingId = owner.ParentId;
            row.Notes.Add(owner.ParentId != null ? $"{rel} {owner.FullName} ({p.Phone}) is already on the list: linked."
                : $"Same {rel.ToLower()} as row {owner.RowNo} ({owner.FullName}).");
            return;
        }
        var where = owner.ParentId != null ? "already on the list" : $"row {owner.RowNo}";
        row.Warnings.Add($"{rel}'s Mobile {p.Phone} is also {owner.FullName}'s ({where}): {p.FullName} is added without a mobile.");
        var note = $"Mobile of {p.FullName} in the imported list: {p.Phone} (also {owner.FullName}'s)";
        row.StudentNotes = row.StudentNotes == null ? note : row.StudentNotes + "\n" + note;
        p.Phone = null;
    }

    private static bool SameClass(SchoolClass c, string standard, string? section) =>
        IndiaSchool.KnownStandard(c) == standard && (IndiaSchool.SectionOf(c) ?? "") == (section ?? "");

    /// <summary>The one class it can mean; null when none does, or several do (two branches' "1st-A").</summary>
    private static int? FindClass(List<SchoolClass> classes, string raw, string? rawSection, string? standard, string? section)
    {
        int? Only(IEnumerable<SchoolClass> matches) => matches.Take(2).ToList() is [var one] ? one.Id : null;
        var key = ImportColumns.Key(raw + rawSection);
        var same = classes.Where(c => ImportColumns.Key(c.Name) == key).ToList();
        if (same.Count > 0) return Only(same);
        if (standard == null) return null;
        same = classes.Where(c => SameClass(c, standard, section)).ToList();
        if (same.Count > 0) return Only(same);
        // No section in the file, and the school has just one class of that standard
        return section == null ? Only(classes.Where(c => IndiaSchool.KnownStandard(c) == standard)) : null;
    }

    /// <summary>The admission form's details, with the form's own checks: a value it refuses is left empty.</summary>
    private static void ReadAdmission(ImportRow row, Func<string, string?> get)
    {
        // A choice from a list: ours, or left empty with a warning
        string? Pick(string field, Func<string?, string?> read, string? why = null)
        {
            var text = get(field);
            var value = read(text);
            if (text != null && value == null) row.Warnings.Add($"{field} \"{Short(text)}\" {why ?? "isn't in our list"}: left empty.");
            return value;
        }
        string? FromList(string? text, string[] list) => text == null ? null : list.FirstOrDefault(v => ImportColumns.Key(v) == ImportColumns.Key(text));

        var state = get("State") ?? IndiaSchool.Telangana;
        if (ImportColumns.Key(state) == ImportColumns.Key(IndiaSchool.Telangana)) state = IndiaSchool.Telangana;
        var aadhaar = get("Aadhaar");
        if (aadhaar != null && ImportColumns.IsMaskedAadhaar(aadhaar)) aadhaar = null;   // "********4320": no full number to save
        var ews = get("EWS")?.ToLowerInvariant();
        var cwsn = get("CWSN");
        var a = row.Admission = new AdmissionDetailsRequest
        {
            Religion = Pick("Religion", ImportColumns.Religion),
            Category = Pick("Category", ImportColumns.Category,
                ImportColumns.Key(get("Category")) is "obc" or "bc" ? "doesn't say which BC group" : null),
            SubCaste = get("Sub-caste"),
            IsEws = ews is "yes" or "y" or "true" or "1",
            MotherTongue = ImportColumns.MotherTongue(get("Mother Tongue")),
            BloodGroup = Pick("Blood Group", ImportColumns.BloodGroup),
            Nationality = "Indian",
            Aadhaar = aadhaar,
            Pen = get("PEN"),
            ApaarId = get("APAAR ID"),
            ChildInfoId = get("Child Info ID"),
            IdentificationMark1 = get("Identification Mark 1"),
            IdentificationMark2 = get("Identification Mark 2"),
            Cwsn = ImportColumns.Key(cwsn) is "" or "no" or "none" or "n" ? null : Pick("CWSN", t => FromList(t, IndiaSchool.CwsnTypes)),
            AdmittedClass = get("Class Admitted To") ?? row.ClassName,
            PreviousSchool = get("Previous School"),
            PreviousClass = get("Previous Class"),
            PreviousTcNo = get("TC No"),
            AddressLine = get("Address"),
            Village = get("Village / Town"),
            Mandal = get("Mandal"),
            District = state == IndiaSchool.Telangana ? Pick("District", t => FromList(t, IndiaSchool.TelanganaDistricts)) : get("District"),
            State = state,
            PinCode = get("PIN")?.Replace(" ", ""),
        };

        foreach (var (field, max) in MaxLengths)
        {
            var prop = typeof(AdmissionDetailsRequest).GetProperty(field)!;
            if (prop.GetValue(a) is not string v || v.Length <= max) continue;
            prop.SetValue(a, v[..max]);
            row.Warnings.Add($"\"{Short(v)}\" is longer than {max} characters: shortened.");
        }
        // Aadhaar, PEN, APAAR, PIN …: each problem names its field, which is emptied
        for (var i = 0; i < 20 && AdmissionForm.Validate(a) is { } problem; i++)
        {
            string Read(string n) => (string)problem.GetType().GetProperty(n)!.GetValue(problem)!;
            var prop = typeof(AdmissionDetailsRequest).GetProperty(Read("field").Replace("admission.", ""),
                System.Reflection.BindingFlags.IgnoreCase | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance)!;
            prop.SetValue(a, null);
            row.Warnings.Add($"{Read("message")} Left empty.");
        }
    }

    private static readonly (string field, int max)[] MaxLengths =
    {
        ("SubCaste", 60), ("MotherTongue", 30), ("ChildInfoId", 20), ("IdentificationMark1", 150), ("IdentificationMark2", 150),
        ("AdmittedClass", 50), ("PreviousSchool", 200), ("PreviousClass", 50), ("PreviousTcNo", 30), ("AddressLine", 250),
        ("Village", 100), ("Mandal", 100), ("District", 100), ("State", 60)
    };

    private static string Short(string s) => s.Length > 40 ? s[..40] + "…" : s;

    private static ImportParent? ReadParent(ImportRow row, string rel, string? name, string? mobile, string? occupation)
    {
        // "98765 43210 / 91234 56780": the first one
        var (phone, error) = IndianMobile(mobile);
        if (error != null && mobile!.Split('/', ',', ';', '&') is { Length: > 1 } several) (phone, error) = IndianMobile(several[0]);
        if (name == null)
        {
            if (mobile != null)
            {
                row.Warnings.Add($"{rel}'s Mobile is given without the {rel.ToLower()}'s name: kept in the child's notes.");
                row.StudentNotes = $"{rel}'s mobile in the imported list: {Short(mobile)}";
            }
            return null;
        }
        if (error != null) row.Warnings.Add($"{rel}'s Mobile \"{Short(mobile!)}\" isn't a 10-digit mobile: left empty.");
        return new ImportParent
        {
            FullName = name.Length > 150 ? name[..150] : name, Phone = phone,
            Occupation = occupation is { Length: > 100 } ? occupation[..100] : occupation
        };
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

    private static DateTime? ReadDate(IXLCell cell, string text, bool monthFirst)
    {
        if (cell.Value.IsDateTime) return cell.Value.GetDateTime().Date;
        if (cell.Value.IsNumber)
        {
            var n = cell.Value.GetNumber();
            return n is > 1 and < 80000 ? DateTime.FromOADate(n).Date : null;   // a date typed as an Excel serial number
        }
        return ImportColumns.ParseDate(text, monthFirst);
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
        // Mothers without a mobile are the same person when the father and the name are the same
        var mothersOf = new Dictionary<Parent, List<Parent>>();
        foreach (var link in await db.StudentParents.Where(f => parentIds.Contains(f.ParentId))
                     .SelectMany(f => db.StudentParents.Where(m => m.StudentId == f.StudentId && m.Parent.Relationship == "Mother"),
                         (f, m) => new { f.ParentId, Mother = m.Parent }).ToListAsync())
        {
            if (!mothersOf.TryGetValue(existingParents[link.ParentId], out var known)) mothersOf[existingParents[link.ParentId]] = known = new();
            if (!known.Contains(link.Mother)) known.Add(link.Mother);
        }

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
                ClassId = r.ClassId, JoinedOn = r.JoinedOn, SessionType = Student.FullDay, Notes = r.StudentNotes
            };
            db.Students.Add(s);
            var a = new StudentAdmission { Student = s };
            AdmissionForm.Apply(a, r.Admission, serverSecret);
            db.StudentAdmissions.Add(a);

            Parent? father = null;
            foreach (var (p, rel) in new[] { (r.Father, "Father"), (r.Mother, "Mother") })
            {
                if (p == null) continue;
                Parent parent;
                if (p.ExistingId != null) parent = existingParents[p.ExistingId.Value];
                else if (p.Phone != null && newParents.TryGetValue($"{rel}|{p.Phone}", out var again)) parent = again;
                else if (rel == "Mother" && p.Phone == null && father != null && mothersOf.TryGetValue(father, out var mothers)
                         && mothers.FirstOrDefault(m => ImportColumns.SamePerson(m.FullName, p.FullName)) is { } mother) parent = mother;
                else
                {
                    parent = new Parent { FullName = p.FullName, Phone = p.Phone, Relationship = rel, Occupation = p.Occupation, Email = p.Email };
                    db.Parents.Add(parent);
                    if (p.Phone != null) newParents[$"{rel}|{p.Phone}"] = parent;
                }
                if (parent.Occupation == null && p.Occupation != null) parent.Occupation = p.Occupation;
                db.StudentParents.Add(new StudentParent { Student = s, Parent = parent });
                if (rel == "Father") father = parent;
                else if (father != null)
                {
                    if (!mothersOf.TryGetValue(father, out var list)) mothersOf[father] = list = new();
                    if (!list.Contains(parent)) list.Add(parent);
                }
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
