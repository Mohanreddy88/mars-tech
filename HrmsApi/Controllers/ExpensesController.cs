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
/// Expenses, other money in, and cash moved to / from the bank (India). Admins do everything; staff logins the school chose
/// (<see cref="Expenses.LoadUserAsync"/>) add expenses and see their own. The day's cash and the reports: DayBookController.
/// </summary>
[ApiController]
[Route("api/school/expenses")]
[Authorize]
[RequiresSchoolFeatures]
[RequiresIndia]
[BranchAdminAllowed]   // school groups: every branch has its own cash box
public class ExpensesController : ControllerBase
{
    private const int MaxRows = 500;
    private const decimal MaxAmount = 100_000_000;

    private readonly HrmsDbContext _db;
    private readonly ICompanySettingsService _settings;
    private readonly IAuditService _audit;
    private readonly IMediaStore _media;
    private readonly IPushService _push;
    private readonly IChatNotifier _live;

    public ExpensesController(HrmsDbContext db, ICompanySettingsService settings, IAuditService audit, IMediaStore media, IPushService push, IChatNotifier live)
    {
        _db = db; _settings = settings; _audit = audit; _media = media; _push = push; _live = live;
    }

    // ── The page ──

    /// <summary>GET options — the choices of the form, and what this login may do.</summary>
    [HttpGet("options")]
    public async Task<IActionResult> Options()
    {
        var me = await Expenses.LoadUserAsync(_db, User);
        if (me == null) return Forbid();
        var types = await Expenses.TypesAsync(_db);
        return Ok(new
        {
            today = Ymd(SchoolClock.Today), isAdmin = me.IsAdmin, methods = MoneyEntry.Methods,
            types = types.Where(t => me.IsAdmin || t.Kind == MoneyEntry.Expense).Select(TypeDto),
            buses = await _db.TransportBuses.AsNoTracking().OrderBy(b => b.Name).Select(b => new { b.Id, b.Name, b.Number, b.BranchId, b.IsActive }).ToListAsync(),
            branches = await BranchesAsync()
        });
    }

    /// <summary>
    /// GET ?kind=Expense|Income|Transfer&amp;from=&amp;to=&amp;typeId=&amp;method=&amp;busId=&amp;branchId=&amp;q= — newest first (at most 500), with the
    /// totals of everything found. Staff logins: their own expenses.
    /// </summary>
    [HttpGet]
    public async Task<IActionResult> List([FromQuery] MoneyQuery query)
    {
        var me = await Expenses.LoadUserAsync(_db, User);
        if (me == null) return Forbid();
        var q = Find(query, me);
        var live = q.Where(m => m.Status == MoneyEntry.Active);
        var byType = await live.Where(m => m.TypeId != null).GroupBy(m => m.TypeId).Select(g => new { typeId = g.Key, total = g.Sum(m => m.Amount) }).ToListAsync();
        var count = await q.CountAsync();
        var rows = await q.Include(m => m.Type).Include(m => m.Bus).OrderByDescending(m => m.Date).ThenByDescending(m => m.Id).Take(MaxRows).ToListAsync();
        var closed = await DayBook.ClosedUntilAsync(_db);
        return Ok(new
        {
            total = await live.SumAsync(m => (decimal?)m.Amount) ?? 0, count, shown = rows.Count,
            byType = byType.OrderByDescending(t => t.total), rows = rows.Select(m => Dto(m, closed))
        });
    }

    private IQueryable<MoneyEntry> Find(MoneyQuery query, SchoolViewer me)
    {
        var kind = me.IsAdmin ? query.Kind : MoneyEntry.Expense;
        var q = _db.MoneyEntries.AsNoTracking().AsQueryable();
        q = kind == "Transfer" ? q.Where(m => m.Kind == MoneyEntry.ToBank || m.Kind == MoneyEntry.FromBank) : q.Where(m => m.Kind == kind);
        if (!me.IsAdmin) q = q.Where(m => m.CreatedByUserId == me.UserId);
        if (query.From is { } from) q = q.Where(m => m.Date >= from.Date);
        if (query.To is { } to) q = q.Where(m => m.Date <= to.Date);
        if (query.TypeId != null) q = q.Where(m => m.TypeId == query.TypeId);
        if (!string.IsNullOrEmpty(query.Method)) q = q.Where(m => m.Method == query.Method);
        if (query.BusId != null) q = q.Where(m => m.BusId == query.BusId);
        if (query.BranchId != null) q = q.Where(m => m.BranchId == query.BranchId);
        var text = query.Q?.Trim().ToLower();
        if (!string.IsNullOrEmpty(text))
            q = q.Where(m => m.VoucherNo.ToLower().Contains(text) || (m.Party != null && m.Party.ToLower().Contains(text))
                             || (m.Note != null && m.Note.ToLower().Contains(text)) || (m.Reference != null && m.Reference.ToLower().Contains(text)));
        return q;
    }

