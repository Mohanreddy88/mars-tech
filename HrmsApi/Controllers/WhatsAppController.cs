using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using System.Text.RegularExpressions;
using HrmsApi.Data;
using HrmsApi.Models;
using HrmsApi.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace HrmsApi.Controllers;

/// <summary>
/// WhatsApp messages to parents about fees and new admissions (India schools) — see <see cref="WhatsAppNotices"/>.
///   Head office: connect the school's WhatsApp Business number (Meta Cloud API), the approved
///   template names, switch it on, send a test (Master → WhatsApp & SMS).
///   Office: the messages sent and why some failed (send again), reminders to parents with fees
///   pending, and — when WhatsApp isn't connected — each message to send by hand ("Open in WhatsApp").
/// </summary>
[ApiController]
[Route("api/school/whatsapp")]
[Authorize(Roles = UserAccess.Admin)]
[RequiresSchoolFeatures]
[RequiresIndia]
[BranchAdminAllowed]   // branch admins see their branch's messages and send reminders; the settings are the head office's
public partial class WhatsAppController : ControllerBase
{
    private readonly HrmsDbContext _db;
    private readonly WhatsAppNotices _wa;
    private readonly IWhatsAppApi _api;
    private readonly IAuditService _audit;

    public WhatsAppController(HrmsDbContext db, WhatsAppNotices wa, IWhatsAppApi api, IAuditService audit)
    {
        _db = db; _wa = wa; _api = api; _audit = audit;
    }

    // ════════════════════════════ Settings (head office) ════════════════════════════

    /// <summary>GET /api/school/whatsapp/settings — connection, templates, switch; the suggested template texts.</summary>
    [HttpGet("settings")]
    public async Task<IActionResult> GetSettings() => Ok(SettingsView(await _wa.SettingsAsync()));

    /// <summary>
    /// PUT /api/school/whatsapp/connection { phoneNumberId, accessToken } — checked with Meta first (the number
    /// it belongs to is shown), then stored encrypted; the token is never shown again. Leave the token empty
    /// to keep the saved one.
    /// </summary>
    [HttpPut("connection")]
    [HeadOfficeOnly]
    public async Task<IActionResult> Connect([FromBody] WhatsAppConnectRequest req)
    {
        if (!_wa.CanStoreSecrets) return BadRequest(new { message = "The server can't store the token safely (no server secret configured)." });
        var s = await _wa.SettingsAsync();
        var id = (req.PhoneNumberId ?? "").Trim();
        var token = (req.AccessToken ?? "").Trim();
        if (!Digits().IsMatch(id))
            return BadRequest(new { message = "The Phone number ID is a long number (WhatsApp Manager → API setup), not the phone number itself.", field = "phoneNumberId" });

        var saved = _wa.Account(s);
        if (token.Length == 0)
        {
            if (saved == null) return BadRequest(new { message = "Paste the access token too.", field = "accessToken" });
            token = saved.AccessToken;
        }
        else if (token.Length < 20 || token.Any(char.IsWhiteSpace))
            return BadRequest(new { message = "Paste the whole access token.", field = "accessToken" });

        WhatsAppNumberInfo info;
        try { info = await _api.CheckAsync(new WhatsAppAccount(id, token), HttpContext.RequestAborted); }
        catch (WhatsAppException ex) { return BadRequest(new { message = ex.Message, field = "accessToken" }); }

        var first = s.WhatsAppPhoneNumberId == null;
        s.WhatsAppPhoneNumberId = id;
        s.WhatsAppTokenEncrypted = _wa.Encrypt(token);
        s.WhatsAppDisplayNumber = Cut(info.DisplayNumber, 30);
        s.WhatsAppVerifiedName = info.VerifiedName == null ? null : Cut(info.VerifiedName, 150);
        s.WhatsAppConnectedAt = DateTime.UtcNow;
        s.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();
        await Audit("Updated", $"WhatsApp {(first ? "connected" : "connection changed")}: {info.DisplayNumber} (Phone number ID {id})");
        return Ok(SettingsView(s));
    }

