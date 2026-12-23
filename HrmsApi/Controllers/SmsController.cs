using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using System.Text.RegularExpressions;
using HrmsApi.Data;
using HrmsApi.Models;
using HrmsApi.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace HrmsApi.Controllers;

/// <summary>
/// SMS to parents (India, MSG91) — see <see cref="SmsNotices"/>. Head office: connect the school's MSG91
/// auth key, choose when SMS goes (only when WhatsApp can't deliver, or always), the MSG91 template IDs,
/// send a test (Fees → WhatsApp &amp; SMS → Settings). The log is shared with WhatsApp
/// (<c>GET /api/school/whatsapp/messages</c>); a failed SMS is sent again here.
/// </summary>
[ApiController]
[Route("api/school/sms")]
[Authorize(Roles = UserAccess.Admin)]
[RequiresSchoolFeatures]
[RequiresIndia]
[BranchAdminAllowed]   // branch admins can send a failed SMS again; the settings are the head office's
public partial class SmsController : ControllerBase
{
    private readonly HrmsDbContext _db;
    private readonly SmsNotices _sms;
    private readonly WhatsAppNotices _wa;
    private readonly ISmsApi _api;
    private readonly IAuditService _audit;

    public SmsController(HrmsDbContext db, SmsNotices sms, WhatsAppNotices wa, ISmsApi api, IAuditService audit)
    {
        _db = db; _sms = sms; _wa = wa; _api = api; _audit = audit;
    }

    /// <summary>GET /api/school/sms/settings — connection, mode, template IDs; the suggested DLT / MSG91 wording.</summary>
    [HttpGet("settings")]
    public async Task<IActionResult> GetSettings() => Ok(View(await _wa.SettingsAsync()));

    /// <summary>PUT /api/school/sms/connection { authKey } — checked with MSG91 (credits shown when it says), stored encrypted.</summary>
    [HttpPut("connection")]
    [HeadOfficeOnly]
    public async Task<IActionResult> Connect([FromBody] SmsConnectRequest req)
    {
        if (!_sms.CanStoreSecrets) return BadRequest(new { message = "The server can't store the key safely (no server secret configured)." });
        var key = (req.AuthKey ?? "").Trim();
        if (key.Length < 10 || key.Any(char.IsWhiteSpace))
            return BadRequest(new { message = "Paste the whole auth key from MSG91 → Authkey (API).", field = "authKey" });

        decimal? credits;
        try { credits = await _api.CheckAsync(key, HttpContext.RequestAborted); }
        catch (SmsException ex) { return BadRequest(new { message = ex.Message, field = "authKey" }); }

        var s = await _wa.SettingsAsync();
        var first = s.SmsAuthKeyEncrypted == null;
        s.SmsAuthKeyEncrypted = _sms.Encrypt(key);
        s.SmsConnectedAt = DateTime.UtcNow;
        s.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();
        await Audit("Updated", $"MSG91 SMS {(first ? "connected" : "auth key changed")}{(credits != null ? $" ({credits} credits)" : "")}");
        return Ok(new { settings = View(s), credits });
    }

    /// <summary>DELETE /api/school/sms/connection — disconnects; SMS stops.</summary>
    [HttpDelete("connection")]
    [HeadOfficeOnly]
    public async Task<IActionResult> Disconnect()
    {
        var s = await _wa.SettingsAsync();
        s.SmsAuthKeyEncrypted = null;
        s.SmsConnectedAt = null;
        s.SmsMode = SmsNotices.Off;
        s.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();
        await Audit("Deleted", "MSG91 SMS disconnected; SMS off");
        return Ok(View(s));
    }

