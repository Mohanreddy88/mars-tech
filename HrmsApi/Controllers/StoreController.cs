using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using HrmsApi.Data;
using HrmsApi.Hubs;
using HrmsApi.Models;
using HrmsApi.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace HrmsApi.Controllers;

/// <summary>
/// School store (India, off until switched on). Admins and the staff the school chose (<see cref="Store.LoadUserAsync"/>) sell and add
/// stock; items, prices, discounts and cancelling are for admins. This file: selling. Items, sets, import: StoreController.Items.cs.
/// Stock in, school use, count and reports: StoreController.Stock.cs and StoreController.Reports.cs.
/// </summary>
[ApiController]
[Route("api/school/store")]
[Authorize]
[RequiresSchoolFeatures]
[RequiresIndia]
[BranchAdminAllowed]   // school groups: every branch has its own items and stock
public partial class StoreController : ControllerBase
{
    private const decimal MaxAmount = 1_000_000;
    private const int MaxQty = 10_000;

    private readonly HrmsDbContext _db;
    private readonly ICompanySettingsService _settings;
    private readonly IAuditService _audit;
    private readonly IPushService _push;
    private readonly IChatNotifier _live;
    private readonly IMediaStore _media;

    public StoreController(HrmsDbContext db, ICompanySettingsService settings, IAuditService audit, IPushService push, IChatNotifier live, IMediaStore media)
    {
        _db = db; _settings = settings; _audit = audit; _push = push; _live = live; _media = media;
    }

    // ── The page ──

    /// <summary>GET overview — counts and choices of the store page.</summary>
    [HttpGet("overview")]
    public async Task<IActionResult> Overview()
    {
        var (me, no) = await RunnerAsync();
        if (me == null) return no!;
        var today = SchoolClock.Today;
        var sold = _db.StoreSaleLines.Where(l => l.Date == today && l.Sale.Status == StoreSale.Active);
        return Ok(new
        {
            today = Ymd(today), isAdmin = me.IsAdmin,
            soldToday = await sold.SumAsync(l => (decimal?)(l.Qty * l.Price)) ?? 0,
            salesToday = await _db.StoreSales.CountAsync(s => s.Date == today && s.Status == StoreSale.Active),
            waiting = await _db.StoreSaleLines.Where(l => l.Waiting > 0 && l.Sale.Status == StoreSale.Active).SumAsync(l => (int?)l.Waiting) ?? 0,
            low = await LowSizes().CountAsync(),
            categories = StoreItem.Categories, methods = StorePayment.Methods, expenseMethods = MoneyEntry.Methods,
            classes = await _db.SchoolClasses.AsNoTracking().Where(c => c.IsActive).OrderBy(c => c.SortOrder).ThenBy(c => c.Name).Select(c => new { c.Id, c.Name, c.BranchId }).ToListAsync(),
            // Only when the branch has to be chosen
            branches = _db.BranchFilter != null ? new() : await _db.Branches.AsNoTracking().OrderBy(b => b.SortOrder).ThenBy(b => b.Name).Select(b => new BranchName(b.Id, b.Name)).ToListAsync()
        });
    }

    [HttpGet("people")]
    public async Task<IActionResult> People([FromQuery] string? q = null)
    {
        var (me, no) = await RunnerAsync();
        return me == null ? no! : Ok(await Library.PeopleAsync(_db, q));
    }

    /// <summary>GET buyer?kind=child|staff&amp;id= (or code= of a scanned ID card) — who it is, their class's sets, what they still wait for and bought before.</summary>
    [HttpGet("buyer")]
    public async Task<IActionResult> Buyer([FromQuery] string? kind = null, [FromQuery] int id = 0, [FromQuery] string? code = null)
    {
        var (me, no) = await RunnerAsync();
        if (me == null) return no!;
        if (code != null)
        {
            var (child, staff) = await Library.FindPersonAsync(_db, code);
            if (child == null && staff == null) return NotFound(new { message = "Nobody has this number." });
            (kind, id) = child != null ? (LibraryController.Child, child.Id) : (LibraryController.StaffKind, staff!.Id);
        }
        var who = await WhoAsync(kind, id);
        if (who == null) return NotFound(new { message = "Nobody found." });
        var (sid, eid) = Ids(kind!, id);
        var sales = await Sales().AsNoTracking().Where(s => s.StudentId == sid && s.EmployeeId == eid && s.Status == StoreSale.Active).OrderByDescending(s => s.Id).Take(10).ToListAsync();
        return Ok(new
        {
            kind, id, name = who.Name, detail = who.Detail, branchId = who.BranchId,
            setIds = who.ClassId == null ? new() : await _db.StoreSets.Where(s => s.Classes.Any(c => c.ClassId == who.ClassId)).OrderBy(s => s.Name).Select(s => s.Id).ToListAsync(),
            sales = sales.Select(SaleDto)
        });
    }