    // ── Adding ──

    [HttpPost]
    public async Task<IActionResult> Add([FromBody] MoneyRequest req)
    {
        var me = await Expenses.LoadUserAsync(_db, User);
        if (me == null) return Forbid();
        var (entries, problem) = await SaveAsync(me, new() { req });
        return problem ?? Ok(Dto(entries[0], await DayBook.ClosedUntilAsync(_db)));
    }

    /// <summary>GET repeat?branchId= — last month's monthly bills (rent, internet…) not entered this month yet.</summary>
    [HttpGet("repeat")]
    [Authorize(Roles = UserAccess.Admin)]
    public async Task<IActionResult> Repeat([FromQuery] int? branchId = null)
    {
        var month = new DateTime(SchoolClock.Today.Year, SchoolClock.Today.Month, 1);
        var last = month.AddMonths(-1);
        var rows = await _db.MoneyEntries.AsNoTracking().Include(m => m.Type)
            .Where(m => m.Kind == MoneyEntry.Expense && m.Status == MoneyEntry.Active && m.Date >= last && m.Type!.Monthly && m.Type.IsActive
                        && (branchId == null || m.BranchId == branchId)).OrderBy(m => m.Type!.SortOrder).ThenBy(m => m.Id).ToListAsync();
        static string Who(MoneyEntry m) => $"{m.BranchId}|{m.TypeId}|{m.Party?.Trim().ToLower()}";
        var done = rows.Where(m => m.Date >= month).Select(Who).ToHashSet();
        return Ok(rows.Where(m => m.Date < month && !done.Contains(Who(m))).Select(m => new
            { m.Id, m.BranchId, m.TypeId, type = m.Type!.Name, m.Party, m.Amount, m.Method, m.Note, m.BusId, date = Ymd(m.Date) }));
    }

    /// <summary>POST many — the bills checked in "Repeat last month"; all are saved or none.</summary>
    [HttpPost("many")]
    [Authorize(Roles = UserAccess.Admin)]
    public async Task<IActionResult> AddMany([FromBody] List<MoneyRequest> list)
    {
        var me = await Expenses.LoadUserAsync(_db, User);
        if (me == null) return Forbid();
        if (list.Count is 0 or > 50) return Bad("Tick the bills to add.");
        var (entries, problem) = await SaveAsync(me, list);
        return problem ?? Ok(new { added = entries.Count, total = entries.Sum(m => m.Amount) });
    }

