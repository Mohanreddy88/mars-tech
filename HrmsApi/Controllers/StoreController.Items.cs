using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using HrmsApi.Data;
using HrmsApi.Models;
using HrmsApi.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace HrmsApi.Controllers;

/// <summary>What the store keeps: items with sizes and prices, class sets, the import of a list, and the settings.</summary>
public partial class StoreController
{
    /// <summary>GET items — all of them with their sizes and stock (a store has some hundreds at most; the page filters them).</summary>
    [HttpGet("items")]
    public async Task<IActionResult> Items()
    {
        var (me, no) = await RunnerAsync();
        if (me == null) return no!;
        var items = await _db.StoreItems.AsNoTracking().Include(i => i.Sizes).OrderBy(i => i.Name).ThenBy(i => i.Id).ToListAsync();
        var waiting = await WaitingBySizeAsync();
        return Ok(items.Select(i => ItemDto(i, waiting)));
    }

    /// <summary>POST items — add (id null) or change one. New sizes may come with what is on the shelf now; later stock changes only through the stock pages.</summary>
    [HttpPost("items")]
    [Authorize(Roles = UserAccess.Admin)]
    public async Task<IActionResult> SaveItem([FromBody] StoreItemRequest req)
    {
        var (me, no) = await RunnerAsync();
        if (me == null) return no!;
        if (Clean(req.Name) is not { } name) return Bad("Enter the name.");
        if (!StoreItem.Categories.Contains(req.Category)) return Bad("Choose the category.");
        if (req.Price is < 0 or > MaxAmount) return Bad("Check the price.");
        if (req.ForSale && req.Price == 0 && (req.Sizes ?? new()).All(s => s.Price is null or 0)) return Bad("Enter the price, or mark it as for the school's own use.");
        if (req.LowStock is < 0 or > MaxQty) return Bad("Check the low stock number.");
        var sizes = req.Sizes is { Count: > 0 } ? req.Sizes : new() { new() };
        if (sizes.Count > 60) return Bad("At most 60 sizes.");
        foreach (var s in sizes)
        {
            s.Size = Clean(s.Size) ?? "";
            if (sizes.Count > 1 && s.Size.Length == 0) return Bad("Write the size on every line.");
            if (s.Price is < 0 or > MaxAmount || s.Cost is < 0 or > MaxAmount) return Bad("Check the prices of the sizes.");
            if (s.Stock is < 0 or > MaxQty * 10) return Bad("Check the stock of the sizes.");
        }
        if (sizes.GroupBy(s => s.Size.ToLower()).FirstOrDefault(g => g.Count() > 1) is { } twice) return Bad($"Size {twice.First().Size} is there twice.");
        var (branch, wrong) = await BranchAsync(req.BranchId);
        if (req.Id == null && wrong != null) return Bad(wrong);

        var (item, problem) = await RetryAsync<StoreItem>(async () =>
        {
            var item = req.Id == null ? new StoreItem { BranchId = branch } : await _db.StoreItems.Include(i => i.Sizes).FirstOrDefaultAsync(i => i.Id == req.Id);
            if (item == null) return (null, "This item isn't in the store any more.");
            if (await _db.StoreItems.AnyAsync(i => i.Id != item.Id && i.BranchId == item.BranchId && i.Name.ToLower() == name.ToLower())) return (null, $"{name} is in the store already.");
            (item.Name, item.Category, item.Price, item.LowStock, item.ForSale, item.IsActive) = (name, req.Category, Math.Round(req.Price, 2), req.LowStock, req.ForSale, req.IsActive);
            foreach (var gone in item.Sizes.Where(s => sizes.All(r => r.Id != s.Id)).ToList())
            {
                if (await SizeUsedAsync(gone.Id)) return (null, $"Size {gone.Size} was sold or counted already, so it can't be removed. Switch it off instead.");
                _db.StoreMoves.RemoveRange(await _db.StoreMoves.Where(m => m.SizeId == gone.Id).ToListAsync());
                item.Sizes.Remove(gone);
                _db.StoreSizes.Remove(gone);
            }
            for (var i = 0; i < sizes.Count; i++)
            {
                var r = sizes[i];
                var size = r.Id == null ? null : item.Sizes.FirstOrDefault(s => s.Id == r.Id);
                if (r.Id != null && size == null) return (null, "A size was changed by someone else. Open the item again.");
                var added = size == null;
                if (size == null) item.Sizes.Add(size = new StoreSize { BranchId = item.BranchId, Item = item });
                (size.Size, size.Price, size.Cost, size.IsActive, size.SortOrder) = (r.Size, r.Price == null || Math.Round(r.Price.Value, 2) == item.Price ? null : Math.Round(r.Price.Value, 2), r.Cost, r.IsActive, i);
                if (added && r.Stock > 0) Store.Move(_db, size, StoreMove.Opening, r.Stock, me.Name);
            }
            if (req.Id == null) _db.StoreItems.Add(item);
            await _db.SaveChangesAsync();
            return (item, null);
        });
        if (item == null) return Bad(problem!);
        await Audit(req.Id == null ? "Created" : "Updated", "StoreItem", item.Id, $"Store item {item.Name}: {Store.Rs(item.Price)}, {item.Sizes.Count} size(s){(item.IsActive ? "" : ", switched off")}");
        return Ok(ItemDto(item, await WaitingBySizeAsync()));
    }