    // ── Selling ──

    /// <summary>
    /// POST sales — things for a child or a staff member: paid now (one or more ways), or for a child added to the fees as an ordinary
    /// invoice. What is out of stock is sold as "to be given". Sent twice with the same key = one sale.
    /// </summary>
    [HttpPost("sales")]
    public async Task<IActionResult> Sell([FromBody] StoreSaleRequest req)
    {
        var (me, no) = await RunnerAsync();
        if (me == null) return no!;
        var key = Clean(req.Key);
        var again = false;
        var (sale, problem) = await RetryAsync<StoreSale>(async () =>
        {
            if (key != null && await Sales().FirstOrDefaultAsync(s => s.ClientKey == key) is { } before) { again = true; return (before, null); }
            var who = await WhoAsync(req.Kind, req.PersonId);
            if (who == null) return (null, "Choose who it is for.");
            var (sid, eid) = Ids(req.Kind, req.PersonId);
            var sale = new StoreSale
            {
                Date = SchoolClock.Today, StudentId = sid, EmployeeId = eid, PersonName = who.Name, ClassName = sid == null ? null : who.ClassName, Note = Clean(req.Note), ClientKey = key, CreatedByName = me.Name
            };
            if (await AddLinesAsync(me, sale, req.Lines, sid == null ? null : who.BranchId, sid != null) is { } wrong) return (null, wrong);
            sale.Total = sale.Lines.Sum(l => l.Amount);
            if (req.Total != null && Math.Round(req.Total.Value, 2) != sale.Total) return (null, $"A price changed a moment ago. The total is now {Store.Rs(sale.Total)}: check it and save again.");
            var branch = sale.BranchId == null ? null : await _db.Branches.AsNoTracking().FirstOrDefaultAsync(b => b.Id == sale.BranchId);
            sale.SaleNo = await new BranchNumbers.Counter(_db.StoreSales.IgnoreQueryFilters().Select(s => s.SaleNo)).TakeAsync($"{BranchNumbers.Code(branch)}STR-{sale.Date:yyyyMM}-");
            if (req.ToFees)
            {
                if (sid == null) return (null, "Staff pay at the store. Only a child's things can be added to the fees.");
                if (sale.Total > 0) sale.Invoice = await NewInvoiceAsync(sale, sid.Value, me.Name);
            }
            else
            {
                var money = (req.Money ?? new()).Where(m => m.Amount != 0).ToList();
                foreach (var m in money)
                {
                    if (m.Amount < 0) return (null, "Amounts can't be negative.");
                    if (!StorePayment.Methods.Contains(m.Method)) return (null, "Choose how it was paid.");
                    sale.Payments.Add(Payment(sale, Math.Round(m.Amount, 2), m.Method!, m.Reference, me.Name));
                }
                var paid = sale.Payments.Sum(p => p.Amount);
                if (paid != sale.Total) return (null, $"The money entered ({Store.Rs(paid)}) isn't the same as the total ({Store.Rs(sale.Total)}).");
            }
            _db.StoreSales.Add(sale);
            await _db.SaveChangesAsync();
            return (sale, null);
        });
        if (sale == null) return Bad(problem!);
        if (again) return Ok(SaleDto(sale));
        if (sale.Payments.Count > 0) await DayBook.SyncAsync(_db, true);
        await TellLowAsync(sale.Lines.Select(l => l.SizeId));
        if (sale.Invoice is { } inv)
            await SchoolAlerts.SendAsync(_db, _push, _live, await SchoolParticipants.ParentUserIdsAsync(_db, sale.StudentId!.Value), $"School store: {sale.PersonName}",
                $"{Names(sale.Lines)}. Invoice {inv.InvoiceNo}: {Store.Rs(inv.Total)} due by {inv.DueDate:d MMM yyyy}.", "school_fees", "/parent/fees", "fees", new { studentId = sale.StudentId });
        await Audit("Created", "StoreSale", sale.Id, $"Store sale {sale.SaleNo} to {sale.PersonName}: {Store.Rs(sale.Total)}{(sale.Invoice != null ? $", added to the fees ({sale.Invoice.InvoiceNo})" : "")}");
        return Ok(SaleDto(await SaleAsync(sale.Id)));
    }

