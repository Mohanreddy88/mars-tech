using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using HrmsApi.Data;
using HrmsApi.Models;
using HrmsApi.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace HrmsApi.Controllers;

/// <summary>
/// The day book (India, admins): one page per day of a cash box (one per branch), closing a day with the cash counted, and
/// money in and out by month. Lines come from <see cref="DayBook"/>.
/// </summary>
[ApiController]
[Route("api/school/day-book")]
[Authorize(Roles = UserAccess.Admin)]
[RequiresSchoolFeatures]
[RequiresIndia]
[BranchAdminAllowed]
public class DayBookController : ControllerBase
{
    private readonly HrmsDbContext _db;
    private readonly ICompanySettingsService _settings;
    private readonly IAuditService _audit;

    public DayBookController(HrmsDbContext db, ICompanySettingsService settings, IAuditService audit)
    {
        _db = db; _settings = settings; _audit = audit;
    }

    // ── A day ──

    /// <summary>GET ?date=&amp;branchId= — the day (default: today, or the next day when today is closed). Head office of a group: one branch at a time.</summary>
    [HttpGet]
    public async Task<IActionResult> Day([FromQuery] DateTime? date = null, [FromQuery] int? branchId = null)
    {
        await DayBook.SyncAsync(_db);
        var (box, branches) = await BoxAsync(branchId);
        var start = await _db.DayBookStarts.AsNoTracking().FirstOrDefaultAsync(s => s.BranchId == box);
        var today = SchoolClock.Today;
        if (start == null) return Ok(new { today = Ymd(today), branchId = box, branches, started = false });

        var d = await LoadAsync(start, date);
        var closes = await _db.DayBookCloses.AsNoTracking().Where(c => c.BranchId == box && c.ReopenedAt == null).OrderByDescending(c => c.Date).Take(10).ToListAsync();
        var cheques = await _db.FeeCheques.AsNoTracking().Where(c => c.Status == FeeCheque.Pending && (box == null || c.Student.BranchId == box))
            .GroupBy(_ => 1).Select(g => new { count = g.Count(), total = g.Sum(c => c.Amount) }).FirstOrDefaultAsync();
        return Ok(new
        {
            today = Ymd(today), branchId = box, branches, started = true, date = Ymd(d.Date), latest = Ymd(d.Latest),
            startDate = Ymd(start.StartDate), startCash = start.OpeningCash, canChangeStart = closes.Count == 0, closedUntil = d.ClosedUntil == null ? null : Ymd(d.ClosedUntil.Value),
            opening = d.Opening, cashIn = d.CashIn, cashOut = d.CashOut, cash = d.Cash,
            moneyIn = d.In.Sum(l => l.Amount), moneyOut = -d.Out.Sum(l => l.Amount),
            methods = d.Methods.Select(m => new { method = m.Method, moneyIn = m.In, moneyOut = m.Out }),
            linesIn = d.In.Select(LineDto), linesOut = d.Out.Select(LineDto), moves = d.Moves.Select(LineDto),
            closing = d.Close == null ? null : new
            {
                expected = d.Close.ExpectedCash, counted = d.Close.CountedCash, d.Close.Difference, d.Close.Reason, byName = d.Close.ClosedByName, at = d.Close.ClosedAt,
                isLast = d.Close.Date == d.ClosedUntil
            },
            closings = closes.Select(c => new { date = Ymd(c.Date), counted = c.CountedCash, c.Difference, byName = c.ClosedByName }),
            chequesWaiting = new { count = cheques?.count ?? 0, total = cheques?.total ?? 0 },
            // Money the book can't place: said, never hidden
            refundsWithoutMethod = await RefundsWithoutMethodAsync(start),
            withoutBranch = branches.Count == 0 ? 0 : await _db.FeePayments.CountAsync(p => p.PaidOn >= start.StartDate && p.Invoice.Student.BranchId == null)
        });
    }

