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
/// Term-wise fees (India schools, Fees Master → Fee Structure): the year's fee structure — tuition
/// per class, transport slabs, one-time fees, caution deposit and the terms they are paid in — and
/// each child's fee plan for a year (made at admission, changed on a class change, copied to the
/// next year after promotion). Plans become invoices (one per term), collected under Fee Collection.
/// </summary>
[ApiController]
[Route("api/school/fee-structures")]
[Authorize(Roles = UserAccess.Admin)]
[RequiresSchoolFeatures]
[RequiresIndia]
[BranchAdminAllowed]   // school groups: branch admins use this (data limited to their branch)
public class FeeStructuresController : ControllerBase
{
    private readonly HrmsDbContext _db;
    private readonly IAuditService _audit;

    public FeeStructuresController(HrmsDbContext db, IAuditService audit)
    {
        _db = db; _audit = audit;
    }

    // ════════════════════════════ Structures ════════════════════════════

    /// <summary>GET /api/school/fee-structures?yearId= — the years, the structures of one year (default the current), the classes.</summary>
    [HttpGet]
    public async Task<IActionResult> Get([FromQuery] int? yearId)
    {
        var years = await _db.AcademicYears.AsNoTracking().OrderByDescending(y => y.StartDate)
            .Select(y => new { y.Id, y.Name, y.IsCurrent, y.StartDate, y.EndDate }).ToListAsync();
        var chosen = yearId ?? years.FirstOrDefault(y => y.IsCurrent)?.Id ?? years.FirstOrDefault()?.Id;
        var structures = chosen == null ? new List<FeeStructure>() : await LoadStructures().Where(s => s.AcademicYearId == chosen).ToListAsync();
        // standard: the sections of one class (Nursery-A, -B, -C) get one fee
        var classes = (await _db.SchoolClasses.AsNoTracking().Include(c => c.Branch).Where(c => c.IsActive)
            .OrderBy(c => c.SortOrder).ThenBy(c => c.Name).ToListAsync())
            .Select(c => new { c.Id, c.Name, c.BranchId, branchName = c.Branch?.Name, standard = ClassOrder.StandardName(c) }).ToList();
        var planCounts = await _db.StudentFeePlans.Where(p => p.AcademicYearId == chosen && p.FeeStructureId != null)
            .GroupBy(p => p.FeeStructureId).Select(g => new { id = g.Key, n = g.Count() }).ToListAsync();
        var withoutPlan = chosen == null ? 0 : await _db.Students.CountAsync(s => s.IsActive
            && !_db.StudentFeePlans.Any(p => p.StudentId == s.Id && p.AcademicYearId == chosen));
        return Ok(new
        {
            years, yearId = chosen, classes,
            branchId = _db.BranchFilter,
            structures = structures.Select(s => ToDto(s, planCounts.FirstOrDefault(p => p.id == s.Id)?.n ?? 0)),
            childrenWithoutFees = withoutPlan
        });
    }

    /// <summary>
    /// GET /api/school/fee-structures/quote?yearId=&amp;classId=&amp;branchId= — for the admission form:
    /// the structure that applies (the branch's own, else every branch's) and the class's tuition.
    /// </summary>
    [HttpGet("quote")]
    public async Task<IActionResult> Quote([FromQuery] int? yearId, [FromQuery] int? classId, [FromQuery] int? branchId)
    {
        var years = await _db.AcademicYears.AsNoTracking().OrderByDescending(y => y.StartDate)
            .Select(y => new { y.Id, y.Name, y.IsCurrent }).ToListAsync();
        var year = yearId ?? years.FirstOrDefault(y => y.IsCurrent)?.Id ?? years.FirstOrDefault()?.Id;
        if (year == null) return Ok(new { years, yearId = (int?)null, structure = (object?)null, tuition = (decimal?)null });
        var structure = await FeePlans.StructureForAsync(_db, year.Value, _db.BranchFilter ?? branchId);
        return Ok(new
        {
            years, yearId = year,
            structure = structure == null ? null : ToDto(structure, 0),
            tuition = structure == null ? null : await FeePlans.TuitionAsync(_db, structure, classId)
        });
    }