    private async Task<(List<MoneyEntry> entries, IActionResult? problem)> SaveAsync(SchoolViewer me, List<MoneyRequest> list)
    {
        var types = await Expenses.TypesAsync(_db);
        var closed = await DayBook.ClosedUntilAsync(_db);
        var entries = new List<MoneyEntry>();
        var codes = await _db.Branches.AsNoTracking().ToDictionaryAsync(b => b.Id, b => b);
        foreach (var r in list)
        {
            var which = list.Count > 1 ? $"{types.FirstOrDefault(t => t.Id == r.TypeId)?.Name}: " : "";
            IActionResult Wrong(string text, string field) => BadRequest(new { message = which + text, field });
            if (!MoneyEntry.Kinds.Contains(r.Kind)) return (entries, Bad("Choose what to add."));
            if (!me.IsAdmin && r.Kind != MoneyEntry.Expense) return (entries, Forbid());
            var move = r.Kind is MoneyEntry.ToBank or MoneyEntry.FromBank;
            var amount = Math.Round(r.Amount, 2);
            if (amount <= 0) return (entries, Wrong("Enter the amount.", "amount"));
            if (amount > MaxAmount) return (entries, Wrong("The amount is too large.", "amount"));
            var date = (r.Date ?? SchoolClock.Today).Date;
            if (date > SchoolClock.Today) return (entries, Wrong("The date can't be in the future.", "date"));
            if (date < SchoolClock.Today.AddYears(-2)) return (entries, Wrong("Check the date.", "date"));
            var branch = _db.BranchFilter ?? r.BranchId;
            if (_db.BranchFilter == null && codes.Count > 0 && (branch == null || !codes.ContainsKey(branch.Value))) return (entries, Wrong("Choose the branch.", "branchId"));
            if (codes.Count == 0) branch = null;
            if (closed.TryGetValue(branch ?? 0, out var until) && date <= until)
                return (entries, Wrong($"The day book is closed up to {until:d MMM yyyy}. Use a later date.", "date"));
            if (!move && !types.Any(t => t.Id == r.TypeId && t.Kind == r.Kind && t.IsActive))
                return (entries, Wrong(r.Kind == MoneyEntry.Expense ? "Choose what it was for." : "Choose where the money came from.", "typeId"));
            var method = move ? MoneyEntry.Cash : r.Method ?? "";
            if (!MoneyEntry.Methods.Contains(method)) return (entries, Wrong("Choose how it was paid.", "method"));
            var reference = Clean(r.Reference);
            if (method == "Cheque" && !IndiaSchool.IsValidChequeNo(reference)) return (entries, Wrong(IndiaSchool.ChequeNoError, "reference"));
            if (r.Kind == MoneyEntry.Expense && Clean(r.Party) == null) return (entries, Wrong("Enter who was paid.", "party"));
            if (r.BusId != null && !await _db.TransportBuses.AnyAsync(b => b.Id == r.BusId && (codes.Count == 0 || b.BranchId == branch)))
                return (entries, Wrong("Choose one of this branch's buses.", "busId"));
            entries.Add(new MoneyEntry
            {
                BranchId = branch, Kind = r.Kind, Date = date, TypeId = move ? null : r.TypeId, Amount = amount, Party = move ? null : Clean(r.Party), Method = method,
                Reference = reference, Note = Clean(r.Note), BusId = r.Kind == MoneyEntry.Expense ? r.BusId : null, CreatedByUserId = me.UserId, CreatedByName = me.Name
            });
        }
        for (var attempt = 1; ; attempt++)
        {
            var numbers = new BranchNumbers.Counter(_db.MoneyEntries.IgnoreQueryFilters().Select(m => m.VoucherNo));
            foreach (var m in entries)
                m.VoucherNo = await numbers.TakeAsync(BranchNumbers.Code(codes.GetValueOrDefault(m.BranchId ?? 0)) + Expenses.NumberPrefix(m.Kind, m.Date));
            _db.MoneyEntries.AddRange(entries);
            try { await _db.SaveChangesAsync(); break; }
            catch (DbUpdateException) when (attempt < 4)   // someone else took the same number at the same moment
            {
                foreach (var m in entries) { _db.Entry(m).State = EntityState.Detached; m.Id = 0; }
            }
        }
        await DayBook.SyncAsync(_db, true);
        var typeIds = entries.Select(m => m.TypeId).ToList();
        await _db.MoneyTypes.Where(t => typeIds.Contains(t.Id)).LoadAsync();
        var busIds = entries.Select(m => m.BusId).ToList();
        await _db.TransportBuses.Where(b => busIds.Contains(b.Id)).LoadAsync();
        foreach (var m in entries) await Audit("Created", m.Id, $"{Words(m)} {m.VoucherNo}: {Rs(m.Amount)}{(m.Party != null ? $" to / from {m.Party}" : "")} ({m.Method}), dated {m.Date:dd-MM-yyyy}");
        if (!me.IsAdmin) await TellAdminsAsync(me, entries);
        return (entries, null);
    }