    /// <summary>PUT start — the first day and the cash that morning; until the first day is closed.</summary>
    [HttpPut("start")]
    public async Task<IActionResult> Start([FromBody] DayBookStartRequest req)
    {
        var (box, _) = await BoxAsync(req.BranchId, true);
        var today = SchoolClock.Today;
        var from = (req.StartDate ?? today).Date;
        if (from > today) return Bad("The first day can't be in the future.");
        if (from < today.AddYears(-1)) return Bad("Choose a day within the last 12 months.");
        if (req.OpeningCash is < 0 or > 100_000_000) return Bad("Enter the cash in the box that morning (0 if it was empty).");
        var by = await ByNameAsync();
        var problem = await DayBook.LockedAsync(_db, async () =>
        {
            if (await _db.DayBookCloses.AnyAsync(c => c.BranchId == box && c.ReopenedAt == null)) return "A day is closed already, so the first day can't change.";
            var s = await _db.DayBookStarts.FirstOrDefaultAsync(x => x.BranchId == box);
            if (s == null) _db.DayBookStarts.Add(s = new DayBookStart { BranchId = box });
            (s.StartDate, s.OpeningCash, s.SetByName, s.UpdatedAt) = (from, Math.Round(req.OpeningCash, 2), by, DateTime.UtcNow);
            await _db.SaveChangesAsync();
            await DayBook.SyncInsideAsync(_db, true);
            return null;
        });
        if (problem != null) return Bad(problem);
        await Audit("Updated", $"Day book starts on {from:dd-MM-yyyy} with {Rs(req.OpeningCash)} cash");
        return await Day(null, box);
    }

    /// <summary>POST close — the cash counted. The day and all before it are fixed; the next day opens with the counted cash.</summary>
    [HttpPost("close")]
    public async Task<IActionResult> Close([FromBody] DayBookCloseRequest req)
    {
        var (box, _) = await BoxAsync(req.BranchId, true);
        var start = await _db.DayBookStarts.AsNoTracking().FirstOrDefaultAsync(s => s.BranchId == box);
        if (start == null) return Bad("Start the day book first.");
        if (req.CountedCash is null or < 0 or > 100_000_000) return Bad("Enter the cash you counted.");
        var counted = Math.Round(req.CountedCash.Value, 2);
        var day = req.Date.Date;
        if (day > SchoolClock.Today) return Bad("This day hasn't come yet.");
        if (day < start.StartDate) return Bad("The day book starts later than this day.");
        var reason = string.IsNullOrWhiteSpace(req.Reason) ? null : req.Reason.Trim();
        var by = await ByNameAsync();
        var problem = await DayBook.LockedAsync(_db, async () =>
        {
            await DayBook.SyncInsideAsync(_db, true);
            var until = await DayBook.ClosedUntilAsync(_db, box);
            if (day <= until) return $"The day book is closed up to {until:d MMM yyyy} already.";
            var expected = (await LoadAsync(start, day)).Cash;
            // What the person saw while counting: a payment that came in meanwhile must not look like a shortage
            if (req.ExpectedCash != null && Math.Round(req.ExpectedCash.Value, 2) != expected)
                return $"The cash in the app changed to {Rs(expected)} while you were counting. Check the page and close the day again.";
            if (counted != expected && reason == null) return "The cash doesn't match. Write the reason.";
            _db.DayBookCloses.Add(new DayBookClose
            {
                BranchId = box, Date = day, ExpectedCash = expected, CountedCash = counted, Difference = counted - expected, Reason = reason, ClosedByName = by, ClosedAt = DateTime.UtcNow
            });
            await _db.SaveChangesAsync();
            return null;
        });
        if (problem != null) return Bad(problem);
        await Audit("Updated", $"Closed {day:dd-MM-yyyy}: {Rs(counted)} counted{(reason != null ? $" ({reason})" : "")}");
        return await Day(day, box);
    }

    /// <summary>POST reopen — the last closed day only, with a reason (head office).</summary>
    [HttpPost("reopen")]
    [HeadOfficeOnly]
    public async Task<IActionResult> Reopen([FromBody] DayBookReopenRequest req)
    {
        var (box, _) = await BoxAsync(req.BranchId, true);
        if (string.IsNullOrWhiteSpace(req.Reason)) return Bad("Write why the day is opened again.");
        var by = await ByNameAsync();
        var problem = await DayBook.LockedAsync(_db, async () =>
        {
            var last = await _db.DayBookCloses.Where(c => c.BranchId == box && c.ReopenedAt == null).OrderByDescending(c => c.Date).FirstOrDefaultAsync();
            if (last == null || last.Date != req.Date.Date) return last == null ? "No day is closed." : $"Only the last closed day ({last.Date:d MMM yyyy}) can be opened again.";
            (last.ReopenedAt, last.ReopenedByName, last.ReopenReason) = (DateTime.UtcNow, by, req.Reason.Trim());
            await _db.SaveChangesAsync();
            await DayBook.SyncInsideAsync(_db, true);
            return null;
        });
        if (problem != null) return Bad(problem);
        await Audit("Updated", $"Opened {req.Date:dd-MM-yyyy} again: {req.Reason.Trim()}");
        return await Day(req.Date, box);
    }