    /// <summary>DELETE items/{id} — only one that was never sold, bought or counted; others are switched off.</summary>
    [HttpDelete("items/{id:int}")]
    [Authorize(Roles = UserAccess.Admin)]
    public async Task<IActionResult> DeleteItem(int id)
    {
        var (me, no) = await RunnerAsync();
        if (me == null) return no!;
        var item = await _db.StoreItems.Include(i => i.Sizes).FirstOrDefaultAsync(i => i.Id == id) ?? throw new KeyNotFoundException("Item not found.");
        foreach (var s in item.Sizes) if (await SizeUsedAsync(s.Id)) return Bad($"{item.Name} was sold, bought or counted already. Switch it off instead.");
        if (await _db.StoreSets.Where(s => s.Lines.Any(l => l.ItemId == id)).Select(s => s.Name).FirstOrDefaultAsync() is { } set) return Bad($"{item.Name} is in the set {set}. Take it out of the set first.");
        var ids = item.Sizes.Select(s => s.Id).ToList();
        _db.StoreMoves.RemoveRange(await _db.StoreMoves.Where(m => ids.Contains(m.SizeId)).ToListAsync());
        _db.StoreItems.Remove(item);
        await _db.SaveChangesAsync();
        await Audit("Deleted", "StoreItem", id, $"Removed store item {item.Name}");
        return NoContent();
    }

    /// <summary>GET items/{id}/history — every change of its stock, newest first (at most 300).</summary>
    [HttpGet("items/{id:int}/history")]
    public async Task<IActionResult> History(int id)
    {
        var (me, no) = await RunnerAsync();
        if (me == null) return no!;
        var rows = await _db.StoreMoves.AsNoTracking().Include(m => m.Size).ThenInclude(s => s.Item).Where(m => m.Size.ItemId == id).OrderByDescending(m => m.Id).Take(300).ToListAsync();
        return Ok(rows.Select(MoveDto));
    }

    /// <summary>More than its first stock was entered for it.</summary>
    private async Task<bool> SizeUsedAsync(int sizeId) =>
        await _db.StoreMoves.AnyAsync(m => m.SizeId == sizeId && m.Kind != StoreMove.Opening) || await _db.StoreSaleLines.AnyAsync(l => l.SizeId == sizeId)
        || await _db.StorePurchaseLines.AnyAsync(l => l.SizeId == sizeId) || await _db.StoreSets.AnyAsync(s => s.Lines.Any(l => l.SizeId == sizeId));

    private async Task<Dictionary<int, int>> WaitingBySizeAsync() =>
        (await _db.StoreSaleLines.Where(l => l.Waiting > 0 && l.Sale.Status == StoreSale.Active).GroupBy(l => l.SizeId).Select(g => new { g.Key, n = g.Sum(l => l.Waiting) }).ToListAsync()).ToDictionary(g => g.Key, g => g.n);

    // ── Class sets ──

