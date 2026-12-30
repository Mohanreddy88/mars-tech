using ClosedXML.Excel;
using HrmsApi.Data;
using HrmsApi.Models;
using Microsoft.EntityFrameworkCore;

namespace HrmsApi.Services;

/// <summary>One student on the fee call list: what is still due (per fee chosen) and whom to call.</summary>
public sealed record FeeCallRow(
    int StudentId, string StudentName, string? AdmissionNo, string? ClassName, int ClassOrder,
    string? FatherName, string? FatherPhone, string? MotherName, string? MotherPhone,
    /// <summary>Still due per fee chosen (key → amount), e.g. "Tuition" → 21,000; "item:Caution deposit" → 15,000.</summary>
    IReadOnlyDictionary<string, decimal> Due,
    /// <summary>The fees chosen, added up.</summary>
    decimal Total,
    /// <summary>Everything the child still owes this year (any fee, any due date).</summary>
    decimal YearBalance,
    DateTime? OldestDueDate, DateTime? LastPaidOn,
    /// <summary>Brothers and sisters share it (their parents), so one caller rings the family once.</summary>
    string FamilyKey);

/// <summary>A kind of fee the call list can include, with its terms (tuition / transport).</summary>
public sealed record FeeCallKind(string Key, string Label, IReadOnlyList<FeeCallTerm> Terms);
public sealed record FeeCallTerm(int No, string Name);

/// <summary>
/// Which fees and up to when: <paramref name="Keys"/> are kinds ("Tuition", "Transport", "item:Annual Fee",
/// "Other") or single terms ("Tuition:2", "Transport:1"); empty = every fee. <paramref name="DueBy"/>: fees due
/// on or before that day; null = the whole year (any balance).
/// </summary>
public sealed record FeeCallFilter(IReadOnlyCollection<string> Keys, DateTime? DueBy);

/// <summary>
/// Fee Collection → Students → "Call list": the students with fees pending — the fees chosen (tuition,
/// a term of it, transport, annual fee, caution deposit…), due by today / a date / the whole year — with
/// both parents' names and phone numbers, as an Excel file the office uses to ring the parents
/// (brothers and sisters next to each other, so each family gets one call).
/// </summary>
public static class FeeCallList
{
    /// <summary>Students list filter: "due" = something due by today; "balance" = any balance left this year.</summary>
    public const string DueNow = "due", AnyBalance = "balance";

    /// <summary>"Tuition", "Transport", "item:Registration fee", "Other" (monthly fees).</summary>
    public static string KeyOf(string? category, string? title) => category switch
    {
        FeeCategory.Tuition or FeeCategory.Transport => category,
        FeeCategory.Admission or FeeCategory.Deposit or FeeCategory.Library or FeeCategory.Store => "item:" + FeeCategory.Label(new FeeInvoice { Category = category, Title = title }),
        _ => "Other"
    };

    public static string LabelOf(string key) => key switch
    {
        FeeCategory.Tuition => "Tuition fee",
        FeeCategory.Transport => "Transport fee",
        "Other" => "Other (monthly) fees",
        _ => key.StartsWith("item:") ? key[5..] : key
    };

    /// <summary>"Tuition fee — Term 2 (2026-27)" → "Term 2".</summary>
    public static string TermName(string? title, int termNo)
    {
        if (title == null) return $"Term {termNo}";
        var a = title.IndexOf(" — ", StringComparison.Ordinal);
        var b = title.LastIndexOf(" (", StringComparison.Ordinal);
        return a >= 0 && b > a ? title[(a + 3)..b] : $"Term {termNo}";
    }

    /// <summary>The fees billed to active children (that the list can be limited to), with their terms.</summary>
    public static async Task<List<FeeCallKind>> KindsAsync(HrmsDbContext db)
    {
        var invoices = await db.FeeInvoices.AsNoTracking().Where(i => i.Status != FeeInvoice.Void && i.Student.IsActive)
            .Select(i => new { i.Category, i.Title, i.TermNo }).Distinct().ToListAsync();
        return invoices.GroupBy(i => KeyOf(i.Category, i.Title))
            .OrderBy(g => g.Key == FeeCategory.Tuition ? 0 : g.Key == FeeCategory.Transport ? 1 : g.Key.StartsWith("item:") ? 2 : 3).ThenBy(g => g.Key)
            .Select(g => new FeeCallKind(g.Key, LabelOf(g.Key),
                g.Where(i => i.TermNo != null).GroupBy(i => i.TermNo!.Value).OrderBy(t => t.Key)
                    .Select(t => new FeeCallTerm(t.Key, TermName(t.First().Title, t.Key))).ToList()))
            .ToList();
    }

