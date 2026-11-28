using System.Security.Claims;
using System.Text.Json;
using HrmsApi.Data;
using HrmsApi.Models;
using HrmsApi.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace HrmsApi.Controllers;

/// <summary>
/// Master → Statutory Rates for Indian companies: PF, ESI, Professional Tax and TDS rates by
/// effective date. Payroll uses the latest set starting on or before the payroll month; each payroll
/// keeps the amounts it worked out, so changing or adding rates never alters past payrolls.
/// </summary>
[ApiController]
[Route("api/statutoryrates/india")]
[Authorize]
[RequiresIndia]
public class IndiaStatutoryRatesController : ControllerBase
{
    private readonly HrmsDbContext _db;
    private readonly IAuditService _audit;

    public IndiaStatutoryRatesController(HrmsDbContext db, IAuditService audit)
    {
        _db = db; _audit = audit;
    }

    /// <summary>GET /api/statutoryrates/india — all India rate sets, newest first (the starting set is saved the first time).</summary>
    [HttpGet]
    public async Task<IActionResult> GetAll()
    {
        var today = SchoolClock.Today;
        await IndiaPayroll.RatesForMonthAsync(_db, today.Month, today.Year);
        var sets = await _db.IndiaStatutoryRateSets.AsNoTracking().OrderByDescending(r => r.EffectiveFrom).ToListAsync();
        var usage = await _db.Payrolls.Where(p => p.StatutoryCountry == Countries.IndiaCode && p.StatutoryRateSetId != null)
            .GroupBy(p => p.StatutoryRateSetId).Select(g => new { Id = g.Key!.Value, Count = g.Count() })
            .ToDictionaryAsync(x => x.Id, x => x.Count);
        var currentId = sets.FirstOrDefault(s => s.EffectiveFrom <= today)?.Id;
        return Ok(sets.Select(s => ToDto(s, usage.GetValueOrDefault(s.Id), s.Id == currentId)));
    }

    /// <summary>POST /api/statutoryrates/india/preview — try rates on a month's gross without saving.</summary>
    [HttpPost("preview")]
    [Authorize(Roles = UserAccess.Admin)]
    public IActionResult Preview([FromBody] IndiaPreviewRequest req)
    {
        var errors = Validate(req.Rates);
        if (errors.Count > 0) return BadRequest(new { message = errors[0], errors });
        if (req.Gross < 0 || req.BasicDa < 0) return BadRequest(new { message = "Amounts can't be negative." });
        var set = Apply(new IndiaStatutoryRateSet(), req.Rates);
        var share = req.Gross > 0 && req.BasicDa > 0 ? req.BasicDa / req.Gross : 1;
        // A full year at this salary (April payroll, nothing earlier)
        var r = IndiaPayroll.Calculate(set, req.Gross, share, false, req.Age, 4, set.EffectiveFrom.Year, 0, 0);
        return Ok(new
        {
            r.PfWages, r.PfEmployee, r.PfEmployer, r.EpsEmployer, epfEmployer = r.EpfEmployer,
            r.EsiWages, r.EsiEmployee, r.EsiEmployer, r.ProfessionalTax, r.AnnualTax, r.Tds,
            net = req.Gross - r.PfEmployee - r.EsiEmployee - r.ProfessionalTax - r.Tds
        });
    }

    [HttpPost]
    [Authorize(Roles = UserAccess.Admin)]
    public async Task<IActionResult> Create([FromBody] IndiaStatutoryRateSetRequest req)
    {
        var errors = Validate(req);
        if (errors.Count > 0) return BadRequest(new { message = errors[0], errors });
        var from = req.EffectiveFrom.Date;
        if (await _db.IndiaStatutoryRateSets.AnyAsync(r => r.EffectiveFrom == from))
            return BadRequest(new { message = $"A rate set already starts on {from:dd MMM yyyy}. Edit it instead." });
        var set = Apply(new IndiaStatutoryRateSet(), req);
        _db.IndiaStatutoryRateSets.Add(set);
        await _db.SaveChangesAsync();
        await Audit("Created", set.Id, $"Added India statutory rates \"{set.Name}\" effective {set.EffectiveFrom:dd MMM yyyy}", null, Snapshot(set));
        return Ok(ToDto(set, 0, false));
    }