    [HttpGet("sets")]
    public async Task<IActionResult> Sets()
    {
        var (me, no) = await RunnerAsync();
        if (me == null) return no!;
        var sets = await _db.StoreSets.AsNoTracking().Include(s => s.Lines).Include(s => s.Classes).OrderBy(s => s.Name).ToListAsync();
        return Ok(sets.Select(s => new
        {
            s.Id, s.BranchId, s.Name, classIds = s.Classes.Select(c => c.ClassId), lines = s.Lines.OrderBy(l => l.Id).Select(l => new { l.ItemId, l.SizeId, l.Qty })
        }));
    }

    [HttpPost("sets")]
    [Authorize(Roles = UserAccess.Admin)]
    public async Task<IActionResult> SaveSet([FromBody] StoreSetRequest req)
    {
        var (me, no) = await RunnerAsync();
        if (me == null) return no!;
        if (Clean(req.Name) is not { } name) return Bad("Enter the name of the set.");
        var lines = req.Lines ?? new();
        if (lines.Count is 0 or > 100) return Bad("Add the things of the set.");
        if (lines.Any(l => l.Qty is < 1 or > 1000)) return Bad("Check how many of each thing.");
        var (branch, wrong) = await BranchAsync(req.BranchId);
        if (req.Id == null && wrong != null) return Bad(wrong);
        var set = req.Id == null ? new StoreSet { BranchId = branch } : await _db.StoreSets.Include(s => s.Lines).Include(s => s.Classes).FirstOrDefaultAsync(s => s.Id == req.Id) ?? throw new KeyNotFoundException("Set not found.");
        var ids = lines.Select(l => l.ItemId).Distinct().ToList();
        var items = await _db.StoreItems.AsNoTracking().Include(i => i.Sizes).Where(i => ids.Contains(i.Id) && i.BranchId == set.BranchId && i.ForSale).ToDictionaryAsync(i => i.Id);
        if (lines.Any(l => !items.TryGetValue(l.ItemId, out var i) || (l.SizeId != null && i.Sizes.All(s => s.Id != l.SizeId)))) return Bad("Something in the set isn't sold in this store. Take it out.");
        if (await _db.StoreSets.AnyAsync(s => s.Id != set.Id && s.BranchId == set.BranchId && s.Name.ToLower() == name.ToLower())) return Bad($"There is already a set called {name}.");
        var classes = (req.ClassIds ?? new()).Distinct().ToList();
        classes = await _db.SchoolClasses.Where(c => classes.Contains(c.Id) && (set.BranchId == null || c.BranchId == set.BranchId)).Select(c => c.Id).ToListAsync();
        set.Name = name;
        set.Lines.Clear();
        set.Lines.AddRange(lines.Select(l => new StoreSetLine { ItemId = l.ItemId, SizeId = l.SizeId, Qty = l.Qty }));
        set.Classes.RemoveAll(c => !classes.Contains(c.ClassId));
        set.Classes.AddRange(classes.Where(c => set.Classes.All(x => x.ClassId != c)).Select(c => new StoreSetClass { ClassId = c }).ToList());
        if (set.Id == 0) _db.StoreSets.Add(set);
        await _db.SaveChangesAsync();
        return Ok(new { set.Id });
    }

    [HttpDelete("sets/{id:int}")]
    [Authorize(Roles = UserAccess.Admin)]
    public async Task<IActionResult> DeleteSet(int id)
    {
        var (me, no) = await RunnerAsync();
        if (me == null) return no!;
        _db.StoreSets.Remove(await _db.StoreSets.Include(s => s.Lines).Include(s => s.Classes).FirstOrDefaultAsync(s => s.Id == id) ?? throw new KeyNotFoundException("Set not found."));
        await _db.SaveChangesAsync();
        return NoContent();
    }

    // ── Import ──

    [HttpGet("import/template")]
    [Authorize(Roles = UserAccess.Admin)]
    public IActionResult ImportTemplate() => File(StoreImport.Template(), ExpensesController.Xlsx, "Store-items.xlsx");