    [HttpPost]
    public async Task<IActionResult> Create([FromBody] FeeStructureRequest req)
    {
        var branchId = _db.BranchFilter ?? (req.BranchId is > 0 ? req.BranchId : null);
        var error = await ValidateAsync(req, null, branchId);
        if (error != null) return BadRequest(new { message = error });
        var s = new FeeStructure { AcademicYearId = req.AcademicYearId, BranchId = branchId };
        Apply(s, req);
        _db.FeeStructures.Add(s);
        await _db.SaveChangesAsync();
        await Audit("Created", s.Id, $"Added fee structure {s.Name}");
        return Ok(ToDto(await LoadStructures().FirstAsync(x => x.Id == s.Id), 0));
    }

    [HttpPut("{id:int}")]
    public async Task<IActionResult> Update(int id, [FromBody] FeeStructureRequest req)
    {
        var s = await _db.FeeStructures.Include(x => x.Classes).Include(x => x.Items).Include(x => x.Terms).FirstOrDefaultAsync(x => x.Id == id)
                ?? throw new KeyNotFoundException("Fee structure not found.");
        if (NotThisBranch(s) is { } refused) return refused;
        req.AcademicYearId = s.AcademicYearId;   // a structure stays in its year (copy it to another year instead)
        var error = await ValidateAsync(req, id, s.BranchId);
        if (error != null) return BadRequest(new { message = error });
        Apply(s, req);
        s.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();
        await Audit("Updated", s.Id, $"Changed fee structure {s.Name}");
        var plans = await _db.StudentFeePlans.CountAsync(p => p.FeeStructureId == id);
        return Ok(ToDto(await LoadStructures().FirstAsync(x => x.Id == s.Id), plans));
    }

    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Delete(int id)
    {
        var s = await _db.FeeStructures.FirstOrDefaultAsync(x => x.Id == id) ?? throw new KeyNotFoundException("Fee structure not found.");
        if (NotThisBranch(s) is { } refused) return refused;
        if (await _db.StudentFeePlans.IgnoreQueryFilters().AnyAsync(p => p.FeeStructureId == id))
            return BadRequest(new { message = "Children's fees were made from this structure, so it can't be deleted. Change it instead." });
        _db.FeeStructures.Remove(s);
        await _db.SaveChangesAsync();
        await Audit("Deleted", id, $"Deleted fee structure {s.Name}");
        return NoContent();
    }

    /// <summary>
    /// POST /api/school/fee-structures/{id}/copy — the structure for another year (the next one), with
    /// the tuition and transport raised by a percentage (e.g. 10) and the due dates moved to that year.
    /// </summary>
    [HttpPost("{id:int}/copy")]
    public async Task<IActionResult> Copy(int id, [FromBody] CopyStructureRequest req)
    {
        var from = await LoadStructures().FirstOrDefaultAsync(x => x.Id == id) ?? throw new KeyNotFoundException("Fee structure not found.");
        if (NotThisBranch(from) is { } refused) return refused;
        var to = await _db.AcademicYears.AsNoTracking().FirstOrDefaultAsync(y => y.Id == req.ToYearId);
        if (to == null) return BadRequest(new { message = "Choose the year to copy to." });
        if (to.Id == from.AcademicYearId) return BadRequest(new { message = "Choose another year to copy to." });
        if (req.IncreasePercent is < 0 or > 100) return BadRequest(new { message = "The increase must be between 0 and 100%." });
        if (await _db.FeeStructures.IgnoreQueryFilters().AnyAsync(s => s.AcademicYearId == to.Id && s.BranchId == from.BranchId))
            return BadRequest(new { message = $"{to.Name} already has a fee structure{(from.BranchId != null ? " for this branch" : "")}. Change that one instead." });

        var shift = to.StartDate.Year - from.AcademicYear.StartDate.Year;
        decimal Up(decimal v) => Math.Round(v * (1 + req.IncreasePercent / 100m), 0, MidpointRounding.AwayFromZero);
        var copy = new FeeStructure
        {
            AcademicYearId = to.Id, BranchId = from.BranchId, Notes = from.Notes,
            Name = $"Fee structure {to.Name}",
            Classes = from.Classes.Select(c => new FeeStructureClass { ClassId = c.ClassId, Amount = Up(c.Amount) }).ToList(),
            Items = from.Items.Select(i => new FeeStructureItem
            {
                Kind = i.Kind, Name = i.Name, SortOrder = i.SortOrder,
                Amount = i.Kind == FeeStructureItem.Transport ? Up(i.Amount) : i.Amount
            }).ToList(),
            Terms = from.Terms.Select(t => new FeeStructureTerm
            {
                Category = t.Category, TermNo = t.TermNo, Name = t.Name, Percent = t.Percent, DueDate = SafeAddYears(t.DueDate, shift)
            }).ToList()
        };
        _db.FeeStructures.Add(copy);
        await _db.SaveChangesAsync();
        await Audit("Created", copy.Id, $"Copied fee structure {from.Name} to {to.Name} (+{req.IncreasePercent}%)");
        return Ok(ToDto(await LoadStructures().FirstAsync(x => x.Id == copy.Id), 0));
    }