    /// <summary>A staff login added a large expense: the head office and that branch's admins hear about it.</summary>
    private async Task TellAdminsAsync(SchoolViewer me, List<MoneyEntry> entries)
    {
        var from = (await _settings.GetAsync()).ExpenseNotifyFrom;
        if (from <= 0) return;
        foreach (var m in entries.Where(m => m.Amount >= from))
        {
            var admins = (await Transport.OfficeAsync(_db)).Where(a => a.BranchId == null || a.BranchId == m.BranchId).Select(a => a.Id).ToList();
            await SchoolAlerts.SendAsync(_db, _push, _live, admins, $"Expense of {Rs(m.Amount)} added",
                $"{me.Name}: {m.Type?.Name}, paid to {m.Party} ({m.Method}). Voucher {m.VoucherNo}.", "school_expense", "/school/expenses?tab=expenses", "expenses", new { m.Id });
        }
    }

    // ── One entry ──

    /// <summary>PUT {id} — type, name, bus and note. The money, date and method never change: cancel and enter it again.</summary>
    [HttpPut("{id:int}")]
    [Authorize(Roles = UserAccess.Admin)]
    public async Task<IActionResult> Update(int id, [FromBody] MoneyDetailsRequest req)
    {
        var m = await FindOneAsync(id);
        if (m.Status == MoneyEntry.Cancelled) return Bad("This entry is cancelled.");
        if (m.TypeId != null && req.TypeId != m.TypeId)
        {
            if (!await _db.MoneyTypes.AnyAsync(t => t.Id == req.TypeId && t.Kind == m.Kind && t.IsActive)) return Bad("Choose the type.");
            m.TypeId = req.TypeId;
        }
        if (m.Kind == MoneyEntry.Expense)
        {
            if (Clean(req.Party) == null) return Bad("Enter who was paid.");
            if (req.BusId != null && req.BusId != m.BusId && !await _db.TransportBuses.AnyAsync(b => b.Id == req.BusId && (m.BranchId == null || b.BranchId == m.BranchId)))
                return Bad("Choose one of this branch's buses.");
            m.BusId = req.BusId;
        }
        if (m.TypeId != null) m.Party = Clean(req.Party);
        m.Note = Clean(req.Note);
        await _db.SaveChangesAsync();
        await DayBook.SyncAsync(_db, true);
        await Audit("Updated", id, $"Changed the details of {m.VoucherNo}");
        return Ok(Dto(await FindOneAsync(id), await DayBook.ClosedUntilAsync(_db)));
    }

    [HttpPost("{id:int}/cancel")]
    [Authorize(Roles = UserAccess.Admin)]
    public async Task<IActionResult> Cancel(int id, [FromBody] MoneyReasonRequest req)
    {
        var m = await FindOneAsync(id);
        if (m.Status == MoneyEntry.Cancelled) return Bad("This entry is already cancelled.");
        if (Clean(req.Reason) == null) return Bad("Say why it is cancelled.");
        m.Status = MoneyEntry.Cancelled;
        m.CancelReason = Clean(req.Reason);
        m.CancelledAt = DateTime.UtcNow;
        m.CancelledByName = (await SchoolViewer.LoadAsync(_db, User))?.Name ?? "Office";
        await _db.SaveChangesAsync();
        await DayBook.SyncAsync(_db, true);
        await Audit("Updated", id, $"Cancelled {m.VoucherNo} ({Rs(m.Amount)}): {m.CancelReason}");
        return Ok(Dto(m, await DayBook.ClosedUntilAsync(_db)));
    }

    /// <summary>POST {id}/file (multipart "file") — the photo or PDF of the bill; replaces the earlier one.</summary>
    [HttpPost("{id:int}/file")]
    [RequestSizeLimit(MoneyEntry.MaxFileBytes + 1024 * 1024)]
    public async Task<IActionResult> AddFile(int id, IFormFile file, CancellationToken ct)
    {
        var (m, denied) = await MineAsync(id);
        if (denied != null) return denied;
        if (file == null || file.Length == 0) return Bad("Choose a photo or PDF.");
        if (file.Length > MoneyEntry.MaxFileBytes) return Bad("The file must be 10 MB or smaller.");
        var head = new byte[8];
        await using (var peek = file.OpenReadStream()) { _ = await peek.ReadAtLeastAsync(head, head.Length, false, ct); }
        var (type, ext) = HomeworkController.Detect(head);   // from the file's first bytes, never from its name
        if (type == null) return Bad("Attach a photo (JPG, PNG) or a PDF.");
        await using var stream = file.OpenReadStream();
        var (path, _) = await _media.SaveAsync($"{_media.CompanyFolder}/expenses/{id}", ext!, stream, MoneyEntry.MaxFileBytes, ct);
        var old = m!.StoragePath;
        (m.StoragePath, m.FileType, m.FileName) = (path, type, $"Bill-{m.VoucherNo}{ext}");
        try { await _db.SaveChangesAsync(ct); }
        catch { _media.Delete(path); throw; }
        if (old != null) _media.Delete(old);
        return Ok(Dto(m, await DayBook.ClosedUntilAsync(_db)));
    }