    [HttpGet("export")]
    public async Task<IActionResult> Export([FromQuery] DateTime? date, [FromQuery] int? branchId = null, [FromQuery] string format = "pdf")
    {
        await DayBook.SyncAsync(_db);
        var (box, _) = await BoxAsync(branchId);
        var start = await _db.DayBookStarts.AsNoTracking().FirstOrDefaultAsync(s => s.BranchId == box);
        if (start == null) return Bad("Start the day book first.");
        var d = await LoadAsync(start, date);
        string[] cols = { "Details", "Receipt / voucher", "Paid by", "Amount" };
        float[] widths = { 4f, 2f, 1.4f, 1.5f };
        MoneyTable Lines(string title, List<DayBookLine> lines, int sign) => new(title, cols, widths,
            lines.Select(l => new object?[] { Text(l), l.RefNo, l.Method, sign * l.Amount })
                .Append(new object?[] { "Total", null, null, sign * lines.Sum(l => l.Amount) }).ToList(), true);
        var cash = new List<object?[]>
        {
            new object?[] { "Opening cash", d.Opening }, new object?[] { "Cash in", d.CashIn }, new object?[] { "Cash out", -d.CashOut }, new object?[] { "Cash by the app", d.Cash }
        };
        if (d.Close != null)
        {
            cash.Add(new object?[] { $"Counted by {d.Close.ClosedByName}", d.Close.CountedCash });
            if (d.Close.Difference != 0) cash.Add(new object?[] { $"{(d.Close.Difference < 0 ? "Short" : "Extra")}: {d.Close.Reason}", d.Close.Difference });
        }
        var tables = new List<MoneyTable>
        {
            new("Cash box", new[] { "", "Amount" }, new[] { 4f, 1.5f }, cash),
            Lines("Money in", d.In, 1), Lines("Money out", d.Out, -1),
            new("By way of paying", new[] { "", "In", "Out" }, new[] { 4f, 1.5f, 1.5f }, d.Methods.Select(m => new object?[] { m.Method, m.In, m.Out }).ToList())
        };
        if (d.Moves.Count > 0) tables.Insert(3, new MoneyTable("Cash and bank", cols, widths, d.Moves.Select(l => new object?[] { Text(l), l.RefNo, l.Method, l.Amount }).ToList()));
        var sub = $"{d.Date:dddd, d MMMM yyyy}" + (d.Close == null ? "" : " (closed)");
        return format == "xlsx" ? File(MoneyPdf.Excel("Day book", sub, tables), ExpensesController.Xlsx, $"Day-book-{Ymd(d.Date)}.xlsx")
            : File(MoneyPdf.Pdf(await ExpensesController.HeaderAsync(_db, _settings, box), "Day book", sub, tables, false, true), "application/pdf", $"Day-book-{Ymd(d.Date)}.pdf");
    }

    private static string Text(DayBookLine l) => Names(l.Kind) + l.Title + (l.ForDate == null ? "" : $" [for {l.ForDate:dd-MM-yyyy}]");
    private static string Names(string kind) => kind switch { DayBookLine.Fees => "Fees: ", DayBookLine.Online => "Online fees: ", _ => "" };

    private sealed record DayData(DateTime Date, DateTime Latest, DateTime? ClosedUntil, decimal Opening, decimal CashIn, decimal CashOut, List<DayBookLine> In, List<DayBookLine> Out,
        List<DayBookLine> Moves, List<(string Method, decimal In, decimal Out)> Methods, DayBookClose? Close)
    {
        public decimal Cash => Opening + CashIn - CashOut;
    }