    // ════════════════════════════ Children's fee plans ════════════════════════════

    /// <summary>GET /api/school/fee-structures/plans/{studentId} — the child's fee plans (newest year first) with their invoices.</summary>
    [HttpGet("plans/{studentId:int}")]
    public async Task<IActionResult> Plans(int studentId)
    {
        if (!await _db.Students.AnyAsync(s => s.Id == studentId)) throw new KeyNotFoundException("Student not found.");
        var plans = await _db.StudentFeePlans.AsNoTracking().Include(p => p.AcademicYear)
            .Where(p => p.StudentId == studentId).OrderByDescending(p => p.AcademicYear.StartDate).ToListAsync();
        var result = new List<object>();
        foreach (var p in plans) result.Add(await PlanDtoAsync(p));
        return Ok(result);
    }

    /// <summary>POST /api/school/fee-structures/plans — a child's fees for a year (admission); returns the plan and its new invoices.</summary>
    [HttpPost("plans")]
    public async Task<IActionResult> CreatePlan([FromBody] FeePlanRequest req)
    {
        var (result, error) = await FeePlans.CreateAsync(_db, req.ToInput(), SchoolClock.Today, await ByNameAsync());
        if (error != null) return BadRequest(new { message = error });
        await AuditPlan("Created", result!.Plan, "Set fees");
        return Ok(new { plan = await PlanDtoAsync(result.Plan), invoiceIds = result.Invoices.Select(i => i.Id) });
    }

    /// <summary>PUT /api/school/fee-structures/plans/{id} — change a child's fees (class change, discount, transport); unpaid terms are re-spread.</summary>
    [HttpPut("plans/{id:int}")]
    public async Task<IActionResult> UpdatePlan(int id, [FromBody] FeePlanRequest req)
    {
        var existing = await _db.StudentFeePlans.AsNoTracking().FirstOrDefaultAsync(p => p.Id == id) ?? throw new KeyNotFoundException("Fee plan not found.");
        req.StudentId = existing.StudentId;
        req.AcademicYearId = existing.AcademicYearId;
        req.AdmissionItemIds = null;
        var (result, error) = await FeePlans.UpdateAsync(_db, id, req.ToInput(), SchoolClock.Today, await ByNameAsync());
        if (error != null) return BadRequest(new { message = error });
        await AuditPlan("Updated", result!.Plan, "Changed fees");
        return Ok(new { plan = await PlanDtoAsync(result.Plan), invoiceIds = result.Invoices.Where(i => i.Status != FeeInvoice.Void).Select(i => i.Id) });
    }

    /// <summary>
    /// POST /api/school/fee-structures/plans/{id}/concession — a fee concession on the year's tuition,
    /// from the counter. Given once: afterwards it is read-only (who gave it and when are shown).
    /// </summary>
    [HttpPost("plans/{id:int}/concession")]
    public async Task<IActionResult> Concession(int id, [FromBody] ConcessionRequest req)
    {
        var (result, error) = await FeePlans.GiveConcessionAsync(_db, id, req.Amount, req.Reason, SchoolClock.Today, await ByNameAsync());
        if (error != null) return BadRequest(new { message = error });
        await AuditPlan("Updated", result!.Plan, "Fee concession given");
        return Ok(new { plan = await PlanDtoAsync(result.Plan), invoiceIds = result.Invoices.Where(i => i.Status != FeeInvoice.Void).Select(i => i.Id) });
    }

