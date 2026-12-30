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
/// Master → Branches (school groups with several branches at one web address).
/// Admins without a branch manage the list; branch admins only read their own branch.
/// </summary>
[ApiController]
[Route("api/branches")]
[Authorize(Roles = UserAccess.Admin)]
public class BranchesController : ControllerBase
{
    private readonly HrmsDbContext _db;
    private readonly IAuditService _audit;
    private readonly BranchScope _scope;

    public BranchesController(HrmsDbContext db, IAuditService audit, BranchScope scope)
    {
        _db = db; _audit = audit; _scope = scope;
    }

    /// <summary>
    /// GET /api/branches — the branches this admin may pick (a branch admin: only theirs), whether
    /// they are a branch admin, and the branch the request is limited to.
    /// </summary>
    [HttpGet]
    [BranchAdminAllowed]
    public async Task<IActionResult> Get()
    {
        var q = _db.Branches.AsNoTracking();
        if (_scope.IsBranchAdmin) q = q.Where(b => b.Id == _scope.BranchId);
        var branches = await q.OrderBy(b => b.SortOrder).ThenBy(b => b.Name).ToListAsync();

        // Counts per branch, for the Branches page (filters off: the head office sees every branch)
        var ids = branches.Select(b => b.Id).ToList();
        var classes = await _db.SchoolClasses.IgnoreQueryFilters().Where(c => c.BranchId != null && ids.Contains(c.BranchId.Value) && c.IsActive)
            .GroupBy(c => c.BranchId).Select(g => new { g.Key, n = g.Count() }).ToListAsync();
        var students = await _db.Students.IgnoreQueryFilters().Where(s => s.BranchId != null && ids.Contains(s.BranchId.Value) && s.IsActive)
            .GroupBy(s => s.BranchId).Select(g => new { g.Key, n = g.Count() }).ToListAsync();
        var staff = await _db.Employees.Where(e => e.BranchId != null && ids.Contains(e.BranchId.Value) && e.IsActive)
            .GroupBy(e => e.BranchId).Select(g => new { g.Key, n = g.Count() }).ToListAsync();

        return Ok(new
        {
            isBranchAdmin = _scope.IsBranchAdmin,
            currentBranchId = _scope.BranchId,
            branches = branches.Select(b => new
            {
                b.Id, b.Name, b.Code, b.Address, b.Phone, b.IsActive, b.SortOrder,
                classes  = classes.FirstOrDefault(x => x.Key == b.Id)?.n ?? 0,
                students = students.FirstOrDefault(x => x.Key == b.Id)?.n ?? 0,
                staff    = staff.FirstOrDefault(x => x.Key == b.Id)?.n ?? 0
            })
        });
    }

