using System.ComponentModel.DataAnnotations;
using System.Globalization;
using HrmsApi.Data;
using HrmsApi.Models;
using HrmsApi.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace HrmsApi.Controllers;

/// <summary>
/// Fees Master (India schools, School → Fees Master): fee heads — monthly, yearly or one-time, the
/// same amount for every class or an amount per class — and generating them into the children's
/// monthly invoices (one month, several, or the whole April–March session).
/// </summary>
[ApiController]
[Route("api/school/fee-heads")]
[Authorize(Roles = UserAccess.Admin)]
[RequiresSchoolFeatures]
[BranchAdminAllowed]   // school groups: branch admins use this (data limited to their branch)
public class FeeHeadsController : ControllerBase
{
    private readonly HrmsDbContext _db;
    private readonly ICompanySettingsService _settings;
    private readonly IAuditService _audit;

    public FeeHeadsController(HrmsDbContext db, ICompanySettingsService settings, IAuditService audit)
    {
        _db = db; _settings = settings; _audit = audit;
    }

    /// <summary>GET /api/school/fee-heads — the heads, the classes, and this session's months with what was generated.</summary>
    [HttpGet]
    public async Task<IActionResult> Get()
    {
        var (today, country) = await TodayAsync();
        var heads = await _db.FeeHeads.AsNoTracking().Include(h => h.Classes)
            .OrderBy(h => h.SortOrder).ThenBy(h => h.Id).ToListAsync();
        var classes = await _db.SchoolClasses.AsNoTracking().Where(c => c.IsActive)
            .OrderBy(c => c.SortOrder).ThenBy(c => c.Name)
            .Select(c => new { c.Id, c.Name, c.BranchId, branchName = c.Branch != null ? c.Branch.Name : null, children = c.Students.Count(s => s.IsActive) }).ToListAsync();

        var months = FeeHeadGenerator.SessionMonths(today, country.AcademicYearStartMonth);
        var keys = months.Select(m => m.Year * 12 + m.Month).ToList();
        var generated = await _db.FeeInvoiceLines.AsNoTracking()
            .Where(l => l.FeeHeadId != null && l.Invoice.Status != FeeInvoice.Void && keys.Contains(l.Invoice.Year * 12 + l.Invoice.Month))
            .GroupBy(l => new { l.Invoice.Year, l.Invoice.Month })
            .Select(g => new { g.Key.Year, g.Key.Month, lines = g.Count(), amount = g.Sum(l => l.Amount), children = g.Select(l => l.Invoice.StudentId).Distinct().Count() })
            .ToListAsync();

        return Ok(new
        {
            heads = heads.Select(ToDto),
            classes,
            today = today.ToString("yyyy-MM-dd"),
            session = $"{months[0].Year}–{months[^1].Year}",
            months = months.Select(m =>
            {
                var g = generated.FirstOrDefault(x => x.Year == m.Year && x.Month == m.Month);
                return new
                {
                    m.Year, m.Month,
                    label = new DateTime(m.Year, m.Month, 1).ToString("MMM yyyy", CultureInfo.InvariantCulture),
                    isCurrent = m.Year == today.Year && m.Month == today.Month,
                    isFuture = new DateTime(m.Year, m.Month, 1) > today,
                    lines = g?.lines ?? 0, children = g?.children ?? 0, amount = g?.amount ?? 0
                };
            })
        });
    }

    [HttpPost]
    public async Task<IActionResult> Create([FromBody] FeeHeadRequest req)
    {
        var error = await ValidateAsync(req, null);
        if (error != null) return BadRequest(error);
        var head = new FeeHead { SortOrder = (await _db.FeeHeads.MaxAsync(h => (int?)h.SortOrder) ?? 0) + 1 };
        Apply(head, req);
        _db.FeeHeads.Add(head);
        await _db.SaveChangesAsync();
        await Audit("Created", head.Id, $"Added fee head {head.Name} ({Describe(head)})");
        return Ok(ToDto(head));
    }

    [HttpPut("{id:int}")]
    public async Task<IActionResult> Update(int id, [FromBody] FeeHeadRequest req)
    {
        var head = await _db.FeeHeads.Include(h => h.Classes).FirstOrDefaultAsync(h => h.Id == id)
                   ?? throw new KeyNotFoundException("Fee head not found.");
        if (NotThisBranch(head) is { } refused) return refused;
        var error = await ValidateAsync(req, id);
        if (error != null) return BadRequest(error);
        var before = Describe(head);
        Apply(head, req);
        head.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();
        await Audit("Updated", head.Id, $"Updated fee head {head.Name} ({before} → {Describe(head)})");
        return Ok(ToDto(head));
    }

