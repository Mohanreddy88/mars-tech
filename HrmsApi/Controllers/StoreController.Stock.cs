using System.ComponentModel.DataAnnotations;
using HrmsApi.Models;
using HrmsApi.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace HrmsApi.Controllers;

/// <summary>Stock bought in, used by the school, damaged or missing, and the count of the shelves.</summary>
public partial class StoreController
{
    // ── Stock in ──

    /// <summary>GET purchases?from=&amp;to=&amp;q= — bills, newest first (at most 300), and the suppliers used before.</summary>
    [HttpGet("purchases")]
    public async Task<IActionResult> Purchases([FromQuery] DateTime? from = null, [FromQuery] DateTime? to = null, [FromQuery] string? q = null)
    {
        var (me, no) = await RunnerAsync();
        if (me == null) return no!;
        var bills = _db.StorePurchases.AsNoTracking();
        if (from != null) bills = bills.Where(p => p.Date >= from.Value.Date);
        if (to != null) bills = bills.Where(p => p.Date <= to.Value.Date);
        if (Clean(q)?.ToLower() is { } t)
            bills = bills.Where(p => p.Supplier.ToLower().Contains(t) || (p.BillNo != null && p.BillNo.ToLower().Contains(t)) || p.Lines.Any(l => l.Size.Item.Name.ToLower().Contains(t)));
        var rows = await bills.Include(p => p.Lines).ThenInclude(l => l.Size).ThenInclude(s => s.Item).Include(p => p.Expense).OrderByDescending(p => p.Date).ThenByDescending(p => p.Id).Take(300).ToListAsync();
        return Ok(new
        {
            total = await bills.Where(p => p.Status == StoreSale.Active).SumAsync(p => (decimal?)p.Total) ?? 0,
            suppliers = await _db.StorePurchases.Select(p => p.Supplier).Distinct().OrderBy(s => s).Take(200).ToListAsync(),
            rows = rows.Select(PurchaseDto)
        });
    }

