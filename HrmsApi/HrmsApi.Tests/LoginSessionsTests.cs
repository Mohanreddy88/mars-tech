using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using FluentAssertions;
using HrmsApi.Controllers;
using HrmsApi.Data;
using HrmsApi.Models;
using HrmsApi.Platform;
using HrmsApi.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace HrmsApi.Tests;

/// <summary>The same login on several browsers / phones: each keeps its own session, signing out ends only that one.</summary>
public class LoginSessionsTests
{
    private static HrmsDbContext Setup()
    {
        var db = new HrmsDbContext(new DbContextOptionsBuilder<HrmsDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        db.Users.AddRange(
            new User { Id = 1, Username = "admin", Email = "admin@school.test", Role = "Admin", PasswordHash = BCrypt.Net.BCrypt.HashPassword("secret-1") },
            new User { Id = 2, Username = "other", Email = "other@school.test", Role = "Admin", PasswordHash = BCrypt.Net.BCrypt.HashPassword("secret-2") });
        db.SaveChanges();
        return db;
    }

    private static AuthController Auth(HrmsDbContext db, string? sid = null)
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Jwt:Key"] = "unit-test-key-unit-test-key-unit-test-key", ["Jwt:Issuer"] = "t", ["Jwt:Audience"] = "t"
        }).Build();
        var tenant = new NoTenant();
        var claims = new List<Claim> { new(ClaimTypes.NameIdentifier, "1") };
        if (sid != null) claims.Add(new Claim(TokenService.SessionClaim, sid));
        return new AuthController(db, new TokenService(config, tenant), new NoEmail(), config, tenant)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(claims, "test")) } }
        };
    }

    private static async Task<(string sid, string refresh)> LoginAsync(HrmsDbContext db, string user = "admin", string password = "secret-1") =>
        Read(await Auth(db).Login(new LoginRequest(user, password)));

    private static (string sid, string refresh) Read(IActionResult r)
    {
        var res = (LoginResponse)((OkObjectResult)r).Value!;
        var sid = new JwtSecurityTokenHandler().ReadJwtToken(res.Token).Claims.Single(c => c.Type == TokenService.SessionClaim).Value;
        return (sid, res.RefreshToken!);
    }

    [Fact]
    public async Task A_second_login_keeps_the_first_signed_in()
    {
        var db = Setup();
        var laptop = await LoginAsync(db);
        var phone = await LoginAsync(db);

        phone.sid.Should().NotBe(laptop.sid);
        (await LoginSessions.IsSignedInAsync(db, 1, laptop.sid)).Should().BeTrue();
        (await LoginSessions.IsSignedInAsync(db, 1, phone.sid)).Should().BeTrue();

        // Both can renew, each keeping its own session; a used refresh token stops working
        Read(await Auth(db).Refresh(new RefreshRequest(laptop.refresh))).sid.Should().Be(laptop.sid);
        Read(await Auth(db).Refresh(new RefreshRequest(phone.refresh))).sid.Should().Be(phone.sid);
        await FluentActions.Invoking(() => Auth(db).Refresh(new RefreshRequest(laptop.refresh))).Should().ThrowAsync<UnauthorizedAccessException>();
    }

    [Fact]
    public async Task Signing_out_ends_only_that_device()
    {
        var db = Setup();
        var laptop = await LoginAsync(db);
        var phone = await LoginAsync(db);

        await Auth(db, laptop.sid).Logout(null);

        (await LoginSessions.IsSignedInAsync(db, 1, laptop.sid)).Should().BeFalse();
        (await LoginSessions.IsSignedInAsync(db, 1, phone.sid)).Should().BeTrue();
        await FluentActions.Invoking(() => Auth(db).Refresh(new RefreshRequest(laptop.refresh))).Should().ThrowAsync<UnauthorizedAccessException>();
    }

    [Fact]
    public async Task A_new_password_ends_the_other_sessions_of_that_user_only()
    {
        var db = Setup();
        var laptop = await LoginAsync(db);
        var phone = await LoginAsync(db);
        var other = await LoginAsync(db, "other", "secret-2");

        await LoginSessions.EndAllAsync(db, 1, laptop.sid);   // changed on the laptop
        await db.SaveChangesAsync();
        (await LoginSessions.IsSignedInAsync(db, 1, laptop.sid)).Should().BeTrue();
        (await LoginSessions.IsSignedInAsync(db, 1, phone.sid)).Should().BeFalse();

        await LoginSessions.EndAllAsync(db, 1);               // reset by email / set by an admin
        await db.SaveChangesAsync();
        (await LoginSessions.IsSignedInAsync(db, 1, laptop.sid)).Should().BeFalse();
        (await LoginSessions.IsSignedInAsync(db, 2, other.sid)).Should().BeTrue();
    }

    [Fact]
    public async Task A_session_only_works_for_its_own_user_and_expired_ones_are_removed()
    {
        var db = Setup();
        var old = await LoginAsync(db);
        (await LoginSessions.IsSignedInAsync(db, 2, old.sid)).Should().BeFalse();
        (await LoginSessions.IsSignedInAsync(db, 1, null)).Should().BeFalse();

        (await db.UserSessions.SingleAsync()).ExpiresAt = DateTime.UtcNow.AddMinutes(-1);
        await db.SaveChangesAsync();
        await FluentActions.Invoking(() => Auth(db).Refresh(new RefreshRequest(old.refresh))).Should().ThrowAsync<UnauthorizedAccessException>();
        var now = await LoginAsync(db);
        (await db.UserSessions.SingleAsync()).Id.Should().Be(now.sid);
    }

    private sealed class NoTenant : ITenantContext
    {
        public bool MultiTenant => false;
        public TenantInfo? Tenant => null;
        public bool IsPlatform => false;
        public string ConnectionString => "";
        public string TokenScope => "";
        public string FrontendUrl => "";
        public void Use(TenantInfo tenant) { }
        public void UsePlatform() { }
    }

    private sealed class NoEmail : IEmailService
    {
        public Task SendPayslipEmailAsync(string toEmail, string employeeName, string month, string year, decimal netSalary) => Task.CompletedTask;
        public Task SendBulkPayslipEmailsAsync(List<PayslipEmailData> recipients) => Task.CompletedTask;
        public Task SendEmailAsync(string toEmail, string subject, string body) => Task.CompletedTask;
        public Task SendEmailWithAttachmentAsync(string toEmail, string subject, string body, byte[] attachmentData, string attachmentName) => Task.CompletedTask;
        public Task SendAttendanceApprovedEmailAsync(string toEmail, string employeeName, DateTime startDate, DateTime endDate) => Task.CompletedTask;
        public Task SendAttendanceRejectedEmailAsync(string toEmail, string employeeName, DateTime startDate, DateTime endDate, string rejectionReason) => Task.CompletedTask;
        public Task SendLeaveApprovedEmailAsync(string toEmail, string employeeName, string leaveTypeName, DateTime startDate, DateTime endDate, decimal totalDays, string remarks) => Task.CompletedTask;
        public Task SendLeaveRejectedEmailAsync(string toEmail, string employeeName, string leaveTypeName, DateTime startDate, DateTime endDate, string remarks) => Task.CompletedTask;
    }
}