    /// <summary>GET sales?from=&amp;to=&amp;q=&amp;show=all|fees|cancelled — newest first (at most 300), with the total of all found.</summary>
    [HttpGet("sales")]
    public async Task<IActionResult> SaleList([FromQuery] DateTime? from = null, [FromQuery] DateTime? to = null, [FromQuery] string? q = null, [FromQuery] string show = "all")
    {
        var (me, no) = await RunnerAsync();
        if (me == null) return no!;
        var sales = _db.StoreSales.AsNoTracking();
        if (from != null) sales = sales.Where(s => s.Date >= from.Value.Date);
        if (to != null) sales = sales.Where(s => s.Date <= to.Value.Date);
        if (show == "fees") sales = sales.Where(s => s.InvoiceId != null);
        sales = show == "cancelled" ? sales.Where(s => s.Status == StoreSale.Cancelled) : show == "fees" ? sales.Where(s => s.Status == StoreSale.Active) : sales;
        if (Clean(q)?.ToLower() is { } t)
            sales = sales.Where(s => s.PersonName.ToLower().Contains(t) || s.SaleNo.ToLower().Contains(t) || (s.ClassName != null && s.ClassName.ToLower() == t) || s.Lines.Any(l => l.ItemName.ToLower().Contains(t)));
        var count = await sales.CountAsync();
        var total = await sales.Where(s => s.Status == StoreSale.Active).SumAsync(s => (decimal?)s.Total) ?? 0;
        var ids = await sales.OrderByDescending(s => s.Id).Take(300).Select(s => s.Id).ToListAsync();
        var rows = await Sales().AsNoTracking().Where(s => ids.Contains(s.Id)).OrderByDescending(s => s.Id).ToListAsync();
        return Ok(new { count, total, rows = rows.Select(SaleDto) });
    }

    [HttpGet("sales/{id:int}")]
    public async Task<IActionResult> Sale(int id)
    {
        var (me, no) = await RunnerAsync();
        return me == null ? no! : Ok(SaleDto(await SaleAsync(id)));
    }