    /// <summary>POST purchases — the stock goes up; ticked, the bill is also an expense (ordinary <see cref="MoneyEntry"/>, so it is in the day book).</summary>
    [HttpPost("purchases")]
    public async Task<IActionResult> AddPurchase([FromBody] StorePurchaseRequest req)
    {
        var (me, no) = await RunnerAsync();
        if (me == null) return no!;
        var today = SchoolClock.Today;
        var date = (req.Date ?? today).Date;
        if (date > today) return Bad("The date can't be in the future.");
        if (date < today.AddYears(-2)) return Bad("Check the date.");
        if (Clean(req.Supplier) is not { } supplier) return Bad("Enter who it was bought from.");
        var lines = (req.Lines ?? new()).Where(l => l.Qty != 0).ToList();
        if (lines.Count is 0 or > 200) return Bad("Add what was bought.");
        if (lines.Any(l => l.Qty is < 1 or > MaxQty * 10)) return Bad("Check how many of each thing.");
        if (lines.Any(l => l.Cost is < 0 or > MaxAmount)) return Bad("Check the cost of each thing.");
        var total = Math.Round(req.Total ?? lines.Sum(l => l.Qty * l.Cost), 2);
        if (total is < 0 or > 100_000_000) return Bad("Check the total of the bill.");
        if (req.Expense)
        {
            if (total == 0) return Bad("Enter the cost, so it can be added to the expenses.");
            if (!MoneyEntry.Methods.Contains(req.Method)) return Bad("Choose how the bill was paid.");
            if (req.Method == "Cheque" && !IndiaSchool.IsValidChequeNo(Clean(req.Reference))) return Bad(IndiaSchool.ChequeNoError);
        }
        var (bill, problem) = await RetryAsync<StorePurchase>(async () =>
        {
            var ids = lines.Select(l => l.SizeId).Distinct().ToList();
            var sizes = await _db.StoreSizes.Include(s => s.Item).Where(s => ids.Contains(s.Id)).ToDictionaryAsync(s => s.Id);
            if (sizes.Count != ids.Count) return (null, "Something on the list isn't in the store any more. Take it off.");
            var branchId = sizes[ids[0]].BranchId;
            // First, before anything is changed: making the list of types saves
            var type = req.Expense ? await Store.ExpenseTypeAsync(_db) : null;
            if (sizes.Values.Any(s => s.BranchId != branchId)) return (null, "The things on the list are from different branches. Enter one bill for each branch.");
            var bill = new StorePurchase
            {
                BranchId = branchId, Date = date, Supplier = supplier, BillNo = Clean(req.BillNo), Total = total, Note = Clean(req.Note), CreatedByUserId = me.UserId, CreatedByName = me.Name,
                Lines = lines.Select(l => new StorePurchaseLine { SizeId = l.SizeId, Qty = l.Qty, Cost = Math.Round(l.Cost, 2) }).ToList()
            };
            if (bill.BillNo != null && !req.Confirm && await _db.StorePurchases.AnyAsync(p => p.Status == StoreSale.Active && p.Supplier.ToLower() == supplier.ToLower() && p.BillNo == bill.BillNo))
                return (null, Again);
            foreach (var l in bill.Lines)
            {
                var size = sizes[l.SizeId];
                if (l.Cost > 0) size.Cost = Store.CostAfter(size, l.Qty, l.Cost);
                Store.Move(_db, size, StoreMove.In, l.Qty, me.Name, supplier, bill.BillNo == null ? null : $"Bill {bill.BillNo}").Purchase = bill;
            }
            if (req.Expense)
            {
                if (await DayBook.ClosedUntilAsync(_db, branchId) is { } until && date <= until) return (null, $"The day book is closed up to {until:d MMM yyyy}. Use a later date, or don't add it to the expenses.");
                var branch = branchId == null ? null : await _db.Branches.AsNoTracking().FirstOrDefaultAsync(b => b.Id == branchId);
                bill.Expense = new MoneyEntry
                {
                    BranchId = branchId, Kind = MoneyEntry.Expense, Date = date, Type = type, Amount = total, Party = supplier, Method = req.Method!, Reference = Clean(req.Reference),
                    Note = bill.BillNo == null ? "School store" : $"School store, bill {bill.BillNo}", CreatedByUserId = me.UserId, CreatedByName = me.Name,
                    VoucherNo = await new BranchNumbers.Counter(_db.MoneyEntries.IgnoreQueryFilters().Select(m => m.VoucherNo)).TakeAsync(BranchNumbers.Code(branch) + Expenses.NumberPrefix(MoneyEntry.Expense, date))
                };
            }
            _db.StorePurchases.Add(bill);
            await _db.SaveChangesAsync();
            return (bill, null);
        });
        if (problem == Again) return BadRequest(new { message = $"Bill {Clean(req.BillNo)} of {supplier} is entered already. Enter it again?", confirm = true });
        if (bill == null) return Bad(problem!);
        if (bill.Expense is { } expense)
        {
            await DayBook.SyncAsync(_db, true);
            await TellExpenseAsync(me, expense);
        }
        await Audit("Created", "StorePurchase", bill.Id, $"Stock in from {supplier}{(bill.BillNo != null ? $", bill {bill.BillNo}" : "")}: {lines.Sum(l => l.Qty)} pieces, {Store.Rs(total)}{(bill.Expense != null ? $", expense {bill.Expense.VoucherNo}" : "")}");
        return Ok(PurchaseDto(await PurchaseAsync(bill.Id)));
    }

    private const string Again = "again";

    /// <summary>As when a staff login adds a large expense on the Expenses page.</summary>
    private async Task TellExpenseAsync(SchoolViewer me, MoneyEntry m)
    {
        var from = (await _settings.GetAsync()).ExpenseNotifyFrom;
        if (me.IsAdmin || from <= 0 || m.Amount < from) return;
        var admins = (await Transport.OfficeAsync(_db)).Where(a => a.BranchId == null || a.BranchId == m.BranchId).Select(a => a.Id).ToList();
        await SchoolAlerts.SendAsync(_db, _push, _live, admins, $"Expense of {Store.Rs(m.Amount)} added",
            $"{me.Name}: {Store.ExpenseTypeName}, paid to {m.Party} ({m.Method}). Voucher {m.VoucherNo}.", "school_expense", "/school/expenses?tab=expenses", "expenses", new { m.Id });
    }

