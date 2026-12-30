using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using HrmsApi.Models;
using HrmsApi.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace HrmsApi.Controllers;

/// <summary>The books and their copies: list, add, change, labels, and the import of the old register.</summary>
public partial class LibraryController
{
    private const int PageSize = 50, MaxCopies = 200, MaxLabels = 1000;

    /// <summary>GET books?q=&amp;categoryId=&amp;show=all|in|out&amp;page= — by title, author, subject, ISBN or accession number.</summary>
    [HttpGet("books")]
    public async Task<IActionResult> Books([FromQuery] string? q = null, [FromQuery] int? categoryId = null, [FromQuery] string show = "all", [FromQuery] int page = 1)
    {
        var (me, no) = await RunnerAsync();
        if (me == null) return no!;
        var books = _db.LibraryBooks.AsNoTracking();
        if (Clean(q)?.ToLower() is { } t)
            books = books.Where(b => b.Title.ToLower().Contains(t) || (b.Author != null && b.Author.ToLower().Contains(t)) || (b.Subject != null && b.Subject.ToLower().Contains(t))
                                     || (b.Isbn != null && b.Isbn.Contains(t)) || b.Copies.Any(c => c.AccessionNo.ToLower() == t));
        if (categoryId != null) books = books.Where(b => b.CategoryId == categoryId);
        if (show == "in") books = books.Where(b => b.Copies.Any(c => c.Status == LibraryCopy.In));
        if (show == "out") books = books.Where(b => b.Copies.Any(c => c.Status == LibraryCopy.Out));
        page = Math.Clamp(page, 1, 100_000);
        var total = await books.CountAsync();
        var rows = await books.OrderBy(b => b.Title).ThenBy(b => b.Id).Skip((page - 1) * PageSize).Take(PageSize).Select(b => new
        {
            b.Id, b.BranchId, b.Title, b.Author, b.Subject, b.Language, b.ClassLevel, b.Shelf, category = b.Category!.Name,
            copies = b.Copies.Count(c => c.Status == LibraryCopy.In || c.Status == LibraryCopy.Out), free = b.Copies.Count(c => c.Status == LibraryCopy.In)
        }).ToListAsync();
        return Ok(new { total, page, pageSize = PageSize, rows });
    }

    [HttpGet("books/{id:int}")]
    public async Task<IActionResult> Book(int id)
    {
        var (me, no) = await RunnerAsync();
        if (me == null) return no!;
        var b = await _db.LibraryBooks.AsNoTracking().Include(x => x.Category).Include(x => x.Copies).FirstOrDefaultAsync(x => x.Id == id) ?? throw new KeyNotFoundException("Book not found.");
        var loans = await Loans().AsNoTracking().Where(l => l.Copy.BookId == id).OrderBy(l => l.ClosedOn == null ? 0 : 1).ThenByDescending(l => l.Id).Take(100).ToListAsync();
        return Ok(new
        {
            b.Id, b.BranchId, b.Title, b.Author, b.Publisher, b.Subject, b.Language, b.ClassLevel, b.Isbn, b.Price, b.Shelf, b.CategoryId, category = b.Category?.Name,
            copies = b.Copies.OrderBy(c => c.Id).Select(c => new
            {
                c.Id, c.AccessionNo, c.Status, c.Note, addedOn = Ymd(c.AddedOn),
                loan = loans.FirstOrDefault(l => l.CopyId == c.Id && l.ClosedOn == null) is { } l ? LoanDto(l) : null
            }),
            history = loans.Where(l => l.ClosedOn != null).Take(30).Select(LoanDto),
            waiting = (await Library.WaitingAsync(_db, id)).Select(r => new { r.Id, person = r.PersonName })
        });
    }