    private async Task<DayData> LoadAsync(DayBookStart start, DateTime? date)
    {
        var until = await DayBook.ClosedUntilAsync(_db, start.BranchId);
        var today = SchoolClock.Today;
        var latest = until >= today ? until.Value.AddDays(1) : today;   // what comes after closing today belongs to tomorrow
        var day = (date ?? today).Date;
        day = day > latest ? latest : day < start.StartDate ? start.StartDate : day;
        var lines = await _db.DayBookLines.AsNoTracking().Where(l => l.BranchId == start.BranchId && l.Date == day).OrderBy(l => l.Id).ToListAsync();
        var cash = lines.Where(l => l.Method == MoneyEntry.Cash).ToList();
        var real = lines.Where(l => l.Kind != DayBookLine.Transfer).ToList();
        return new DayData(day, latest, until, await DayBook.OpeningCashAsync(_db, start, day), cash.Where(l => l.Amount > 0).Sum(l => l.Amount), -cash.Where(l => l.Amount < 0).Sum(l => l.Amount),
            real.Where(l => l.Amount > 0).ToList(), real.Where(l => l.Amount < 0).ToList(), lines.Where(l => l.Kind == DayBookLine.Transfer).ToList(),
            real.GroupBy(l => l.Method).OrderBy(g => g.Key != MoneyEntry.Cash).ThenBy(g => g.Key)
                .Select(g => (g.Key, g.Where(l => l.Amount > 0).Sum(l => l.Amount), -g.Where(l => l.Amount < 0).Sum(l => l.Amount))).ToList(),
            await _db.DayBookCloses.AsNoTracking().FirstOrDefaultAsync(c => c.BranchId == start.BranchId && c.Date == day && c.ReopenedAt == null));
    }

    // ── Reports ──

    /// <summary>GET report?from=&amp;to=&amp;branchId= — by month, by type, by bus and (all branches) by branch. No branchId: every branch.</summary>
    [HttpGet("report")]
    public async Task<IActionResult> Report([FromQuery] DateTime from, [FromQuery] DateTime to, [FromQuery] int? branchId = null)
    {
        var (r, problem) = await ReportAsync(from, to, branchId);
        return problem != null ? Bad(problem) : Ok(r);
    }

    [HttpGet("report/export")]
    public async Task<IActionResult> ReportExport([FromQuery] DateTime from, [FromQuery] DateTime to, [FromQuery] int? branchId = null, [FromQuery] string format = "pdf")
    {
        var (r, problem) = await ReportAsync(from, to, branchId);
        if (r == null) return Bad(problem!);
        MoneyTable Sums(string title, string name, List<MoneySum> rows) => new(title, new[] { name, "Amount" }, new[] { 4f, 1.5f },
            rows.Select(x => new object?[] { x.Name, x.Amount }).Append(new object?[] { "Total", rows.Sum(x => x.Amount) }).ToList(), true);
        var tables = new List<MoneyTable>
        {
            new("Month by month", new[] { "Month", "Fees", "Other money in", "Expenses", "Deposits returned", "Left" }, new[] { 1.6f, 1.4f, 1.4f, 1.4f, 1.4f, 1.4f },
                r.Months.Append(r.Total).Select(m => new object?[] { m.Name, m.Fees, m.Other, m.Expenses, m.Refunds, m.Left }).ToList(), true),
            Sums("Expenses by type", "Type", r.ExpenseTypes)
        };
        if (r.IncomeTypes.Count > 0) tables.Add(Sums("Other money in by type", "Type", r.IncomeTypes));
        if (r.Buses.Count > 0) tables.Add(Sums("Expenses by bus", "Bus", r.Buses));
        if (r.Branches.Count > 0) tables.Add(new("By branch", new[] { "Branch", "Fees", "Other money in", "Expenses", "Deposits returned", "Left" }, new[] { 1.6f, 1.4f, 1.4f, 1.4f, 1.4f, 1.4f },
            r.Branches.Select(m => new object?[] { m.Name, m.Fees, m.Other, m.Expenses, m.Refunds, m.Left }).ToList()));
        var sub = $"{from:dd-MM-yyyy} to {to:dd-MM-yyyy}";
        return format == "xlsx" ? File(MoneyPdf.Excel("Money in and out", sub, tables), ExpensesController.Xlsx, "Money-in-and-out.xlsx")
            : File(MoneyPdf.Pdf(await ExpensesController.HeaderAsync(_db, _settings, _db.BranchFilter ?? branchId), "Money in and out", sub, tables, false), "application/pdf", "Money-in-and-out.pdf");
    }