    /// <summary>POST import/preview — multipart "file", optional "columns" (JSON: column → field) and "branchId": how it was read, and each row's problem.</summary>
    [HttpPost("import/preview")]
    [Authorize(Roles = UserAccess.Admin)]
    [RequestSizeLimit(12 * 1024 * 1024)]
    public async Task<IActionResult> ImportPreview(IFormFile? file, [FromForm] string? columns = null, [FromForm] int? branchId = null)
    {
        var (me, no) = await RunnerAsync();
        if (me == null) return no!;
        var (cols, rows, problem) = await ReadAsync(file, columns, _db.BranchFilter ?? branchId);
        if (problem != null) return Bad(problem);
        var good = rows.Where(r => r.Problem == null).ToList();
        return Ok(new
        {
            fields = StoreImport.Fields, columns = cols, total = rows.Count, good = good.Count, items = good.Select(r => r.Name!.ToLower()).Distinct().Count(), stock = good.Sum(r => r.Stock),
            rows = rows.Take(200).Select(r => new { row = r.Line, r.Name, r.Category, r.Size, r.Price, r.Cost, r.Stock, r.Problem }),
            problems = rows.Where(r => r.Problem != null).Take(200).Select(r => new { row = r.Line, name = r.Size.Length == 0 ? r.Name : $"{r.Name} ({r.Size})", r.Problem })
        });
    }

    [HttpPost("import")]
    [Authorize(Roles = UserAccess.Admin)]
    [RequestSizeLimit(12 * 1024 * 1024)]
    public async Task<IActionResult> Import(IFormFile? file, [FromForm] string? columns = null, [FromForm] int? branchId = null)
    {
        var (me, no) = await RunnerAsync();
        if (me == null) return no!;
        var (branch, wrong) = await BranchAsync(branchId);
        if (wrong != null) return Bad(wrong);
        var (_, rows, problem) = await ReadAsync(file, columns, branch);
        if (problem != null) return Bad(problem);
        var good = rows.Where(r => r.Problem == null).ToList();
        if (good.Count == 0) return Bad("There is no item to add in this file.");
        var (items, sizes) = await StoreImport.AddAsync(_db, good, branch, me.Name);
        await _db.SaveChangesAsync();
        await Audit("Created", "StoreItem", 0, $"Imported {items} store items ({sizes} lines) from {file!.FileName}; {rows.Count - good.Count} rows left out");
        return Ok(new { items, sizes, leftOut = rows.Count - good.Count });
    }

    private async Task<(List<ImportTable.Column> columns, List<StoreImport.Row> rows, string? problem)> ReadAsync(IFormFile? file, string? columns, int? branchId)
    {
        if (file == null || file.Length == 0) return (new(), new(), "Choose an Excel or CSV file.");
        Dictionary<int, string?>? chosen = null;
        try { if (Clean(columns) != null) chosen = JsonSerializer.Deserialize<Dictionary<int, string?>>(columns!); }
        catch (JsonException) { return (new(), new(), "Could not read the chosen columns."); }
        using var buffer = new MemoryStream();
        await file.CopyToAsync(buffer);
        buffer.Position = 0;
        return await StoreImport.ReadAsync(_db, buffer, chosen, branchId);
    }

    // ── Settings (head office) ──

    /// <summary>GET switch — Company Settings → School features.</summary>
    [HttpGet("switch")]
    [Authorize(Roles = UserAccess.Admin)]
    public async Task<IActionResult> GetSwitch() => Ok(new { enabled = (await _settings.GetAsync()).StoreEnabled });

    [HttpPut("switch")]
    [HeadOfficeOnly]   // shared by every branch
    [Authorize(Roles = UserAccess.Admin)]
    public async Task<IActionResult> SaveSwitch([FromBody] LibrarySwitchRequest req)
    {
        var s = await _settings.GetAsync();
        (s.StoreEnabled, s.UpdatedAt) = (req.Enabled, DateTime.UtcNow);
        await _db.SaveChangesAsync();
        await Audit("Updated", "Store", 0, $"School store {(req.Enabled ? "on" : "off")}");
        return await GetSwitch();
    }

    /// <summary>GET settings — the staff logins, and which of them run the store.</summary>
    [HttpGet("settings")]
    [HeadOfficeOnly]
    [Authorize(Roles = UserAccess.Admin)]
    public async Task<IActionResult> GetSettings()
    {
        var chosen = await _db.StoreStaff.Select(x => x.UserId).ToListAsync();
        var logins = await StaffLogins().Select(u => new { u.Id, u.Username, u.Email }).ToListAsync();
        var names = (await _db.Employees.AsNoTracking().Where(e => e.IsActive).Select(e => new { e.Email, e.Name }).ToListAsync())
            .Where(e => !string.IsNullOrEmpty(e.Email)).GroupBy(e => e.Email.ToLower()).ToDictionary(g => g.Key, g => g.First().Name);
        return Ok(new { staff = logins.Select(u => new { userId = u.Id, name = names.GetValueOrDefault((u.Email ?? "").ToLower()) ?? u.Username, chosen = chosen.Contains(u.Id) }).OrderBy(u => u.name) });
    }