    /// <summary>POST books — a title with its copies. Accession numbers: typed ones, or the next ones.</summary>
    [HttpPost("books")]
    public async Task<IActionResult> AddBook([FromBody] LibraryBookRequest req)
    {
        var (me, no) = await RunnerAsync();
        if (me == null) return no!;
        var b = new LibraryBook { BranchId = _db.BranchFilter ?? req.BranchId };
        var branches = await _db.Branches.Select(x => x.Id).ToListAsync();
        if (branches.Count == 0) b.BranchId = null;
        else if (b.BranchId == null || !branches.Contains(b.BranchId.Value)) return Bad("Choose the branch.");
        if (await FillAsync(b, req) is { } problem) return Bad(problem);
        if (await AddCopiesAsync(b, req) is { } wrong) return Bad(wrong);
        _db.LibraryBooks.Add(b);
        if (!await SaveCopiesAsync()) return Bad("Someone added books with the same numbers a moment ago. Save again.");
        await Audit("Created", b.Id, $"Added {b.Title}, {Many(b.Copies.Count)} ({b.Copies[0].AccessionNo}{(b.Copies.Count > 1 ? $" to {b.Copies[^1].AccessionNo}" : "")})");
        return Ok(new { b.Id, copyIds = b.Copies.Select(c => c.Id), accessionNos = b.Copies.Select(c => c.AccessionNo) });
    }

    [HttpPut("books/{id:int}")]
    public async Task<IActionResult> UpdateBook(int id, [FromBody] LibraryBookRequest req)
    {
        var (me, no) = await RunnerAsync();
        if (me == null) return no!;
        var b = await _db.LibraryBooks.FirstOrDefaultAsync(x => x.Id == id) ?? throw new KeyNotFoundException("Book not found.");
        if (await FillAsync(b, req) is { } problem) return Bad(problem);
        await _db.SaveChangesAsync();
        await Audit("Updated", b.Id, $"Changed {b.Title}");
        return Ok(new { b.Id });
    }

    [HttpPost("books/{id:int}/copies")]
    public async Task<IActionResult> AddCopies(int id, [FromBody] LibraryCopiesRequest req)
    {
        var (me, no) = await RunnerAsync();
        if (me == null) return no!;
        var b = await _db.LibraryBooks.FirstOrDefaultAsync(x => x.Id == id) ?? throw new KeyNotFoundException("Book not found.");
        if (await AddCopiesAsync(b, req) is { } wrong) return Bad(wrong);
        var added = b.Copies.Where(c => c.Id == 0).ToList();
        if (!await SaveCopiesAsync()) return Bad("Someone added books with the same numbers a moment ago. Save again.");
        await Audit("Updated", b.Id, $"Added {Many(added.Count)} of {b.Title}");
        return Ok(new { b.Id, copyIds = added.Select(c => c.Id), accessionNos = added.Select(c => c.AccessionNo) });
    }

    /// <summary>PUT copies/{id} — its number, note and state (found again, withdrawn…). A book that is given out keeps its state.</summary>
    [HttpPut("copies/{id:int}")]
    public async Task<IActionResult> UpdateCopy(int id, [FromBody] LibraryCopyRequest req)
    {
        var (me, no) = await RunnerAsync();
        if (me == null) return no!;
        var c = await _db.LibraryCopies.Include(x => x.Book).FirstOrDefaultAsync(x => x.Id == id) ?? throw new KeyNotFoundException("Book not found.");
        var number = Clean(req.AccessionNo);
        if (number == null) return Bad("Enter the accession number.");
        if (number != c.AccessionNo && await _db.LibraryCopies.IgnoreQueryFilters().AnyAsync(x => x.Id != id && x.BranchId == c.BranchId && x.AccessionNo.ToLower() == number.ToLower()))
            return Bad($"Number {number} is used by another book.");
        if (req.Status != c.Status)
        {
            if (c.Status == LibraryCopy.Out) return Bad("This book is given out. Take it back first, or mark it lost there.");
            if (!LibraryCopy.Settable.Contains(req.Status)) return Bad("Choose the state.");
        }
        var old = c.Status;
        (c.AccessionNo, c.Status, c.Note) = (number, req.Status, Clean(req.Note));
        if (!await SaveAsync()) return Bad(TooLate);
        await Audit("Updated", c.Id, $"{c.Book.Title} ({c.AccessionNo}){(old != c.Status ? $": {old} → {c.Status}" : " changed")}");
        return Ok(new { c.Id });
    }

