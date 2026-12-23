using HrmsApi.Data;
using HrmsApi.Models;
using Microsoft.EntityFrameworkCore;

namespace HrmsApi.Services;

/// <summary>Signed-in browsers and phones of a user (<see cref="UserSession"/>). The caller saves the changes.</summary>
public static class LoginSessions
{
    /// <summary>A new session beside the user's other ones; the user's sessions that ran out are removed.</summary>
    public static async Task<UserSession> StartAsync(HrmsDbContext db, int userId)
    {
        var now = DateTime.UtcNow;
        db.UserSessions.RemoveRange(await db.UserSessions.Where(s => s.UserId == userId && s.ExpiresAt <= now).ToListAsync());
        var session = new UserSession { UserId = userId };
        db.UserSessions.Add(session);
        return session;
    }

    /// <summary>Is this access token's session still signed in?</summary>
    public static Task<bool> IsSignedInAsync(HrmsDbContext db, int userId, string? sessionId) =>
        string.IsNullOrEmpty(sessionId)
            ? Task.FromResult(false)
            : db.UserSessions.AsNoTracking().AnyAsync(s => s.Id == sessionId && s.UserId == userId);

    /// <summary>Signs out one browser / phone.</summary>
    public static async Task EndAsync(HrmsDbContext db, int userId, string? sessionId) =>
        db.UserSessions.RemoveRange(await db.UserSessions.Where(s => s.UserId == userId && s.Id == sessionId).ToListAsync());

    /// <summary>Signs out every browser and phone of the user (the password changed), except the one given.</summary>
    public static async Task EndAllAsync(HrmsDbContext db, int userId, string? exceptSessionId = null) =>
        db.UserSessions.RemoveRange(await db.UserSessions.Where(s => s.UserId == userId && s.Id != exceptSessionId).ToListAsync());
}