    /// <summary>DELETE /api/school/whatsapp/connection — disconnects (automatic messages stop; sending by hand still works).</summary>
    [HttpDelete("connection")]
    [HeadOfficeOnly]
    public async Task<IActionResult> Disconnect()
    {
        var s = await _wa.SettingsAsync();
        s.WhatsAppPhoneNumberId = null;
        s.WhatsAppTokenEncrypted = null;
        s.WhatsAppDisplayNumber = null;
        s.WhatsAppVerifiedName = null;
        s.WhatsAppConnectedAt = null;
        s.WhatsAppEnabled = false;
        s.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();
        await Audit("Deleted", "WhatsApp disconnected; automatic messages off");
        return Ok(SettingsView(s));
    }

    /// <summary>PUT /api/school/whatsapp/settings { enabled, language, receiptTemplate, dueTemplate, notConfirmedTemplate, admissionTemplate, attachReceipt, attachInvoice }.</summary>
    [HttpPut("settings")]
    [HeadOfficeOnly]
    public async Task<IActionResult> SaveSettings([FromBody] WhatsAppSettingsRequest req)
    {
        var s = await _wa.SettingsAsync();
        string? Name(string? v) => string.IsNullOrWhiteSpace(v) ? null : v.Trim();
        var receipt = Name(req.ReceiptTemplate);
        var due = Name(req.DueTemplate);
        var notConfirmed = Name(req.NotConfirmedTemplate);
        var admission = Name(req.AdmissionTemplate);
        foreach (var (value, field) in new[] { (receipt, "receiptTemplate"), (due, "dueTemplate"), (notConfirmed, "notConfirmedTemplate"), (admission, "admissionTemplate") })
            if (value != null && !TemplateName().IsMatch(value))
                return BadRequest(new { message = "Template names use small letters, numbers and _ only, as in WhatsApp Manager (e.g. fee_receipt).", field });
        var language = (req.Language ?? "").Trim();
        if (!Language().IsMatch(language))
            return BadRequest(new { message = "Enter the templates' language code, e.g. en, en_US, te or hi.", field = "language" });
        if (req.Enabled && _wa.Account(s) == null) return BadRequest(new { message = "Connect WhatsApp first." });
        if (req.Enabled && receipt == null && due == null && notConfirmed == null && admission == null)
            return BadRequest(new { message = "Type at least one template name, or leave automatic messages off." });

        var was = s.WhatsAppEnabled;
        s.WhatsAppEnabled = req.Enabled;
        s.WhatsAppLanguage = language;
        s.WhatsAppReceiptTemplate = receipt;
        s.WhatsAppDueTemplate = due;
        s.WhatsAppNotConfirmedTemplate = notConfirmed;
        s.WhatsAppAdmissionTemplate = admission;
        s.WhatsAppAttachReceipt = req.AttachReceipt;
        s.WhatsAppAttachInvoice = req.AttachInvoice;
        s.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();
        await Audit("Updated", $"WhatsApp messages {(req.Enabled ? "on" : "off")}{(was != req.Enabled ? " (changed)" : "")}; " +
                               $"templates: receipt {receipt ?? "-"}, due {due ?? "-"}, not confirmed {notConfirmed ?? "-"}, admission {admission ?? "-"} ({language})" +
                               (req.AttachReceipt ? ", receipt PDF attached" : "") + (req.AttachInvoice ? ", invoice PDF attached" : ""));
        return Ok(SettingsView(s));
    }

