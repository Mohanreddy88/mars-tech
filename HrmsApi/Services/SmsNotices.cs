using System.Text.Json;
using System.Text.RegularExpressions;
using HrmsApi.Data;
using HrmsApi.Models;
using Microsoft.EntityFrameworkCore;

namespace HrmsApi.Services;

/// <summary>
/// SMS to parents (India) from the school's own MSG91 account — the same messages as WhatsApp
/// (<see cref="WhatsAppNotices"/>: payment received, fees pending, payment not confirmed, admission confirmed),
/// with DLT-approved templates. The school picks when:
///   • <see cref="Fallback"/> — only when WhatsApp can't deliver: WhatsApp not connected / off, no WhatsApp
///     template for that message, the WhatsApp message failed after its tries, or was dropped because
///     WhatsApp was switched off before it went;
///   • <see cref="Both"/> — always, as well as WhatsApp.
/// Queued in <see cref="SmsMessage"/> and sent in the background (<see cref="WhatsAppSender"/> runs both), 3 tries.
/// The SMS values are the WhatsApp values without the parent's and school's names (an SMS template starts
/// "Dear Parent" and ends with the school's name, as DLT needs), each cut to DLT's 30 characters and kept
/// to plain letters so one SMS stays one SMS (₹ → Rs.).
/// </summary>
public sealed partial class SmsNotices
{
    public const string Off = "Off", Fallback = "Fallback", Both = "Both";
    public static readonly string[] Modes = { Off, Fallback, Both };
    public const string KeyPurpose = "msg91-auth-key";
    /// <summary>DLT's longest value ({#var#}).</summary>
    public const int MaxValue = 30;

    /// <summary>The wording we suggest for the DLT templates ({#var#} = the values in order); "{school}" is the school's name.</summary>
    public static readonly IReadOnlyDictionary<string, string> SuggestedText = new Dictionary<string, string>
    {
        [WhatsAppMessage.KindReceipt] =
            "Dear Parent, we received {#var#} towards school fees of {#var#}. Receipt No. {#var#}. Balance due: {#var#}. - {school}",
        [WhatsAppMessage.KindDue] =
            "Dear Parent, school fees of {#var#} for {#var#} are pending ({#var#}). Please pay at the school office or online. Ignore if paid. - {school}",
        [WhatsAppMessage.KindNotConfirmed] =
            "Dear Parent, we could not confirm your payment of {#var#} for {#var#}. Reason: {#var#}. Please contact the school office. - {school}",
        [WhatsAppMessage.KindAdmission] =
            "Dear Parent, the admission of {#var#} is confirmed. Admission No. {#var#}, date of admission {#var#}. Welcome! - {school}"
    };

    /// <summary>What each {#var#} is, for the settings page.</summary>
    public static readonly IReadOnlyDictionary<string, string[]> ValueNames = new Dictionary<string, string[]>
    {
        [WhatsAppMessage.KindReceipt] = new[] { "Amount received", "Child / children", "Receipt no.", "Balance due now" },
        [WhatsAppMessage.KindDue] = new[] { "Amount pending", "Child / children", "Due date (\"due since 10 Dec 2026\")" },
        [WhatsAppMessage.KindNotConfirmed] = new[] { "Amount", "Child", "Reason" },
        [WhatsAppMessage.KindAdmission] = new[] { "Child (class)", "Admission no.", "Date of admission" }
    };

    private readonly HrmsDbContext _db;
    private readonly ISmsApi _api;
    private readonly string _secret;
    private readonly ILogger<SmsNotices>? _logger;

    public SmsNotices(HrmsDbContext db, ISmsApi api, IConfiguration config, ILogger<SmsNotices>? logger = null)
    {
        _db = db; _api = api; _logger = logger;
        _secret = config["Jwt:Key"] ?? "";
    }

    // ════════════════════════════ Settings ════════════════════════════