    /// <summary>
    /// POST /api/school/fee-structures/plans/next-year — fees for the year for every child placed in a
    /// class for it (after the year-end promotion) who has none yet.
    /// </summary>
    [HttpPost("plans/next-year")]
    public async Task<IActionResult> NextYear([FromBody] NextYearFeesRequest req)
    {
        var (created, skipped) = await FeePlans.NextYearAsync(_db, req.AcademicYearId, req.KeepDiscount, SchoolClock.Today, await ByNameAsync());
        if (created > 0) await Audit("Created", 0, $"Set fees for {created} children for the year (#{req.AcademicYearId})" + (req.KeepDiscount ? ", discounts kept" : ""));
        return Ok(new { created, skipped });
    }

    // ════════════════════════════ helpers ════════════════════════════

    private IQueryable<FeeStructure> LoadStructures() =>
        _db.FeeStructures.AsNoTracking().Include(s => s.AcademicYear).Include(s => s.Classes).ThenInclude(c => c.Class)
            .Include(s => s.Items).Include(s => s.Terms);

    private static object ToDto(FeeStructure s, int plans) => new
    {
        s.Id, s.AcademicYearId, yearName = s.AcademicYear?.Name, s.BranchId, s.Name, s.Notes, plans,
        classes = s.Classes.OrderBy(c => c.Class?.SortOrder ?? 0).ThenBy(c => c.Class?.Name)
            .Select(c => new { c.ClassId, className = c.Class?.Name, c.Amount }),
        items = s.Items.OrderBy(i => Array.IndexOf(FeeStructureItem.Kinds, i.Kind)).ThenBy(i => i.SortOrder)
            .Select(i => new { i.Id, i.Kind, i.Name, i.Amount }),
        terms = s.Terms.OrderBy(t => t.Category == FeeCategory.Tuition ? 0 : 1).ThenBy(t => t.TermNo)
            .Select(t => new { t.Id, t.Category, t.TermNo, t.Name, dueDate = t.DueDate.ToString("yyyy-MM-dd"), t.Percent })
    };

    private async Task<object> PlanDtoAsync(StudentFeePlan p)
    {
        var yearName = p.AcademicYear?.Name ?? await _db.AcademicYears.Where(y => y.Id == p.AcademicYearId).Select(y => y.Name).FirstAsync();
        var className = p.ClassId == null ? null : await _db.SchoolClasses.Where(c => c.Id == p.ClassId).Select(c => c.Name).FirstOrDefaultAsync();
        var invoices = await _db.FeeInvoices.AsNoTracking().Where(i => i.StudentFeePlanId == p.Id && i.Status != FeeInvoice.Void)
            .OrderBy(i => i.Category == FeeCategory.Admission || i.Category == FeeCategory.Deposit ? 0 : i.Category == FeeCategory.Tuition ? 1 : 2).ThenBy(i => i.TermNo).ThenBy(i => i.Id)
            .Select(i => new { i.Id, i.InvoiceNo, i.Title, i.Category, i.TermNo, i.DueDate, i.Total, i.AmountPaid, i.Status, i.SentAt })
            .ToListAsync();
        return new
        {
            p.Id, p.StudentId, p.AcademicYearId, yearName, p.ClassId, className, p.TuitionFee, p.Discount, p.DiscountReason,
            p.DiscountByName, p.DiscountAt,
            netTuition = p.NetTuition, p.TransportItemId, p.TransportName, p.TransportFee, p.Notes, p.CreatedByName, p.CreatedAt, p.UpdatedAt,
            invoices = invoices.Select(i => new
            {
                i.Id, i.InvoiceNo, i.Title, i.Category, i.TermNo, dueDate = i.DueDate.ToString("yyyy-MM-dd"),
                i.Total, i.AmountPaid, balance = Math.Max(0, i.Total - i.AmountPaid), i.Status, i.SentAt
            }),
            total = invoices.Sum(i => i.Total),
            paid = invoices.Sum(i => i.AmountPaid),
            balance = invoices.Sum(i => Math.Max(0, i.Total - i.AmountPaid))
        };
    }

    private IActionResult? NotThisBranch(FeeStructure s) =>
        _db.BranchFilter != null && s.BranchId != _db.BranchFilter
            ? BadRequest(new { message = $"{s.Name} is for every branch. The head office changes it (with All branches picked at the top)." })
            : null;

