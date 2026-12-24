using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using HrmsApi.Data;
using HrmsApi.Models;
using HrmsApi.Platform;
using HrmsApi.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace HrmsApi.Controllers;

/// <summary>
/// Online fee payments (India schools, Razorpay) — see <see cref="OnlineFeePayments"/>.
///   Admins: connect the school's Razorpay keys (Master → Online Payments), switch it on, see every
///   payment, check one with Razorpay, refund.
///   Parents: start a payment for invoices they pick, confirm it after Razorpay's checkout.
/// </summary>
[ApiController]
[Route("api/school/fees/online")]
[Authorize]
[RequiresSchoolFeatures]
[RequiresIndia]
[BranchAdminAllowed]   // branch admins see their branch's payments; settings are the head office's
public class OnlinePaymentsController : ControllerBase
{
    private readonly HrmsDbContext _db;
    private readonly OnlineFeePayments _online;
    private readonly IRazorpayApi _api;
    private readonly IAuditService _audit;
    private readonly ITenantContext _tenant;

    public OnlinePaymentsController(HrmsDbContext db, OnlineFeePayments online, IRazorpayApi api, IAuditService audit, ITenantContext tenant)
    {
        _db = db; _online = online; _api = api; _audit = audit; _tenant = tenant;
    }

    // ════════════════════════════ Settings (admins) ════════════════════════════

    /// <summary>GET /api/school/fees/online/settings — connection, switch, part payments, the webhook address to give Razorpay.</summary>
    [HttpGet("settings")]
    [Authorize(Roles = UserAccess.Admin)]
    public async Task<IActionResult> GetSettings() => Ok(SettingsView(await _online.SettingsAsync()));

    /// <summary>
    /// PUT /api/school/fees/online/keys { keyId, keySecret, webhookSecret } — connects the school's Razorpay
    /// account. The keys are tested with Razorpay first, then stored encrypted; the secrets are never shown again.
    /// Leave keySecret empty to change only the webhook secret.
    /// </summary>
    [HttpPut("keys")]
    [HeadOfficeOnly]
    [Authorize(Roles = UserAccess.Admin)]
    public async Task<IActionResult> ConnectKeys([FromBody] RazorpayKeysRequest req)
    {
        if (!_online.CanStoreSecrets) return BadRequest(new { message = "The server can't store keys safely (no server secret configured)." });
        var s = await _online.SettingsAsync();
        var keyId = (req.KeyId ?? "").Trim();
        var keySecret = (req.KeySecret ?? "").Trim();
        var webhookSecret = (req.WebhookSecret ?? "").Trim();

        if (!(keyId.StartsWith("rzp_test_") || keyId.StartsWith("rzp_live_")) || keyId.Length > 50 || keyId.Any(char.IsWhiteSpace))
            return BadRequest(new { message = "The Key ID starts with rzp_test_ or rzp_live_.", field = "keyId" });

        var sameKey = keyId == s.RazorpayKeyId && _online.Keys(s) != null;
        if (keySecret.Length == 0 && !sameKey)
            return BadRequest(new { message = "Paste the Key Secret too (it's shown once, when the key is made).", field = "keySecret" });
        if (keySecret.Length > 0 && (keySecret.Length < 10 || keySecret.Length > 100 || keySecret.Any(char.IsWhiteSpace)))
            return BadRequest(new { message = "Paste the whole Key Secret.", field = "keySecret" });
        if (webhookSecret.Length > 100) return BadRequest(new { message = "The webhook secret is too long.", field = "webhookSecret" });

        if (keySecret.Length > 0)
        {
            var problem = await _api.CheckKeysAsync(new RazorpayKeys(keyId, keySecret), HttpContext.RequestAborted);
            if (problem != null) return BadRequest(new { message = problem, field = "keySecret" });
            s.RazorpayKeySecretEncrypted = _online.Encrypt(keySecret, OnlineFeePayments.KeyPurpose);
        }
        var wasMode = s.RazorpayKeyId?.StartsWith("rzp_test_") == true ? "test" : s.RazorpayKeyId != null ? "live" : null;
        s.RazorpayKeyId = keyId;
        // First connection: parents see "Pay online" straight away (the admin can switch it off)
        if (wasMode == null) s.OnlinePaymentsEnabled = true;
        if (webhookSecret.Length > 0) s.RazorpayWebhookSecretEncrypted = _online.Encrypt(webhookSecret, OnlineFeePayments.WebhookPurpose);
        s.RazorpayConnectedAt = DateTime.UtcNow;
        s.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();

        var mode = keyId.StartsWith("rzp_test_") ? "test" : "live";
        await Audit("Updated", "OnlinePayments", "settings",
            $"Razorpay keys {(wasMode == null ? "connected" : "changed")} ({mode} mode, {keyId})" + (webhookSecret.Length > 0 ? ", webhook secret set" : ""));
        return Ok(SettingsView(s));
    }