    [HttpGet("{id:int}/file")]
    public async Task<IActionResult> GetFile(int id)
    {
        var (m, denied) = await MineAsync(id);
        if (denied != null) return denied;
        var full = m!.StoragePath == null ? null : _media.FullPath(m.StoragePath);
        if (full == null) return NotFound(new { message = "There is no bill attached." });
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        return PhysicalFile(full, m.FileType!, m.FileName);
    }

    [HttpGet("{id:int}/voucher")]
    public async Task<IActionResult> Voucher(int id)
    {
        var (m, denied) = await MineAsync(id);
        if (denied != null) return denied;
        return File(MoneyPdf.Voucher(await HeaderAsync(_db, _settings, m!.BranchId), m), "application/pdf", $"Voucher-{m.VoucherNo}.pdf");
    }

    // ── Export ──

    [HttpGet("export")]
    public async Task<IActionResult> Export([FromQuery] MoneyQuery query, [FromQuery] string format = "pdf")
    {
        var me = await Expenses.LoadUserAsync(_db, User);
        if (me == null) return Forbid();
        var rows = await Find(query, me).Where(m => m.Status == MoneyEntry.Active).Include(m => m.Type).Include(m => m.Bus)
            .OrderBy(m => m.Date).ThenBy(m => m.Id).Take(20000).ToListAsync();
        var heading = !me.IsAdmin || query.Kind == MoneyEntry.Expense ? "Expenses" : query.Kind == MoneyEntry.Income ? "Other money in" : "Cash and bank";
        var table = new MoneyTable("", new[] { "Date", "Voucher", "Type", "Paid to / from", "Paid by", "Note", "Amount" }, new[] { 1f, 1.7f, 1.6f, 2f, 1.5f, 2.2f, 1.4f },
            rows.Select(m => new object?[]
            {
                $"{m.Date:dd-MM-yyyy}", m.VoucherNo, m.Type?.Name ?? Words(m), m.Party, m.TypeId == null ? m.Reference : m.Method + (m.Reference != null ? $" {m.Reference}" : ""),
                string.Join(". ", new[] { m.Bus?.Name, m.Note }.Where(v => v != null)), m.Amount
            }).Append(new object?[] { "Total", null, null, null, null, null, rows.Sum(m => m.Amount) }).ToList(), true);
        var dates = query.From == null && query.To == null ? null : $"{query.From?.ToString("dd-MM-yyyy") ?? "Start"} to {(query.To ?? SchoolClock.Today):dd-MM-yyyy}";
        return format == "xlsx"
            ? File(MoneyPdf.Excel(heading, dates, new[] { table }), Xlsx, $"{heading.Replace(' ', '-')}.xlsx")
            : File(MoneyPdf.Pdf(await HeaderAsync(_db, _settings, _db.BranchFilter ?? query.BranchId), heading, dates, new[] { table }, true), "application/pdf", $"{heading.Replace(' ', '-')}.pdf");
    }

    // ── Settings (head office) ──