    private async Task<string?> ValidateAsync(FeeStructureRequest req, int? id, int? branchId)
    {
        if (string.IsNullOrWhiteSpace(req.Name)) return "Give the fee structure a name.";
        if (!await _db.AcademicYears.AnyAsync(y => y.Id == req.AcademicYearId)) return "Choose the academic year (add years under School → Academic Year).";
        if (await _db.FeeStructures.IgnoreQueryFilters().AnyAsync(s => s.Id != id && s.AcademicYearId == req.AcademicYearId && s.BranchId == branchId))
            return "This year already has a fee structure" + (branchId != null ? " for this branch" : "") + ". Change that one instead.";

        var classes = req.Classes ?? new();
        if (classes.Any(c => c.Amount < 0)) return "Tuition fees can't be negative.";
        if (classes.GroupBy(c => c.ClassId).Any(g => g.Count() > 1)) return "A class is listed twice.";
        var ids = classes.Select(c => c.ClassId).ToList();
        if (await _db.SchoolClasses.CountAsync(c => ids.Contains(c.Id)) != ids.Count) return "One of the classes was not found. Reload the page.";

        var items = req.Items ?? new();
        if (items.Any(i => !FeeStructureItem.Kinds.Contains(i.Kind))) return "Unknown kind of fee.";
        if (items.Any(i => string.IsNullOrWhiteSpace(i.Name))) return "Every fee needs a name.";
        if (items.Any(i => i.Name!.Trim().Length > 100)) return "A fee name can be at most 100 characters.";
        if (items.Any(i => i.Amount < 0)) return "Amounts can't be negative.";

        var terms = req.Terms ?? new();
        if (terms.Any(t => !FeeCategory.Termed.Contains(t.Category))) return "Terms are for tuition or transport.";
        if (terms.Any(t => string.IsNullOrWhiteSpace(t.Name) || t.Name!.Trim().Length > 60)) return "Every term needs a name (at most 60 characters).";
        if (terms.Any(t => t.DueDate == null)) return "Every term needs a due date.";
        if (terms.Any(t => t.Percent <= 0 || t.Percent > 100)) return "Each term's share must be more than 0 and at most 100%.";
        foreach (var cat in FeeCategory.Termed)
        {
            var mine = terms.Where(t => t.Category == cat).ToList();
            var label = cat == FeeCategory.Tuition ? "Tuition" : "Transport";
            if (mine.Count > 12) return $"{label}: at most 12 terms.";
            if (mine.Count > 0 && mine.Sum(t => t.Percent) != 100) return $"{label} terms must add up to 100% (now {mine.Sum(t => t.Percent):0.##}%).";
        }
        if (classes.Any(c => c.Amount > 0) && !terms.Any(t => t.Category == FeeCategory.Tuition)) return "Add the tuition terms (e.g. Term 1 40%, Term 2 30%, Term 3 30%).";
        if (items.Any(i => i.Kind == FeeStructureItem.Transport) && !terms.Any(t => t.Category == FeeCategory.Transport))
            return "Add the transport terms (e.g. two instalments of 50%).";
        return null;
    }

    private void Apply(FeeStructure s, FeeStructureRequest req)
    {
        s.Name = req.Name!.Trim();
        s.Notes = string.IsNullOrWhiteSpace(req.Notes) ? null : req.Notes.Trim();

        // Classes: changed in place, classes left at 0 removed
        var wanted = (req.Classes ?? new()).Where(c => c.Amount > 0).ToDictionary(c => c.ClassId, c => Math.Round(c.Amount, 2));
        foreach (var row in s.Classes.Where(c => !wanted.ContainsKey(c.ClassId)).ToList())
        {
            _db.FeeStructureClasses.Remove(row);
            s.Classes.Remove(row);
        }
        foreach (var (classId, amount) in wanted)
        {
            var row = s.Classes.FirstOrDefault(c => c.ClassId == classId);
            if (row == null) s.Classes.Add(new FeeStructureClass { ClassId = classId, Amount = amount });
            else row.Amount = amount;
        }

        // Items: kept by id (children's plans point at their transport slab), new ones added, missing ones removed
        var keep = new List<FeeStructureItem>();
        var order = 0;
        foreach (var r in req.Items ?? new())
        {
            var item = r.Id is > 0 ? s.Items.FirstOrDefault(i => i.Id == r.Id) : null;
            item ??= new FeeStructureItem();
            item.Kind = r.Kind; item.Name = r.Name!.Trim(); item.Amount = Math.Round(r.Amount, 2); item.SortOrder = order++;
            keep.Add(item);
        }
        foreach (var gone in s.Items.Where(i => !keep.Contains(i)).ToList()) _db.FeeStructureItems.Remove(gone);
        s.Items = keep;

        // Terms: replaced, numbered by due date within tuition / transport
        if (s.Terms.Count > 0) _db.FeeStructureTerms.RemoveRange(s.Terms);
        s.Terms = (req.Terms ?? new()).GroupBy(t => t.Category)
            .SelectMany(g => g.OrderBy(t => t.DueDate).Select((t, i) => new FeeStructureTerm
            {
                Category = t.Category, TermNo = i + 1, Name = t.Name!.Trim(), DueDate = t.DueDate!.Value.Date, Percent = Math.Round(t.Percent, 2)
            })).ToList();
    }

