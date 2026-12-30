using HrmsApi.Models;
using HrmsApi.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace HrmsApi.Controllers;

/// <summary>Stock check and reports.</summary>
public partial class LibraryController
{
    // ── Stock check: scan the shelves, see what is missing ──

    /// <summary>GET stock?branchId= — the running check (or null) and the earlier ones.</summary>
    [HttpGet("stock")]
    public async Task<IActionResult> Stock([FromQuery] int? branchId = null)
    {
        var (me, no) = await RunnerAsync();
        if (me == null) return no!;
        var checks = await _db.LibraryStockChecks.AsNoTracking().Where(c => branchId == null || c.BranchId == branchId).OrderByDescending(c => c.Id).Take(20)
            .Select(c => new { c.Id, c.BranchId, c.StartedOn, c.StartedBy, c.FinishedOn, c.FinishedBy, seen = c.Copies.Count(x => x.Seen), missing = c.Copies.Count(x => !x.Seen) }).ToListAsync();
        var running = checks.FirstOrDefault(c => c.FinishedOn == null);
        return Ok(new
        {
            running = running == null ? null : new { running.Id, running.BranchId, startedOn = Ymd(running.StartedOn), running.StartedBy, running.seen, missing = await MissingQuery(running.Id, running.BranchId).CountAsync() },
            earlier = checks.Where(c => c.FinishedOn != null).Select(c => new { c.Id, startedOn = Ymd(c.StartedOn), finishedOn = Ymd(c.FinishedOn!.Value), c.FinishedBy, c.seen, c.missing })
        });
    }

    [HttpPost("stock")]
    public async Task<IActionResult> StartStock([FromBody] StockRequest req)
    {
        var (me, no) = await RunnerAsync();
        if (me == null) return no!;
        var branch = _db.BranchFilter ?? req.BranchId;
        var branches = await _db.Branches.Select(b => b.Id).ToListAsync();
        if (branches.Count == 0) branch = null;
        else if (branch == null || !branches.Contains(branch.Value)) return Bad("Choose the branch.");
        if (await _db.LibraryStockChecks.AnyAsync(c => c.BranchId == branch && c.FinishedOn == null)) return Bad("A stock check is running already.");
        if (!await _db.LibraryCopies.AnyAsync(c => c.BranchId == branch)) return Bad("There are no books yet.");
        var check = new LibraryStockCheck { BranchId = branch, StartedOn = SchoolClock.Today, StartedBy = me.Name };
        _db.LibraryStockChecks.Add(check);
        await _db.SaveChangesAsync();
        return Ok(new { check.Id });
    }

    /// <summary>POST stock/{id}/scan — a book seen on the shelf.</summary>
    [HttpPost("stock/{id:int}/scan")]
    public async Task<IActionResult> ScanStock(int id, [FromBody] StockScanRequest req)
    {
        var (me, no) = await RunnerAsync();
        if (me == null) return no!;
        var check = await RunningAsync(id);
        if (check == null) return Bad("This stock check is finished.");
        var branch = _db.BranchFilter;
        _db.BranchFilter ??= check.BranchId;   // the head office scans one branch: plain numbers are that branch's
        var copy = await Library.FindCopyAsync(_db, req.Code);
        _db.BranchFilter = branch;
        if (copy == null) return Bad($"No book has the number {req.Code?.Trim()}.");
        var again = await _db.LibraryStockCopies.AnyAsync(x => x.CheckId == id && x.CopyId == copy.Id);
        if (!again)
        {
            _db.LibraryStockCopies.Add(new LibraryStockCopy { CheckId = id, CopyId = copy.Id });
            try { await _db.SaveChangesAsync(); }
            catch (DbUpdateException) { again = true; }   // two people scanned it at the same moment
        }
        return Ok(new
        {
            title = copy.Book.Title, copy.AccessionNo, again,
            // On the shelf, but the register says something else
            note = copy.Status == LibraryCopy.In ? null : copy.Status == LibraryCopy.Out ? "This book is marked as given out." : $"This book is marked {copy.Status.ToLower()}.",
            seen = await _db.LibraryStockCopies.CountAsync(x => x.CheckId == id), missing = await MissingQuery(id, check.BranchId).CountAsync()
        });
    }