    [HttpGet("settings")]
    [HeadOfficeOnly]
    [Authorize(Roles = UserAccess.Admin)]
    public async Task<IActionResult> GetSettings()
    {
        var chosen = await _db.ExpenseStaff.Select(x => x.UserId).ToListAsync();
        var logins = await StaffLogins().Select(u => new { u.Id, u.Username, u.Email }).ToListAsync();
        var names = (await _db.Employees.AsNoTracking().Where(e => e.IsActive).Select(e => new { e.Email, e.Name }).ToListAsync())
            .Where(e => !string.IsNullOrEmpty(e.Email)).GroupBy(e => e.Email.ToLower()).ToDictionary(g => g.Key, g => g.First().Name);
        return Ok(new
        {
            notifyFrom = (await _settings.GetAsync()).ExpenseNotifyFrom,
            staff = logins.Select(u => new { userId = u.Id, name = names.GetValueOrDefault((u.Email ?? "").ToLower()) ?? u.Username, chosen = chosen.Contains(u.Id) }).OrderBy(u => u.name),
            types = (await Expenses.TypesAsync(_db)).Select(TypeDto)
        });
    }

    [HttpPut("settings")]
    [HeadOfficeOnly]
    [Authorize(Roles = UserAccess.Admin)]
    public async Task<IActionResult> SaveSettings([FromBody] ExpenseSettingsRequest req)
    {
        if (req.NotifyFrom is < 0 or > MaxAmount) return Bad("Enter the amount, or 0 for no notices.");
        (await _settings.GetAsync()).ExpenseNotifyFrom = Math.Round(req.NotifyFrom, 2);
        var wanted = (req.StaffUserIds ?? new()).Distinct().ToList();
        var valid = await StaffLogins().Where(u => wanted.Contains(u.Id)).Select(u => u.Id).ToListAsync();
        var now = await _db.ExpenseStaff.ToListAsync();
        _db.ExpenseStaff.RemoveRange(now.Where(x => !valid.Contains(x.UserId)));
        _db.ExpenseStaff.AddRange(valid.Where(id => now.All(x => x.UserId != id)).Select(id => new ExpenseStaff { UserId = id }));
        await _db.SaveChangesAsync();
        await Audit("Updated", 0, $"Expenses: {valid.Count} staff allowed, notice from {Rs(req.NotifyFrom)}");
        return await GetSettings();
    }