    private async Task<(MoneyReport? report, string? problem)> ReportAsync(DateTime from, DateTime to, int? branchId)
    {
        (from, to) = (from.Date, to.Date);
        if (to < from) return (null, "The last day is before the first day.");
        if (to > from.AddMonths(36)) return (null, "Choose at most 3 years.");
        await DayBook.SyncAsync(_db);
        var lines = _db.DayBookLines.AsNoTracking().Where(l => l.Date >= from && l.Date <= to && l.Kind != DayBookLine.Transfer && (branchId == null || l.BranchId == branchId));
        var sums = (await lines.GroupBy(l => new { l.Date.Year, l.Date.Month, l.BranchId, l.Kind }).Select(g => new { g.Key.Year, g.Key.Month, g.Key.BranchId, g.Key.Kind, sum = g.Sum(l => l.Amount) }).ToListAsync())
            .Select(s => (Month: new DateTime(s.Year, s.Month, 1), s.BranchId, s.Kind, Sum: s.sum)).ToList();

        static MoneyRow Row(string name, IEnumerable<(DateTime Month, int? BranchId, string Kind, decimal Sum)> rows)
        {
            var by = rows.GroupBy(r => r.Kind).ToDictionary(g => g.Key, g => g.Sum(r => r.Sum));
            return new MoneyRow(name, by.GetValueOrDefault(DayBookLine.Fees) + by.GetValueOrDefault(DayBookLine.Online), by.GetValueOrDefault(DayBookLine.Income) + by.GetValueOrDefault(DayBookLine.Store),
                -by.GetValueOrDefault(DayBookLine.Expense), -by.GetValueOrDefault(DayBookLine.Refund));
        }

        var months = new List<MoneyRow>();
        for (var m = new DateTime(from.Year, from.Month, 1); m <= to; m = m.AddMonths(1))
            if (m <= SchoolClock.Today || sums.Any(s => s.Month == m)) months.Add(Row($"{m:MMM yyyy}", sums.Where(s => s.Month == m)));

        // Types and buses through the entry, so renaming a type or correcting an expense's type shows at once
        var typed = await (from l in lines where l.EntryId != null join m in _db.MoneyEntries.AsNoTracking() on l.EntryId equals m.Id
                           group l.Amount by new { l.Kind, m.TypeId, m.BusId } into g select new { g.Key.Kind, g.Key.TypeId, g.Key.BusId, sum = g.Sum() }).ToListAsync();
        var types = await _db.MoneyTypes.AsNoTracking().ToDictionaryAsync(t => t.Id, t => t.Name);
        var buses = await _db.TransportBuses.AsNoTracking().ToDictionaryAsync(b => b.Id, b => $"{b.Name} ({b.Number})");
        List<MoneySum> Sum(IEnumerable<(string Name, decimal Amount)> rows) =>
            rows.GroupBy(r => r.Name).Select(g => new MoneySum(g.Key, g.Sum(r => r.Amount))).Where(r => r.Amount != 0).OrderByDescending(r => r.Amount).ToList();

        var branches = _db.BranchFilter == null && branchId == null ? await _db.Branches.AsNoTracking().OrderBy(b => b.SortOrder).ThenBy(b => b.Name).ToListAsync() : new();
        var firstStart = await _db.DayBookStarts.AsNoTracking().Where(s => branchId == null || s.BranchId == branchId).MinAsync(s => (DateTime?)s.StartDate);
        var difference = await _db.DayBookCloses.AsNoTracking().Where(c => c.ReopenedAt == null && c.Date >= from && c.Date <= to && (branchId == null || c.BranchId == branchId)).SumAsync(c => (decimal?)c.Difference) ?? 0;
        return (new MoneyReport(months, Row("Total", sums),
            Sum(typed.Where(t => t.Kind == DayBookLine.Expense).Select(t => (types.GetValueOrDefault(t.TypeId ?? 0, "Other"), -t.sum))),
            Sum(typed.Where(t => t.Kind == DayBookLine.Income).Select(t => (types.GetValueOrDefault(t.TypeId ?? 0, "Other"), t.sum))
                .Append(("School store", sums.Where(s => s.Kind == DayBookLine.Store).Sum(s => s.Sum)))),
            Sum(typed.Where(t => t.Kind == DayBookLine.Expense && t.BusId != null).Select(t => (buses.GetValueOrDefault(t.BusId!.Value, "Bus"), -t.sum))),
            branches.Select(b => Row(b.Name, sums.Where(s => s.BranchId == b.Id))).ToList(), difference, firstStart == null ? null : Ymd(firstStart.Value)), null);
    }