    [HttpPut("{id:int}")]
    [Authorize(Roles = UserAccess.Admin)]
    public async Task<IActionResult> Update(int id, [FromBody] IndiaStatutoryRateSetRequest req)
    {
        var set = await _db.IndiaStatutoryRateSets.FindAsync(id);
        if (set is null) return NotFound(new { message = "Rate set not found." });
        var errors = Validate(req);
        if (errors.Count > 0) return BadRequest(new { message = errors[0], errors });
        var from = req.EffectiveFrom.Date;
        if (await _db.IndiaStatutoryRateSets.AnyAsync(r => r.Id != id && r.EffectiveFrom == from))
            return BadRequest(new { message = $"Another rate set already starts on {from:dd MMM yyyy}." });
        var before = Snapshot(set);
        Apply(set, req);
        set.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();
        await Audit("Updated", id, $"Updated India statutory rates \"{set.Name}\" effective {set.EffectiveFrom:dd MMM yyyy}", before, Snapshot(set));
        return Ok(ToDto(set, 0, false));
    }

    [HttpDelete("{id:int}")]
    [Authorize(Roles = UserAccess.Admin)]
    public async Task<IActionResult> Delete(int id)
    {
        var set = await _db.IndiaStatutoryRateSets.FindAsync(id);
        if (set is null) return NotFound(new { message = "Rate set not found." });
        if (await _db.IndiaStatutoryRateSets.CountAsync() <= 1)
            return BadRequest(new { message = "At least one rate set is needed for payroll. Edit this one instead." });
        var before = Snapshot(set);
        _db.IndiaStatutoryRateSets.Remove(set);
        await _db.SaveChangesAsync();
        await Audit("Deleted", id, $"Deleted India statutory rates \"{set.Name}\"", before, null);
        return Ok(new { message = "Rate set deleted." });
    }

    // ── helpers ──

    internal static List<string> Validate(IndiaStatutoryRateSetRequest r)
    {
        var e = new List<string>();
        if (string.IsNullOrWhiteSpace(r.Name)) e.Add("Enter a name, e.g. \"India FY 2026-27\".");
        if (r.EffectiveFrom.Year < 2000) e.Add("Enter the date the rates start.");
        foreach (var (v, label) in new[] { (r.PfEmployeeRate, "PF employee rate"), (r.PfEmployerRate, "PF employer rate"), (r.EpsRate, "EPS rate"),
                                           (r.EsiEmployeeRate, "ESI employee rate"), (r.EsiEmployerRate, "ESI employer rate"), (r.TdsCessRate, "Cess") })
            if (v is < 0 or > 100) e.Add($"{label} must be between 0 and 100%.");
        if (r.EpsRate > r.PfEmployerRate) e.Add("The EPS rate is part of the employer PF rate, so it can't be higher.");
        if (r.PfWageCeiling <= 0) e.Add("Enter the PF wage ceiling (₹15,000).");
        if (r.EsiWageLimit <= 0) e.Add("Enter the ESI wage limit (₹21,000).");
        if (r.EpsAgeLimit is < 40 or > 80) e.Add("The EPS age limit must be between 40 and 80.");
        if (r.TdsStandardDeduction < 0 || r.TdsRebateLimit < 0 || r.TdsRebateMax < 0) e.Add("TDS amounts can't be negative.");
        e.AddRange(Bands(r.PtSlabs.Select(s => s.UpTo).ToList(), "Professional tax slabs"));
        if (r.PtSlabs.Any(s => s.Amount < 0)) e.Add("Professional tax amounts can't be negative.");
        e.AddRange(Bands(r.TdsBands.Select(b => b.UpTo).ToList(), "TDS slabs"));
        if (r.TdsBands.Any(b => b.Rate is < 0 or > 100)) e.Add("TDS slab rates must be between 0 and 100%.");
        return e;
    }