    /// <summary>POST purchases/{id}/cancel — entered by mistake: the stock goes down again and its expense is cancelled.</summary>
    [HttpPost("purchases/{id:int}/cancel")]
    [Authorize(Roles = UserAccess.Admin)]
    public async Task<IActionResult> CancelPurchase(int id, [FromBody] MoneyReasonRequest req)
    {
        var (me, no) = await RunnerAsync();
        if (me == null) return no!;
        if (Clean(req.Reason) is not { } reason) return Bad("Say why it is cancelled.");
        var (bill, problem) = await RetryAsync<StorePurchase>(async () =>
        {
            var bill = await PurchaseAsync(id);
            if (bill.Status != StoreSale.Active) return (null, "This bill is cancelled already.");
            foreach (var l in bill.Lines)
            {
                if (l.Size.Stock < l.Qty) return (null, $"Only {l.Size.Stock} of the {l.Qty} {l.Size.FullName} are left, so the bill can't be cancelled. Correct the stock with a stock count.");
                if (l.Cost > 0) l.Size.Cost = Store.CostWithout(l.Size, l.Qty, l.Cost);
                Store.Move(_db, l.Size, StoreMove.Cancelled, -l.Qty, me.Name, bill.Supplier, Cut($"Bill cancelled: {reason}", 300)).Purchase = bill;
            }
            (bill.Status, bill.CancelReason, bill.CancelledAt, bill.CancelledByName) = (StoreSale.Cancelled, reason, DateTime.UtcNow, me.Name);
            if (bill.Expense is { Status: MoneyEntry.Active } m)
                (m.Status, m.CancelReason, m.CancelledAt, m.CancelledByName) = (MoneyEntry.Cancelled, Cut($"Store bill cancelled: {reason}", 300), DateTime.UtcNow, me.Name);
            await _db.SaveChangesAsync();
            return (bill, null);
        });
        if (bill == null) return Bad(problem!);
        if (bill.Expense != null) await DayBook.SyncAsync(_db, true);
        await Audit("Updated", "StorePurchase", id, $"Cancelled stock in from {bill.Supplier} ({Store.Rs(bill.Total)}): {reason}");
        return Ok(PurchaseDto(await PurchaseAsync(id)));
    }

    /// <summary>POST purchases/{id}/file (multipart "file") — the photo or PDF of the bill; its expense gets a copy.</summary>
    [HttpPost("purchases/{id:int}/file")]
    [RequestSizeLimit(MoneyEntry.MaxFileBytes + 1024 * 1024)]
    public async Task<IActionResult> AddBill(int id, IFormFile file, CancellationToken ct)
    {
        var (me, no) = await RunnerAsync();
        if (me == null) return no!;
        var bill = await PurchaseAsync(id);
        if (file == null || file.Length == 0) return Bad("Choose a photo or PDF.");
        if (file.Length > MoneyEntry.MaxFileBytes) return Bad("The file must be 10 MB or smaller.");
        var head = new byte[8];
        await using (var peek = file.OpenReadStream()) { _ = await peek.ReadAtLeastAsync(head, head.Length, false, ct); }
        var (type, ext) = HomeworkController.Detect(head);   // from the file's first bytes, never from its name
        if (type == null) return Bad("Attach a photo (JPG, PNG) or a PDF.");
        async Task<string> Save(string folder)
        {
            await using var stream = file.OpenReadStream();
            return (await _media.SaveAsync($"{_media.CompanyFolder}/{folder}", ext!, stream, MoneyEntry.MaxFileBytes, ct)).relativePath;
        }
        var old = new List<string?> { bill.StoragePath };
        var saved = new List<string> { await Save($"store/{id}") };
        (bill.StoragePath, bill.FileType, bill.FileName) = (saved[0], type, $"Bill-{id}{ext}");
        if (bill.Expense is { } m)
        {
            old.Add(m.StoragePath);
            saved.Add(await Save($"expenses/{m.Id}"));
            (m.StoragePath, m.FileType, m.FileName) = (saved[1], type, $"Bill-{m.VoucherNo}{ext}");
        }
        try { await _db.SaveChangesAsync(ct); }
        catch { foreach (var path in saved) _media.Delete(path); throw; }
        foreach (var path in old) if (path != null) _media.Delete(path);
        return Ok(PurchaseDto(bill));
    }

