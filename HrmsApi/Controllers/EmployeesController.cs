using HrmsApi.Data;
using HrmsApi.Models;
using HrmsApi.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;
using System.Text.Json;
using BCrypt.Net;
using HrmsApi.Platform;
using System.Security.Cryptography;

namespace HrmsApi.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize]
[BranchAdminAllowed]   // school groups: branch admins use this (data limited to their branch)
public class EmployeesController : ControllerBase
{
    private readonly HrmsDbContext _db;
    private readonly IAuditService _audit;
    private readonly ILogger<EmployeesController> _logger;
    private readonly IEmailQueue _emailQueue;
    private readonly ICompanySettingsService _company;
    private readonly ITenantContext _tenant;
    private readonly IAccountService _accounts;
    private readonly IWebHostEnvironment _env;
    /// <summary>Server secret for the staff Aadhaar numbers (SecretBox).</summary>
    private readonly string _secret;

    public EmployeesController(HrmsDbContext db, IAuditService audit, ILogger<EmployeesController> logger,
        IEmailQueue emailQueue, ICompanySettingsService company, ITenantContext tenant, IAccountService accounts,
        IWebHostEnvironment env, IConfiguration config)
    {
        _env    = env;
        _secret = config["Jwt:Key"] ?? "";
        _db     = db;
        _audit  = audit;
        _logger = logger;
        _emailQueue = emailQueue;
        _company    = company;
        _tenant     = tenant;
        _accounts   = accounts;
    }

    private string CurrentUser() => User.FindFirst(ClaimTypes.Name)?.Value ?? "system";
    private int?   CurrentUserId() { var v = User.FindFirst(ClaimTypes.NameIdentifier)?.Value; return int.TryParse(v, out var id) ? id : null; }

    /// <summary>
    /// School groups: staff of the branch the request is limited to (branch admin, or a branch picked
    /// at the top); everyone otherwise. Payroll and HR pages stay company-wide (one payroll).
    /// </summary>
    private IQueryable<Employee> InBranch(IQueryable<Employee> q) =>
        _db.BranchFilter is { } branch ? q.Where(e => e.BranchId == branch) : q;

    /// <summary>An employee the request may see (another branch's staff: not found).</summary>
    private Task<Employee?> FindInBranchAsync(int id) => InBranch(_db.Employees).FirstOrDefaultAsync(e => e.Id == id);

    /// <summary>Digits only (spaces / dashes removed); null when empty.</summary>
    private static string? Digits(string? v) { var d = new string((v ?? "").Where(char.IsDigit).ToArray()); return d.Length == 0 ? null : d; }

    /// <summary>Optional per-employee EPF rates must be valid percentages.</summary>
    private static string? EpfOverrideError(EmployeeRequest req)
    {
        static bool Bad(decimal? v) => v is < 0 or > 100;
        if (Bad(req.EpfEmployeeRateOverride)) return "EPF employee rate must be between 0 and 100%.";
        if (Bad(req.EpfEmployerRateOverride)) return "EPF employer rate must be between 0 and 100%.";
        // India payroll fields
        if (Digits(req.Uan) is { } uan && uan.Length != 12) return "UAN has 12 digits.";
        if (Digits(req.EsiNumber) is { } esi && esi.Length != 10 && esi.Length != 17) return "ESI number has 10 digits (IP number).";
        if (req.PfBasicDa is < 0) return "Basic + DA can't be negative.";
        if (req.PfBasicDa > req.Salary) return "Basic + DA can't be more than the monthly salary.";
        return null;
    }

    /// <summary>
    /// GET /api/employees
    /// Returns all employees with their department name and bank name for display in list/dropdown.
    /// </summary>
    [HttpGet]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> GetAll()
    {
        var employees = await InBranch(_db.Employees)
            .Include(e => e.Department)
            .Include(e => e.Bank)
            .OrderBy(e => e.Name)
            .Select(e => new
            {
                e.Id, e.EmployeeCode, e.Name, e.Email, e.Phone,
                e.DepartmentId,
                DepartmentName = e.Department != null ? e.Department.Name : null,
                e.Designation,
                e.JoinDate, e.Salary, e.IsActive,
                e.BankId, e.AccountNumber,
                BankName = e.Bank != null ? e.Bank.Name : null,
                e.Gender,
                e.PhoneCountryCode, e.IdType, e.IcPassport, e.IdCountry, e.TaxNumber, e.ProfilePicture, e.DateOfBirth,
                e.EpfEmployeeRateOverride, e.EpfEmployerRateOverride, e.Uan, e.EsiNumber, e.PfBasicDa, e.PfOptOut,
                e.BranchId, BranchName = _db.Branches.Where(b => b.Id == e.BranchId).Select(b => b.Name).FirstOrDefault()
            })
            .ToListAsync();

        // Remove duplicates in memory
        var uniqueEmployees = employees
            .GroupBy(e => e.Id)
            .Select(g => g.First())
            .ToList();

        return Ok(uniqueEmployees);
    }