    /// <summary>POST types — add (id null) or change one. A type already used keeps its entries; it can be switched off.</summary>
    [HttpPost("types")]
    [HeadOfficeOnly]
    [Authorize(Roles = UserAccess.Admin)]
    public async Task<IActionResult> SaveType([FromBody] MoneyTypeRequest req)
    {
        var name = Clean(req.Name);
        if (name == null) return Bad("Enter the name.");
        if (req.Kind is not (MoneyEntry.Expense or MoneyEntry.Income)) return Bad("Choose expense or money in.");
        var all = await Expenses.TypesAsync(_db);
        var t = req.Id == null ? new MoneyType { Kind = req.Kind, SortOrder = all.Where(x => x.Kind == req.Kind).Select(x => x.SortOrder).DefaultIfEmpty(0).Max() + 1 }
            : await _db.MoneyTypes.FirstOrDefaultAsync(x => x.Id == req.Id) ?? throw new KeyNotFoundException("Type not found.");
        if (all.Any(x => x.Id != t.Id && x.Kind == t.Kind && string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase))) return Bad($"There is already a type called {name}.");
        (t.Name, t.Monthly, t.IsActive) = (name, req.Monthly && t.Kind == MoneyEntry.Expense, req.IsActive);
        if (t.Id == 0) _db.MoneyTypes.Add(t);
        await _db.SaveChangesAsync();
        await Audit("Updated", t.Id, $"Type {name} saved{(t.IsActive ? "" : " (switched off)")}");
        return Ok(TypeDto(t));
    }

    // ── Shared ──

    internal const string Xlsx = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    internal static async Task<CompanySettings> HeaderAsync(HrmsDbContext db, ICompanySettingsService settings, int? branchId)
    {
        var branch = branchId == null ? null : await db.Branches.AsNoTracking().FirstOrDefaultAsync(b => b.Id == branchId);
        return (await settings.GetAsync()).ForBranch(branch);
    }

    private async Task<object> BranchesAsync() => _db.BranchFilter != null ? Array.Empty<object>()
        : await _db.Branches.AsNoTracking().OrderBy(b => b.SortOrder).ThenBy(b => b.Name).Select(b => new { b.Id, b.Name }).ToListAsync();

    private IQueryable<User> StaffLogins() => _db.Users.Where(u => u.IsActive && u.Role != UserAccess.Admin && u.Role != SchoolViewer.ParentRole);

    private async Task<MoneyEntry> FindOneAsync(int id) =>
        await _db.MoneyEntries.Include(m => m.Type).Include(m => m.Bus).FirstOrDefaultAsync(m => m.Id == id) ?? throw new KeyNotFoundException("Entry not found.");

    /// <summary>The entry, when this login may see it: admins (of its branch), or the staff member who added it.</summary>
    private async Task<(MoneyEntry? entry, IActionResult? denied)> MineAsync(int id)
    {
        var me = await Expenses.LoadUserAsync(_db, User);
        if (me == null) return (null, Forbid());
        var m = await FindOneAsync(id);
        return me.IsAdmin || m.CreatedByUserId == me.UserId ? (m, null) : (null, Forbid());
    }

    private static object TypeDto(MoneyType t) => new { t.Id, t.Kind, t.Name, t.Monthly, t.IsActive };

    private static object Dto(MoneyEntry m, IReadOnlyDictionary<int, DateTime> closed) => new
    {
        m.Id, m.BranchId, m.Kind, m.VoucherNo, date = Ymd(m.Date), m.TypeId, type = m.Type?.Name ?? Words(m), m.Amount, m.Party, m.Method, m.Reference, m.Note,
        m.BusId, busName = m.Bus?.Name, hasFile = m.StoragePath != null, m.Status, m.CancelReason, m.CancelledByName, m.CreatedByName, m.CreatedAt,
        dayClosed = closed.TryGetValue(m.BranchId ?? 0, out var until) && m.Date <= until
    };

    private static string Words(MoneyEntry m) => m.Kind switch
    {
        MoneyEntry.Expense => "Expense", MoneyEntry.Income => "Money in", MoneyEntry.ToBank => "Cash put in the bank", _ => "Cash taken from the bank"
    };

    private static string Rs(decimal v) => Countries.For(Countries.IndiaCode).Money(v);
    private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
    private static string Ymd(DateTime d) => d.ToString("yyyy-MM-dd");
    private BadRequestObjectResult Bad(string message) => BadRequest(new { message });

    private Task Audit(string action, int id, string text) =>
        _audit.LogAsync(action, "Expense", id.ToString(), text, User.Identity?.Name ?? "unknown",
            int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var uid) ? uid : null, null, null, HttpContext.Connection.RemoteIpAddress?.ToString());
}

public class MoneyQuery
{
    /// <summary>Expense, Income or Transfer (cash to / from the bank).</summary>
    public string Kind { get; set; } = MoneyEntry.Expense;
    public DateTime? From { get; set; }
    public DateTime? To { get; set; }
    public int? TypeId { get; set; }
    public string? Method { get; set; }
    public int? BusId { get; set; }
    public int? BranchId { get; set; }
    public string? Q { get; set; }
}

public class MoneyRequest
{
    public string Kind { get; set; } = MoneyEntry.Expense;
    public int? BranchId { get; set; }
    public DateTime? Date { get; set; }
    public int? TypeId { get; set; }
    public decimal Amount { get; set; }
    [StringLength(150)] public string? Party { get; set; }
    public string? Method { get; set; }
    [StringLength(100)] public string? Reference { get; set; }
    [StringLength(500)] public string? Note { get; set; }
    public int? BusId { get; set; }
}

public class MoneyDetailsRequest
{
    public int? TypeId { get; set; }
    [StringLength(150)] public string? Party { get; set; }
    [StringLength(500)] public string? Note { get; set; }
    public int? BusId { get; set; }
}

public class MoneyReasonRequest { [StringLength(300)] public string? Reason { get; set; } }

public class ExpenseSettingsRequest { public decimal NotifyFrom { get; set; } public List<int>? StaffUserIds { get; set; } }

public class MoneyTypeRequest
{
    public int? Id { get; set; }
    public string Kind { get; set; } = MoneyEntry.Expense;
    [StringLength(60)] public string? Name { get; set; }
    public bool Monthly { get; set; }
    public bool IsActive { get; set; } = true;
}