    /// <summary>POST labels — sticker sheet (24 on A4) with the QR code and number. skip: stickers already used on the first sheet.</summary>
    [HttpPost("labels")]
    public async Task<IActionResult> Labels([FromBody] LibraryLabelsRequest req)
    {
        var (me, no) = await RunnerAsync();
        if (me == null) return no!;
        var copies = _db.LibraryCopies.AsNoTracking().Include(c => c.Book).Where(c => c.Status == LibraryCopy.In || c.Status == LibraryCopy.Out);
        if (req.CopyIds is { Count: > 0 }) copies = copies.Where(c => req.CopyIds.Contains(c.Id));
        else if (req.AddedFrom != null) copies = copies.Where(c => c.AddedOn >= req.AddedFrom.Value.Date);
        else return Bad("Choose the books.");
        var list = await copies.OrderBy(c => c.Id).Take(MaxLabels + 1).ToListAsync();
        if (list.Count == 0) return Bad("No books to print labels for.");
        if (list.Count > MaxLabels) return Bad($"That is more than {MaxLabels} labels. Choose fewer books.");
        return File(LibraryPdf.Labels((await _settings.GetAsync()).NameForDisplay, list, Math.Clamp(req.Skip, 0, 23)), "application/pdf", "Library-labels.pdf");
    }

    // ── Import ──

    [HttpGet("import/template")]
    public async Task<IActionResult> ImportTemplate()
    {
        var (me, no) = await RunnerAsync();
        return me == null ? no! : File(LibraryImport.Template(), ExpensesController.Xlsx, "Library-books.xlsx");
    }

    /// <summary>POST import/preview — multipart "file" and optional "columns" (JSON: column → field): how it was read, and each row's problem.</summary>
    [HttpPost("import/preview")]
    [RequestSizeLimit(12 * 1024 * 1024)]
    public async Task<IActionResult> ImportPreview(IFormFile? file, [FromForm] string? columns = null)
    {
        var (me, no) = await RunnerAsync();
        if (me == null) return no!;
        var (f, problem) = await ReadAsync(file, columns, _db.BranchFilter);
        if (f == null) return Bad(problem!);
        return Ok(new
        {
            fields = LibraryImport.Fields, f.Columns, total = f.Rows.Count, good = f.Rows.Count(r => r.Problem == null), copies = f.Rows.Where(r => r.Problem == null).Sum(r => r.Copies),
            rows = f.Rows.Take(200).Select(r => new { r.Row, r.Title, r.Author, number = r.AccessionNo, r.Copies, r.Problem }),
            problems = f.Rows.Where(r => r.Problem != null).Take(200).Select(r => new { r.Row, r.Title, r.Problem })
        });
    }

    /// <summary>POST import — adds every good row; the others are left out.</summary>
    [HttpPost("import")]
    [RequestSizeLimit(12 * 1024 * 1024)]
    public async Task<IActionResult> Import(IFormFile? file, [FromForm] string? columns = null, [FromForm] int? branchId = null)
    {
        var (me, no) = await RunnerAsync();
        if (me == null) return no!;
        var branch = _db.BranchFilter ?? branchId;
        var branches = await _db.Branches.Select(x => x.Id).ToListAsync();
        if (branches.Count == 0) branch = null;
        else if (branch == null || !branches.Contains(branch.Value)) return Bad("Choose the branch.");
        var (f, problem) = await ReadAsync(file, columns, branch);
        if (f == null) return Bad(problem!);
        var good = f.Rows.Where(r => r.Problem == null).ToList();
        if (good.Count == 0) return Bad("There is no book to add in this file.");
        var (titles, copies) = await LibraryImport.AddAsync(_db, good, branch);
        if (!await SaveCopiesAsync()) return Bad("Someone added books with the same numbers a moment ago. Import again.");
        await Audit("Created", 0, $"Imported {copies} books ({titles} titles) from {file!.FileName}; {f.Rows.Count - good.Count} rows left out");
        return Ok(new { titles, copies, leftOut = f.Rows.Count - good.Count });
    }

    private async Task<(LibraryImport.Sheet? sheet, string? problem)> ReadAsync(IFormFile? file, string? columns, int? branchId)
    {
        if (file == null || file.Length == 0) return (null, "Choose an Excel or CSV file.");
        Dictionary<int, string?>? chosen = null;
        try { if (Clean(columns) != null) chosen = JsonSerializer.Deserialize<Dictionary<int, string?>>(columns!); }
        catch (JsonException) { return (null, "Could not read the chosen columns."); }
        using var buffer = new MemoryStream();
        await file.CopyToAsync(buffer);
        buffer.Position = 0;
        return await LibraryImport.ReadAsync(_db, buffer, chosen, branchId);
    }