    /// <summary>
    /// DELETE /api/school/fee-heads/{id} — removed if never billed; once on an invoice it is switched
    /// off instead (invoices are financial records and keep their lines).
    /// </summary>
    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Delete(int id)
    {
        var head = await _db.FeeHeads.FindAsync(id) ?? throw new KeyNotFoundException("Fee head not found.");
        if (NotThisBranch(head) is { } refused) return refused;
        if (await _db.FeeInvoiceLines.AnyAsync(l => l.FeeHeadId == id))
        {
            head.IsActive = false;
            head.UpdatedAt = DateTime.UtcNow;
            await _db.SaveChangesAsync();
            await Audit("Updated", id, $"Switched off fee head {head.Name} (already on invoices)");
            return Ok(new { deleted = false, message = $"{head.Name} is already on invoices, so it was switched off instead. Invoices keep it." });
        }
        _db.FeeHeads.Remove(head);
        await _db.SaveChangesAsync();
        await Audit("Deleted", id, $"Deleted fee head {head.Name}");
        return Ok(new { deleted = true, message = $"{head.Name} was deleted." });
    }

    /// <summary>
    /// POST /api/school/fee-heads/generate — add the heads due in these months to the children's
    /// invoices (only one head with headId). Months already done are skipped head by head.
    /// </summary>
    [HttpPost("generate")]
    public async Task<IActionResult> Generate([FromBody] GenerateFeeHeadsRequest req)
    {
        var months = (req.Months ?? new()).Select(m => (m.Year, m.Month)).Distinct().ToList();
        if (months.Count == 0) return BadRequest(new { message = "Choose at least one month." });
        if (months.Count > 24 || months.Any(m => m.Month is < 1 or > 12 || m.Year is < 2020 or > 2100))
            return BadRequest(new { message = "Choose valid months (at most 24)." });
        if (req.HeadId != null && !await _db.FeeHeads.AnyAsync(h => h.Id == req.HeadId && h.IsActive))
            return BadRequest(new { message = "That fee head is switched off or no longer exists." });

        var (today, _) = await TodayAsync();
        var by = (await SchoolViewer.LoadAsync(_db, User))?.Name ?? User.Identity?.Name ?? "Office";
        var results = await FeeHeadGenerator.GenerateAsync(_db, months, today, by, req.HeadId);

        var lines = results.Sum(r => r.LinesAdded);
        await Audit("Created", req.HeadId ?? 0,
            $"Fees Master: generated {string.Join(", ", results.Select(r => $"{r.Month:00}/{r.Year}"))} — {lines} fee(s), " +
            $"{results.Sum(r => r.InvoicesCreated)} new invoice(s)");
        return Ok(new
        {
            linesAdded = lines,
            invoicesCreated = results.Sum(r => r.InvoicesCreated),
            amountAdded = results.Sum(r => r.AmountAdded),
            months = results.Select(r => new { r.Year, r.Month, r.LinesAdded, r.InvoicesCreated, r.AmountAdded })
        });
    }

    // ── helpers ──

    private async Task<(DateTime today, CountryProfile country)> TodayAsync()
    {
        var country = Countries.For((await _settings.GetAsync()).Country);
        return ((DateTime.UtcNow + country.UtcOffset).Date, country);
    }

    /// <summary>
    /// School groups: a branch-limited request sees the fees for every branch too, but only the head
    /// office ("All branches") may change them.
    /// </summary>
    private IActionResult? NotThisBranch(FeeHead head) =>
        _db.BranchFilter != null && head.BranchId != _db.BranchFilter
            ? BadRequest(new { message = $"{head.Name} is for every branch. The head office changes it (with All branches picked at the top)." })
            : null;

    private static object ToDto(FeeHead h) => new
    {
        h.Id, h.Name, h.Frequency, dueDate = h.DueDate?.ToString("yyyy-MM-dd"), h.AllClasses, h.Amount,
        h.AutoGenerate, h.IsActive, h.SortOrder, h.BranchId,
        classes = h.Classes.Select(c => new { c.ClassId, c.Amount })
    };

    private static string Describe(FeeHead h)
    {
        var when = h.Frequency switch
        {
            FeeHead.Monthly => "monthly",
            FeeHead.Yearly  => $"yearly on {h.DueDate:d MMM}",
            _               => $"once on {h.DueDate:d MMM yyyy}"
        };
        var amount = h.AllClasses ? h.Amount.ToString("#,##0.00", CultureInfo.InvariantCulture) + " all classes"
                                  : $"{h.Classes.Count} class(es)";
        return $"{when}, {amount}{(h.IsActive ? "" : ", off")}";
    }