    /// <summary>DELETE /api/school/fees/online/keys — disconnects Razorpay (online payment goes off).</summary>
    [HttpDelete("keys")]
    [HeadOfficeOnly]
    [Authorize(Roles = UserAccess.Admin)]
    public async Task<IActionResult> DisconnectKeys()
    {
        var s = await _online.SettingsAsync();
        s.RazorpayKeyId = null;
        s.RazorpayKeySecretEncrypted = null;
        s.RazorpayWebhookSecretEncrypted = null;
        s.RazorpayConnectedAt = null;
        s.OnlinePaymentsEnabled = false;
        s.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();
        await Audit("Deleted", "OnlinePayments", "settings", "Razorpay disconnected; online payment off");
        return Ok(SettingsView(s));
    }

    /// <summary>PUT /api/school/fees/online/settings { enabled, allowPart, minAmount }.</summary>
    [HttpPut("settings")]
    [HeadOfficeOnly]
    [Authorize(Roles = UserAccess.Admin)]
    public async Task<IActionResult> SaveSettings([FromBody] OnlineSettingsRequest req)
    {
        var s = await _online.SettingsAsync();
        if (req.Enabled && _online.Keys(s) == null)
            return BadRequest(new { message = "Connect your Razorpay keys first." });
        if (req.MinAmount < 1 || req.MinAmount > 1_000_000)
            return BadRequest(new { message = "Enter the smallest part payment, e.g. 500.", field = "minAmount" });
        var was = s.OnlinePaymentsEnabled;
        s.OnlinePaymentsEnabled = req.Enabled;
        s.OnlinePartPayments = req.AllowPart;
        s.OnlinePaymentMinAmount = Math.Round(req.MinAmount, 2);
        s.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();
        await Audit("Updated", "OnlinePayments", "settings",
            $"Online payment {(req.Enabled ? "on" : "off")}{(was != req.Enabled ? " (changed)" : "")}; part payments " +
            (req.AllowPart ? $"allowed from {s.OnlinePaymentMinAmount:0.##}" : "not allowed"));
        return Ok(SettingsView(s));
    }

    private object SettingsView(CompanySettings s)
    {
        var keys = _online.Keys(s);
        return new
        {
            enabled = s.OnlinePaymentsEnabled && keys != null,
            connected = keys != null,
            keyId = s.RazorpayKeyId,
            // Stored but no longer readable (server secret changed): connect again
            keysUnreadable = s.RazorpayKeyId != null && keys == null,
            mode = keys == null ? null : keys.TestMode ? "test" : "live",
            hasWebhookSecret = _online.WebhookSecret(s) != null,
            connectedAt = s.RazorpayConnectedAt,
            allowPart = s.OnlinePartPayments,
            minAmount = s.OnlinePaymentMinAmount,
            webhookUrl = WebhookUrl(),
            webhookEvents = RazorpayWebhookController.Events
        };
    }

    /// <summary>This company's own address + the webhook path (Razorpay → Webhooks → Add).</summary>
    private string WebhookUrl() => WebhookAddress(_tenant, Request, RazorpayWebhookController.Path);

    /// <summary>A webhook path on the company's own address.</summary>
    internal static string WebhookAddress(ITenantContext tenant, HttpRequest request, string path)
    {
        var host = request.Host.HasValue ? request.Host.Value : "";
        var local = host.StartsWith("localhost") || host.StartsWith("127.0.0.1");
        var origin = tenant.MultiTenant && !string.IsNullOrEmpty(tenant.FrontendUrl) && !local
            ? tenant.FrontendUrl.TrimEnd('/')
            : $"{(local ? request.Scheme : "https")}://{host}";
        return origin + path;
    }