    /// <summary>
    /// POST sales/{id}/return — things brought back, and what is taken instead (another size). The difference is paid or given back at the
    /// store; when the sale is on the fees the invoice changes, and only what was paid on it already is given back in money.
    /// </summary>
    [HttpPost("sales/{id:int}/return")]
    public async Task<IActionResult> Return(int id, [FromBody] StoreReturnRequest req)
    {
        var (me, no) = await RunnerAsync();
        if (me == null) return no!;
        var back = (req.Lines ?? new()).Where(l => l.Qty != 0 || l.NotGiven != 0).ToList();
        if (back.Count == 0) return Bad("Choose what is brought back.");
        if (back.GroupBy(l => l.LineId).Any(g => g.Count() > 1)) return Bad("One thing is on the list twice.");
        decimal money = 0;
        string words = "";
        var (sale, problem) = await RetryAsync<StoreSale>(async () =>
        {
            var sale = await SaleAsync(id);
            if (sale.Status != StoreSale.Active) return (null, "This sale was cancelled.");
            var today = SchoolClock.Today;
            var (added, invoiceLines) = (new List<StoreSaleLine>(), new List<(string Text, decimal Amount)>());
            foreach (var r in back)
            {
                var l = sale.Lines.FirstOrDefault(x => x.Id == r.LineId && x.Qty > 0);
                if (l == null) return (null, "This isn't on the sale. Open it again.");
                if (r.Qty < 0 || r.NotGiven < 0) return (null, "Enter how many are brought back.");
                if (r.Qty > Kept(sale, l) - l.Waiting) return (null, $"{sale.PersonName} has only {Kept(sale, l) - l.Waiting} of {l.ItemName}.");
                if (r.NotGiven > l.Waiting) return (null, $"Only {l.Waiting} of {l.ItemName} are still to be given.");
                l.Waiting -= r.NotGiven;
                if (r.Qty > 0)
                {
                    Store.Move(_db, l.Size, StoreMove.Return, r.Qty, me.Name, sale.PersonName, Clean(req.Reason)).Sale = sale;
                    if (r.Damaged) Store.Move(_db, l.Size, StoreMove.Damaged, -r.Qty, me.Name, null, Cut($"Brought back damaged by {sale.PersonName}", 300)).Sale = sale;
                }
                var line = new StoreSaleLine { SizeId = l.SizeId, Size = l.Size, ItemName = l.ItemName, Qty = -(r.Qty + r.NotGiven), Price = l.Price, Cost = l.Cost, Date = today, ReturnOf = l, ByName = me.Name };
                added.Add(line);
                invoiceLines.Add(($"Returned: {l.ItemName}{Times(-line.Qty)}", line.Amount));
            }
            sale.Lines.AddRange(added);
            var before = sale.Lines.Count;
            if (req.NewLines is { Count: > 0 })
            {
                if (await AddLinesAsync(me, sale, req.NewLines, sale.BranchId, true) is { } wrong) return (null, wrong);
                invoiceLines.AddRange(sale.Lines.Skip(before).Select(l => (l.ItemName + Times(l.Qty), l.Amount)));
            }
            var difference = invoiceLines.Sum(l => l.Amount);
            if (req.Difference != null && Math.Round(req.Difference.Value, 2) != difference) return (null, $"A price changed a moment ago. The difference is now {Store.Rs(difference)}: check it and save again.");
            sale.Total += difference;
            sale.Version++;
            money = difference;
            if (sale.Invoice is { } inv)
            {
                if (inv.Status == FeeInvoice.Void) return (null, "The invoice of this sale was cancelled. Cancel the sale instead.");
                var left = inv.Total + difference;
                money = Math.Min(0, left - inv.AmountPaid);   // paid already: that part is handed back
                var order = inv.Lines.Select(l => l.SortOrder).DefaultIfEmpty(0).Max();
                if (money < 0) invoiceLines.Add(("Money given back at the store", -money));
                foreach (var (text, amount) in invoiceLines) inv.Lines.Add(new FeeInvoiceLine { Description = Cut(text, 150), Amount = amount, SortOrder = ++order });
                inv.Recalculate();
                if (inv.Total == 0 && inv.AmountPaid == 0) (inv.Status, inv.VoidReason) = (FeeInvoice.Void, "Everything was returned to the school store");
            }
            if (money != 0)
            {
                if (!StorePayment.Methods.Contains(req.Method)) return (null, money > 0 ? $"Choose how the difference of {Store.Rs(money)} was paid." : $"Choose how {Store.Rs(-money)} was given back.");
                sale.Payments.Add(Payment(sale, money, req.Method!, req.Reference, me.Name));
            }
            words = string.Join(", ", invoiceLines.Select(l => l.Text));
            await _db.SaveChangesAsync();
            return (sale, null);
        });
        if (sale == null) return Bad(problem!);
        if (money != 0) await DayBook.SyncAsync(_db, true);
        await TellLowAsync(sale.Lines.Where(l => l.ReturnOfId == null).Select(l => l.SizeId));
        await Audit("Updated", "StoreSale", id, $"Store sale {sale.SaleNo} ({sale.PersonName}): {words}{(money == 0 ? "" : money > 0 ? $"; {Store.Rs(money)} more paid" : $"; {Store.Rs(-money)} given back")}");
        return Ok(new { sale = SaleDto(await SaleAsync(id)), money });
    }

    /// <summary>POST sales/{id}/cancel — entered by mistake: the things go back on the shelf, the money leaves the day book, the invoice is void.</summary>
    [HttpPost("sales/{id:int}/cancel")]
    [Authorize(Roles = UserAccess.Admin)]
    public async Task<IActionResult> CancelSale(int id, [FromBody] MoneyReasonRequest req)
    {
        var (me, no) = await RunnerAsync();
        if (me == null) return no!;
        if (Clean(req.Reason) is not { } reason) return Bad("Say why it is cancelled.");
        var (sale, problem) = await RetryAsync<StoreSale>(async () =>
        {
            var sale = await SaleAsync(id);
            if (sale.Status != StoreSale.Active) return (null, "This sale is cancelled already.");
            if (sale.Invoice is { } inv && inv.Status != FeeInvoice.Void)
            {
                if (inv.Payments.Count > 0) return (null, $"Invoice {inv.InvoiceNo} is paid, fully or partly. Use \"Return or exchange\", so the money is given back.");
                (inv.Status, inv.VoidReason) = (FeeInvoice.Void, Cut($"Store sale cancelled: {reason}", 300));
            }
            foreach (var l in sale.Lines.Where(l => l.Qty > 0).ToList())
            {
                var given = Kept(sale, l) - l.Waiting;
                if (given > 0) Store.Move(_db, l.Size, StoreMove.Cancelled, given, me.Name, sale.PersonName, Cut($"Sale {sale.SaleNo} cancelled: {reason}", 300)).Sale = sale;
                l.Waiting = 0;
            }
            foreach (var p in sale.Payments) p.Status = StoreSale.Cancelled;
            (sale.Status, sale.CancelReason, sale.CancelledAt, sale.CancelledByName) = (StoreSale.Cancelled, reason, DateTime.UtcNow, me.Name);
            sale.Version++;
            await _db.SaveChangesAsync();
            return (sale, null);
        });
        if (sale == null) return Bad(problem!);
        if (sale.Payments.Count > 0) await DayBook.SyncAsync(_db, true);
        await Audit("Updated", "StoreSale", id, $"Cancelled store sale {sale.SaleNo} to {sale.PersonName} ({Store.Rs(sale.Total)}): {reason}");
        return Ok(SaleDto(await SaleAsync(id)));
    }