    // ── Shared ──

    private async Task<string?> FillAsync(LibraryBook b, LibraryBookRequest req)
    {
        if (Clean(req.Title) is not { } title) return "Enter the title.";
        if (req.Price is < 0 or > MaxAmount) return "Check the price.";
        if (req.CategoryId != null && req.CategoryId != b.CategoryId && !await _db.LibraryCategories.AnyAsync(c => c.Id == req.CategoryId && c.IsActive)) return "Choose the category.";
        (b.Title, b.Author, b.Publisher, b.Subject, b.Language) = (title, Clean(req.Author), Clean(req.Publisher), Clean(req.Subject), Clean(req.Language));
        (b.ClassLevel, b.Isbn, b.Price, b.Shelf, b.CategoryId) = (Clean(req.ClassLevel), Clean(req.Isbn), req.Price == null ? null : Math.Round(req.Price.Value, 2), Clean(req.Shelf), req.CategoryId);
        return null;
    }

    private async Task<string?> AddCopiesAsync(LibraryBook b, LibraryCopiesRequest req)
    {
        var numbers = (req.AccessionNos ?? new()).Select(Clean).OfType<string>().ToList();
        if (numbers.Any(n => n.Length > 30)) return "An accession number is too long (30 letters at most).";
        if (numbers.GroupBy(n => n.ToLower()).FirstOrDefault(g => g.Count() > 1) is { } twice) return $"Number {twice.First()} is entered twice.";
        if (numbers.Count == 0)
        {
            if (req.Count is < 1 or > MaxCopies) return $"Copies: enter 1 to {MaxCopies}.";
            var next = await Library.NextNumberAsync(_db, b.BranchId);
            numbers = Enumerable.Range(0, req.Count).Select(i => (next + i).ToString()).ToList();
        }
        if (numbers.Count > MaxCopies) return $"Add at most {MaxCopies} copies at once.";
        var lower = numbers.Select(n => n.ToLower()).ToList();
        if (await _db.LibraryCopies.IgnoreQueryFilters().Where(c => c.BranchId == b.BranchId && lower.Contains(c.AccessionNo.ToLower())).Select(c => c.AccessionNo).FirstOrDefaultAsync() is { } used)
            return $"Number {used} is used already.";
        b.Copies.AddRange(numbers.Select(n => new LibraryCopy { BranchId = b.BranchId, AccessionNo = n, AddedOn = SchoolClock.Today }));
        return null;
    }

    /// <summary>False when someone else took the same accession number at the same moment.</summary>
    private async Task<bool> SaveCopiesAsync()
    {
        try { await _db.SaveChangesAsync(); return true; }
        catch (DbUpdateException e) when (e.InnerException?.Message.Contains("LibraryCopies") == true) { return false; }
    }

    private static string Many(int n) => n == 1 ? "1 copy" : $"{n} copies";
}

public class LibraryCopiesRequest
{
    public int Count { get; set; } = 1;
    /// <summary>The numbers already written in the books; empty = the next automatic ones.</summary>
    public List<string>? AccessionNos { get; set; }
}
public class LibraryBookRequest : LibraryCopiesRequest
{
    public int? BranchId { get; set; }
    [StringLength(200)] public string? Title { get; set; }
    [StringLength(150)] public string? Author { get; set; }
    [StringLength(150)] public string? Publisher { get; set; }
    [StringLength(60)] public string? Subject { get; set; }
    [StringLength(30)] public string? Language { get; set; }
    [StringLength(40)] public string? ClassLevel { get; set; }
    [StringLength(20)] public string? Isbn { get; set; }
    [StringLength(40)] public string? Shelf { get; set; }
    public decimal? Price { get; set; }
    public int? CategoryId { get; set; }
}
public class LibraryCopyRequest { [StringLength(30)] public string? AccessionNo { get; set; } public string Status { get; set; } = LibraryCopy.In; [StringLength(300)] public string? Note { get; set; } }
public class LibraryLabelsRequest { public List<int>? CopyIds { get; set; } public DateTime? AddedFrom { get; set; } public int Skip { get; set; } }
