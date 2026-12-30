using HrmsApi.Models;
using HrmsApi.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace HrmsApi.Controllers;

/// <summary>The store's reports, on the page and as PDF or Excel.</summary>
public partial class StoreController
{
    /// <summary>GET report/{kind}?from=&amp;to=&amp;format=json|pdf|xlsx — stock, low, waiting, days, items, classes, purchases, used, losses; profit (admins).</summary>
    [HttpGet("report/{kind}")]
    public async Task<IActionResult> Report(string kind, [FromQuery] DateTime? from = null, [FromQuery] DateTime? to = null, [FromQuery] string format = "json")
    {
        var (me, no) = await RunnerAsync();
        if (me == null) return no!;
        var today = SchoolClock.Today;
        var last = (to ?? today).Date;
        var first = (from ?? new DateTime(today.Year, today.Month, 1)).Date;
        if (first > last) return Bad("The first date is after the last date.");
        var dates = $"{first:dd-MM-yyyy} to {last:dd-MM-yyyy}";
        var now = $"{today:dd-MM-yyyy}";
        var sold = _db.StoreSaleLines.AsNoTracking().Where(l => l.Sale.Status == StoreSale.Active && l.Date >= first && l.Date <= last);
        const string nothingSold = "Nothing was sold in these dates.";
        switch (kind)
        {
            case "stock":
            {
                var rows = (await _db.StoreSizes.AsNoTracking().Include(s => s.Item).Where(s => s.Stock > 0 || (s.IsActive && s.Item.IsActive)).ToListAsync())
                    .OrderBy(s => Array.IndexOf(StoreItem.Categories, s.Item.Category)).ThenBy(s => s.Item.Name).ThenBy(s => s.SortOrder).ToList();
                return await TableAsync(new("", new[] { "Category", "Item", "In stock", "Selling price", "Cost of one", "Value at cost" }, new[] { 1.2f, 3f, 1f, 1.3f, 1.3f, 1.4f },
                    rows.Select(s => new object?[] { s.Item.Category, s.FullName, $"{s.Stock}", s.Item.ForSale ? s.SellPrice : null, s.Cost is { } c ? Math.Round(c, 2) : null, s.Cost is { } v ? Math.Round(v * s.Stock, 2) : null })
                        .Append(Total(6, (2, $"{rows.Sum(s => s.Stock)}"), (5, rows.Sum(s => Math.Round((s.Cost ?? 0) * s.Stock, 2))))).ToList(), true), "Store stock", now, format);
            }
            case "low":
            {
                var rows = (await LowSizes().AsNoTracking().Include(s => s.Item).ToListAsync()).OrderBy(s => s.Stock).ThenBy(s => s.Item.Name).ThenBy(s => s.SortOrder).ToList();
                var waiting = await WaitingBySizeAsync();
                return await TableAsync(new("", new[] { "Item", "In stock", "Low stock number", "To be given" }, new[] { 3f, 1f, 1.2f, 1f },
                    rows.Select(s => new object?[] { s.FullName, $"{s.Stock}", $"{s.Item.LowStock}", waiting.TryGetValue(s.Id, out var w) ? $"{w}" : "" }).ToList(), false, "Nothing is low."), "Low stock", now, format);
            }
            case "waiting":
            {
                var rows = (await _db.StoreSaleLines.AsNoTracking().Where(l => l.Waiting > 0 && l.Sale.Status == StoreSale.Active)
                    .Select(l => new { l.ItemName, l.Waiting, l.Size.Stock, l.Sale.PersonName, l.Sale.ClassName, l.Sale.SaleNo, l.Date }).ToListAsync()).OrderBy(l => l.ItemName).ThenBy(l => l.Date).ToList();
                return await TableAsync(new("", new[] { "Item", "Name", "Class", "To give", "In stock", "Sale", "Date" }, new[] { 2.4f, 2f, 1.1f, 0.8f, 0.8f, 1.7f, 1.1f },
                    rows.Select(l => new object?[] { l.ItemName, l.PersonName, l.ClassName ?? "Staff", $"{l.Waiting}", $"{l.Stock}", l.SaleNo, $"{l.Date:dd-MM-yyyy}" }).ToList(), false, "Everything is given."), "To be given", now, format);
            }
            case "days":
            {
                var lines = await sold.Select(l => new { l.Date, l.Qty, l.Price, l.SaleId }).ToListAsync();
                var money = (await _db.StorePayments.AsNoTracking().Where(p => p.Status == StoreSale.Active && p.Date >= first && p.Date <= last).Select(p => new { p.Date, p.Amount }).ToListAsync())
                    .GroupBy(p => p.Date).ToDictionary(g => g.Key, g => g.Sum(p => p.Amount));
                var rows = lines.GroupBy(l => l.Date).OrderBy(g => g.Key).Select(g => (Date: g.Key, Sales: g.Where(l => l.Qty > 0).Select(l => l.SaleId).Distinct().Count(),
                    Sold: g.Where(l => l.Qty > 0).Sum(l => l.Qty * l.Price), Back: -g.Where(l => l.Qty < 0).Sum(l => l.Qty * l.Price), Paid: money.GetValueOrDefault(g.Key))).ToList();
                return await TableAsync(new("", new[] { "Date", "Sales", "Sold", "Returned", "Paid at the store", "On the fees" }, new[] { 1.2f, 0.8f, 1.4f, 1.3f, 1.5f, 1.4f },
                    rows.Select(r => new object?[] { $"{r.Date:dd-MM-yyyy}", $"{r.Sales}", r.Sold, r.Back, r.Paid, r.Sold - r.Back - r.Paid })
                        .Append(Total(6, (1, $"{rows.Sum(r => r.Sales)}"), (2, rows.Sum(r => r.Sold)), (3, rows.Sum(r => r.Back)), (4, rows.Sum(r => r.Paid)), (5, rows.Sum(r => r.Sold - r.Back - r.Paid)))).ToList(), true, nothingSold),
                    "Store sales by day", dates, format, rows.Count == 0);
            }
            case "items":
            {
                var rows = (await sold.Select(l => new { l.ItemName, l.Qty, l.Price }).ToListAsync()).GroupBy(l => l.ItemName).OrderBy(g => g.Key)
                    .Select(g => (Name: g.Key, Sold: g.Where(l => l.Qty > 0).Sum(l => l.Qty), Back: -g.Where(l => l.Qty < 0).Sum(l => l.Qty), Amount: g.Sum(l => l.Qty * l.Price))).ToList();
                return await TableAsync(new("", new[] { "Item", "Sold", "Returned", "Amount" }, new[] { 3f, 0.9f, 0.9f, 1.4f },
                    rows.Select(r => new object?[] { r.Name, $"{r.Sold}", $"{r.Back}", r.Amount }).Append(Total(4, (1, $"{rows.Sum(r => r.Sold)}"), (2, $"{rows.Sum(r => r.Back)}"), (3, rows.Sum(r => r.Amount)))).ToList(), true, nothingSold),
                    "Store sales by item", dates, format, rows.Count == 0);
            }
            case "classes":
            {
                var order = await _db.SchoolClasses.AsNoTracking().OrderBy(c => c.SortOrder).ThenBy(c => c.Name).Select(c => c.Name).ToListAsync();
                var rows = (await sold.Select(l => new { l.Sale.ClassName, child = l.Sale.StudentId, l.SaleId, l.Sale.PersonName, l.Qty, l.Price }).ToListAsync()).GroupBy(l => l.ClassName ?? (l.child == null ? "Staff" : "No class"))
                    .OrderBy(g => order.IndexOf(g.Key) is var i && i < 0 ? int.MaxValue : i).ThenBy(g => g.Key)
                    .Select(g => (Name: g.Key, People: g.Select(l => (l.child, l.child == null ? l.PersonName : null)).Distinct().Count(), Amount: g.Sum(l => l.Qty * l.Price))).ToList();
                return await TableAsync(new("", new[] { "Class", "Bought something", "Amount" }, new[] { 2f, 1.2f, 1.4f },
                    rows.Select(r => new object?[] { r.Name, $"{r.People}", r.Amount }).Append(Total(3, (1, $"{rows.Sum(r => r.People)}"), (2, rows.Sum(r => r.Amount)))).ToList(), true, nothingSold), "Store sales by class", dates, format, rows.Count == 0);
            }
            case "purchases":
            {
                var rows = (await _db.StorePurchases.AsNoTracking().Include(p => p.Lines).Where(p => p.Status == StoreSale.Active && p.Date >= first && p.Date <= last).ToListAsync()).OrderBy(p => p.Supplier).ThenBy(p => p.Date).ToList();
                var bills = new MoneyTable("Bills", new[] { "Supplier", "Date", "Bill number", "Pieces", "Amount" }, new[] { 2.6f, 1.1f, 1.4f, 0.8f, 1.4f },
                    rows.Select(p => new object?[] { p.Supplier, $"{p.Date:dd-MM-yyyy}", p.BillNo, $"{p.Lines.Sum(l => l.Qty)}", p.Total }).Append(Total(5, (4, rows.Sum(p => p.Total)))).ToList(), true, "Nothing was bought in these dates.");
                return await TableAsync(bills, "Purchases by supplier", dates, format, rows.Count == 0);
            }
            case "profit":
            {
                if (!me.IsAdmin) return Forbid();
                var rows = (await sold.Select(l => new { l.ItemName, l.Qty, l.Price, l.Cost }).ToListAsync()).GroupBy(l => l.ItemName).OrderBy(g => g.Key)
                    .Select(g => (Name: g.Key, Qty: g.Sum(l => l.Qty), Amount: g.Sum(l => l.Qty * l.Price), Cost: g.All(l => l.Cost != null) ? Math.Round(g.Sum(l => l.Qty * l.Cost!.Value), 2) : (decimal?)null)).ToList();
                var known = rows.Where(r => r.Cost != null).ToList();
                return await TableAsync(new("", new[] { "Item", "Sold", "Amount", "Cost", "Profit" }, new[] { 3f, 0.8f, 1.4f, 1.4f, 1.4f },
                    rows.Select(r => new object?[] { r.Name, $"{r.Qty}", r.Amount, r.Cost, r.Amount - r.Cost })
                        .Append(new object?[] { known.Count == rows.Count ? "Total" : "Total (only items with a known cost)", null, known.Sum(r => r.Amount), known.Sum(r => r.Cost), known.Sum(r => r.Amount - r.Cost) }).ToList(), true, nothingSold),
                    "Profit per item", dates, format, rows.Count == 0);
            }
            case "used":
            {
                var rows = await MovesAsync(first, last, StoreMove.Used);
                return await TableAsync(new("", new[] { "Date", "Item", "Pieces", "Given to", "Note", "Cost" }, new[] { 1.1f, 2.4f, 0.8f, 1.8f, 2f, 1.2f },
                    rows.Select(m => new object?[] { $"{m.Date:dd-MM-yyyy}", m.Size.FullName, $"{-m.Qty}", m.Party, m.Note, Value(m) }).Append(Total(6, (2, $"{-rows.Sum(m => m.Qty)}"), (5, rows.Sum(m => Value(m) ?? 0)))).ToList(), true,
                    "The school used nothing in these dates."), "Used by the school", dates, format, rows.Count == 0);
            }
            case "losses":
            {
                var rows = (await MovesAsync(first, last, StoreMove.Damaged, StoreMove.Missing, StoreMove.Count)).Where(m => m.Qty != 0).ToList();
                return await TableAsync(new("", new[] { "Date", "What", "Item", "Pieces", "Reason", "By", "Cost" }, new[] { 1.1f, 1.2f, 2.2f, 0.8f, 2f, 1.4f, 1.2f },
                    rows.Select(m => new object?[] { $"{m.Date:dd-MM-yyyy}", m.Kind == StoreMove.Count ? "Stock count" : m.Kind, m.Size.FullName, $"{m.Qty:+0;-0}", m.Note, m.ByName, Value(m) })
                        .Append(Total(7, (3, $"{rows.Sum(m => m.Qty):+0;-0;0}"), (6, rows.Sum(m => Value(m) ?? 0)))).ToList(), true, "Nothing was damaged or missing in these dates."), "Damaged and missing", dates, format, rows.Count == 0);
            }
            default: return NotFound();
        }
    }