    // ════════════════════════════ Payments list (admins) ════════════════════════════

    /// <summary>GET /api/school/fees/online/payments?status=&amp;q= — newest first (200).</summary>
    [HttpGet("payments")]
    [Authorize(Roles = UserAccess.Admin)]
    public async Task<IActionResult> GetPayments([FromQuery] string? status, [FromQuery] string? q)
    {
        var list = _db.OnlinePayments.AsNoTracking();
        if (!string.IsNullOrEmpty(status)) list = list.Where(p => p.Status == status);
        if (!string.IsNullOrWhiteSpace(q))
        {
            var term = q.Trim().ToLower();
            list = list.Where(p => p.Student.FullName.ToLower().Contains(term) || p.CreatedByName.ToLower().Contains(term)
                                   || (p.PaymentId != null && p.PaymentId.ToLower().Contains(term)) || p.OrderId.ToLower().Contains(term)
                                   || (p.ReceiptNo != null && p.ReceiptNo.ToLower().Contains(term)));
        }
        var rows = await list.OrderByDescending(p => p.CreatedAt).Take(200).ToListAsync();
        var studentIds = rows.SelectMany(r => r.StudentIdList).Distinct().ToList();
        var names = await _db.Students.IgnoreQueryFilters().Where(x => studentIds.Contains(x.Id))
            .Select(x => new { x.Id, x.FullName, className = x.Class != null ? x.Class.Name : null }).ToListAsync();

        var since = DateTime.UtcNow.AddDays(-30);
        var paid30 = await _db.OnlinePayments.Where(p => p.Status == OnlinePayment.Paid && p.PaidAt >= since)
            .Select(p => p.Amount).ToListAsync();
        return Ok(new
        {
            summary = new
            {
                paidLast30Days = paid30.Sum(), paidCountLast30Days = paid30.Count,
                problems = await _db.OnlinePayments.CountAsync(p => p.Status == OnlinePayment.Problem)
            },
            payments = rows.Select(p => Row(p, names.Where(n => p.StudentIdList.Contains(n.Id)).Select(n => n.FullName + (n.className != null ? $" ({n.className})" : ""))))
        });
    }

    private static object Row(OnlinePayment p, IEnumerable<string> children) => new
    {
        p.Id, p.Status, p.Amount, p.TestMode, p.OrderId, p.PaymentId, p.Method, p.MethodDetail, p.Error,
        p.FeeReceiptId, p.ReceiptNo, p.FamilyReceiptNo, p.CreatedByName, p.CreatedAt, p.PaidAt,
        p.RefundId, p.RefundReason, p.RefundedByName, p.RefundedAt,
        children = children.ToList(), invoiceCount = p.InvoiceIdList.Count
    };

    /// <summary>POST /api/school/fees/online/payments/{id}/check — ask Razorpay now (and record it if it was paid).</summary>
    [HttpPost("payments/{id:int}/check")]
    [Authorize(Roles = UserAccess.Admin)]
    public async Task<IActionResult> Check(int id)
    {
        var op = await _db.OnlinePayments.FirstOrDefaultAsync(p => p.Id == id) ?? throw new KeyNotFoundException("Payment not found.");
        try { op = await _online.CheckAsync(op, HttpContext.RequestAborted); }
        catch (RazorpayException ex) { return BadRequest(new { message = ex.Message }); }
        return Ok(new { op.Id, op.Status, op.Error, op.ReceiptNo });
    }

    /// <summary>POST /api/school/fees/online/payments/{id}/refund { reason } — the whole amount goes back; the receipt is cancelled.</summary>
    [HttpPost("payments/{id:int}/refund")]
    [Authorize(Roles = UserAccess.Admin)]
    public async Task<IActionResult> Refund(int id, [FromBody] RefundRequest req)
    {
        var op = await _db.OnlinePayments.FirstOrDefaultAsync(p => p.Id == id) ?? throw new KeyNotFoundException("Payment not found.");
        var by = (await SchoolViewer.LoadAsync(_db, User))?.Name ?? User.Identity?.Name ?? "Office";
        var error = await _online.RefundAsync(op, req.Reason ?? "", by, HttpContext.RequestAborted);
        if (error != null && op.Status != OnlinePayment.Refunded) return BadRequest(new { message = error });
        await Audit("Updated", "OnlinePayment", op.Id.ToString(),
            $"Refunded online payment {op.PaymentId} ({op.Amount:0.00}) by {op.CreatedByName}: {req.Reason}");
        return Ok(new { op.Id, op.Status, op.RefundId, warning = error });
    }