    /// <summary>GET sales/{id}/receipt?format=a5|thermal — for the store, and for the parents of the child.</summary>
    [HttpGet("sales/{id:int}/receipt")]
    public async Task<IActionResult> Receipt(int id, [FromQuery] string format = "a5")
    {
        if (await OffAsync() is { } off) return off;
        var me = await SchoolViewer.LoadAsync(_db, User);
        if (me == null) return Unauthorized();
        if (!me.IsParent && await Store.LoadUserAsync(_db, User) == null) return Forbid();
        var sale = await SaleAsync(id);
        if (me.IsParent && (sale.StudentId == null || !me.ChildIds.Contains(sale.StudentId.Value) || sale.Status != StoreSale.Active)) return Forbid();
        return File(StorePdf.Receipt(await ExpensesController.HeaderAsync(_db, _settings, sale.BranchId), sale, format), "application/pdf", $"Store-{sale.SaleNo}.pdf");
    }

    // ── To be given ──

    /// <summary>GET waiting — paid for but not given yet, oldest first, with what is in stock now.</summary>
    [HttpGet("waiting")]
    public async Task<IActionResult> Waiting()
    {
        var (me, no) = await RunnerAsync();
        if (me == null) return no!;
        var rows = await _db.StoreSaleLines.AsNoTracking().Where(l => l.Waiting > 0 && l.Sale.Status == StoreSale.Active).OrderBy(l => l.Id)
            .Select(l => new { l.Id, l.SaleId, l.Sale.SaleNo, l.SizeId, item = l.ItemName, person = l.Sale.PersonName, className = l.Sale.ClassName, l.Date, qty = l.Waiting, stock = l.Size.Stock }).ToListAsync();
        return Ok(rows.Select(l => new { l.Id, l.SaleId, l.SaleNo, l.SizeId, l.item, l.person, l.className, date = Ymd(l.Date), l.qty, l.stock }));
    }

    /// <summary>POST waiting/{lineId}/give — it is handed over now.</summary>
    [HttpPost("waiting/{lineId:int}/give")]
    public async Task<IActionResult> Give(int lineId, [FromBody] StoreGiveRequest req)
    {
        var (me, no) = await RunnerAsync();
        if (me == null) return no!;
        var (line, problem) = await RetryAsync<StoreSaleLine>(async () =>
        {
            var l = await _db.StoreSaleLines.Include(x => x.Sale).Include(x => x.Size).ThenInclude(s => s.Item).FirstOrDefaultAsync(x => x.Id == lineId);
            if (l == null || l.Waiting == 0 || l.Sale.Status != StoreSale.Active) return (null, "This is given already.");
            if (req.Qty < 1 || req.Qty > l.Waiting) return (null, $"Enter 1 to {l.Waiting}.");
            if (l.Size.Stock < req.Qty) return (null, l.Size.Stock == 0 ? $"{l.ItemName} is still out of stock." : $"Only {l.Size.Stock} of {l.ItemName} are left.");
            l.Waiting -= req.Qty;
            l.Sale.Version++;
            l.Cost ??= l.Size.Cost;
            Store.Move(_db, l.Size, StoreMove.Sold, -req.Qty, me.Name, l.Sale.PersonName).Sale = l.Sale;
            await _db.SaveChangesAsync();
            return (l, null);
        });
        if (line == null) return Bad(problem!);
        await TellLowAsync(new[] { line.SizeId });
        return Ok(SaleDto(await SaleAsync(line.SaleId)));
    }

    // ── Parents ──

    /// <summary>GET child/{id} — a parent's own child: what was bought and what is still to be given.</summary>
    [HttpGet("child/{studentId:int}")]
    public async Task<IActionResult> ChildSales(int studentId)
    {
        if (await OffAsync() is { } off) return off;
        var me = await SchoolViewer.LoadAsync(_db, User);
        if (me == null) return Unauthorized();
        if (!me.ChildIds.Contains(studentId) && !me.IsAdmin) return Forbid();
        var sales = await Sales().AsNoTracking().Where(s => s.StudentId == studentId && s.Status == StoreSale.Active).OrderByDescending(s => s.Id).Take(100).ToListAsync();
        return Ok(sales.Select(SaleDto));
    }