    public static async Task<List<FeeCallRow>> RowsAsync(HrmsDbContext db, DateTime today, int? classId, FeeCallFilter filter)
    {
        var students = db.Students.AsNoTracking().Where(s => s.IsActive);
        if (classId != null) students = students.Where(s => s.ClassId == classId);
        var list = await students.Select(s => new
        {
            s.Id, s.FullName, s.AdmissionNo,
            className = s.Class != null ? s.Class.Name : null,
            classOrder = s.Class != null ? s.Class.SortOrder : int.MaxValue,
            parents = s.Parents.Select(p => new { p.ParentId, p.Parent.FullName, p.Parent.Phone, p.Parent.Relationship }).ToList()
        }).ToListAsync();
        var ids = list.Select(s => s.Id).ToList();

        var open = (await db.FeeInvoices.AsNoTracking()
                .Where(i => ids.Contains(i.StudentId) && i.Status != FeeInvoice.Void && i.Total > i.AmountPaid)
                .Select(i => new { i.StudentId, i.Category, i.Title, i.TermNo, i.DueDate, left = i.Total - i.AmountPaid }).ToListAsync())
            .Select(i => new { i.StudentId, key = KeyOf(i.Category, i.Title), i.TermNo, i.DueDate, i.left }).ToList();
        var lastPaid = await db.FeeReceipts.AsNoTracking()
            .Where(r => ids.Contains(r.StudentId) && r.Status == FeeReceipt.Active)
            .GroupBy(r => r.StudentId).Select(g => new { g.Key, last = g.Max(r => r.PaidOn) }).ToListAsync();

        bool Chosen(string key, int? term) =>
            filter.Keys.Count == 0 || filter.Keys.Contains(key) || (term != null && filter.Keys.Contains($"{key}:{term}"));

        var rows = new List<FeeCallRow>();
        foreach (var s in list)
        {
            var all = open.Where(i => i.StudentId == s.Id).ToList();
            var mine = all.Where(i => Chosen(i.key, i.TermNo) && (filter.DueBy == null || i.DueDate <= filter.DueBy)).ToList();
            var total = mine.Sum(i => i.left);
            if (total <= 0) continue;
            var father = s.parents.FirstOrDefault(p => p.Relationship == "Father");
            var mother = s.parents.FirstOrDefault(p => p.Relationship == "Mother");
            father ??= s.parents.FirstOrDefault(p => p != mother);   // a guardian when there is no father on record
            rows.Add(new FeeCallRow(s.Id, s.FullName, s.AdmissionNo, s.className, s.classOrder,
                father?.FullName, father?.Phone, mother?.FullName, mother?.Phone,
                mine.GroupBy(i => i.key).ToDictionary(g => g.Key, g => g.Sum(i => i.left)),
                total, all.Sum(i => i.left),
                mine.Select(i => (DateTime?)i.DueDate).Min(),
                lastPaid.FirstOrDefault(l => l.Key == s.Id)?.last,
                s.parents.Count == 0 ? $"s{s.Id}" : string.Join("-", s.parents.Select(p => p.ParentId).OrderBy(x => x))));
        }
        return rows.OrderByDescending(r => r.Total).ThenBy(r => r.ClassOrder).ThenBy(r => r.StudentName).ToList();
    }

    /// <summary>The call list in calling order: by class, brothers and sisters (same parents) next to each other.</summary>
    public static List<FeeCallRow> InCallingOrder(IEnumerable<FeeCallRow> rows) =>
        rows.GroupBy(r => r.FamilyKey)
            .OrderBy(g => g.Min(r => r.ClassOrder)).ThenBy(g => g.Min(r => r.StudentName))
            .SelectMany(g => g.OrderBy(r => r.ClassOrder).ThenBy(r => r.StudentName)).ToList();

