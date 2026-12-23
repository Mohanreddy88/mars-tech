namespace HrmsApi.Models;

/// <summary>
/// One signed-in browser or phone. A user can have many at the same time; each has its own refresh token, and
/// signing out ends only its own. Its id is in the access token ("sid" claim): no row = signed out.
/// </summary>
public class UserSession
{
    public string   Id        { get; set; } = Guid.NewGuid().ToString("N");
    public int      UserId    { get; set; }
    /// <summary>SHA-256 (hex) of the current refresh token; the token itself is never stored.</summary>
    public string   RefreshTokenHash { get; set; } = string.Empty;
    /// <summary>When the refresh token ends (moved forward on every refresh).</summary>
    public DateTime ExpiresAt { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public User User { get; set; } = null!;
}