    // ── Shared ──

    /// <summary>The store is switched off: the page says so.</summary>
    private async Task<IActionResult?> OffAsync() =>
        (await _settings.GetAsync()).StoreEnabled ? null : BadRequest(new { message = "The school store is switched off (Company Settings → School features)." });

    /// <summary>The store staff or admin, or the answer to send back.</summary>
    private async Task<(SchoolViewer? me, IActionResult? no)> RunnerAsync()
    {
        if (await OffAsync() is { } off) return (null, off);
        var me = await Store.LoadUserAsync(_db, User);
        return me == null ? (null, Forbid()) : (me, null);
    }

    /// <summary>
    /// Does <paramref name="work"/> again from the start when someone else sold the same thing or took the same number at the same moment.
    /// It must load everything itself; notices and the audit come after it, so they are never repeated.
    /// </summary>
    private async Task<(T? done, string? problem)> RetryAsync<T>(Func<Task<(T?, string?)>> work) where T : class
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                var (done, problem) = await work();
                if (done == null) _db.ChangeTracker.Clear();   // nothing half-done is saved later with the audit
                return (done, problem);
            }
            // (a deadlock comes wrapped in an InvalidOperationException)
            catch (Exception e) when (attempt < 10 && (e is DbUpdateException || e is InvalidOperationException { InnerException: DbUpdateException }))
            {
                _db.ChangeTracker.Clear();
                await Task.Delay(Random.Shared.Next(10, 40 * attempt));
            }
        }
    }

    /// <summary>Adds new things to a sale and takes what is given now from the stock. Gives the reason when it can't.</summary>
    private async Task<string?> AddLinesAsync(SchoolViewer me, StoreSale sale, List<StoreLineRequest>? lines, int? branchId, bool checkBranch)
    {
        lines = (lines ?? new()).Where(l => l.Qty != 0).ToList();
        if (lines.Count == 0) return "Add what is sold.";
        if (lines.Count > 100) return "At most 100 things on one sale.";
        var ids = lines.Select(l => l.SizeId).Distinct().ToList();
        var sizes = await _db.StoreSizes.Include(s => s.Item).Where(s => ids.Contains(s.Id)).ToDictionaryAsync(s => s.Id);
        foreach (var r in lines)
        {
            if (!sizes.TryGetValue(r.SizeId, out var size) || !size.IsActive || !size.Item.IsActive || !size.Item.ForSale) return "Something on the list isn't sold any more. Take it off.";
            if (checkBranch && size.BranchId != branchId) return $"{size.FullName} belongs to another branch's store.";
            if (size.BranchId != sizes[ids[0]].BranchId) return "The things on the list are from different branches.";
            if (r.Qty is < 1 or > MaxQty) return $"Check how many of {size.FullName}.";
            if (r.Waiting < 0 || r.Waiting > r.Qty) return $"Check how many of {size.FullName} are given later.";
            var now = r.Qty - r.Waiting;
            if (now > size.Stock) return $"{(size.Stock == 0 ? $"{size.FullName} is out of stock" : $"Only {size.Stock} of {size.FullName} are left")}. Mark the rest as \"to be given\".";
            var price = size.SellPrice;
            if (r.Price != null && Math.Round(r.Price.Value, 2) is var own && own != price)
            {
                if (!me.IsAdmin) return $"The price of {size.FullName} is {Store.Rs(price)}. Only the office can give it for less.";
                if (own < 0 || own > price) return $"The price of {size.FullName} can only be lowered from {Store.Rs(price)}.";
                price = own;
            }
            sale.BranchId = size.BranchId;
            sale.Lines.Add(new StoreSaleLine
            {
                SizeId = size.Id, Size = size, ItemName = size.FullName, Qty = r.Qty, Waiting = r.Waiting, Price = price, FullPrice = price == size.SellPrice ? null : size.SellPrice, Cost = size.Cost,
                Date = SchoolClock.Today, ByName = me.Name
            });
            if (now > 0) Store.Move(_db, size, StoreMove.Sold, -now, me.Name, sale.PersonName).Sale = sale;
        }
        return null;
    }

    private async Task<FeeInvoice> NewInvoiceAsync(StoreSale sale, int studentId, string by)
    {
        var (today, now) = (sale.Date, DateTime.UtcNow);
        var code = BranchNumbers.Code(await BranchNumbers.OfStudentAsync(_db, studentId));
        var inv = new FeeInvoice
        {
            InvoiceNo = await new BranchNumbers.Counter(_db.FeeInvoices.IgnoreQueryFilters().Select(i => i.InvoiceNo)).TakeAsync($"{code}INV-{today:yyyyMM}-"),
            StudentId = studentId, Year = today.Year, Month = today.Month, IssueDate = today, DueDate = today.AddDays(7), CreatedByName = by, Category = FeeCategory.Store, Title = "School store",
            SentAt = now, LastSentAt = now, SendCount = 1,
            Lines = sale.Lines.Select((l, i) => new FeeInvoiceLine { Description = Cut(l.ItemName + Times(l.Qty), 150), Amount = l.Amount, SortOrder = i }).ToList()
        };
        inv.Recalculate();
        return inv;
    }

    private static StorePayment Payment(StoreSale sale, decimal amount, string method, string? reference, string by) =>
        new() { BranchId = sale.BranchId, Date = SchoolClock.Today, Amount = amount, Method = method, Reference = method == "Cash" ? null : Clean(reference), ByName = by };

    /// <summary>A size that fell to its low number just now: the office hears about it once, until it is filled up again.</summary>
    private async Task TellLowAsync(IEnumerable<int> sizeIds)
    {
        var ids = sizeIds.Distinct().ToList();
        var low = await _db.StoreSizes.AsNoTracking().Include(s => s.Item).Where(s => ids.Contains(s.Id) && s.Item.LowStock > 0 && s.Stock <= s.Item.LowStock).ToListAsync();
        if (low.Count == 0) return;
        var fell = new List<StoreSize>();
        foreach (var s in low)
        {
            // The last change says what was there before it: only the fall past the number counts
            var last = await _db.StoreMoves.AsNoTracking().Where(m => m.SizeId == s.Id).OrderByDescending(m => m.Id).FirstOrDefaultAsync();
            if (last is { Qty: < 0 } && last.StockAfter == s.Stock && last.StockAfter - last.Qty > s.Item.LowStock) fell.Add(s);
        }
        foreach (var g in fell.GroupBy(s => s.BranchId))
        {
            var admins = (await Transport.OfficeAsync(_db)).Where(a => a.BranchId == null || a.BranchId == g.Key).Select(a => a.Id).ToList();
            await SchoolAlerts.SendAsync(_db, _push, _live, admins, g.Count() == 1 ? $"School store: {g.First().FullName} is low" : "School store: some items are low",
                string.Join(", ", g.Select(s => $"{s.FullName}: {s.Stock} left")), "school_store", "/school/store?tab=items&show=low", "store", new { });
        }
    }

    private IQueryable<StoreSize> LowSizes() => _db.StoreSizes.Where(s => s.IsActive && s.Item.IsActive && s.Item.LowStock > 0 && s.Stock <= s.Item.LowStock);

    private IQueryable<StoreSale> Sales() => _db.StoreSales.Include(s => s.Lines).ThenInclude(l => l.Size).ThenInclude(s => s.Item).Include(s => s.Payments)
        .Include(s => s.Invoice).ThenInclude(i => i!.Lines).Include(s => s.Invoice).ThenInclude(i => i!.Payments).AsSplitQuery();
    private async Task<StoreSale> SaleAsync(int id) => await Sales().FirstOrDefaultAsync(s => s.Id == id) ?? throw new KeyNotFoundException("Sale not found.");

    /// <summary>How many of a sold line weren't brought back (given or still to be given).</summary>
    private static int Kept(StoreSale sale, StoreSaleLine l) => l.Qty + sale.Lines.Where(x => x.ReturnOfId == l.Id && l.Id != 0).Sum(x => x.Qty);

    private sealed record Who(string Name, string Detail, int? BranchId, int? ClassId, string? ClassName);

    private async Task<Who?> WhoAsync(string? kind, int id)
    {
        if (kind == LibraryController.Child)
            return await _db.Students.AsNoTracking().Where(s => s.Id == id && s.IsActive).Select(s => new { s.FullName, s.BranchId, s.ClassId, cls = s.Class != null ? s.Class.Name : null, s.AdmissionNo }).FirstOrDefaultAsync() is { } s
                ? new(s.FullName, (s.cls ?? "No class") + (s.AdmissionNo != null ? " · " + s.AdmissionNo : ""), s.BranchId, s.ClassId, s.cls) : null;
        return kind == LibraryController.StaffKind && await Library.Staff(_db).AsNoTracking().Where(e => e.Id == id).Select(e => new { e.Name, e.BranchId, e.EmployeeCode }).FirstOrDefaultAsync() is { } e
            ? new(e.Name, "Staff · " + e.EmployeeCode, e.BranchId, null, null) : null;
    }

    private static (int? studentId, int? employeeId) Ids(string kind, int id) => kind == LibraryController.Child ? (id, null) : (null, id);

    private static object SaleDto(StoreSale s) => new
    {
        s.Id, s.SaleNo, s.BranchId, date = Ymd(s.Date), kind = s.ClassName == null && s.StudentId == null ? "staff" : "child", person = s.PersonName, s.ClassName, s.Total, s.Note, s.Status,
        s.CancelReason, s.CancelledByName, byName = s.CreatedByName, s.CreatedAt,
        lines = s.Lines.Where(l => l.Qty > 0).OrderBy(l => l.Id).Select(l => new { l.Id, l.SizeId, name = l.ItemName, l.Qty, l.Price, l.FullPrice, l.Waiting, returned = l.Qty - Kept(s, l), date = Ymd(l.Date) }),
        returns = s.Lines.Where(l => l.Qty < 0).OrderBy(l => l.Id).Select(l => new { l.Id, name = l.ItemName, qty = -l.Qty, amount = -l.Amount, date = Ymd(l.Date), l.ByName }),
        payments = s.Payments.OrderBy(p => p.Id).Select(p => new { p.Id, date = Ymd(p.Date), p.Amount, p.Method, p.Reference, p.ByName }),
        invoice = s.Invoice == null ? null : new { s.Invoice.Id, s.Invoice.InvoiceNo, s.Invoice.Status, s.Invoice.Total, paid = s.Invoice.AmountPaid, s.Invoice.Balance }
    };

    private static string Names(IEnumerable<StoreSaleLine> lines)
    {
        var names = lines.Select(l => l.ItemName + Times(l.Qty)).ToList();
        return string.Join(", ", names.Take(4)) + (names.Count > 4 ? $" and {names.Count - 4} more" : "");
    }

    private static string Times(int qty) => qty == 1 ? "" : $" × {qty}";
    private static string Cut(string s, int max) => s.Length <= max ? s : s[..max];
    private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
    private static string Ymd(DateTime d) => d.ToString("yyyy-MM-dd");
    private BadRequestObjectResult Bad(string message) => BadRequest(new { message });
    private sealed record BranchName(int Id, string Name);

    private Task Audit(string action, string type, int id, string text) =>
        _audit.LogAsync(action, type, id.ToString(), text, User.Identity?.Name ?? "unknown",
            int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var uid) ? uid : null, null, null, HttpContext.Connection.RemoteIpAddress?.ToString());
}