    /// <summary>Slabs must go up and end with an open slab ("and above").</summary>
    private static IEnumerable<string> Bands(List<decimal?> upTo, string label)
    {
        if (upTo.Count == 0) { yield return $"{label}: add at least one slab."; yield break; }
        if (upTo[^1] != null) yield return $"{label}: the last slab must be \"and above\" (no upper amount).";
        var bounded = upTo.Take(upTo.Count - 1).ToList();
        if (bounded.Any(u => u == null)) yield return $"{label}: only the last slab can be open.";
        else if (bounded.Zip(bounded.Skip(1)).Any(p => p.Second <= p.First)) yield return $"{label}: the upper amounts must go up.";
    }

    private static IndiaStatutoryRateSet Apply(IndiaStatutoryRateSet s, IndiaStatutoryRateSetRequest r)
    {
        s.Name = r.Name.Trim();
        s.EffectiveFrom = r.EffectiveFrom.Date;
        s.Notes = string.IsNullOrWhiteSpace(r.Notes) ? null : r.Notes.Trim();
        s.PfEmployeeRate = r.PfEmployeeRate; s.PfEmployerRate = r.PfEmployerRate; s.EpsRate = r.EpsRate;
        s.PfWageCeiling = r.PfWageCeiling; s.PfOnActualWages = r.PfOnActualWages; s.EpsAgeLimit = r.EpsAgeLimit;
        s.EsiEmployeeRate = r.EsiEmployeeRate; s.EsiEmployerRate = r.EsiEmployerRate; s.EsiWageLimit = r.EsiWageLimit;
        s.PtState = string.IsNullOrWhiteSpace(r.PtState) ? "Telangana" : r.PtState.Trim();
        s.SetPtSlabs(r.PtSlabs);
        s.TdsStandardDeduction = r.TdsStandardDeduction; s.TdsRebateLimit = r.TdsRebateLimit;
        s.TdsRebateMax = r.TdsRebateMax; s.TdsCessRate = r.TdsCessRate;
        s.SetTdsBands(r.TdsBands);
        return s;
    }

    private static object ToDto(IndiaStatutoryRateSet s, int payrollsUsing, bool isCurrent) => new
    {
        s.Id, s.Name, s.EffectiveFrom, s.Notes,
        s.PfEmployeeRate, s.PfEmployerRate, s.EpsRate, s.PfWageCeiling, s.PfOnActualWages, s.EpsAgeLimit,
        s.EsiEmployeeRate, s.EsiEmployerRate, s.EsiWageLimit,
        s.PtState, ptSlabs = s.GetPtSlabs(),
        s.TdsStandardDeduction, tdsBands = s.GetTdsBands(), s.TdsRebateLimit, s.TdsRebateMax, s.TdsCessRate,
        s.CreatedAt, s.UpdatedAt, payrollsUsing, isCurrent
    };

    private static string Snapshot(IndiaStatutoryRateSet s) => JsonSerializer.Serialize(new
    {
        s.Name, s.EffectiveFrom, s.PfEmployeeRate, s.PfEmployerRate, s.EpsRate, s.PfWageCeiling, s.PfOnActualWages, s.EpsAgeLimit,
        s.EsiEmployeeRate, s.EsiEmployerRate, s.EsiWageLimit, s.PtState, s.PtSlabsJson,
        s.TdsStandardDeduction, s.TdsBandsJson, s.TdsRebateLimit, s.TdsRebateMax, s.TdsCessRate
    });

    private Task Audit(string action, int id, string description, string? oldValues, string? newValues) =>
        _audit.LogAsync(action, "IndiaStatutoryRates", id.ToString(), description, User.Identity?.Name ?? "unknown",
            int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var uid) ? uid : null,
            oldValues, newValues, HttpContext.Connection.RemoteIpAddress?.ToString());
}

public class IndiaPreviewRequest
{
    public IndiaStatutoryRateSetRequest Rates { get; set; } = new();
    /// <summary>Monthly gross salary.</summary>
    public decimal Gross { get; set; }
    /// <summary>Monthly Basic + DA (0 = the whole gross).</summary>
    public decimal BasicDa { get; set; }
    public int? Age { get; set; }
}
