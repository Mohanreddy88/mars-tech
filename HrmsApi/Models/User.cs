namespace HrmsApi.Models;

/// <summary>
/// System user account — used for login and role-based access.
/// </summary>
public class User
{
    public int       Id                       { get; set; }
    public string    Username                 { get; set; } = string.Empty;
    public string    Email                    { get; set; } = string.Empty;
    public string    PasswordHash             { get; set; } = string.Empty;
    public string    Role                     { get; set; } = "Admin";
    /// <summary>Admins only: a branch admin sees just this branch (null = every branch).</summary>
    public int?      BranchId                 { get; set; }
    public bool      IsActive                 { get; set; } = true;
    public DateTime  CreatedAt                { get; set; } = DateTime.UtcNow;

    // ── Password reset ────────────────────────────────────
    public string?   PasswordResetToken       { get; set; }
    public DateTime? PasswordResetTokenExpiry { get; set; }

    // ── Force password change on first login ──────────────
    public bool MustChangePassword { get; set; } = false;

    // ── Not used any more ─────────────────────────────────
    // Before UserSession a user had one session, kept here. The migration copied it to UserSessions; the
    // columns only stay so an older version of the app can still run on the database.
    public string? CurrentSessionId { get; set; }
    public string?   RefreshTokenHash      { get; set; }
    public DateTime? RefreshTokenExpiresAt { get; set; }
}

/// <summary>
/// A phone that receives push notifications for a login (Firebase Cloud Messaging token).
/// </summary>
public class DeviceToken
{
    public int      Id         { get; set; }
    public int      UserId     { get; set; }
    public string   Token      { get; set; } = string.Empty;
    /// <summary>"android" or "ios".</summary>
    public string   Platform   { get; set; } = "android";
    public DateTime CreatedAt  { get; set; } = DateTime.UtcNow;
    public DateTime LastSeenAt { get; set; } = DateTime.UtcNow;

    public User User { get; set; } = null!;
}