    // ════════════════════════════ Parents ════════════════════════════

    /// <summary>
    /// POST /api/school/fees/online/orders { invoiceIds, amount? } — starts a payment (no amount = all that's due).
    /// Returns what Razorpay's checkout needs.
    /// </summary>
    [HttpPost("orders")]
    public async Task<IActionResult> Start([FromBody] StartOnlinePaymentRequest req)
    {
        var me = await SchoolViewer.LoadAsync(_db, User);
        if (me is not { IsParent: true }) return Forbid();
        var (op, keys, error) = await _online.StartAsync(me, req.InvoiceIds ?? new(), req.Amount, HttpContext.RequestAborted);
        if (error != null) return BadRequest(new { message = error });

        var s = await _online.SettingsAsync();
        var parent = await _db.Parents.AsNoTracking().Where(p => p.Id == me.ParentId)
            .Select(p => new { p.FullName, p.Email, p.Phone }).FirstOrDefaultAsync();
        return Ok(new
        {
            id = op!.Id, keyId = keys!.KeyId, orderId = op.OrderId,
            amount = RazorpaySignature.Paise(op.Amount), currency = op.Currency,
            testMode = keys.TestMode,
            name = string.IsNullOrWhiteSpace(s.DisplayName) ? s.NameForDocuments : s.DisplayName,
            description = "School fees",
            prefill = new { name = parent?.FullName ?? me.Name, email = parent?.Email, contact = parent?.Phone },
            color = s.BrandColor
        });
    }

    /// <summary>POST /api/school/fees/online/orders/{id}/verify { orderId, paymentId, signature } — after the checkout says "paid".</summary>
    [HttpPost("orders/{id:int}/verify")]
    public async Task<IActionResult> Verify(int id, [FromBody] VerifyOnlinePaymentRequest req)
    {
        var me = await SchoolViewer.LoadAsync(_db, User);
        if (me is not { IsParent: true }) return Forbid();
        try
        {
            var (op, error) = await _online.ConfirmFromCheckoutAsync(id, me.UserId, req.OrderId ?? "", req.PaymentId ?? "",
                req.Signature ?? "", HttpContext.RequestAborted);
            if (op == null) return NotFound(new { message = error });
            if (error != null) return BadRequest(new { message = error });
            return Ok(ParentView(op));
        }
        catch (RazorpayException)
        {
            // The webhook / background check will record it
            return Ok(new { id, status = "Processing" });
        }
    }

    /// <summary>POST /api/school/fees/online/orders/{id}/failed { reason } — the checkout was closed or a try failed.</summary>
    [HttpPost("orders/{id:int}/failed")]
    public async Task<IActionResult> Failed(int id, [FromBody] OnlinePaymentFailedRequest? req)
    {
        var me = await SchoolViewer.LoadAsync(_db, User);
        if (me is not { IsParent: true }) return Forbid();
        var op = await _online.MarkFailedAsync(id, me.UserId, req?.Reason);
        return op == null ? NotFound() : Ok(ParentView(op));
    }

    /// <summary>GET /api/school/fees/online/orders/{id} — the parent's own payment (to wait for "Paid").</summary>
    [HttpGet("orders/{id:int}")]
    public async Task<IActionResult> Get(int id)
    {
        var me = await SchoolViewer.LoadAsync(_db, User);
        if (me is not { IsParent: true }) return Forbid();
        var op = await _db.OnlinePayments.AsNoTracking().FirstOrDefaultAsync(p => p.Id == id && p.CreatedByUserId == me.UserId);
        return op == null ? NotFound() : Ok(ParentView(op));
    }