    /// <summary>What the pieces that went out cost the school (a count that found more is taken off).</summary>
    private static decimal? Value(StoreMove m) => m.Cost is { } c ? Math.Round(-m.Qty * c, 2) : null;

    private Task<List<StoreMove>> MovesAsync(DateTime first, DateTime last, params string[] kinds) =>
        _db.StoreMoves.AsNoTracking().Include(m => m.Size).ThenInclude(s => s.Item).Where(m => kinds.Contains(m.Kind) && m.Date >= first && m.Date <= last).OrderBy(m => m.Date).ThenBy(m => m.Id).ToListAsync();

    private static object?[] Total(int columns, params (int At, object Value)[] sums)
    {
        var row = new object?[columns];
        row[0] = "Total";
        foreach (var (at, value) in sums) row[at] = value;
        return row;
    }

    private async Task<IActionResult> TableAsync(MoneyTable table, string heading, string subtitle, string format, bool empty = false)
    {
        if (empty) table = table with { Rows = new(), Total = false };   // no total under nothing
        var name = heading.Replace(' ', '-');
        return format switch
        {
            "xlsx" => File(MoneyPdf.Excel(heading, subtitle, new[] { table }), ExpensesController.Xlsx, $"{name}.xlsx"),
            "pdf" => File(MoneyPdf.Pdf(await ExpensesController.HeaderAsync(_db, _settings, _db.BranchFilter), heading, subtitle, new[] { table }, table.Columns.Length > 6), "application/pdf", $"{name}.pdf"),
            _ => Ok(new { heading, subtitle, columns = table.Columns, rows = table.Rows, empty = table.Empty, total = table.Total })
        };
    }
}