    [HttpGet("purchases/{id:int}/file")]
    public async Task<IActionResult> GetBill(int id)
    {
        var (me, no) = await RunnerAsync();
        if (me == null) return no!;
        var bill = await PurchaseAsync(id);
        var full = bill.StoragePath == null ? null : _media.FullPath(bill.StoragePath);
        if (full == null) return NotFound(new { message = "There is no bill attached." });
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        return PhysicalFile(full, bill.FileType!, bill.FileName);
    }

    private async Task<StorePurchase> PurchaseAsync(int id) =>
        await _db.StorePurchases.Include(p => p.Lines).ThenInclude(l => l.Size).ThenInclude(s => s.Item).Include(p => p.Expense).FirstOrDefaultAsync(p => p.Id == id) ?? throw new KeyNotFoundException("Bill not found.");

    private static object PurchaseDto(StorePurchase p) => new
    {
        p.Id, p.BranchId, date = Ymd(p.Date), p.Supplier, p.BillNo, p.Total, p.Note, voucherNo = p.Expense?.VoucherNo, hasFile = p.StoragePath != null, p.Status, p.CancelReason, p.CancelledByName, byName = p.CreatedByName,
        lines = p.Lines.OrderBy(l => l.Id).Select(l => new { l.SizeId, name = l.Size.FullName, l.Qty, l.Cost })
    };

    // ── Used by the school, damaged, missing ──

    /// <summary>GET out?from=&amp;to= — given to teachers and departments, damaged and missing, newest first (at most 300).</summary>
    [HttpGet("out")]
    public async Task<IActionResult> OutList([FromQuery] DateTime? from = null, [FromQuery] DateTime? to = null)
    {
        var (me, no) = await RunnerAsync();
        if (me == null) return no!;
        var q = _db.StoreMoves.AsNoTracking().Where(m => m.Kind == StoreMove.Used || m.Kind == StoreMove.Damaged || m.Kind == StoreMove.Missing);
        if (from != null) q = q.Where(m => m.Date >= from.Value.Date);
        if (to != null) q = q.Where(m => m.Date <= to.Value.Date);
        return Ok((await q.Include(m => m.Size).ThenInclude(s => s.Item).OrderByDescending(m => m.Id).Take(300).ToListAsync()).Select(MoveDto));
    }

    /// <summary>POST out — things leave the store without a sale: for the school's own use (who got them), damaged or missing (why).</summary>
    [HttpPost("out")]
    public async Task<IActionResult> TakeOut([FromBody] StoreOutRequest req)
    {
        var (me, no) = await RunnerAsync();
        if (me == null) return no!;
        if (req.Kind is not (StoreMove.Used or StoreMove.Damaged or StoreMove.Missing)) return Bad("Choose what happened.");
        var lines = (req.Lines ?? new()).Where(l => l.Qty != 0).ToList();
        if (lines.Count is 0 or > 100) return Bad("Add the things.");
        if (lines.Any(l => l.Qty is < 1 or > MaxQty * 10)) return Bad("Check how many of each thing.");
        var used = req.Kind == StoreMove.Used;
        if (used && Clean(req.Party) == null) return Bad("Enter who got it: a teacher or a department.");
        if (!used && Clean(req.Note) == null) return Bad("Write the reason.");
        var (done, problem) = await RetryAsync<List<string>>(async () =>
        {
            var words = new List<string>();
            foreach (var l in lines)
            {
                var size = await _db.StoreSizes.Include(s => s.Item).FirstOrDefaultAsync(s => s.Id == l.SizeId);
                if (size == null) return (null, "Something on the list isn't in the store any more. Take it off.");
                if (size.Stock < l.Qty) return (null, size.Stock == 0 ? $"{size.FullName} is out of stock." : $"Only {size.Stock} of {size.FullName} are left.");
                Store.Move(_db, size, req.Kind, -l.Qty, me.Name, used ? Clean(req.Party) : null, Clean(req.Note));
                words.Add(size.FullName + Times(l.Qty));
            }
            await _db.SaveChangesAsync();
            return (words, null);
        });
        if (done == null) return Bad(problem!);
        await TellLowAsync(lines.Select(l => l.SizeId));
        await Audit("Updated", "StoreItem", 0, $"Store: {string.Join(", ", done)} {(used ? $"given to {Clean(req.Party)}" : $"{req.Kind.ToLower()}: {Clean(req.Note)}")}");
        return NoContent();
    }