    private void Apply(FeeHead head, FeeHeadRequest req)
    {
        head.Name = req.Name.Trim();
        head.Frequency = req.Frequency;
        head.DueDate = req.Frequency == FeeHead.Monthly ? null : req.DueDate?.Date;
        head.AllClasses = req.AllClasses;
        head.Amount = req.AllClasses ? Math.Round(req.Amount, 2) : 0;
        head.AutoGenerate = req.AutoGenerate;
        head.IsActive = req.IsActive;
        head.BranchId = _db.BranchFilter ?? (req.BranchId is > 0 ? req.BranchId : null);

        var wanted = req.AllClasses ? new List<FeeHeadClassRequest>()
            : (req.Classes ?? new()).Where(c => c.Amount > 0).GroupBy(c => c.ClassId).Select(g => g.First()).ToList();
        head.Classes.RemoveAll(c => wanted.All(w => w.ClassId != c.ClassId));
        foreach (var w in wanted)
        {
            var row = head.Classes.FirstOrDefault(c => c.ClassId == w.ClassId);
            if (row == null) head.Classes.Add(new FeeHeadClass { ClassId = w.ClassId, Amount = Math.Round(w.Amount, 2) });
            else row.Amount = Math.Round(w.Amount, 2);
        }
    }

    private async Task<object?> ValidateAsync(FeeHeadRequest req, int? id)
    {
        var name = req.Name?.Trim() ?? "";
        if (name.Length == 0) return new { message = "Enter the fee name, e.g. Tuition fee.", field = "name" };
        if (name.Length > 100) return new { message = "The name can be at most 100 characters.", field = "name" };
        var lower = name.ToLower();
        // Unique among the fees of the same branch (each branch can have its own "Tuition fee")
        var branchId = _db.BranchFilter ?? req.BranchId;
        if (await _db.FeeHeads.IgnoreQueryFilters().AnyAsync(h => h.Id != id && h.BranchId == branchId && h.Name.ToLower() == lower))
            return new { message = $"There is already a fee called {name}.", field = "name" };
        if (!FeeHead.Frequencies.Contains(req.Frequency))
            return new { message = "Choose monthly, yearly or one-time.", field = "frequency" };
        if (req.Frequency != FeeHead.Monthly && req.DueDate == null)
            return new { message = "Choose the date this fee falls due.", field = "dueDate" };
        if (req.AllClasses)
        {
            if (req.Amount <= 0 || req.Amount > 10_000_000) return new { message = "Enter the amount.", field = "amount" };
        }
        else
        {
            var rows = (req.Classes ?? new()).Where(c => c.Amount > 0).ToList();
            if (rows.Count == 0) return new { message = "Enter the amount for at least one class.", field = "classes" };
            if (rows.Any(c => c.Amount > 10_000_000)) return new { message = "One of the amounts is too large.", field = "classes" };
            var ids = rows.Select(c => c.ClassId).Distinct().ToList();
            if (await _db.SchoolClasses.CountAsync(c => ids.Contains(c.Id)) != ids.Count)
                return new { message = "One of the classes no longer exists. Reload the page.", field = "classes" };
        }
        return null;
    }

    private Task Audit(string action, int id, string description) =>
        _audit.LogAsync(action, "FeeHead", id.ToString(), description, User.Identity?.Name ?? "unknown",
            int.TryParse(User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value, out var uid) ? uid : null,
            null, null, HttpContext.Connection.RemoteIpAddress?.ToString());
}

public class FeeHeadRequest
{
    public string Name { get; set; } = "";
    /// <summary>"Monthly", "Yearly" or "OneTime".</summary>
    public string Frequency { get; set; } = FeeHead.Monthly;
    public DateTime? DueDate { get; set; }
    public bool AllClasses { get; set; } = true;
    public decimal Amount { get; set; }
    public bool AutoGenerate { get; set; } = true;
    public bool IsActive { get; set; } = true;
    public List<FeeHeadClassRequest>? Classes { get; set; }
    /// <summary>School groups: the branch this fee is for (null = every branch; a branch admin's fees are their branch's).</summary>
    public int? BranchId { get; set; }
}

public class FeeHeadClassRequest
{
    public int ClassId { get; set; }
    public decimal Amount { get; set; }
}

public class GenerateFeeHeadsRequest
{
    public List<FeeMonthRequest>? Months { get; set; }
    /// <summary>Only this head (e.g. "generate now" for a new one-time fee); null = every active head.</summary>
    public int? HeadId { get; set; }
}

public class FeeMonthRequest
{
    [Range(2020, 2100)] public int Year { get; set; }
    [Range(1, 12)] public int Month { get; set; }
}