    /// <summary>
    /// POST /api/branches — a new branch. The first branch also takes every class, child, parent and
    /// staff member that has no branch yet, so nothing disappears when the selector appears.
    /// </summary>
    [HttpPost]
    public async Task<IActionResult> Create([FromBody] BranchRequest req)
    {
        var error = await ValidateAsync(req, null);
        if (error != null) return BadRequest(new { message = error });

        var first = !await _db.Branches.AnyAsync();
        var b = new Branch { SortOrder = (await _db.Branches.MaxAsync(x => (int?)x.SortOrder) ?? 0) + 1 };
        Apply(b, req);
        _db.Branches.Add(b);
        await _db.SaveChangesAsync();

        var moved = 0;
        if (first)
        {
            foreach (var c in await _db.SchoolClasses.IgnoreQueryFilters().Where(c => c.BranchId == null).ToListAsync()) { c.BranchId = b.Id; moved++; }
            foreach (var s in await _db.Students.IgnoreQueryFilters().Where(s => s.BranchId == null).ToListAsync()) s.BranchId = b.Id;
            foreach (var p in await _db.Parents.IgnoreQueryFilters().Where(p => p.BranchId == null).ToListAsync()) p.BranchId = b.Id;
            foreach (var e in await _db.Employees.Where(e => e.BranchId == null).ToListAsync()) e.BranchId = b.Id;
            foreach (var q in await _db.Enquiries.IgnoreQueryFilters().Where(q => q.BranchId == null).ToListAsync()) q.BranchId = b.Id;
            foreach (var x in await _db.TransportBuses.IgnoreQueryFilters().Where(x => x.BranchId == null).ToListAsync()) x.BranchId = b.Id;
            foreach (var x in await _db.TransportPeople.IgnoreQueryFilters().Where(x => x.BranchId == null).ToListAsync()) x.BranchId = b.Id;
            foreach (var x in await _db.TransportRoutes.IgnoreQueryFilters().Where(x => x.BranchId == null).ToListAsync()) x.BranchId = b.Id;
            foreach (var x in await _db.MoneyEntries.IgnoreQueryFilters().Where(x => x.BranchId == null).ToListAsync()) x.BranchId = b.Id;
            foreach (var x in await _db.DayBookStarts.IgnoreQueryFilters().Where(x => x.BranchId == null).ToListAsync()) x.BranchId = b.Id;
            foreach (var x in await _db.DayBookLines.IgnoreQueryFilters().Where(x => x.BranchId == null).ToListAsync()) x.BranchId = b.Id;
            foreach (var x in await _db.DayBookCloses.IgnoreQueryFilters().Where(x => x.BranchId == null).ToListAsync()) x.BranchId = b.Id;
            foreach (var x in await _db.LibraryBooks.IgnoreQueryFilters().Where(x => x.BranchId == null).ToListAsync()) x.BranchId = b.Id;
            foreach (var x in await _db.LibraryCopies.IgnoreQueryFilters().Where(x => x.BranchId == null).ToListAsync()) x.BranchId = b.Id;
            foreach (var x in await _db.LibraryStockChecks.IgnoreQueryFilters().Where(x => x.BranchId == null).ToListAsync()) x.BranchId = b.Id;
            foreach (var x in await _db.StoreItems.IgnoreQueryFilters().Where(x => x.BranchId == null).ToListAsync()) x.BranchId = b.Id;
            foreach (var x in await _db.StoreSizes.IgnoreQueryFilters().Where(x => x.BranchId == null).ToListAsync()) x.BranchId = b.Id;
            foreach (var x in await _db.StoreSets.IgnoreQueryFilters().Where(x => x.BranchId == null).ToListAsync()) x.BranchId = b.Id;
            foreach (var x in await _db.StoreSales.IgnoreQueryFilters().Where(x => x.BranchId == null).ToListAsync()) x.BranchId = b.Id;
            foreach (var x in await _db.StorePayments.IgnoreQueryFilters().Where(x => x.BranchId == null).ToListAsync()) x.BranchId = b.Id;
            foreach (var x in await _db.StorePurchases.IgnoreQueryFilters().Where(x => x.BranchId == null).ToListAsync()) x.BranchId = b.Id;
            foreach (var x in await _db.StoreMoves.IgnoreQueryFilters().Where(x => x.BranchId == null).ToListAsync()) x.BranchId = b.Id;
            foreach (var x in await _db.GateVisits.IgnoreQueryFilters().Where(x => x.BranchId == null).ToListAsync()) x.BranchId = b.Id;
            foreach (var x in await _db.GatePasses.IgnoreQueryFilters().Where(x => x.BranchId == null).ToListAsync()) x.BranchId = b.Id;
            // (a blocked person without a branch stays blocked in every branch)
            await _db.SaveChangesAsync();
        }
        await Audit("Created", b.Id, $"Added branch {b.Name}{(first ? " (existing classes, children and staff moved into it)" : "")}");
        return Ok(new { b.Id, movedClasses = moved });
    }

    [HttpPut("{id:int}")]
    public async Task<IActionResult> Update(int id, [FromBody] BranchRequest req)
    {
        var b = await _db.Branches.FindAsync(id) ?? throw new KeyNotFoundException("Branch not found.");
        var error = await ValidateAsync(req, id);
        if (error != null) return BadRequest(new { message = error });
        Apply(b, req);
        b.IsActive = req.IsActive;
        await _db.SaveChangesAsync();
        await Audit("Updated", b.Id, $"Updated branch {b.Name}");
        return Ok(new { b.Id });
    }