    /// <summary>GET stock/{id}/missing — not seen (yet), by shelf. A running check says what is still to scan.</summary>
    [HttpGet("stock/{id:int}/missing")]
    public async Task<IActionResult> Missing(int id, [FromQuery] string format = "json")
    {
        var (me, no) = await RunnerAsync();
        if (me == null) return no!;
        var check = await _db.LibraryStockChecks.AsNoTracking().FirstOrDefaultAsync(c => c.Id == id) ?? throw new KeyNotFoundException("Stock check not found.");
        var copies = check.FinishedOn == null ? MissingQuery(id, check.BranchId) : _db.LibraryStockCopies.Where(x => x.CheckId == id && !x.Seen).Select(x => x.Copy);
        var rows = await copies.AsNoTracking().OrderBy(c => c.Book.Shelf).ThenBy(c => c.Book.Title).ThenBy(c => c.Id)
            .Select(c => new { c.Book.Shelf, c.AccessionNo, c.Book.Title, c.Book.Author, c.Status, c.Book.Price }).ToListAsync();
        var table = new MoneyTable("", new[] { "Shelf", "Number", "Title", "Author", "Now", "Price" }, new[] { 1f, 1f, 3f, 2f, 1.2f, 1f },
            rows.Select(r => new object?[] { r.Shelf, r.AccessionNo, r.Title, r.Author, StatusText(r.Status), r.Price }).ToList(), false, "Nothing is missing.");
        return await TableAsync(table, "Missing books", $"Stock check of {check.StartedOn:dd-MM-yyyy}", format, check.BranchId, false);
    }

    /// <summary>POST stock/{id}/finish — writes what is missing; markLost also marks those books lost.</summary>
    [HttpPost("stock/{id:int}/finish")]
    public async Task<IActionResult> FinishStock(int id, [FromBody] FinishStockRequest req)
    {
        var (me, no) = await RunnerAsync();
        if (me == null) return no!;
        var check = await RunningAsync(id);
        if (check == null) return Bad("This stock check is finished.");
        var missing = await MissingQuery(id, check.BranchId).ToListAsync();
        _db.LibraryStockCopies.AddRange(missing.Select(c => new LibraryStockCopy { CheckId = id, CopyId = c.Id, Seen = false }));
        if (req.MarkLost) foreach (var c in missing) { c.Status = LibraryCopy.Lost; c.Note = $"Missing in the stock check of {check.StartedOn:dd-MM-yyyy}"; }
        (check.FinishedOn, check.FinishedBy) = (SchoolClock.Today, me.Name);
        try { await _db.SaveChangesAsync(); }
        catch (DbUpdateException) { return Bad("A book changed a moment ago. Finish again."); }
        await Audit("Updated", id, $"Stock check finished: {missing.Count} missing{(req.MarkLost && missing.Count > 0 ? ", marked lost" : "")}");
        return Ok(new { missing = missing.Count });
    }

    /// <summary>In the library by the register, but not scanned in this check.</summary>
    private IQueryable<LibraryCopy> MissingQuery(int checkId, int? branchId) =>
        _db.LibraryCopies.Where(c => c.BranchId == branchId && c.Status == LibraryCopy.In && !_db.LibraryStockCopies.Any(x => x.CheckId == checkId && x.CopyId == c.Id));

    private Task<LibraryStockCheck?> RunningAsync(int id) => _db.LibraryStockChecks.FirstOrDefaultAsync(c => c.Id == id && c.FinishedOn == null);

    // ── Reports ──