    /// <summary>PUT /api/school/sms/settings { mode, receiptTemplateId, dueTemplateId, notConfirmedTemplateId, admissionTemplateId }.</summary>
    [HttpPut("settings")]
    [HeadOfficeOnly]
    public async Task<IActionResult> Save([FromBody] SmsSettingsRequest req)
    {
        var s = await _wa.SettingsAsync();
        string? Id(string? v) => string.IsNullOrWhiteSpace(v) ? null : v.Trim();
        var ids = new[] { (Id(req.ReceiptTemplateId), "receiptTemplateId"), (Id(req.DueTemplateId), "dueTemplateId"),
                          (Id(req.NotConfirmedTemplateId), "notConfirmedTemplateId"), (Id(req.AdmissionTemplateId), "admissionTemplateId") };
        foreach (var (value, field) in ids)
            if (value != null && !TemplateId().IsMatch(value))
                return BadRequest(new { message = "Copy the template ID from MSG91 → SMS → Templates (letters and numbers only).", field });
        var mode = SmsNotices.Modes.Contains(req.Mode) ? req.Mode! : SmsNotices.Off;
        if (mode != SmsNotices.Off && _sms.AuthKey(s) == null) return BadRequest(new { message = "Connect MSG91 first." });
        if (mode != SmsNotices.Off && ids.All(i => i.Item1 == null))
            return BadRequest(new { message = "Type at least one template ID, or leave SMS off." });

        s.SmsMode = mode;
        s.SmsReceiptTemplateId = ids[0].Item1;
        s.SmsDueTemplateId = ids[1].Item1;
        s.SmsNotConfirmedTemplateId = ids[2].Item1;
        s.SmsAdmissionTemplateId = ids[3].Item1;
        s.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();
        await Audit("Updated", $"SMS {mode}; templates: receipt {ids[0].Item1 ?? "-"}, due {ids[1].Item1 ?? "-"}, " +
                               $"not confirmed {ids[2].Item1 ?? "-"}, admission {ids[3].Item1 ?? "-"}");
        return Ok(View(s));
    }

    /// <summary>POST /api/school/sms/test { kind, phone } — sends that template now with made-up values.</summary>
    [HttpPost("test")]
    [HeadOfficeOnly]
    public async Task<IActionResult> Test([FromBody] WhatsAppTestRequest req)
    {
        var s = await _wa.SettingsAsync();
        var kind = WhatsAppMessage.Kinds.Contains(req.Kind) ? req.Kind! : WhatsAppMessage.KindReceipt;
        var (phone, error) = PhoneNumbers.Normalize(req.Phone);
        if (phone == null) return BadRequest(new { message = error ?? "Enter the mobile number to send the test to.", field = "phone" });
        try
        {
            await _sms.SendTestAsync(s, kind, phone, HttpContext.RequestAborted);
            return Ok(new { message = $"MSG91 accepted it for {phone}. It should arrive within a minute — if not, check MSG91 → Reports." });
        }
        catch (SmsException ex) { return BadRequest(new { message = ex.Message }); }
    }

    /// <summary>POST /api/school/sms/messages/{id}/retry — a failed SMS again.</summary>
    [HttpPost("messages/{id:int}/retry")]
    public async Task<IActionResult> Retry(int id)
    {
        var error = await _sms.RetryAsync(id);
        if (error != null) return BadRequest(new { message = error });
        _wa.Kick();
        return Ok(new { id });
    }

    private object View(CompanySettings s)
    {
        var key = _sms.AuthKey(s);
        return new
        {
            connected = key != null,
            keyUnreadable = s.SmsAuthKeyEncrypted != null && key == null,
            connectedAt = s.SmsConnectedAt,
            mode = key == null ? SmsNotices.Off : s.SmsMode,
            receiptTemplateId = s.SmsReceiptTemplateId,
            dueTemplateId = s.SmsDueTemplateId,
            notConfirmedTemplateId = s.SmsNotConfirmedTemplateId,
            admissionTemplateId = s.SmsAdmissionTemplateId,
            templates = WhatsAppMessage.Kinds.Select(k =>
            {
                var dlt = SmsNotices.Suggested(s, k);
                return new { kind = k, dltText = dlt, msg91Text = SmsNotices.ForMsg91(dlt), values = SmsNotices.ValueNames[k] };
            })
        };
    }

    private Task Audit(string action, string description) =>
        _audit.LogAsync(action, "SMS", "settings", description, User.Identity?.Name ?? "unknown",
            int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var uid) ? uid : null,
            null, null, HttpContext.Connection.RemoteIpAddress?.ToString());

    [GeneratedRegex(@"^[A-Za-z0-9_-]{6,50}$")] private static partial Regex TemplateId();
}

public class SmsConnectRequest
{
    [StringLength(200)] public string? AuthKey { get; set; }
}

public class SmsSettingsRequest
{
    [StringLength(10)] public string? Mode { get; set; }
    [StringLength(50)] public string? ReceiptTemplateId { get; set; }
    [StringLength(50)] public string? DueTemplateId { get; set; }
    [StringLength(50)] public string? NotConfirmedTemplateId { get; set; }
    [StringLength(50)] public string? AdmissionTemplateId { get; set; }
}