    private static object ParentView(OnlinePayment p) => new
    {
        p.Id, p.Status, p.Amount, p.TestMode, p.PaymentId, p.MethodDetail, p.FeeReceiptId,
        receiptNo = p.FamilyReceiptNo ?? p.ReceiptNo, p.PaidAt,
        error = p.Status is OnlinePayment.Failed ? p.Error : null
    };

    private Task Audit(string action, string entity, string id, string description) =>
        _audit.LogAsync(action, entity, id, description, User.Identity?.Name ?? "unknown",
            int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var uid) ? uid : null,
            null, null, HttpContext.Connection.RemoteIpAddress?.ToString());
}

/// <summary>
/// POST /api/payments/razorpay/webhook — Razorpay tells us about payments (even when the parent closed
/// the app). No login: the call is checked with the webhook secret the school typed in Razorpay and in
/// our settings. The company comes from the address (sloka.marshrms.com/api/…), like every request.
/// Always answers 200 for calls it can't use, so Razorpay doesn't keep retrying them.
/// </summary>
[ApiController]
[AllowAnonymous]
public class RazorpayWebhookController : ControllerBase
{
    public const string Path = "/api/payments/razorpay/webhook";
    public static readonly string[] Events = { "payment.captured", "payment.failed", "order.paid" };

    private readonly OnlineFeePayments _online;
    private readonly ILogger<RazorpayWebhookController> _logger;

    public RazorpayWebhookController(OnlineFeePayments online, ILogger<RazorpayWebhookController> logger)
    {
        _online = online; _logger = logger;
    }

    [HttpPost("api/payments/razorpay/webhook")]
    [RequestSizeLimit(256 * 1024)]
    public async Task<IActionResult> Receive()
    {
        string body;
        using (var reader = new StreamReader(Request.Body, Encoding.UTF8))
            body = await reader.ReadToEndAsync();

        CompanySettings s;
        try { s = await _online.SettingsAsync(); }
        catch (InvalidOperationException) { return Ok(); }
        var secret = _online.WebhookSecret(s);
        if (secret == null)
        {
            _logger.LogWarning("Razorpay webhook received, but no webhook secret is set for this company");
            return Unauthorized();
        }
        if (!RazorpaySignature.WebhookIsValid(body, Request.Headers["X-Razorpay-Signature"].FirstOrDefault() ?? "", secret))
        {
            _logger.LogWarning("Razorpay webhook with a wrong signature ignored");
            return Unauthorized();
        }

        try
        {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            var evt = root.TryGetProperty("event", out var e) ? e.GetString() : null;
            if (evt is "payment.captured" or "payment.failed" or "order.paid"
                && root.TryGetProperty("payload", out var payload)
                && payload.TryGetProperty("payment", out var pay) && pay.TryGetProperty("entity", out var entity))
            {
                await _online.HandleWebhookPaymentAsync(RazorpayApi.ToPayment(entity), HttpContext.RequestAborted);
            }
        }
        catch (JsonException)
        {
            return Ok();
        }
        catch (RazorpayException ex)
        {
            // e.g. capture failed: Razorpay retries the webhook, and the background check runs anyway
            _logger.LogWarning("Razorpay webhook: {Message}", ex.Message);
            return StatusCode(503);
        }
        return Ok();
    }
}

public class RazorpayKeysRequest
{
    [StringLength(100)] public string? KeyId { get; set; }
    [StringLength(200)] public string? KeySecret { get; set; }
    [StringLength(200)] public string? WebhookSecret { get; set; }
}

public class OnlineSettingsRequest
{
    public bool Enabled { get; set; }
    public bool AllowPart { get; set; } = true;
    public decimal MinAmount { get; set; } = 500;
}

public class RefundRequest
{
    [StringLength(300)] public string? Reason { get; set; }
}

public class StartOnlinePaymentRequest
{
    public List<int>? InvoiceIds { get; set; }
    /// <summary>Null = everything that's due on these invoices.</summary>
    public decimal? Amount { get; set; }
}

public class VerifyOnlinePaymentRequest
{
    [StringLength(60)] public string? OrderId { get; set; }
    [StringLength(60)] public string? PaymentId { get; set; }
    [StringLength(200)] public string? Signature { get; set; }
}

public class OnlinePaymentFailedRequest
{
    [StringLength(500)] public string? Reason { get; set; }
}