public class StoreLineRequest
{
    public int SizeId { get; set; }
    public int Qty { get; set; }
    /// <summary>Of these, how many are given later (out of stock).</summary>
    public int Waiting { get; set; }
    /// <summary>A lower price for one (admins); null = the usual price.</summary>
    public decimal? Price { get; set; }
}

public class StoreMoneyRequest
{
    public string? Method { get; set; }
    public decimal Amount { get; set; }
    [StringLength(100)] public string? Reference { get; set; }
}

public class StoreSaleRequest
{
    /// <summary>"child" or "staff".</summary>
    public string Kind { get; set; } = LibraryController.Child;
    public int PersonId { get; set; }
    public List<StoreLineRequest>? Lines { get; set; }
    public bool ToFees { get; set; }
    public List<StoreMoneyRequest>? Money { get; set; }
    /// <summary>The total the page showed; refused when a price changed since.</summary>
    public decimal? Total { get; set; }
    [StringLength(300)] public string? Note { get; set; }
    [StringLength(40)] public string? Key { get; set; }
}

public class StoreReturnRequest
{
    public List<StoreReturnLine>? Lines { get; set; }
    public List<StoreLineRequest>? NewLines { get; set; }
    /// <summary>What the page showed: + to pay, − to give back.</summary>
    public decimal? Difference { get; set; }
    public string? Method { get; set; }
    [StringLength(100)] public string? Reference { get; set; }
    [StringLength(300)] public string? Reason { get; set; }
}

public class StoreReturnLine
{
    public int LineId { get; set; }
    /// <summary>Brought back.</summary>
    public int Qty { get; set; }
    /// <summary>Of what is still to be given: not wanted any more.</summary>
    public int NotGiven { get; set; }
    /// <summary>Can't be sold again: it doesn't go back on the shelf.</summary>
    public bool Damaged { get; set; }
}

public class StoreGiveRequest { public int Qty { get; set; } = 1; }