    /// <summary>
    /// GET /api/employees/active
    /// Returns only active employees (IsActive = true) for dropdowns and filters.
    /// </summary>
    [HttpGet("active")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> GetActive()
    {
        var employees = await InBranch(_db.Employees)
            .Where(e => e.IsActive)
            .Include(e => e.Department)
            .Include(e => e.Bank)
            .OrderBy(e => e.Name)
            .Select(e => new
            {
                e.Id, e.EmployeeCode, e.Name, e.Email, e.Phone,
                e.DepartmentId,
                DepartmentName = e.Department != null ? e.Department.Name : null,
                e.Designation,
                e.JoinDate, e.Salary, e.IsActive,
                e.BankId, e.AccountNumber,
                BankName = e.Bank != null ? e.Bank.Name : null,
                e.Gender,
                e.PhoneCountryCode, e.IdType, e.IcPassport, e.IdCountry, e.TaxNumber, e.ProfilePicture, e.DateOfBirth,
                e.EpfEmployeeRateOverride, e.EpfEmployerRateOverride, e.Uan, e.EsiNumber, e.PfBasicDa, e.PfOptOut,
                e.BranchId, BranchName = _db.Branches.Where(b => b.Id == e.BranchId).Select(b => b.Name).FirstOrDefault()
            })
            .ToListAsync();

        // Remove duplicates in memory
        var uniqueEmployees = employees
            .GroupBy(e => e.Id)
            .Select(g => g.First())
            .ToList();

        return Ok(uniqueEmployees);
    }

    /// <summary>
    /// GET /api/employees/{id}
    /// Returns a single employee record including department and bank details.
    /// </summary>
    [HttpGet("{id:int}")]
    public async Task<IActionResult> GetById(int id)
    {
        // Admins: any employee. Others: only their own record (the web navbar loads it for the photo).
        if (!User.IsInRole("Admin") && await _db.CurrentEmployeeIdAsync(User) != id)
            return Forbid();

        var emp = await InBranch(_db.Employees)
            .Include(e => e.Department)
            .Include(e => e.Bank)
            .Where(e => e.Id == id)
            .Select(e => new
            {
                e.Id, e.EmployeeCode, e.Name, e.Email, e.Phone,
                e.DepartmentId,
                DepartmentName = e.Department != null ? e.Department.Name : null,
                e.Designation,
                e.JoinDate, e.Salary, e.IsActive,
                e.BankId, e.AccountNumber,
                BankName = e.Bank != null ? e.Bank.Name : null,
                e.Gender,
                e.PhoneCountryCode, e.IdType, e.IcPassport, e.IdCountry, e.TaxNumber, e.ProfilePicture, e.DateOfBirth,
                e.EpfEmployeeRateOverride, e.EpfEmployerRateOverride, e.Uan, e.EsiNumber, e.PfBasicDa, e.PfOptOut,
                e.BranchId, BranchName = _db.Branches.Where(b => b.Id == e.BranchId).Select(b => b.Name).FirstOrDefault()
            })
            .FirstOrDefaultAsync()
            ?? throw new KeyNotFoundException($"Employee {id} not found.");

        return Ok(emp);
    }

    /// <summary>
    /// POST /api/employees
    /// Creates a new employee record.
    /// </summary>
    [HttpPost]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> Create([FromBody] EmployeeRequest req)
    {
        var (id, idField, idError) = EmployeeIdentity.Check(req);
        if (id == null) return BadRequest(new { message = idError, field = idField });
        if (EpfOverrideError(req) is { } epfErr) return BadRequest(new { message = epfErr, field = "epf" });

        // One email = one employee (the login is linked by email)
        var email = (req.Email ?? "").Trim();
        if (await _db.Employees.AnyAsync(e => e.Email.ToLower() == email.ToLower()))
            return BadRequest(new { message = $"Another employee already uses {email}.", field = "email" });

        // Validate department exists if provided
        if (req.DepartmentId.HasValue)
        {
            var deptExists = await _db.Departments.AnyAsync(d => d.Id == req.DepartmentId.Value);
            if (!deptExists)
                throw new KeyNotFoundException($"Department with ID {req.DepartmentId} not found.");
        }

        // Validate bank exists if provided
        if (req.BankId.HasValue)
        {
            var bankExists = await _db.BankMasters.AnyAsync(b => b.Id == req.BankId.Value);
            if (!bankExists)
                throw new KeyNotFoundException($"Bank with ID {req.BankId} not found.");
        }

        // Auto-generate employee code - find the highest sequence number from all employee codes
        var allEmployeeCodes = await _db.Employees
            .Where(e => e.EmployeeCode.StartsWith("EMP"))
            .Select(e => e.EmployeeCode)
            .ToListAsync();
        
        int nextSequence = 1;
        if (allEmployeeCodes.Any())
        {
            var sequenceNumbers = allEmployeeCodes
                .Select(code => 
                {
                    if (code.Length > 3 && int.TryParse(code.Substring(3), out int num))
                        return num;
                    return 0;
                })
                .Where(num => num > 0)
                .ToList();
            
            if (sequenceNumbers.Any())
            {
                nextSequence = sequenceNumbers.Max() + 1;
            }
        }
        
        var employeeCode = $"EMP{nextSequence:D6}";

        // Convert JoinDate to UTC - PostgreSQL requires UTC timestamps
        var joinDateUtc = req.JoinDate.Kind == DateTimeKind.Unspecified
            ? DateTime.SpecifyKind(req.JoinDate, DateTimeKind.Utc)
            : req.JoinDate.ToUniversalTime();

        var emp = new Employee
        {
            EmployeeCode   = employeeCode,
            Name           = req.Name,
            Email          = req.Email,
            Phone          = id.Phone,
            PhoneCountryCode = id.PhoneCountryCode,
            DateOfBirth    = id.DateOfBirth,
            TaxNumber      = req.TaxNumber?.Trim() ?? string.Empty,
            ProfilePicture = req.ProfilePicture ?? string.Empty,
            DepartmentId   = req.DepartmentId,
            Designation    = req.Designation,
            JoinDate       = joinDateUtc,
            Salary         = req.Salary,
            IsActive       = req.IsActive,
            BankId         = req.BankId,
            AccountNumber  = req.AccountNumber,
            Gender         = req.Gender ?? string.Empty,
            EpfEmployeeRateOverride = req.EpfEmployeeRateOverride,
            EpfEmployerRateOverride = req.EpfEmployerRateOverride,
            Uan            = Digits(req.Uan),
            EsiNumber      = Digits(req.EsiNumber),
            PfBasicDa      = req.PfBasicDa,
            PfOptOut       = req.PfOptOut ?? false,
            BranchId       = req.BranchId is > 0 ? req.BranchId : null
        };

        EmployeeIdentity.Apply(emp, id, _secret);

        _db.Employees.Add(emp);
        
        try
        {
            await _db.SaveChangesAsync();
        }
        catch (DbUpdateException ex)
        {
            var innerException = ex.InnerException?.Message ?? ex.Message;
            return StatusCode(500, new
            {
                error = "Database update failed",
                message = ex.Message,
                innerException,
                employeeCode,
                stackTrace = ex.StackTrace
            });
        }

        // Auto-create a login for the employee and email them a "Set my password" link.
        // Username = part of email before '@'  (e.g. "john.doe@company.com" → "john.doe")
        var userCreated = false;
        var userAlreadyExists = false;
        var welcomeEmailSent = false;
        var generatedUsername = _accounts.UsernameFor(emp.Email);

        var existingUser = await _db.Users
            .FirstOrDefaultAsync(u => u.Email.ToLower() == emp.Email.ToLower()
                               || u.Username.ToLower() == generatedUsername);

        if (existingUser == null)
        {
            try
            {
                var newUser = _accounts.NewUser(emp.Email, generatedUsername, "Employee");
                _db.Users.Add(newUser);
                await _db.SaveChangesAsync();
                userCreated = true;
                welcomeEmailSent = await _accounts.SendWelcomeAsync(newUser, emp.Name);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to auto-create user for employee {Email}", emp.Email);
            }
        }
        else
        {
            userAlreadyExists = true;
        }

        await _audit.LogAsync(
            action:      "Created",
            entityType:  "Employee",
            entityId:    emp.Id.ToString(),
            description: $"Created employee {emp.Name} ({employeeCode})" + (userCreated ? $" and auto-created user account ({generatedUsername})" : ""),
            username:    CurrentUser(),
            userId:      CurrentUserId(),
            newValues:   JsonSerializer.Serialize(new { emp.Name, emp.Email, emp.Designation, emp.Salary, emp.IsActive }),
            ipAddress:   HttpContext.Connection.RemoteIpAddress?.ToString());

        return CreatedAtAction(nameof(GetById), new { id = emp.Id }, new {
            message      = "Employee created successfully",
            employeeCode,
            id           = emp.Id,
            userCreated,
            userAlreadyExists,
            username     = userCreated ? generatedUsername : null,
            welcomeEmailSent,
            email        = emp.Email
        });
    }

    /// <summary>
    /// POST /api/employees/{id}/send-welcome
    /// Emails the employee a new "Set my password" link (creates their login if it is missing).
    /// Use when the first link expired or the email was lost. Their current password keeps working
    /// until they use the link.
    /// </summary>
    [HttpPost("{id:int}/send-welcome")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> SendWelcome(int id)
    {
        var emp = await FindInBranchAsync(id)
            ?? throw new KeyNotFoundException($"Employee {id} not found.");
        if (string.IsNullOrWhiteSpace(emp.Email) || !emp.Email.Contains('@'))
            return BadRequest(new { message = "This employee has no valid email address." });

        var user = await _db.Users.FirstOrDefaultAsync(u => u.Email.ToLower() == emp.Email.ToLower());
        var created = false;
        if (user == null)
        {
            var username = _accounts.UsernameFor(emp.Email);
            if (await _db.Users.AnyAsync(u => u.Username.ToLower() == username))
                return BadRequest(new { message = $"The username \"{username}\" is already used by another login. Change it under Master → Users." });
            user = _accounts.NewUser(emp.Email, username, "Employee");
            _db.Users.Add(user);
            await _db.SaveChangesAsync();
            created = true;
        }
        if (!user.IsActive)
            return BadRequest(new { message = "This login is deactivated. Activate it under Master → Users first." });

        var sent = await _accounts.SendWelcomeAsync(user, emp.Name);
        if (!sent) return StatusCode(500, new { message = "The email could not be queued. Please try again." });

        await _audit.LogAsync(
            action:      "Updated",
            entityType:  "Employee",
            entityId:    emp.Id.ToString(),
            description: $"Sent login email to {emp.Name} ({user.Email})" + (created ? $" and created user account ({user.Username})" : ""),
            username:    CurrentUser(),
            userId:      CurrentUserId(),
            ipAddress:   HttpContext.Connection.RemoteIpAddress?.ToString());

        return Ok(new { message = $"Login email sent to {user.Email}.", username = user.Username, email = user.Email, userCreated = created });
    }

    /// <summary>
    /// PUT /api/employees/{id}
    /// Updates an existing employee record.
    /// </summary>
    [HttpPut("{id:int}")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> Update(int id, [FromBody] EmployeeRequest req)
    {
        var emp = await FindInBranchAsync(id)
            ?? throw new KeyNotFoundException($"Employee {id} not found.");

        var (ident, idField, idError) = EmployeeIdentity.Check(req, emp);
        if (ident == null) return BadRequest(new { message = idError, field = idField });
        if (EpfOverrideError(req) is { } epfErr) return BadRequest(new { message = epfErr, field = "epf" });

        // Validate department if changed
        if (req.DepartmentId.HasValue)
        {
            var deptExists = await _db.Departments.AnyAsync(d => d.Id == req.DepartmentId.Value);
            if (!deptExists)
                throw new KeyNotFoundException($"Department with ID {req.DepartmentId} not found.");
        }

        // Validate bank if changed
        if (req.BankId.HasValue)
        {
            var bankExists = await _db.BankMasters.AnyAsync(b => b.Id == req.BankId.Value);
            if (!bankExists)
                throw new KeyNotFoundException($"Bank with ID {req.BankId} not found.");
        }

        // Convert JoinDate to UTC - PostgreSQL requires UTC timestamps
        var joinDateUtc = req.JoinDate.Kind == DateTimeKind.Unspecified
            ? DateTime.SpecifyKind(req.JoinDate, DateTimeKind.Utc)
            : req.JoinDate.ToUniversalTime();

        var oldSnap = JsonSerializer.Serialize(new { emp.Name, emp.Email, emp.Designation, emp.Salary, emp.IsActive });

        // The login is linked by email: a new email must not belong to another employee or login
        var oldEmail = emp.Email;
        var newEmail = (req.Email ?? "").Trim();
        if (!string.Equals(oldEmail, newEmail, StringComparison.OrdinalIgnoreCase))
        {
            if (await _db.Employees.AnyAsync(e => e.Id != id && e.Email.ToLower() == newEmail.ToLower()))
                return BadRequest(new { message = $"Another employee already uses {newEmail}.", field = "email" });
            if (await _db.Users.AnyAsync(u => u.Email.ToLower() == newEmail.ToLower()))
                return BadRequest(new { message = $"{newEmail} is already used by another login (Master → Users).", field = "email" });
        }

        emp.Name           = req.Name;
        emp.Email          = newEmail;
        emp.Phone          = ident.Phone;
        emp.PhoneCountryCode = ident.PhoneCountryCode;
        EmployeeIdentity.Apply(emp, ident, _secret);
        emp.DateOfBirth    = ident.DateOfBirth;
        emp.TaxNumber      = req.TaxNumber?.Trim() ?? string.Empty;
        emp.ProfilePicture = req.ProfilePicture ?? string.Empty;
        emp.DepartmentId   = req.DepartmentId;
        emp.Designation    = req.Designation;
        emp.JoinDate       = joinDateUtc;
        emp.Salary         = req.Salary;
        emp.IsActive       = req.IsActive;
        emp.BankId         = req.BankId;
        emp.AccountNumber  = req.AccountNumber;
        emp.Gender         = req.Gender ?? string.Empty;
        emp.EpfEmployeeRateOverride = req.EpfEmployeeRateOverride;
        emp.EpfEmployerRateOverride = req.EpfEmployerRateOverride;
        // India fields: only clients that know them (they always send pfOptOut) may change them, so an
        // older client — the mobile app — editing an employee doesn't blank the UAN / ESI number.
        if (req.PfOptOut is { } pfOptOut)
        {
            emp.Uan       = Digits(req.Uan);
            emp.EsiNumber = Digits(req.EsiNumber);
            emp.PfBasicDa = req.PfBasicDa;
            emp.PfOptOut  = pfOptOut;
        }
        // School groups: the head office moves staff between branches (a branch admin can't: see HrmsDbContext)
        if (req.BranchId is { } branchId)
        {
            emp.BranchId = branchId > 0 ? branchId : null;
        }

        await _db.SaveChangesAsync();

        // Keep the employee's login in step (email, active / inactive)
        var loginNote = await _accounts.SyncFromEmployeeAsync(oldEmail, emp);

        await _audit.LogAsync(
            action:      "Updated",
            entityType:  "Employee",
            entityId:    id.ToString(),
            description: $"Updated employee {emp.Name} ({emp.EmployeeCode})" + (loginNote != null ? $"; {loginNote}" : ""),
            username:    CurrentUser(),
            userId:      CurrentUserId(),
            oldValues:   oldSnap,
            newValues:   JsonSerializer.Serialize(new { emp.Name, emp.Email, emp.Designation, emp.Salary, emp.IsActive }),
            ipAddress:   HttpContext.Connection.RemoteIpAddress?.ToString());

        return Ok(new { message = "Employee updated", loginNote });
    }

    /// <summary>GET /api/employees/{id}/aadhaar — the full Aadhaar number (each view is logged).</summary>
    [HttpGet("{id:int}/aadhaar")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> ShowAadhaar(int id)
    {
        var emp = await FindInBranchAsync(id) ?? throw new KeyNotFoundException($"Employee {id} not found.");
        if (emp.AadhaarEncrypted == null) return NotFound(new { message = "No Aadhaar number is saved for this person." });
        var plain = SecretBox.TryDecrypt(emp.AadhaarEncrypted, _secret, IndiaSchool.StaffAadhaarPurpose);
        if (plain == null) return BadRequest(new { message = "The saved Aadhaar number can't be read (the server key changed). Enter it again." });
        await _audit.LogAsync("Viewed", "EmployeeAadhaar", id.ToString(), $"Viewed the Aadhaar number of {emp.Name}",
            CurrentUser(), CurrentUserId(), null, null, HttpContext.Connection.RemoteIpAddress?.ToString());
        return Ok(new { aadhaar = IndiaSchool.FormatAadhaar(plain) });
    }

    /// <summary>
    /// POST /api/employees/id-cards { ids } — staff ID cards as a PDF, 10 per A4 page: the people chosen
    /// (one or many), or every active one when none are named.
    /// </summary>
    [HttpPost("id-cards")]
    [Authorize(Roles = "Admin")]
    [RequiresIndia]
    public async Task<IActionResult> IdCards([FromBody] StaffIdCardsRequest req)
    {
        var q = InBranch(_db.Employees).AsNoTracking().Include(e => e.Department).AsQueryable();
        q = req.Ids is { Count: > 0 } ? q.Where(e => req.Ids.Contains(e.Id)) : q.Where(e => e.IsActive);
        var staff = await q.OrderBy(e => e.Name).ToListAsync();
        if (staff.Count == 0) return BadRequest(new { message = "Choose at least one person." });

        var company = await _company.GetAsync();
        var pdf = StaffIdCardsPdf.Generate(company, staff.Select(e => new StaffCard(e, ReadPhoto(e.ProfilePicture))).ToList());
        await _audit.LogAsync("Printed", "Employee", staff.Count == 1 ? staff[0].Id.ToString() : "0",
            staff.Count == 1 ? $"Printed the ID card of {staff[0].Name}" : $"Printed {staff.Count} staff ID cards",
            CurrentUser(), CurrentUserId(), null, null, HttpContext.Connection.RemoteIpAddress?.ToString());
        return File(pdf, "application/pdf", staff.Count == 1 ? $"ID-Card-{staff[0].EmployeeCode}.pdf" : "Staff-ID-Cards.pdf");
    }

    /// <summary>The uploaded profile picture ("/uploads/…/profiles/x.jpg"), or null. Never reads outside the uploads folder.</summary>
    private byte[]? ReadPhoto(string? url)
    {
        if (string.IsNullOrWhiteSpace(url) || string.IsNullOrEmpty(_env.WebRootPath)) return null;
        try
        {
            var root = Path.GetFullPath(Path.Combine(_env.WebRootPath, "uploads")) + Path.DirectorySeparatorChar;
            var file = Path.GetFullPath(Path.Combine(_env.WebRootPath, url.Split('?')[0].TrimStart('/')));
            return file.StartsWith(root, StringComparison.OrdinalIgnoreCase) && System.IO.File.Exists(file) ? System.IO.File.ReadAllBytes(file) : null;
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or NotSupportedException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>
    /// DELETE /api/employees/{id}
    /// Deletes an employee and all related records (cascades).
    /// </summary>
    [HttpDelete("{id:int}")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> Delete(int id)
    {
        var emp = await FindInBranchAsync(id)
            ?? throw new KeyNotFoundException($"Employee {id} not found.");

        if (await _db.LibraryLoans.IgnoreQueryFilters().AnyAsync(l => l.EmployeeId == id && l.ClosedOn == null))
            return BadRequest(new { message = $"{emp.Name} still has a library book. Take it back first." });

        var empName = emp.Name;
        var empCode = emp.EmployeeCode;
        var empEmail = emp.Email;
        _db.Employees.Remove(emp);
        await _db.SaveChangesAsync();

        // Someone who no longer works here must not be able to log in (login kept for the audit trail)
        var loginNote = await _accounts.DeactivateForEmployeeAsync(empEmail);

        await _audit.LogAsync(
            action:      "Deleted",
            entityType:  "Employee",
            entityId:    id.ToString(),
            description: $"Deleted employee {empName} ({empCode})" + (loginNote != null ? $"; {loginNote}" : ""),
            username:    CurrentUser(),
            userId:      CurrentUserId(),
            ipAddress:   HttpContext.Connection.RemoteIpAddress?.ToString());

        return NoContent();
    }
}

public class StaffIdCardsRequest
{
    /// <summary>The people to print; empty = every active one.</summary>
    public List<int>? Ids { get; set; }
}