    /// <summary>DELETE /api/branches/{id} — only a branch with no classes, children, staff or logins.</summary>
    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Delete(int id)
    {
        var b = await _db.Branches.FindAsync(id) ?? throw new KeyNotFoundException("Branch not found.");
        var inUse = await _db.SchoolClasses.IgnoreQueryFilters().AnyAsync(c => c.BranchId == id)
                    || await _db.Students.IgnoreQueryFilters().AnyAsync(s => s.BranchId == id)
                    || await _db.Employees.AnyAsync(e => e.BranchId == id)
                    || await _db.Users.AnyAsync(u => u.BranchId == id);
        // Its cash box is a record of its own and can't be mixed with another one
        if (!inUse && (await _db.MoneyEntries.IgnoreQueryFilters().AnyAsync(x => x.BranchId == id) || await _db.DayBookLines.IgnoreQueryFilters().AnyAsync(x => x.BranchId == id)))
            return BadRequest(new { message = $"{b.Name} has expenses or a day book, which must be kept. Mark the branch inactive instead." });
        // Its books can't go into another branch's register (the same accession numbers may be used there)
        if (!inUse && await _db.LibraryBooks.IgnoreQueryFilters().AnyAsync(x => x.BranchId == id))
            return BadRequest(new { message = $"{b.Name} has library books, which must be kept. Mark the branch inactive instead." });
        if (!inUse && await _db.StoreItems.IgnoreQueryFilters().AnyAsync(x => x.BranchId == id))
            return BadRequest(new { message = $"{b.Name} has items in the school store, which must be kept. Mark the branch inactive instead." });
        if (!inUse && (await _db.GateVisits.IgnoreQueryFilters().AnyAsync(x => x.BranchId == id) || await _db.GatePasses.IgnoreQueryFilters().AnyAsync(x => x.BranchId == id)))
            return BadRequest(new { message = $"{b.Name} has a visitor register, which must be kept. Mark the branch inactive instead." });
        if (inUse)
            return BadRequest(new { message = $"{b.Name} still has classes, children, staff or branch admins. Move them first, or mark the branch inactive." });

        // Notices, banners, stories, parents and fees of only this branch become "every branch"
        foreach (var x in await _db.Announcements.IgnoreQueryFilters().Where(x => x.BranchId == id).ToListAsync()) x.BranchId = null;
        foreach (var x in await _db.SchoolBanners.IgnoreQueryFilters().Where(x => x.BranchId == id).ToListAsync()) x.BranchId = null;
        foreach (var x in await _db.Stories.IgnoreQueryFilters().Where(x => x.BranchId == id).ToListAsync()) x.BranchId = null;
        foreach (var x in await _db.Parents.IgnoreQueryFilters().Where(x => x.BranchId == id).ToListAsync()) x.BranchId = null;
        foreach (var x in await _db.FeeHeads.IgnoreQueryFilters().Where(x => x.BranchId == id).ToListAsync()) x.BranchId = null;
        foreach (var x in await _db.Enquiries.IgnoreQueryFilters().Where(x => x.BranchId == id).ToListAsync()) x.BranchId = null;
        foreach (var x in await _db.TransportBuses.IgnoreQueryFilters().Where(x => x.BranchId == id).ToListAsync()) x.BranchId = null;
        foreach (var x in await _db.TransportPeople.IgnoreQueryFilters().Where(x => x.BranchId == id).ToListAsync()) x.BranchId = null;
        foreach (var x in await _db.TransportRoutes.IgnoreQueryFilters().Where(x => x.BranchId == id).ToListAsync()) x.BranchId = null;
        _db.DayBookStarts.RemoveRange(await _db.DayBookStarts.IgnoreQueryFilters().Where(x => x.BranchId == id).ToListAsync());
        _db.DayBookCloses.RemoveRange(await _db.DayBookCloses.IgnoreQueryFilters().Where(x => x.BranchId == id).ToListAsync());
        _db.LibraryStockChecks.RemoveRange(await _db.LibraryStockChecks.IgnoreQueryFilters().Where(x => x.BranchId == id).ToListAsync());
        _db.StoreSets.RemoveRange(await _db.StoreSets.IgnoreQueryFilters().Where(x => x.BranchId == id).ToListAsync());
        _db.GateBlocks.RemoveRange(await _db.GateBlocks.IgnoreQueryFilters().Where(x => x.BranchId == id).ToListAsync());
        _db.Branches.Remove(b);
        await _db.SaveChangesAsync();
        await Audit("Deleted", id, $"Deleted branch {b.Name}");
        return Ok();
    }

    private async Task<string?> ValidateAsync(BranchRequest req, int? id)
    {
        var name = req.Name?.Trim() ?? "";
        if (name.Length == 0) return "Enter the branch name.";
        var lower = name.ToLower();
        if (await _db.Branches.AnyAsync(b => b.Id != id && b.Name.ToLower() == lower)) return $"There is already a branch called {name}.";
        var code = req.Code?.Trim().ToUpperInvariant();
        if (!string.IsNullOrEmpty(code))
        {
            if (!code.All(char.IsLetterOrDigit)) return "The short code can only have letters and numbers (e.g. HYD).";
            if (await _db.Branches.AnyAsync(b => b.Id != id && b.Code == code)) return $"Another branch already uses the code {code}.";
        }
        return null;
    }

    private static void Apply(Branch b, BranchRequest req)
    {
        b.Name = req.Name!.Trim();
        b.Code = string.IsNullOrWhiteSpace(req.Code) ? null : req.Code.Trim().ToUpperInvariant();
        b.Address = string.IsNullOrWhiteSpace(req.Address) ? null : req.Address.Trim();
        b.Phone = string.IsNullOrWhiteSpace(req.Phone) ? null : req.Phone.Trim();
    }

    private Task Audit(string action, int id, string description) =>
        _audit.LogAsync(action, "Branch", id.ToString(), description, User.Identity?.Name ?? "unknown",
            int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var uid) ? uid : null,
            null, null, HttpContext.Connection.RemoteIpAddress?.ToString());
}

public class BranchRequest
{
    [StringLength(100)] public string? Name { get; set; }
    [StringLength(10)]  public string? Code { get; set; }
    [StringLength(300)] public string? Address { get; set; }
    [StringLength(30)]  public string? Phone { get; set; }
    public bool IsActive { get; set; } = true;
}
