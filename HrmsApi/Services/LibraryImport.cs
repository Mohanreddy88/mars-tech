using System.Globalization;
using System.Text.RegularExpressions;
using ClosedXML.Excel;
using HrmsApi.Data;
using HrmsApi.Models;
using Microsoft.EntityFrameworkCore;

namespace HrmsApi.Services;

/// <summary>
/// Reads the school's book register (.xlsx, .xls, .csv): finds the heading row, matches the columns by their names (the librarian can correct
/// them), and says which rows can't be added. Only a missing title or a number used twice stops a row; other unusable values are left empty.
/// </summary>
public static class LibraryImport
{
    public const string Title = "Title", Author = "Author", Publisher = "Publisher", Subject = "Subject", Category = "Category", Language = "Language", ClassLevel = "Class level",
        Isbn = "ISBN", Price = "Price", Shelf = "Shelf", Number = "Accession number", Copies = "Copies";
    public static readonly string[] Fields = { Number, Title, Author, Publisher, Subject, Category, Language, ClassLevel, Isbn, Price, Shelf, Copies };
    private const int MaxRows = 5000, MaxCopies = 200;

    // Letters and digits only, lower case; the first match wins
    private static readonly (string Field, string[] Names)[] Headings =
    {
        (Number, new[] { "accessionnumber", "accessionno", "accno", "accnumber", "accession", "acno", "bookno", "booknumber", "registerno", "bookid" }),
        (Title, new[] { "title", "booktitle", "bookname", "nameofthebook", "nameofbook", "titleofthebook", "titleofbook", "name", "book" }),
        (Author, new[] { "author", "authorname", "nameoftheauthor", "nameofauthor", "authors", "writer", "writtenby" }),
        (Publisher, new[] { "publisher", "publishername", "publishers", "publication", "publications", "publishedby" }),
        (Subject, new[] { "subject", "subjectname" }), (Category, new[] { "category", "type", "booktype", "kind", "genre" }),
        (Language, new[] { "language", "medium", "lang" }), (ClassLevel, new[] { "classlevel", "class", "level", "standard", "grade", "forclass" }),
        (Isbn, new[] { "isbn", "isbnno", "isbnnumber" }), (Price, new[] { "price", "cost", "rate", "amount", "mrp", "bookprice", "priceinrs", "pricers" }),
        (Shelf, new[] { "shelf", "rack", "location", "shelfno", "rackno", "almirah", "almirahno", "cupboard", "cupboardno" }),
        (Copies, new[] { "copies", "noofcopies", "numberofcopies", "qty", "quantity", "nos" })
    };

    public sealed record Column(int Col, string Heading, List<string> Samples, string? Field);
    public sealed class Book
    {
        public int Row { get; init; }
        public string? Title { get; set; }
        public string? Author { get; set; }
        public string? Publisher { get; set; }
        public string? Subject { get; set; }
        public string? Category { get; set; }
        public string? Language { get; set; }
        public string? ClassLevel { get; set; }
        public string? Isbn { get; set; }
        public string? Shelf { get; set; }
        public decimal? Price { get; set; }
        public string? AccessionNo { get; set; }
        public int Copies { get; set; } = 1;
        public string? Problem { get; set; }
    }
    public sealed record Sheet(List<Column> Columns, List<Book> Rows);

    public static byte[] Template()
    {
        using var wb = new XLWorkbook();
        var ws = wb.AddWorksheet("Books");
        for (var c = 0; c < Fields.Length; c++)
        {
            ws.Cell(1, c + 1).Value = Fields[c];
            ws.Cell(1, c + 1).Style.Font.Bold = true;
            ws.Cell(1, c + 1).Style.Fill.BackgroundColor = XLColor.FromHtml(Fields[c] == Title ? "#FDE7C8" : "#E8EEF7");
            ws.Column(c + 1).Width = Fields[c] is Title or Author or Publisher ? 28 : 16;
            if (Fields[c] is not (Price or Copies)) ws.Column(c + 1).Style.NumberFormat.Format = "@";   // numbers keep their digits
        }
        ws.SheetView.FreezeRows(1);
        var help = wb.AddWorksheet("Instructions");
        var lines = new[]
        {
            "One book on each row. Only Title is needed.",
            "Accession number: the number written in the book. Leave it empty and the app gives the next one.",
            "Copies: for several copies without numbers. A row with an accession number is always one book.",
            "Rows with the same title, author and ISBN become copies of one book."
        };
        for (var i = 0; i < lines.Length; i++) help.Cell(i + 1, 1).Value = lines[i];
        help.Column(1).Width = 100;
        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }

    /// <param name="chosen">The librarian's own choice per column (null = leave out); columns not in it are matched by heading.</param>
    public static async Task<(Sheet? sheet, string? problem)> ReadAsync(HrmsDbContext db, Stream file, Dictionary<int, string?>? chosen, int? branchId)
    {
        using var wb = ImportWorkbook.Open(file);
        if (wb == null) return (null, "This file can't be read. Save it as an Excel or CSV file without a password.");
        var best = wb.Worksheets.Where(w => w.Visibility == XLWorksheetVisibility.Visible).Select(w => (sheet: w, found: FindHeadings(w))).OrderByDescending(x => x.found.score).FirstOrDefault();
        if (best.sheet == null || best.found.score == 0) return (null, "No heading for the book's title was found. The first row needs headings such as Title and Author.");
        var (ws, headingRow) = (best.sheet, best.found.row);
        var lastRow = ws.LastRowUsed()!.RowNumber();
        var lastCol = Math.Min(ws.LastColumnUsed()!.ColumnNumber(), 60);
        if (lastRow - headingRow > MaxRows) return (null, $"The file has more than {MaxRows} rows. Split it into smaller files.");

        var columns = new List<Column>();
        var used = new HashSet<string>();
        for (var c = 1; c <= lastCol; c++)
        {
            var samples = new List<string>();
            for (var r = headingRow + 1; r <= lastRow && r <= headingRow + 200 && samples.Count < 3; r++)
                if (ImportColumns.Text(ws.Cell(r, c)) is { } t && !samples.Contains(t)) samples.Add(t);
            var heading = ImportColumns.Text(ws.Cell(headingRow, c)) ?? "";
            if (heading.Length == 0 && samples.Count == 0) continue;
            var field = chosen != null && chosen.TryGetValue(c, out var own) ? (Fields.Contains(own) ? own : null) : FieldOf(heading);
            if (field != null && !used.Add(field)) field = null;   // two columns can't both be the title
            columns.Add(new(c, heading, samples, field));
        }

        var rows = new List<Book>();
        var at = columns.Where(c => c.Field != null).ToDictionary(c => c.Field!, c => c.Col);
        var numbers = (await db.LibraryCopies.IgnoreQueryFilters().Where(c => c.BranchId == branchId).Select(c => c.AccessionNo).ToListAsync()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var inFile = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var r = headingRow + 1; r <= lastRow; r++)
        {
            string? Get(string field, int max) => at.TryGetValue(field, out var c) && ImportColumns.Text(ws.Cell(r, c)) is { } t ? t.Length <= max ? t : t[..max] : null;
            var b = new Book
            {
                Row = r, Title = Get(Title, 200), Author = Get(Author, 150), Publisher = Get(Publisher, 150), Subject = Get(Subject, 60), Category = Get(Category, 60), Language = Get(Language, 30),
                ClassLevel = Get(ClassLevel, 40), Isbn = Get(Isbn, 20), Shelf = Get(Shelf, 40), Price = Money(Get(Price, 30)), AccessionNo = Get(Number, 60)
            };
            if (b.Title == null && b.Author == null && b.AccessionNo == null) continue;   // empty line, or a total at the end
            if (b.AccessionNo == null && int.TryParse(Get(Copies, 10), out var n)) b.Copies = n;
            if (b.Title == null) b.Problem = "No title";
            else if (b.AccessionNo?.Length > 30) b.Problem = "The accession number is too long";
            else if (b.AccessionNo != null && numbers.Contains(b.AccessionNo)) b.Problem = $"Number {b.AccessionNo} is in the library already";
            else if (b.AccessionNo != null && !inFile.Add(b.AccessionNo)) b.Problem = $"Number {b.AccessionNo} is in this file twice";
            else if (b.Copies is < 1 or > MaxCopies) b.Problem = $"Copies must be 1 to {MaxCopies}";
            rows.Add(b);
        }
        return rows.Count == 0 ? (null, "There are no books under the headings.") : (new(columns, rows), null);
    }