    private static DateTime SafeAddYears(DateTime d, int years)
    {
        var y = d.Year + years;
        return new DateTime(y, d.Month, Math.Min(d.Day, DateTime.DaysInMonth(y, d.Month)));
    }

    private async Task<string> ByNameAsync() =>
        (await SchoolViewer.LoadAsync(_db, User))?.Name ?? User.Identity?.Name ?? "Office";

    private async Task AuditPlan(string action, StudentFeePlan p, string what)
    {
        var name = await _db.Students.Where(s => s.Id == p.StudentId).Select(s => s.FullName).FirstAsync();
        var money = SchoolClock.Country;
        await _audit.LogAsync(action, "StudentFeePlan", p.Id.ToString(),
            $"{what} for {name} (year #{p.AcademicYearId}): tuition {money.Money(p.TuitionFee)}" +
            (p.Discount > 0 ? $" less {money.Money(p.Discount)}{(p.DiscountReason != null ? $" ({p.DiscountReason})" : "")}" : "") +
            (p.TransportFee > 0 ? $", transport {money.Money(p.TransportFee)}" : ""),
            User.Identity?.Name ?? "unknown",
            int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var uid) ? uid : null,
            null, null, HttpContext.Connection.RemoteIpAddress?.ToString());
    }

    private Task Audit(string action, int id, string description) =>
        _audit.LogAsync(action, "FeeStructure", id.ToString(), description, User.Identity?.Name ?? "unknown",
            int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var uid) ? uid : null,
            null, null, HttpContext.Connection.RemoteIpAddress?.ToString());
}

public class FeeStructureRequest
{
    public int AcademicYearId { get; set; }
    public int? BranchId { get; set; }
    [StringLength(100)] public string? Name { get; set; }
    [StringLength(2000)] public string? Notes { get; set; }
    public List<FeeStructureClassRequest>? Classes { get; set; }
    public List<FeeStructureItemRequest>? Items { get; set; }
    public List<FeeStructureTermRequest>? Terms { get; set; }
}

public class FeeStructureClassRequest
{
    public int ClassId { get; set; }
    public decimal Amount { get; set; }
}

public class FeeStructureItemRequest
{
    public int? Id { get; set; }
    public string Kind { get; set; } = FeeStructureItem.OneTime;
    public string? Name { get; set; }
    public decimal Amount { get; set; }
}

public class FeeStructureTermRequest
{
    public string Category { get; set; } = FeeCategory.Tuition;
    public string? Name { get; set; }
    public DateTime? DueDate { get; set; }
    public decimal Percent { get; set; }
}

public class CopyStructureRequest
{
    public int ToYearId { get; set; }
    public decimal IncreasePercent { get; set; }
}

public class FeePlanRequest
{
    public int StudentId { get; set; }
    public int AcademicYearId { get; set; }
    public int? ClassId { get; set; }
    public decimal? TuitionFee { get; set; }
    public decimal Discount { get; set; }
    [StringLength(200)] public string? DiscountReason { get; set; }
    public int? TransportItemId { get; set; }
    public decimal? TransportFee { get; set; }
    [StringLength(500)] public string? Notes { get; set; }
    public List<int>? AdmissionItemIds { get; set; }

    public FeePlanInput ToInput() => new(StudentId, AcademicYearId, ClassId, TuitionFee, Discount, DiscountReason,
        TransportItemId, TransportFee, Notes, AdmissionItemIds);
}

public class ConcessionRequest
{
    public decimal Amount { get; set; }
    [StringLength(200)] public string? Reason { get; set; }
}

public class NextYearFeesRequest
{
    public int AcademicYearId { get; set; }
    public bool KeepDiscount { get; set; }
}
