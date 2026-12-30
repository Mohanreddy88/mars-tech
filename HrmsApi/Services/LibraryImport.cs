using System.Globalization;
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

    private static readonly ImportTable Table = new(new[]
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
    }, Title, "No heading for the book's title was found. The first row needs headings such as Title and Author.", MaxRows);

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
    public sealed record Sheet(List<ImportTable.Column> Columns, List<Book> Rows);

    public static byte[] Template() => ImportTable.Template("Books", Fields, Title, new[] { Title, Author, Publisher }, new[] { Price, Copies }, new[]
    {
        "One book on each row. Only Title is needed.",
        "Accession number: the number written in the book. Leave it empty and the app gives the next one.",
        "Copies: for several copies without numbers. A row with an accession number is always one book.",
        "Rows with the same title, author and ISBN become copies of one book."
    });

    /// <param name="chosen">The librarian's own choice per column (null = leave out); columns not in it are matched by heading.</param>
    public static async Task<(Sheet? sheet, string? problem)> ReadAsync(HrmsDbContext db, Stream file, Dictionary<int, string?>? chosen, int? branchId)
    {
        var (columns, lines, problem) = Table.Read(file, chosen);
        if (problem != null) return (null, problem);
        var rows = new List<Book>();
        var numbers = (await db.LibraryCopies.IgnoreQueryFilters().Where(c => c.BranchId == branchId).Select(c => c.AccessionNo).ToListAsync()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var inFile = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in lines)
        {
            string? Get(string field, int max) => line.Get(field, max);
            var b = new Book
            {
                Row = line.Row, Title = Get(Title, 200), Author = Get(Author, 150), Publisher = Get(Publisher, 150), Subject = Get(Subject, 60), Category = Get(Category, 60), Language = Get(Language, 30),
                ClassLevel = Get(ClassLevel, 40), Isbn = Get(Isbn, 20), Shelf = Get(Shelf, 40), Price = ImportTable.Money(Get(Price, 30)), AccessionNo = Get(Number, 60)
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
}