    // ── Helpers ──

    /// <summary>The cash box asked for. Branch admins: their own; head office of a group: the one chosen, else the first.</summary>
    private async Task<(int? box, List<BranchName> branches)> BoxAsync(int? asked, bool mustChoose = false)
    {
        if (_db.BranchFilter != null) return (_db.BranchFilter, new());
        var branches = await _db.Branches.AsNoTracking().OrderBy(b => b.SortOrder).ThenBy(b => b.Name).Select(b => new BranchName(b.Id, b.Name)).ToListAsync();
        if (branches.Count == 0) return (null, branches);
        if (branches.Any(b => b.Id == asked)) return (asked, branches);
        if (mustChoose) throw new KeyNotFoundException("Choose the branch.");
        return (branches[0].Id, branches);
    }

    private sealed record BranchName(int Id, string Name);

    private async Task<int> RefundsWithoutMethodAsync(DayBookStart start)
    {
        var from = DateTime.SpecifyKind(start.StartDate, DateTimeKind.Utc) - SchoolClock.Offset;
        return await _db.StudentDeposits.CountAsync(d => d.Status == StudentDeposit.Refunded && d.RefundMethod == null && d.SettledAt >= from && (start.BranchId == null || d.Student.BranchId == start.BranchId));
    }

    private static object LineDto(DayBookLine l) => new
        { l.Id, l.Kind, l.Title, l.RefNo, l.Method, amount = Math.Abs(l.Amount), isIn = l.Amount > 0, l.EntryId, forDate = l.ForDate == null ? null : Ymd(l.ForDate.Value), l.ByName, l.CreatedAt };

    private static string Rs(decimal v) => Countries.For(Countries.IndiaCode).Money(v);
    private static string Ymd(DateTime d) => d.ToString("yyyy-MM-dd");
    private BadRequestObjectResult Bad(string message) => BadRequest(new { message });
    private async Task<string> ByNameAsync() => (await SchoolViewer.LoadAsync(_db, User))?.Name ?? User.Identity?.Name ?? "Office";

    private Task Audit(string action, string text) =>
        _audit.LogAsync(action, "DayBook", null, text, User.Identity?.Name ?? "unknown",
            int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var uid) ? uid : null, null, null, HttpContext.Connection.RemoteIpAddress?.ToString());
}

public sealed record MoneyRow(string Name, decimal Fees, decimal Other, decimal Expenses, decimal Refunds)
{
    public decimal Left => Fees + Other - Expenses - Refunds;
}
public sealed record MoneySum(string Name, decimal Amount);
public sealed record MoneyReport(List<MoneyRow> Months, MoneyRow Total, List<MoneySum> ExpenseTypes, List<MoneySum> IncomeTypes, List<MoneySum> Buses, List<MoneyRow> Branches,
    decimal CashDifference, string? StartDate);

public class DayBookStartRequest { public int? BranchId { get; set; } public DateTime? StartDate { get; set; } public decimal OpeningCash { get; set; } }

public class DayBookCloseRequest
{
    public int? BranchId { get; set; }
    public DateTime Date { get; set; }
    public decimal? CountedCash { get; set; }
    /// <summary>The app's cash the page showed; refused when it changed since.</summary>
    public decimal? ExpectedCash { get; set; }
    [StringLength(300)] public string? Reason { get; set; }
}

public class DayBookReopenRequest { public int? BranchId { get; set; } public DateTime Date { get; set; } [StringLength(300)] public string? Reason { get; set; } }
