namespace HrmsApi.Models;

// ── Auth ─────────────────────────────────────────────────────────────────────

public record LoginRequest(string Username, string Password);

public record LoginResponse(string Token, string Username, string Role, DateTime ExpiresAt, int? EmployeeId = null, bool MustChangePassword = false,
    string? RefreshToken = null, DateTime? RefreshExpiresAt = null);

/// <summary>POST /api/auth/refresh</summary>
public record RefreshRequest(string RefreshToken);

/// <summary>POST /api/auth/logout — the device's push token (if any) is removed too.</summary>
public record LogoutRequest(string? DeviceToken);

// ── Employee ──────────────────────────────────────────────────────────────────

/// <summary>
/// Payload for creating or updating an employee.
/// Includes new statutory identity fields (IC, Tax, Bank, Department, ProfilePicture).
/// </summary>
public record EmployeeRequest(
    string   Name,
    string   Email,
    string   Phone,
    int?     DepartmentId,      // Changed from Department string to DepartmentId FK
    string   Designation,
    DateTime JoinDate,
    decimal  Salary,
    bool     IsActive,
    string   IcPassport,
    string   TaxNumber,
    int?     BankId,
    string   AccountNumber,
    string   ProfilePicture,    // Profile picture URL/path
    string?  Gender,            // Male / Female / Other
    string?  IdType           = null,   // "NRIC" or "Passport"
    string?  IdCountry        = null,   // country of the ID (Malaysia for NRIC)
    string?  PhoneCountryCode = null,   // e.g. "+60"
    DateTime? DateOfBirth     = null,   // date only
    decimal? EpfEmployeeRateOverride = null,   // % (null = company rate)
    decimal? EpfEmployerRateOverride = null,   // % (null = company rate)
    string?  Uan              = null,   // India: PF UAN (12 digits)
    string?  EsiNumber        = null,   // India: ESI IP number (10 digits)
    decimal? PfBasicDa        = null,   // India: monthly Basic + DA (null = whole salary)
    bool?    PfOptOut         = null,   // India: not a PF member. Left out (older clients, e.g. the
                                        // mobile app) = Uan / EsiNumber / PfBasicDa / PfOptOut kept on update
    int?     BranchId         = null    // school groups: the branch (null = unchanged / none on create, 0 = no branch)
);

// ── Attendance ────────────────────────────────────────────────────────────────

public record AttendanceRequest(
    int       EmployeeId,
    DateTime  Date,
    string    Status,
    DateTime? CheckIn,
    DateTime? CheckOut,
    string    Remarks
);

// ── Payroll ───────────────────────────────────────────────────────────────────

public record PayrollRequest(
    int     EmployeeId,
    int     Month,
    int     Year,
    decimal BasicSalary,
    decimal Allowances,
    decimal Deductions
);

// ── Password Reset ────────────────────────────────────────────────────────────

public record ForgotPasswordRequest(string Email);

public record ResetPasswordRequest(string Token, string NewPassword);

// ── User Management ───────────────────────────────────────────────────────────

public record UserRequest(
    string Username,
    string Email,
    string Password,
    string Role,
    bool   IsActive
);

public record UserUpdateRequest(
    string  Username,
    string  Email,
    string  Role,
    bool    IsActive,
    string? Password,  // optional — leave blank to keep existing password
    int?    BranchId = null  // school groups, Admin role: a branch admin of this branch (0 = every branch, null = unchanged)
);

// ── Bank Master ───────────────────────────────────────────────────────────────

public record BankMasterRequest(
    string Name,
    bool   IsActive
);