    /// <summary>POST /api/school/whatsapp/test { kind, phone } — sends that template now with made-up values.</summary>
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
            await _wa.SendTestAsync(s, kind, phone, HttpContext.RequestAborted);
            return Ok(new { message = $"Sent to {phone}. It should arrive within a minute." });
        }
        catch (WhatsAppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    private object SettingsView(CompanySettings s)
    {
        var account = _wa.Account(s);
        return new
        {
            connected = account != null,
            // Stored but no longer readable (server secret changed): connect again
            tokenUnreadable = s.WhatsAppPhoneNumberId != null && account == null,
            enabled = s.WhatsAppEnabled && account != null,
            phoneNumberId = s.WhatsAppPhoneNumberId,
            displayNumber = s.WhatsAppDisplayNumber,
            verifiedName = s.WhatsAppVerifiedName,
            connectedAt = s.WhatsAppConnectedAt,
            language = s.WhatsAppLanguage,
            receiptTemplate = s.WhatsAppReceiptTemplate,
            dueTemplate = s.WhatsAppDueTemplate,
            notConfirmedTemplate = s.WhatsAppNotConfirmedTemplate,
            admissionTemplate = s.WhatsAppAdmissionTemplate,
            attachReceipt = s.WhatsAppAttachReceipt,
            attachInvoice = s.WhatsAppAttachInvoice,
            templates = WhatsAppMessage.Kinds.Select(k => new
            {
                kind = k, text = WhatsAppNotices.SuggestedText[k], values = WhatsAppNotices.ValueNames[k]
            })
        };
    }

    // ════════════════════════════ Messages (office) ════════════════════════════

    /// <summary>
    /// GET /api/school/whatsapp/messages?status=&amp;q=&amp;channel= — WhatsApp and SMS together (channel
    /// "WhatsApp" / "SMS" to show one), newest first (200), with counts for the last 30 days.
    /// </summary>
    [HttpGet("messages")]
    public async Task<IActionResult> Messages([FromQuery] string? status, [FromQuery] string? q, [FromQuery] string? channel)
    {
        var term = string.IsNullOrWhiteSpace(q) ? null : q.Trim().ToLower();
        var digits = term == null ? "" : new string(term.Where(char.IsDigit).ToArray());
        var waiting = status == WhatsAppMessage.Queued;

        var rows = new List<MessageRow>();
        if (channel != "SMS")
        {
            var list = _db.WhatsAppMessages.AsNoTracking();
            if (!string.IsNullOrEmpty(status))
                list = waiting ? list.Where(m => m.Status == WhatsAppMessage.Queued || m.Status == WhatsAppMessage.Sending) : list.Where(m => m.Status == status);
            if (term != null)
                list = list.Where(m => m.Student.FullName.ToLower().Contains(term) || m.ParentName.ToLower().Contains(term)
                                       || (m.Reference != null && m.Reference.ToLower().Contains(term))
                                       || (digits.Length >= 4 && m.Phone.Contains(digits)));
            rows.AddRange(await list.OrderByDescending(m => m.Id).Take(200).Select(Row).ToListAsync());
        }
        if (channel != "WhatsApp")
        {
            var list = _db.SmsMessages.AsNoTracking();
            if (!string.IsNullOrEmpty(status))
                list = waiting ? list.Where(m => m.Status == WhatsAppMessage.Queued || m.Status == WhatsAppMessage.Sending) : list.Where(m => m.Status == status);
            if (term != null)
                list = list.Where(m => m.Student.FullName.ToLower().Contains(term) || m.ParentName.ToLower().Contains(term)
                                       || (m.Reference != null && m.Reference.ToLower().Contains(term))
                                       || (digits.Length >= 4 && m.Phone.Contains(digits)));
            rows.AddRange(await list.OrderByDescending(m => m.Id).Take(200).Select(SmsRow).ToListAsync());
        }
        rows = rows.OrderByDescending(r => r.CreatedAt).Take(200).ToList();

        var since = DateTime.UtcNow.AddDays(-30);
        var counts = (await _db.WhatsAppMessages.Where(m => m.CreatedAt >= since).GroupBy(m => m.Status)
                .Select(g => new { g.Key, n = g.Count() }).ToListAsync())
            .Concat(await _db.SmsMessages.Where(m => m.CreatedAt >= since).GroupBy(m => m.Status)
                .Select(g => new { g.Key, n = g.Count() }).ToListAsync()).ToList();
        int N(params string[] st) => counts.Where(c => st.Contains(c.Key)).Sum(c => c.n);
        return Ok(new
        {
            summary = new
            {
                sent = N(WhatsAppMessage.Sent), failed = N(WhatsAppMessage.Failed, WhatsAppMessage.Skipped),
                waiting = N(WhatsAppMessage.Queued, WhatsAppMessage.Sending)
            },
            messages = rows
        });
    }

    /// <summary>One message in the log (WhatsApp or SMS). <c>Why</c>: for an SMS, why it went by SMS.</summary>
    public sealed record MessageRow(int Id, string Channel, string Kind, string Status, string ParentName, string Phone, string Preview,
        string? Reference, string? Error, int Attempts, DateTime CreatedAt, DateTime? SentAt, string CreatedByName, int StudentId,
        string StudentName, bool WithPdf, string? Why);

    private static readonly System.Linq.Expressions.Expression<Func<WhatsAppMessage, MessageRow>> Row = m => new MessageRow(
        m.Id, "WhatsApp", m.Kind, m.Status, m.ParentName, m.Phone, m.Preview, m.Reference, m.Error, m.Attempts, m.CreatedAt, m.SentAt,
        m.CreatedByName, m.StudentId, m.Student.FullName, m.FeeReceiptId != null || m.FamilyReceiptNo != null || m.FeeInvoiceIds != null, null);

    private static readonly System.Linq.Expressions.Expression<Func<SmsMessage, MessageRow>> SmsRow = m => new MessageRow(
        m.Id, "SMS", m.Kind, m.Status, m.ParentName, m.Phone, m.Preview, m.Reference, m.Error, m.Attempts, m.CreatedAt, m.SentAt,
        m.CreatedByName, m.StudentId, m.Student.FullName, false, m.Why);

    /// <summary>POST /api/school/whatsapp/messages/{id}/retry — a failed message again.</summary>
    [HttpPost("messages/{id:int}/retry")]
    public async Task<IActionResult> Retry(int id)
    {
        var error = await _wa.RetryAsync(id);
        return error == null ? Ok(new { id }) : BadRequest(new { message = error });
    }

    // ════════════════════════════ A receipt (Fee Collection) ════════════════════════════

    /// <summary>
    /// GET /api/school/whatsapp/receipt?receiptId=&amp;familyNo= — for the receipt window: automatic (and the
    /// messages queued for it) or, when not connected, each parent's message to send by hand.
    /// </summary>
    [HttpGet("receipt")]
    public async Task<IActionResult> Receipt([FromQuery] int? receiptId, [FromQuery] string? familyNo)
    {
        if (receiptId == null && string.IsNullOrWhiteSpace(familyNo)) return BadRequest(new { message = "Which receipt?" });
        var s = await _wa.SettingsAsync();
        var (reference, firstId) = await ReceiptRefAsync(receiptId, familyNo);
        var auto = _wa.Sends(s, WhatsAppMessage.KindReceipt);
        var messages = reference == null ? new List<MessageRow>() : await _db.WhatsAppMessages.AsNoTracking()
            .Where(m => m.Kind == WhatsAppMessage.KindReceipt && m.Reference == reference)
            .OrderByDescending(m => m.Id).Take(20).Select(Row).ToListAsync();
        return Ok(new
        {
            auto,
            messages,
            manual = await _wa.ComposeReceiptAsync(firstId, familyNo)
        });
    }

    /// <summary>POST /api/school/whatsapp/receipt { receiptId, familyNo } — send the receipt message (again) to the parents.</summary>
    [HttpPost("receipt")]
    public async Task<IActionResult> SendReceipt([FromBody] WhatsAppReceiptRequest req)
    {
        var s = await _wa.SettingsAsync();
        if (!_wa.Reaches(s, WhatsAppMessage.KindReceipt)) return BadRequest(new { message = "Automatic WhatsApp / SMS receipts are off. Send it to each parent from the receipt window instead." });
        var (reference, firstId) = await ReceiptRefAsync(req.ReceiptId, req.FamilyNo);
        if (reference == null) throw new KeyNotFoundException("Receipt not found.");
        var r = await _wa.QueueReceiptAsync(firstId, req.FamilyNo, await StaffNameAsync());
        await Audit("Created", $"WhatsApp receipt {reference} sent again ({r.Queued} message(s))");
        return Ok(r);
    }

    /// <summary>The receipt's number (family number for a family payment) and its first receipt id — only within the caller's branch.</summary>
    private async Task<(string? reference, int? firstId)> ReceiptRefAsync(int? receiptId, string? familyNo)
    {
        var r = await _db.FeeReceipts.AsNoTracking()
            .Where(x => !string.IsNullOrWhiteSpace(familyNo) ? x.FamilyReceiptNo == familyNo : x.Id == receiptId)
            .OrderBy(x => x.Id).Select(x => new { x.Id, x.ReceiptNo, x.FamilyReceiptNo }).FirstOrDefaultAsync();
        return r == null ? (null, null) : (r.FamilyReceiptNo ?? r.ReceiptNo, r.Id);
    }

    // ════════════════════════════ Admission confirmed ════════════════════════════

    /// <summary>
    /// GET /api/school/whatsapp/admission/{studentId} — after a new admission: automatic (and the messages
    /// queued for it) or, when not connected / no template, each parent's message to send by hand.
    /// </summary>
    [HttpGet("admission/{studentId:int}")]
    public async Task<IActionResult> Admission(int studentId)
    {
        var st = await _db.Students.AsNoTracking().FirstOrDefaultAsync(x => x.Id == studentId)   // branch admins: their branch only
                 ?? throw new KeyNotFoundException("Student not found.");
        var s = await _wa.SettingsAsync();
        var reference = WhatsAppNotices.AdmissionReference(st);
        var messages = await _db.WhatsAppMessages.AsNoTracking()
            .Where(m => m.Kind == WhatsAppMessage.KindAdmission && m.StudentId == studentId)
            .OrderByDescending(m => m.Id).Take(20).Select(Row).ToListAsync();
        return Ok(new
        {
            auto = _wa.Reaches(s, WhatsAppMessage.KindAdmission),
            reference,
            messages,
            manual = await _wa.ComposeAdmissionAsync(studentId)
        });
    }

    /// <summary>POST /api/school/whatsapp/admission/{studentId} — send the admission message (again) to the child's parents.</summary>
    [HttpPost("admission/{studentId:int}")]
    public async Task<IActionResult> SendAdmission(int studentId)
    {
        var st = await _db.Students.AsNoTracking().FirstOrDefaultAsync(x => x.Id == studentId)
                 ?? throw new KeyNotFoundException("Student not found.");
        if (!st.IsActive) return BadRequest(new { message = $"{st.FullName} is inactive." });
        var s = await _wa.SettingsAsync();
        if (!_wa.Reaches(s, WhatsAppMessage.KindAdmission))
            return BadRequest(new { message = "Automatic admission messages are off: add the \"admission confirmed\" template (Master → WhatsApp & SMS)." });
        var r = await _wa.QueueAdmissionAsync(studentId, await StaffNameAsync());
        await Audit("Created", $"WhatsApp admission message for {st.FullName} sent ({r.Queued} message(s))");
        return Ok(r);
    }

    // ════════════════════════════ Fees pending (Fee Collection → Students) ════════════════════════════

    /// <summary>
    /// GET /api/school/whatsapp/due/{studentId}?scope=due|balance — automatic, or each parent's message to send by
    /// hand. kind "Due" = the reminder; nothing pending = "Receipt", the message of the child's latest receipt.
    /// </summary>
    [HttpGet("due/{studentId:int}")]
    public async Task<IActionResult> Due(int studentId, [FromQuery] string? scope)
    {
        if (!await _db.Students.AnyAsync(x => x.Id == studentId)) throw new KeyNotFoundException("Student not found.");
        var s = await _wa.SettingsAsync();
        if (!await _wa.HasPendingAsync(studentId, Scope(scope)))
        {
            var last = await _wa.LastReceiptAsync(studentId);
            return Ok(new
            {
                kind = WhatsAppMessage.KindReceipt,
                receiptId = last?.receiptId,
                familyNo = last?.familyNo,
                auto = _wa.Sends(s, WhatsAppMessage.KindReceipt),
                withPdf = s.WhatsAppAttachReceipt,
                manual = last == null ? new List<WhatsAppManual>() : await _wa.ComposeReceiptAsync(last.Value.receiptId, last.Value.familyNo)
            });
        }
        return Ok(new
        {
            kind = WhatsAppMessage.KindDue,
            receiptId = (int?)null,
            familyNo = (string?)null,
            auto = _wa.Sends(s, WhatsAppMessage.KindDue),
            withPdf = s.WhatsAppAttachInvoice,
            manual = await _wa.ComposeDueAsync(studentId, Scope(scope))
        });
    }

    /// <summary>
    /// POST /api/school/whatsapp/remind { studentIds?, classId?, scope } — reminders to the parents of the
    /// students given (none = every active student of the class / school with fees pending). A parent
    /// reminded in the last 12 hours about the same child is skipped.
    /// </summary>
    [HttpPost("remind")]
    public async Task<IActionResult> Remind([FromBody] WhatsAppRemindRequest req)
    {
        var s = await _wa.SettingsAsync();
        if (!_wa.Reaches(s, WhatsAppMessage.KindDue))
            return BadRequest(new { message = "Automatic reminders are off: connect WhatsApp (or SMS) and add the \"fees pending\" template (Master → WhatsApp & SMS)." });
        var students = _db.Students.Where(x => x.IsActive);
        if (req.StudentIds is { Count: > 0 }) students = students.Where(x => req.StudentIds.Contains(x.Id));
        else if (req.ClassId != null) students = students.Where(x => x.ClassId == req.ClassId);
        var ids = await students.Select(x => x.Id).ToListAsync();   // branch admins: their branch only
        if (ids.Count > 3000) return BadRequest(new { message = "Too many students at once: choose a class." });

        var scope = Scope(req.Scope);
        var r = await _wa.QueueRemindersAsync(ids, scope, await StaffNameAsync());
        if (r.Queued > 0)
            await Audit("Created", $"WhatsApp fee reminders ({(scope == FeeCallList.AnyBalance ? "any balance" : "due by today")}): " +
                                   $"{r.Queued} message(s) to the parents of {r.Students} student(s)" + (req.ClassId != null ? $", class #{req.ClassId}" : ""));
        return Ok(r);
    }

    private static string Scope(string? scope) => scope == FeeCallList.AnyBalance ? FeeCallList.AnyBalance : FeeCallList.DueNow;

    // ── helpers ──

    private async Task<string> StaffNameAsync() =>
        (await SchoolViewer.LoadAsync(_db, User))?.Name ?? User.Identity?.Name ?? "Office";

    private Task Audit(string action, string description) =>
        _audit.LogAsync(action, "WhatsApp", "settings", description, User.Identity?.Name ?? "unknown",
            int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var uid) ? uid : null,
            null, null, HttpContext.Connection.RemoteIpAddress?.ToString());

    private static string Cut(string v, int max) => v.Length <= max ? v : v[..max];

    [GeneratedRegex(@"^\d{6,30}$")] private static partial Regex Digits();
    [GeneratedRegex(@"^[a-z0-9_]{1,100}$")] private static partial Regex TemplateName();
    [GeneratedRegex(@"^[a-z]{2,3}(_[A-Z]{2})?$")] private static partial Regex Language();
}