    /// <summary>GET report/{kind}?from=&amp;to=&amp;classId=&amp;format=json|pdf|xlsx — out, late, register, popular, unread, lost.</summary>
    [HttpGet("report/{kind}")]
    public async Task<IActionResult> Report(string kind, [FromQuery] DateTime? from = null, [FromQuery] DateTime? to = null, [FromQuery] int? classId = null, [FromQuery] string format = "json")
    {
        var (me, no) = await RunnerAsync();
        if (me == null) return no!;
        var today = SchoolClock.Today;
        var last = (to ?? today).Date;
        var first = (from ?? today.AddYears(-1)).Date;
        if (first > last) return Bad("The first date is after the last date.");
        var dates = $"{first:dd-MM-yyyy} to {last:dd-MM-yyyy}";
        switch (kind)
        {
            case "out" or "late":
            {
                var q = OpenLoans();
                if (kind == "late") q = q.Where(l => l.DueOn < today);
                if (classId != null) q = q.Where(l => l.Student!.ClassId == classId);
                var rows = (await q.ToListAsync()).OrderBy(l => l.Student?.Class?.SortOrder ?? int.MaxValue).ThenBy(l => l.Student?.Class?.Name).ThenBy(l => l.PersonName).ThenBy(l => l.DueOn);
                return await TableAsync(new("", new[] { "Class", "Name", "Book", "Number", "Given on", "Return by", "Days late" }, new[] { 1.1f, 2f, 3f, 1f, 1.2f, 1.2f, 0.9f },
                    rows.Select(l => new object?[] { l.Student?.Class?.Name ?? (l.EmployeeId != null ? "Staff" : null), l.PersonName, l.Copy.Book.Title, l.Copy.AccessionNo, $"{l.GivenOn:dd-MM-yyyy}", $"{l.DueOn:dd-MM-yyyy}", l.DueOn < today ? $"{(today - l.DueOn).Days}" : "" }).ToList(),
                    false, kind == "late" ? "No book is late." : "No book is given out."), kind == "late" ? "Late books" : "Books given out", $"{today:dd-MM-yyyy}", format, null, true);
            }
            case "register":
            {
                var rows = await _db.LibraryCopies.AsNoTracking().OrderBy(c => c.Id)
                    .Select(c => new { c.AccessionNo, c.AddedOn, c.Book.Title, c.Book.Author, c.Book.Publisher, category = c.Book.Category!.Name, c.Book.Shelf, c.Status, c.Book.Price }).ToListAsync();
                // As in the paper register: by number
                var sorted = rows.OrderBy(r => long.TryParse(r.AccessionNo, out var n) ? n : long.MaxValue).ThenBy(r => r.AccessionNo);
                return await TableAsync(new("", new[] { "Number", "Added on", "Title", "Author", "Publisher", "Category", "Shelf", "Now", "Price" }, new[] { 1f, 1.2f, 3f, 2f, 1.8f, 1.2f, 0.9f, 1.2f, 1.1f },
                    sorted.Select(r => new object?[] { r.AccessionNo, $"{r.AddedOn:dd-MM-yyyy}", r.Title, r.Author, r.Publisher, r.category, r.Shelf, StatusText(r.Status), r.Price }).ToList(), false, "There are no books yet."),
                    "Accession register", $"{today:dd-MM-yyyy}", format, null, true);
            }
            case "popular":
            {
                var rows = await _db.LibraryLoans.AsNoTracking().Where(l => l.GivenOn >= first && l.GivenOn <= last).GroupBy(l => l.Copy.BookId).Select(g => new { id = g.Key, times = g.Count() })
                    .OrderByDescending(g => g.times).ThenBy(g => g.id).Take(50).ToListAsync();
                var ids = rows.Select(r => r.id).ToList();
                var books = await _db.LibraryBooks.AsNoTracking().Include(b => b.Category).Where(b => ids.Contains(b.Id)).ToDictionaryAsync(b => b.Id);
                return await TableAsync(new("", new[] { "Title", "Author", "Category", "Times given" }, new[] { 3f, 2f, 1.4f, 1f },
                    rows.Select(r => new object?[] { books[r.id].Title, books[r.id].Author, books[r.id].Category?.Name, $"{r.times}" }).ToList(), false, "No book was given out in these dates."), "Most read books", dates, format, null, false);
            }
            case "unread":
            {
                var rows = await _db.LibraryBooks.AsNoTracking().Where(b => b.Copies.Any(c => c.Status == LibraryCopy.In) && !_db.LibraryLoans.Any(l => l.Copy.BookId == b.Id && l.GivenOn >= first && l.GivenOn <= last))
                    .OrderBy(b => b.Shelf).ThenBy(b => b.Title).Select(b => new { b.Shelf, b.Title, b.Author, category = b.Category!.Name, copies = b.Copies.Count(c => c.Status == LibraryCopy.In) }).ToListAsync();
                return await TableAsync(new("", new[] { "Shelf", "Title", "Author", "Category", "Copies" }, new[] { 1f, 3f, 2f, 1.4f, 0.8f },
                    rows.Select(r => new object?[] { r.Shelf, r.Title, r.Author, r.category, $"{r.copies}" }).ToList(), false, "Every book was borrowed."), "Books nobody borrowed", dates, format, null, false);
            }
            case "lost":
            {
                var copies = await _db.LibraryCopies.AsNoTracking().Include(c => c.Book).Where(c => c.Status == LibraryCopy.Lost || c.Status == LibraryCopy.Damaged).OrderBy(c => c.Status).ThenBy(c => c.Book.Title).ToListAsync();
                var ids = copies.Select(c => c.Id).ToList();
                var by = (await _db.LibraryLoans.AsNoTracking().Where(l => ids.Contains(l.CopyId) && (l.Outcome == LibraryLoan.Lost || l.Outcome == LibraryLoan.Damaged)).ToListAsync())
                    .GroupBy(l => l.CopyId).ToDictionary(g => g.Key, g => g.OrderBy(l => l.Id).Last());
                return await TableAsync(new("", new[] { "Now", "Number", "Title", "Last with", "On", "Note", "Price" }, new[] { 1f, 1f, 3f, 1.8f, 1.2f, 2f, 1f },
                    copies.Select(c =>
                    {
                        var l = by.GetValueOrDefault(c.Id);
                        return new object?[] { StatusText(c.Status), c.AccessionNo, c.Book.Title, l?.PersonName, l == null ? null : $"{l.ClosedOn:dd-MM-yyyy}", l?.Note ?? c.Note, c.Book.Price };
                    }).ToList(), false, "No book is lost or damaged."), "Lost and damaged books", $"{today:dd-MM-yyyy}", format, null, true);
            }
            default: return NotFound();
        }
    }

    private async Task<IActionResult> TableAsync(MoneyTable table, string heading, string subtitle, string format, int? branchId, bool landscape)
    {
        var name = heading.Replace(' ', '-');
        return format switch
        {
            "xlsx" => File(MoneyPdf.Excel(heading, subtitle, new[] { table }), ExpensesController.Xlsx, $"{name}.xlsx"),
            "pdf" => File(MoneyPdf.Pdf(await ExpensesController.HeaderAsync(_db, _settings, _db.BranchFilter ?? branchId), heading, subtitle, new[] { table }, landscape), "application/pdf", $"{name}.pdf"),
            _ => Ok(new { heading, subtitle, columns = table.Columns, rows = table.Rows, empty = table.Empty })
        };
    }

    private static string StatusText(string s) => s switch { LibraryCopy.In => "In the library", LibraryCopy.Out => "Given out", _ => s };
}

public class StockRequest { public int? BranchId { get; set; } }
public class StockScanRequest { public string? Code { get; set; } }
public class FinishStockRequest { public bool MarkLost { get; set; } }