    // ── Stock count ──

    /// <summary>POST count — what is really on the shelf. Only the sizes counted are sent; a part of the store can be counted at a time.</summary>
    [HttpPost("count")]
    public async Task<IActionResult> Count([FromBody] StoreCountRequest req)
    {
        var (me, no) = await RunnerAsync();
        if (me == null) return no!;
        var lines = req.Lines ?? new();
        if (lines.Count is 0 or > 3000) return Bad("Enter what you counted.");
        if (lines.Any(l => l.Counted is < 0 or > MaxQty * 10)) return Bad("Check the numbers.");
        if (lines.GroupBy(l => l.SizeId).Any(g => g.Count() > 1)) return Bad("One thing is on the list twice.");
        var (done, problem) = await RetryAsync<object>(async () =>
        {
            var ids = lines.Select(l => l.SizeId).ToList();
            var sizes = await _db.StoreSizes.Include(s => s.Item).Where(s => ids.Contains(s.Id)).ToDictionaryAsync(s => s.Id);
            if (sizes.Count != lines.Count) return (null, "Something isn't in the store any more. Open the page again.");
            // Sold while it was being counted: the difference would be wrong
            var changed = lines.Where(l => sizes[l.SizeId].Stock != l.Expected).Select(l => sizes[l.SizeId].FullName).ToList();
            if (changed.Count > 0) return (null, $"The stock of {string.Join(", ", changed.Take(5))}{(changed.Count > 5 ? " and others" : "")} changed while you were counting. Count {(changed.Count == 1 ? "it" : "them")} again.");
            foreach (var l in lines) Store.Move(_db, sizes[l.SizeId], StoreMove.Count, l.Counted - l.Expected, me.Name, null, Clean(req.Note));
            await _db.SaveChangesAsync();
            return (new { counted = lines.Count, differences = lines.Count(l => l.Counted != l.Expected) }, null);
        });
        if (done == null) return Bad(problem!);
        await TellLowAsync(lines.Where(l => l.Counted < l.Expected).Select(l => l.SizeId));
        await Audit("Updated", "StoreItem", 0, $"Stock count of the store: {lines.Count} counted, {lines.Count(l => l.Counted != l.Expected)} corrected");
        return Ok(done);
    }
}

public class StorePurchaseRequest
{
    public DateTime? Date { get; set; }
    [StringLength(150)] public string? Supplier { get; set; }
    [StringLength(50)] public string? BillNo { get; set; }
    /// <summary>The total on the bill (with tax, transport or a discount); null = the lines together.</summary>
    public decimal? Total { get; set; }
    [StringLength(300)] public string? Note { get; set; }
    public List<StorePurchaseLineRequest>? Lines { get; set; }
    /// <summary>Add it to Expenses too, paid by <see cref="Method"/>.</summary>
    public bool Expense { get; set; }
    public string? Method { get; set; }
    [StringLength(100)] public string? Reference { get; set; }
    /// <summary>The same bill number is entered already, and it is meant so.</summary>
    public bool Confirm { get; set; }
}
public class StorePurchaseLineRequest { public int SizeId { get; set; } public int Qty { get; set; } public decimal Cost { get; set; } }

public class StoreOutRequest
{
    public string Kind { get; set; } = StoreMove.Used;
    [StringLength(150)] public string? Party { get; set; }
    [StringLength(300)] public string? Note { get; set; }
    public List<StoreQtyRequest>? Lines { get; set; }
}
public class StoreQtyRequest { public int SizeId { get; set; } public int Qty { get; set; } }

public class StoreCountRequest { [StringLength(300)] public string? Note { get; set; } public List<StoreCountLine>? Lines { get; set; } }
public class StoreCountLine
{
    public int SizeId { get; set; }
    public int Counted { get; set; }
    /// <summary>What the page showed.</summary>
    public int Expected { get; set; }
}