    /// <summary>The school's MSG91 auth key, or null when not connected (or it can't be read any more).</summary>
    public string? AuthKey(CompanySettings s) => SecretBox.TryDecrypt(s.SmsAuthKeyEncrypted, _secret, KeyPurpose);
    public string Encrypt(string key) => SecretBox.Encrypt(key, _secret, KeyPurpose);
    public bool CanStoreSecrets => !string.IsNullOrEmpty(_secret);

    /// <summary>The mode in force: Off unless India, connected and switched on.</summary>
    public string Mode(CompanySettings s) =>
        WhatsAppNotices.IsIndia(s) && s.SmsMode is Fallback or Both && AuthKey(s) != null ? s.SmsMode : Off;

    public static string? TemplateFor(CompanySettings s, string kind) => (kind switch
    {
        WhatsAppMessage.KindReceipt => s.SmsReceiptTemplateId,
        WhatsAppMessage.KindDue => s.SmsDueTemplateId,
        WhatsAppMessage.KindNotConfirmed => s.SmsNotConfirmedTemplateId,
        WhatsAppMessage.KindAdmission => s.SmsAdmissionTemplateId,
        _ => null
    }) is { Length: > 0 } t ? t : null;

    /// <summary>The mode for this kind of message (Off when it has no template).</summary>
    public string ModeFor(CompanySettings s, string kind) => TemplateFor(s, kind) == null ? Off : Mode(s);

    /// <summary>Our wording with the school's name, for the DLT portal / MSG91.</summary>
    public static string Suggested(CompanySettings s, string kind) => SuggestedText[kind].Replace("{school}", Plain(s.NameForDisplay));

    /// <summary>The same wording as MSG91 writes its variables: ##var1##, ##var2##…</summary>
    public static string ForMsg91(string dltText)
    {
        var n = 0;
        return Var().Replace(dltText, _ => $"##var{++n}##");
    }

    // ════════════════════════════ Queue ════════════════════════════

    /// <summary>SMS values from a WhatsApp message's values (without the parent's and school's names).</summary>
    public static string[] ValuesFrom(IReadOnlyList<string> whatsAppValues) =>
        whatsAppValues.Skip(2).Select(Value).ToArray();

    /// <summary>Only Indian mobiles get an SMS.</summary>
    public static bool CanText(string e164) => e164.StartsWith("+91") && e164.Length == 13;

    /// <summary>
    /// Adds one SMS (not saved: the caller saves). False when the number can't get one or, with
    /// <paramref name="checkGap"/>, it was texted about the same child within the reminder gap.
    /// </summary>
    public async Task<bool> AddAsync(CompanySettings s, string kind, int studentId, int? parentId, string parentName, string phone,
        IReadOnlyList<string> whatsAppValues, string by, string? reference, string why, int? whatsAppMessageId = null, bool checkGap = false)
    {
        var template = TemplateFor(s, kind);
        if (template == null || !CanText(phone)) return false;
        if (checkGap)
        {
            var since = DateTime.UtcNow - WhatsAppNotices.ReminderGap;
            if (await _db.SmsMessages.IgnoreQueryFilters().AnyAsync(m => m.Kind == kind && m.StudentId == studentId && m.Phone == phone
                    && m.CreatedAt >= since && m.Status != WhatsAppMessage.Failed && m.Status != WhatsAppMessage.Skipped))
                return false;
        }
        var values = ValuesFrom(whatsAppValues);
        _db.SmsMessages.Add(new SmsMessage
        {
            StudentId = studentId, ParentId = parentId, ParentName = Cut(parentName, 150), Phone = phone, Kind = kind,
            TemplateId = template, Variables = JsonSerializer.Serialize(values),
            Preview = Cut(Fill(Suggested(s, kind), values), 1000), Reference = reference == null ? null : Cut(reference, 60),
            Why = why, WhatsAppMessageId = whatsAppMessageId, CreatedByName = Cut(by, 150)
        });
        return true;
    }