    /// <summary>What the file covers, in words: "Tuition fee (Term 2), Caution deposit — due by 30 Aug 2026".</summary>
    public static string Describe(FeeCallFilter filter, IReadOnlyList<FeeCallKind> kinds)
    {
        string What()
        {
            if (filter.Keys.Count == 0) return "All fees";
            var parts = new List<string>();
            foreach (var k in kinds)
            {
                if (filter.Keys.Contains(k.Key)) { parts.Add(k.Label); continue; }
                var terms = k.Terms.Where(t => filter.Keys.Contains($"{k.Key}:{t.No}")).Select(t => t.Name).ToList();
                if (terms.Count > 0) parts.Add($"{k.Label} ({string.Join(", ", terms)})");
            }
            return parts.Count > 0 ? string.Join(", ", parts) : "All fees";
        }
        return What() + (filter.DueBy is { } d ? $" — due by {d:d MMM yyyy}" : " — whole year");
    }

    public static byte[] Excel(CompanySettings company, IReadOnlyList<FeeCallRow> rows, string description)
    {
        var country = Countries.For(company.Country);
        var list = InCallingOrder(rows);
        // One amount column per fee that appears, in the usual order
        var keys = rows.SelectMany(r => r.Due.Keys).Distinct()
            .OrderBy(k => k == FeeCategory.Tuition ? 0 : k == FeeCategory.Transport ? 1 : k.StartsWith("item:") ? 2 : 3).ThenBy(k => k).ToList();
        using var wb = new XLWorkbook();
        var ws = wb.AddWorksheet("Fees due list");
        ws.Cell(1, 1).Value = $"{company.NameForDocuments} — fees pending: {description}";
        ws.Cell(1, 1).Style.Font.Bold = true;
        ws.Cell(2, 1).Value = $"Amounts in {country.CurrencySymbol}. Brothers and sisters are next to each other — one call per family. " +
                              "Fill in the last columns while calling.";
        ws.Cell(2, 1).Style.Font.FontColor = XLColor.Gray;
        var headers = new List<string> { "S.No", "Student", "Admission no.", "Class", "Father / guardian", "Father's phone", "Mother", "Mother's phone" };
        headers.AddRange(keys.Select(LabelOf));
        headers.AddRange(new[] { "Pending (chosen fees)", "All fees left this year", "Oldest due date", "Last paid on",
                                 "Called on", "Spoke to", "Promised date", "Notes" });
        for (var c = 0; c < headers.Count; c++) Head(ws.Cell(4, c + 1), headers[c]);
        var firstMoney = 9;
        var lastMoney = 8 + keys.Count + 2;

        var row = 5;
        foreach (var (r, n) in list.Select((r, n) => (r, n)))
        {
            var v = new List<object?> { n + 1, r.StudentName, r.AdmissionNo, r.ClassName, r.FatherName, r.FatherPhone, r.MotherName, r.MotherPhone };
            v.AddRange(keys.Select(k => r.Due.TryGetValue(k, out var a) ? (object)a : null));
            v.AddRange(new object?[] { r.Total, r.YearBalance, r.OldestDueDate, r.LastPaidOn });
            for (var c = 0; c < v.Count; c++)
            {
                var cell = ws.Cell(row, c + 1);
                switch (v[c])
                {
                    case null: break;
                    case decimal d: cell.Value = d; cell.Style.NumberFormat.Format = "#,##0.00"; break;
                    case DateTime t: cell.Value = t; cell.Style.DateFormat.Format = "dd/MM/yyyy"; break;
                    case int k: cell.Value = k; break;
                    default: cell.SetValue(v[c]!.ToString()); break;   // phone numbers stay text (+91…)
                }
            }
            row++;
        }
        if (list.Count > 0)
        {
            ws.Cell(row, 2).Value = "Total";
            ws.Cell(row, 2).Style.Font.Bold = true;
            for (var c = firstMoney; c <= lastMoney; c++)
            {
                ws.Cell(row, c).FormulaA1 = $"SUM({ws.Cell(5, c).Address}:{ws.Cell(row - 1, c).Address})";
                ws.Cell(row, c).Style.NumberFormat.Format = "#,##0.00";
                ws.Cell(row, c).Style.Font.Bold = true;
            }
        }
        ws.SheetView.FreezeRows(4);
        ws.Columns().AdjustToContents(4, Math.Max(4, row));
        for (var c = lastMoney + 3; c <= headers.Count; c++) ws.Column(c).Width = c == headers.Count ? 40 : 16;
        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }

    private static void Head(IXLCell cell, string text)
    {
        cell.Value = text;
        cell.Style.Font.Bold = true;
        cell.Style.Fill.BackgroundColor = XLColor.FromHtml("#E8EEF7");
    }
}