public class WhatsAppConnectRequest
{
    [StringLength(50)] public string? PhoneNumberId { get; set; }
    [StringLength(1000)] public string? AccessToken { get; set; }
}

public class WhatsAppSettingsRequest
{
    public bool Enabled { get; set; }
    [StringLength(10)] public string? Language { get; set; } = "en";
    [StringLength(100)] public string? ReceiptTemplate { get; set; }
    [StringLength(100)] public string? DueTemplate { get; set; }
    [StringLength(100)] public string? NotConfirmedTemplate { get; set; }
    [StringLength(100)] public string? AdmissionTemplate { get; set; }
    public bool AttachReceipt { get; set; }
    public bool AttachInvoice { get; set; }
}

public class WhatsAppTestRequest
{
    [StringLength(20)] public string? Kind { get; set; }
    [StringLength(30)] public string? Phone { get; set; }
}

public class WhatsAppReceiptRequest
{
    public int? ReceiptId { get; set; }
    [StringLength(30)] public string? FamilyNo { get; set; }
}

public class WhatsAppRemindRequest
{
    public List<int>? StudentIds { get; set; }
    public int? ClassId { get; set; }
    /// <summary>"due" (by today, default) or "balance" (anything left this year).</summary>
    [StringLength(10)] public string? Scope { get; set; }
}