    /// <summary>
    /// A WhatsApp message failed for good (or was dropped because WhatsApp was switched off): in "only when
    /// WhatsApp can't deliver" mode it goes by SMS instead — once. Saves.
    /// </summary>
    public async Task<bool> FallbackAsync(CompanySettings s, WhatsAppMessage m)
    {
        try
        {
            if (ModeFor(s, m.Kind) != Fallback) return false;
            if (await _db.SmsMessages.IgnoreQueryFilters().AnyAsync(x => x.WhatsAppMessageId == m.Id)) return false;
            var values = JsonSerializer.Deserialize<string[]>(m.Variables) ?? Array.Empty<string>();
            if (!await AddAsync(s, m.Kind, m.StudentId, m.ParentId, m.ParentName, m.Phone, values, m.CreatedByName, m.Reference,
                    SmsMessage.WhyWhatsAppFailed, m.Id)) return false;
            await _db.SaveChangesAsync();
            return true;
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "SMS in place of WhatsApp message {Id} could not be queued", m.Id);
            return false;
        }
    }

    /// <summary>A failed SMS again (same text).</summary>
    public async Task<string?> RetryAsync(int id)
    {
        var m = await _db.SmsMessages.FirstOrDefaultAsync(x => x.Id == id) ?? throw new KeyNotFoundException("Message not found.");
        if (m.Status is not (WhatsAppMessage.Failed or WhatsAppMessage.Skipped)) return "Only a message that failed can be sent again.";
        var s = await _db.CompanySettings.FirstAsync(c => c.Id == CompanySettings.SingletonId);
        if (Mode(s) == Off) return "Connect MSG91 and switch SMS on first.";
        m.Status = WhatsAppMessage.Queued;
        m.Attempts = 0;
        m.NextTryAt = null;
        m.Error = null;
        await _db.SaveChangesAsync();
        return null;
    }

    // ════════════════════════════ Sending (background) ════════════════════════════

    private static readonly SemaphoreSlim SendLock = new(1, 1);

    /// <summary>Sends what's queued for the current company. Returns how many were sent.</summary>
    public async Task<int> ProcessQueuedAsync(CancellationToken ct = default)
    {
        if (!await SendLock.WaitAsync(0, ct)) return 0;
        try
        {
            var now = DateTime.UtcNow;
            var stuck = await _db.SmsMessages.IgnoreQueryFilters()
                .Where(m => m.Status == WhatsAppMessage.Sending && m.CreatedAt < now.AddMinutes(-10)).ToListAsync(ct);
            foreach (var m in stuck) { m.Status = WhatsAppMessage.Failed; m.Error = "Stopped while sending — it may not have arrived. Send it again if needed."; }
            if (stuck.Count > 0) await _db.SaveChangesAsync(ct);

            if (!await _db.SmsMessages.IgnoreQueryFilters().AnyAsync(m => m.Status == WhatsAppMessage.Queued, ct)) return 0;

            var s = await _db.CompanySettings.FirstAsync(c => c.Id == CompanySettings.SingletonId, ct);
            var key = Mode(s) == Off ? null : AuthKey(s);
            if (key == null)
            {
                var waiting = await _db.SmsMessages.IgnoreQueryFilters().Where(m => m.Status == WhatsAppMessage.Queued).ToListAsync(ct);
                foreach (var m in waiting) { m.Status = WhatsAppMessage.Skipped; m.Error = "SMS was switched off or disconnected before it was sent."; }
                await _db.SaveChangesAsync(ct);
                return 0;
            }

            var sent = 0;
            for (var round = 0; round < 20 && !ct.IsCancellationRequested; round++)
            {
                now = DateTime.UtcNow;
                var batch = await _db.SmsMessages.IgnoreQueryFilters()
                    .Where(m => m.Status == WhatsAppMessage.Queued && (m.NextTryAt == null || m.NextTryAt <= now))
                    .OrderBy(m => m.Id).Take(25).ToListAsync(ct);
                if (batch.Count == 0) break;
                foreach (var m in batch)
                {
                    m.Status = WhatsAppMessage.Sending;
                    m.Attempts++;
                    await _db.SaveChangesAsync(ct);
                    try
                    {
                        var values = JsonSerializer.Deserialize<string[]>(m.Variables) ?? Array.Empty<string>();
                        m.ProviderRequestId = Cut(await _api.SendAsync(key, m.TemplateId, m.Phone, values, ct), 200);
                        m.Status = WhatsAppMessage.Sent;
                        m.SentAt = DateTime.UtcNow;
                        m.Error = null;
                        sent++;
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
                    {
                        var retry = ex is not SmsException e || e.Retry;
                        m.Error = Cut(ex is SmsException ? ex.Message : "Could not send: " + ex.Message, 500);
                        if (retry && m.Attempts < WhatsAppMessage.MaxAttempts)
                        {
                            m.Status = WhatsAppMessage.Queued;
                            m.NextTryAt = DateTime.UtcNow.AddMinutes(m.Attempts * 5);
                        }
                        else m.Status = WhatsAppMessage.Failed;
                        _logger?.LogWarning("SMS {Id} not sent: {Error}", m.Id, m.Error);
                    }
                    await _db.SaveChangesAsync(CancellationToken.None);
                }
            }
            return sent;
        }
        finally
        {
            SendLock.Release();
        }
    }

    /// <summary>Sends one SMS now with made-up values (settings → "Send a test").</summary>
    public async Task<string> SendTestAsync(CompanySettings s, string kind, string phone, CancellationToken ct = default)
    {
        var key = AuthKey(s) ?? throw new SmsException("Connect MSG91 first.");
        var template = TemplateFor(s, kind) ?? throw new SmsException("Type this message's MSG91 template ID first.");
        if (!CanText(phone)) throw new SmsException("SMS goes to Indian mobile numbers only.");
        var values = kind switch
        {
            WhatsAppMessage.KindReceipt => new[] { "Rs.1,000", "Test Student", "TEST-0001", "Nil" },
            WhatsAppMessage.KindDue => new[] { "Rs.1,000", "Test Student", "due today" },
            WhatsAppMessage.KindAdmission => new[] { "Test Student (Class 1-A)", "TEST-1001", DateTime.UtcNow.ToString("d MMM yyyy") },
            _ => new[] { "Rs.1,000", "Test Student", "test message" }
        };
        return await _api.SendAsync(key, template, phone, values, ct);
    }

    // ════════════════════════════ Helpers ════════════════════════════

    /// <summary>One DLT value: plain letters (no ₹ or dashes that turn the SMS into Unicode), at most 30 characters.</summary>
    public static string Value(string v)
    {
        v = Plain(v);
        v = Spaces().Replace(v.Replace('\r', ' ').Replace('\n', ' ').Replace('\t', ' '), " ").Trim();
        if (v.Length == 0) return "-";
        return v.Length <= MaxValue ? v : v[..MaxValue].TrimEnd();
    }

    private static string Plain(string v) => (v ?? "")
        .Replace("₹", "Rs.").Replace('—', '-').Replace('–', '-').Replace("…", "...")
        .Replace('‘', '\'').Replace('’', '\'').Replace('“', '"').Replace('”', '"');

    public static string Fill(string text, IReadOnlyList<string> values)
    {
        var i = 0;
        return Var().Replace(text, m => i < values.Count ? values[i++] : m.Value);
    }

    [GeneratedRegex(@"\{#var#\}")] private static partial Regex Var();
    [GeneratedRegex(@"\s{2,}")] private static partial Regex Spaces();

    private static string Cut(string v, int max) => v.Length <= max ? v : v[..(max - 1)] + "…";
}