    [HttpPut("settings")]
    [HeadOfficeOnly]
    [Authorize(Roles = UserAccess.Admin)]
    public async Task<IActionResult> SaveSettings([FromBody] StoreSettingsRequest req)
    {
        var wanted = (req.StaffUserIds ?? new()).Distinct().ToList();
        var valid = await StaffLogins().Where(u => wanted.Contains(u.Id)).Select(u => u.Id).ToListAsync();
        var now = await _db.StoreStaff.ToListAsync();
        _db.StoreStaff.RemoveRange(now.Where(x => !valid.Contains(x.UserId)));
        _db.StoreStaff.AddRange(valid.Where(id => now.All(x => x.UserId != id)).Select(id => new StoreStaff { UserId = id }));
        await _db.SaveChangesAsync();
        await Audit("Updated", "Store", 0, $"School store: {valid.Count} staff may sell and add stock");
        return await GetSettings();
    }

    private IQueryable<User> StaffLogins() => _db.Users.Where(u => u.IsActive && u.Role != UserAccess.Admin && u.Role != SchoolViewer.ParentRole);

    /// <summary>The branch new things go to: the one this request is limited to, else the one chosen (needed when the school has branches).</summary>
    private async Task<(int? branch, string? problem)> BranchAsync(int? asked)
    {
        if (_db.BranchFilter != null) return (_db.BranchFilter, null);
        var ids = await _db.Branches.Select(b => b.Id).ToListAsync();
        if (ids.Count == 0) return (null, null);
        return asked is { } id && ids.Contains(id) ? (id, null) : (null, "Choose the branch.");
    }

    private static object ItemDto(StoreItem i, IReadOnlyDictionary<int, int> waiting) => new
    {
        i.Id, i.BranchId, i.Name, i.Category, i.Price, i.LowStock, i.ForSale, i.IsActive,
        sizes = i.Sizes.OrderBy(s => s.SortOrder).ThenBy(s => s.Id).Select(s => new
        {
            s.Id, s.Size, ownPrice = s.Price, price = s.Price ?? i.Price, s.Cost, s.Stock, s.IsActive, waiting = waiting.GetValueOrDefault(s.Id), low = i.LowStock > 0 && s.Stock <= i.LowStock
        })
    };

    private static object MoveDto(StoreMove m) => new
        { m.Id, date = Ymd(m.Date), m.Kind, item = m.Size.FullName, size = m.Size.Size, m.Qty, m.StockAfter, m.Party, m.Note, m.ByName, m.SaleId, m.PurchaseId };
}

public class StoreItemRequest
{
    public int? Id { get; set; }
    public int? BranchId { get; set; }
    [StringLength(100)] public string? Name { get; set; }
    public string Category { get; set; } = StoreItem.Other;
    public decimal Price { get; set; }
    public int LowStock { get; set; }
    public bool ForSale { get; set; } = true;
    public bool IsActive { get; set; } = true;
    public List<StoreSizeRequest>? Sizes { get; set; }
}

public class StoreSizeRequest
{
    public int? Id { get; set; }
    [StringLength(30)] public string Size { get; set; } = "";
    public decimal? Price { get; set; }
    public decimal? Cost { get; set; }
    /// <summary>On the shelf now; only read for a new size.</summary>
    public int Stock { get; set; }
    public bool IsActive { get; set; } = true;
}

public class StoreSetRequest
{
    public int? Id { get; set; }
    public int? BranchId { get; set; }
    [StringLength(100)] public string? Name { get; set; }
    public List<int>? ClassIds { get; set; }
    public List<StoreSetLineRequest>? Lines { get; set; }
}
public class StoreSetLineRequest { public int ItemId { get; set; } public int? SizeId { get; set; } public int Qty { get; set; } = 1; }
public class StoreSettingsRequest { public List<int>? StaffUserIds { get; set; } }