    /// <summary>Adds the rows (not saved yet): the same title, author and ISBN is one book with several copies, also with books already there.</summary>
    public static async Task<(int titles, int copies)> AddAsync(HrmsDbContext db, List<Book> rows, int? branchId)
    {
        static string Key(string title, string? author, string? isbn) => $"{ImportColumns.Key(title)}|{title.Trim().ToLowerInvariant()}|{ImportColumns.Key(author)}|{ImportColumns.Key(isbn)}";
        var books = (await db.LibraryBooks.IgnoreQueryFilters().Where(b => b.BranchId == branchId).ToListAsync()).GroupBy(b => Key(b.Title, b.Author, b.Isbn)).ToDictionary(g => g.Key, g => g.First());
        await Library.CategoriesAsync(db);
        var categories = (await db.LibraryCategories.ToListAsync()).ToDictionary(c => c.Name, StringComparer.OrdinalIgnoreCase);
        // Automatic numbers start after the highest one of the library and of this file
        var next = Math.Max(await Library.NextNumberAsync(db, branchId), rows.Select(r => r.AccessionNo is { Length: <= 9 } a && long.TryParse(a, NumberStyles.None, CultureInfo.InvariantCulture, out var x) ? x + 1 : 0).DefaultIfEmpty(0).Max());
        var (titles, copies) = (0, 0);
        foreach (var r in rows)
        {
            var key = Key(r.Title!, r.Author, r.Isbn);
            if (!books.TryGetValue(key, out var b))
            {
                LibraryCategory? category = null;
                if (r.Category != null && !categories.TryGetValue(r.Category, out category))
                    db.LibraryCategories.Add(categories[r.Category] = category = new() { Name = r.Category, SortOrder = categories.Values.Select(c => c.SortOrder).DefaultIfEmpty(0).Max() + 1 });
                books[key] = b = new LibraryBook
                {
                    BranchId = branchId, Title = r.Title!, Author = r.Author, Publisher = r.Publisher, Subject = r.Subject, Language = r.Language, ClassLevel = r.ClassLevel, Isbn = r.Isbn,
                    Price = r.Price, Shelf = r.Shelf, Category = category
                };
                db.LibraryBooks.Add(b);
                titles++;
            }
            for (var i = 0; i < r.Copies; i++)
                b.Copies.Add(new LibraryCopy { BranchId = branchId, AccessionNo = r.AccessionNo ?? $"{next++}", AddedOn = SchoolClock.Today });
            copies += r.Copies;
        }
        return (titles, copies);
    }

    private static string? FieldOf(string heading)
    {
        var key = ImportColumns.Key(heading);
        return key.Length == 0 ? null : Headings.FirstOrDefault(h => h.Names.Contains(key)).Field;
    }

    /// <summary>The row (of the first 20) where most headings are known; it must have a title.</summary>
    private static (int row, int score) FindHeadings(IXLWorksheet ws)
    {
        var best = (row: 0, score: 0);
        var lastCol = Math.Min(ws.LastColumnUsed()?.ColumnNumber() ?? 0, 60);
        for (var r = 1; r <= Math.Min(ws.LastRowUsed()?.RowNumber() ?? 0, 20); r++)
        {
            var fields = Enumerable.Range(1, lastCol).Select(c => FieldOf(ImportColumns.Text(ws.Cell(r, c)) ?? "")).OfType<string>().Distinct().ToList();
            if (fields.Contains(Title) && fields.Count > best.score) best = (r, fields.Count);
        }
        return best;
    }

    /// <summary>"Rs. 1,250/-" → 1250; null when it isn't an amount.</summary>
    private static decimal? Money(string? s) =>
        s != null && Regex.Match(s.Replace(",", ""), @"\d+(\.\d+)?") is { Success: true } m && decimal.TryParse(m.Value, NumberStyles.Number, CultureInfo.InvariantCulture, out var v) && v is > 0 and <= 1_000_000 ? Math.Round(v, 2) : null;
}
