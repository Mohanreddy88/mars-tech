using System.Security.Claims;
using HrmsApi.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.EntityFrameworkCore;

namespace HrmsApi.Services;

/// <summary>
/// The branch this request is limited to (see Models/Branch.cs):
///   • a branch admin (an Admin login with User.BranchId) — always their own branch;
///   • an admin without a branch — the branch picked in the header (X-Branch-Id), or every branch;
///   • everyone else (teachers, parents, employees) — no branch limit; their own access rules apply.
/// Worked out from the database on every request; the header is only a choice among branches that exist.
/// </summary>
public sealed class BranchScope
{
    public const string Header = "X-Branch-Id";

    /// <summary>The branch to limit to, or null for every branch.</summary>
    public int? BranchId { get; set; }

    /// <summary>The login is a branch admin: limited to its branch, no HR / payroll / settings pages.</summary>
    public bool IsBranchAdmin { get; set; }
}

/// <summary>Sets <see cref="BranchScope"/> and the database's branch filter for the request.</summary>
public class BranchScopeMiddleware
{
    private readonly RequestDelegate _next;

    public BranchScopeMiddleware(RequestDelegate next) => _next = next;

    public async Task InvokeAsync(HttpContext context, ILogger<BranchScopeMiddleware> logger)
    {
        var path = context.Request.Path;
        if (path.StartsWithSegments("/api") && !path.StartsWithSegments("/api/platform")
            && context.User.Identity?.IsAuthenticated == true && context.User.IsInRole(UserAccess.Admin)
            && int.TryParse(context.User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
        {
            try
            {
                var db = context.RequestServices.GetRequiredService<HrmsDbContext>();
                var scope = context.RequestServices.GetRequiredService<BranchScope>();
                var own = await db.Users.AsNoTracking().Where(u => u.Id == userId).Select(u => u.BranchId).FirstOrDefaultAsync();
                if (own != null)
                {
                    scope.BranchId = own;
                    scope.IsBranchAdmin = true;
                }
                else if (int.TryParse(context.Request.Headers[BranchScope.Header].FirstOrDefault(), out var picked)
                         && await db.Branches.AnyAsync(b => b.Id == picked && b.IsActive))
                {
                    scope.BranchId = picked;
                }
                db.BranchFilter = scope.BranchId;
            }
            catch (Exception ex)
            {
                // A company database without the Branches table yet (before its update) works as before
                logger.LogDebug(ex, "Branch scope not set for {Path}", path);
            }
        }
        await _next(context);
    }
}

/// <summary>
/// Report pages (Insights, Analytics, the HR part of the Dashboard): when the head office picked a
/// branch, staff figures are that branch's (HrmsDbContext.StaffBranchFilter). Not for payroll runs,
/// leave approvals or statutory returns — those always cover every employee.
/// </summary>
[AttributeUsage(AttributeTargets.Class)]
public sealed class StaffFollowsBranchAttribute : Attribute, IActionFilter
{
    public void OnActionExecuting(ActionExecutingContext context)
    {
        var db = context.HttpContext.RequestServices.GetService<HrmsDbContext>();
        if (db != null) db.StaffBranchFilter = db.BranchFilter;
    }

    public void OnActionExecuted(ActionExecutedContext context) { }
}

/// <summary>Marks controllers / actions a branch admin may use (the school pages, staff, own account).</summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class BranchAdminAllowedAttribute : Attribute { }

/// <summary>
/// Inside an allowed controller: changes shared by every branch (school switch and timings, academic
/// years, exams and grade scale, fee settings and price lists) — the head office only.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class HeadOfficeOnlyAttribute : Attribute { }

/// <summary>
/// Deny by default: a branch admin can only reach endpoints marked [BranchAdminAllowed] (or open to
/// everyone), and never one marked [HeadOfficeOnly]. Payroll, leave approvals, HR attendance,
/// reports, users and settings stay with the head office.
/// </summary>
public sealed class BranchAdminGateFilter : IAsyncActionFilter
{
    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var scope = context.HttpContext.RequestServices.GetService<BranchScope>();
        if (scope is { IsBranchAdmin: true } && context.ActionDescriptor is ControllerActionDescriptor action)
        {
            var allowed =
                action.ControllerTypeInfo.IsDefined(typeof(BranchAdminAllowedAttribute), true)
                || action.MethodInfo.IsDefined(typeof(BranchAdminAllowedAttribute), true)
                || action.MethodInfo.IsDefined(typeof(AllowAnonymousAttribute), true)
                || action.ControllerTypeInfo.IsDefined(typeof(AllowAnonymousAttribute), true);
            if (action.MethodInfo.IsDefined(typeof(HeadOfficeOnlyAttribute), true)) allowed = false;
            if (!allowed)
            {
                context.Result = new ObjectResult(new { message = "Branch admins can't open this page. Ask the head office." })
                    { StatusCode = StatusCodes.Status403Forbidden };
                return;
            }
        }
        await next();
    }
}
