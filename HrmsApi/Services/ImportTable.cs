using ClosedXML.Excel;

namespace HrmsApi.Services;

/// <summary>
/// Reads a list out of any school's sheet (.xlsx, .xls, .csv): finds the heading row, matches the columns by their names (the office can
/// correct them) and gives each line as field → text. Used by the library's and the store's imports.
/// </summary>
/// <param name="Headings">Field → names it may have (letters and digits only, lower case); the first match wins.</param>
/// <param name="Required">The field a sheet can't do without.</param>
public sealed record ImportTable((string Field, string[] Names)[] Headings, string Required, string NoHeading, int MaxRows)
{
    public sealed record Column(int Col, string Heading, List<string> Samples, string? Field);
    public sealed record Line(int Row, Dictionary<string, string> Values)
    {
        public string? Get(string field, int max) => Values.TryGetValue(field, out var t) ? t.Length <= max ? t : t[..max] : null;
    }

    /// <param name="chosen">The office's own choice per column (null = leave out); columns not in it are matched by heading.</param>
    public (List<Column> columns, List<Line> lines, string? problem) Read(Stream file, Dictionary<int, string?>? chosen)
    {
        using var wb = ImportWorkbook.Open(file);
        if (wb == null) return (new(), new(), "This file can't be read. Save it as an Excel or CSV file without a password.");
        var best = wb.Worksheets.Where(w => w.Visibility == XLWorksheetVisibility.Visible).Select(w => (sheet: w, found: FindHeadings(w))).OrderByDescending(x => x.found.score).FirstOrDefault();
        if (best.sheet == null || best.found.score == 0) return (new(), new(), NoHeading);
        var (ws, headingRow) = (best.sheet, best.found.row);
        var lastRow = ws.LastRowUsed()!.RowNumber();
        var lastCol = Math.Min(ws.LastColumnUsed()!.ColumnNumber(), 60);
        if (lastRow - headingRow > MaxRows) return (new(), new(), $"The file has more than {MaxRows} rows. Split it into smaller files.");

        var fields = Headings.Select(h => h.Field).ToList();
        var columns = new List<Column>();
        var used = new HashSet<string>();
        for (var c = 1; c <= lastCol; c++)
        {
            var samples = new List<string>();
            for (var r = headingRow + 1; r <= lastRow && r <= headingRow + 200 && samples.Count < 3; r++)
                if (ImportColumns.Text(ws.Cell(r, c)) is { } t && !samples.Contains(t)) samples.Add(t);
            var heading = ImportColumns.Text(ws.Cell(headingRow, c)) ?? "";
            if (heading.Length == 0 && samples.Count == 0) continue;
            var field = chosen != null && chosen.TryGetValue(c, out var own) ? (own != null && fields.Contains(own) ? own : null) : FieldOf(heading);
            if (field != null && !used.Add(field)) field = null;   // two columns can't both be the title
            columns.Add(new(c, heading, samples, field));
        }

        var lines = new List<Line>();
        var taken = columns.Where(c => c.Field != null).ToList();
        for (var r = headingRow + 1; r <= lastRow; r++)
        {
            var values = new Dictionary<string, string>();
            foreach (var c in taken) if (ImportColumns.Text(ws.Cell(r, c.Col)) is { } t) values[c.Field!] = t;
            if (values.Count > 0) lines.Add(new(r, values));
        }
        return (columns, lines, null);
    }

    /// <summary>An empty file to fill in, with a page of instructions.</summary>
    public static byte[] Template(string sheet, string[] fields, string required, string[] wide, string[] numbers, string[] help)
    {
        using var wb = new XLWorkbook();
        var ws = wb.AddWorksheet(sheet);
        for (var c = 0; c < fields.Length; c++)
        {
            ws.Cell(1, c + 1).Value = fields[c];
            ws.Cell(1, c + 1).Style.Font.Bold = true;
            ws.Cell(1, c + 1).Style.Fill.BackgroundColor = XLColor.FromHtml(fields[c] == required ? "#FDE7C8" : "#E8EEF7");
            ws.Column(c + 1).Width = wide.Contains(fields[c]) ? 28 : 16;
            if (!numbers.Contains(fields[c])) ws.Column(c + 1).Style.NumberFormat.Format = "@";   // typed numbers keep their digits
        }
        ws.SheetView.FreezeRows(1);
        var page = wb.AddWorksheet("Instructions");
        for (var i = 0; i < help.Length; i++) page.Cell(i + 1, 1).Value = help[i];
        page.Column(1).Width = 100;
        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }

    /// <summary>"Rs. 1,250/-" → 1250; null when it isn't an amount.</summary>
    public static decimal? Money(string? s) =>
        s != null && System.Text.RegularExpressions.Regex.Match(s.Replace(",", ""), @"\d+(\.\d+)?") is { Success: true } m
        && decimal.TryParse(m.Value, System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var v) && v is > 0 and <= 1_000_000 ? Math.Round(v, 2) : null;

    private string? FieldOf(string heading)
    {
        var key = ImportColumns.Key(heading);
        return key.Length == 0 ? null : Headings.FirstOrDefault(h => h.Names.Contains(key)).Field;
    }

    /// <summary>The row (of the first 20) where most headings are known; it must have the required one.</summary>
    private (int row, int score) FindHeadings(IXLWorksheet ws)
    {
        var best = (row: 0, score: 0);
        var lastCol = Math.Min(ws.LastColumnUsed()?.ColumnNumber() ?? 0, 60);
        for (var r = 1; r <= Math.Min(ws.LastRowUsed()?.RowNumber() ?? 0, 20); r++)
        {
            var fields = Enumerable.Range(1, lastCol).Select(c => FieldOf(ImportColumns.Text(ws.Cell(r, c)) ?? "")).OfType<string>().Distinct().ToList();
            if (fields.Contains(Required) && fields.Count > best.score) best = (r, fields.Count);
        }
        return best;
    }
}
