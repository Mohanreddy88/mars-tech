using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Channels;
using HrmsApi.Data;
using HrmsApi.Models;
using HrmsApi.Platform;
using Microsoft.EntityFrameworkCore;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using Microsoft.Extensions.Options;

namespace HrmsApi.Services;

/// <summary>One parent's message for the office to send by hand (WhatsApp not connected): opens WhatsApp with the text typed.</summary>
public sealed record WhatsAppManual(int ParentId, string ParentName, string Relationship, string Phone, string Text, string Link);

/// <summary>What queuing did: WhatsApp messages queued, SMS queued (MSG91), and why some parents got none.</summary>
public sealed record WhatsAppQueued(int Queued, int NoPhone, int AlreadySent, int Students, int Sms = 0)
{
    public static readonly WhatsAppQueued None = new(0, 0, 0, 0);
}

/// <summary>
/// WhatsApp messages to parents about fees (India schools), sent from the school's own WhatsApp Business
/// number through Meta's Cloud API with templates the school had approved:
///   • money received — Fee Collection "Collect" (also family receipts), online payments (Razorpay), a
///     confirmed "I've paid" or a payment on an invoice — with the receipt PDF when the template has a
///     document header;
///   • fees pending — an invoice sent, a reminder, "WhatsApp reminders" on Fee Collection's student list;
///   • a parent's "I've paid" could not be confirmed;
///   • a new admission was saved ("admission confirmed", with the admission number).
/// Queued in <see cref="WhatsAppMessage"/> and sent by <see cref="WhatsAppSender"/> in the background, so
/// the payment never waits for WhatsApp; failures are tried again (3 times) and shown in the log. The
/// app's own notifications (bell, phone push) are sent as before — WhatsApp comes on top. Not connected:
/// nothing is queued, and the office can still send each message by hand (<see cref="ComposeReceiptAsync"/>).
/// SMS (MSG91, <see cref="SmsNotices"/>) goes out where WhatsApp can't deliver, or as well — the school's choice.
/// </summary>
public sealed partial class WhatsAppNotices
{
    public const string TokenPurpose = "whatsapp-access-token";

    /// <summary>
    /// The wording we suggest for each template (WhatsApp Manager → Message templates → Create, category
    /// "Utility"); the values are always sent in this order. A template can't start or end with a value.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, string> SuggestedText = new Dictionary<string, string>
    {
        [WhatsAppMessage.KindReceipt] =
            "Dear {{1}}, {{2}} has received {{3}} towards the school fees of {{4}}. Receipt no.: {{5}}. Balance due now: {{6}}. Thank you.",
        [WhatsAppMessage.KindDue] =
            "Dear {{1}}, this is a reminder from {{2}}. School fees of {{3}} for {{4}} are pending ({{5}}). " +
            "Please pay at the school office or online. Please ignore this message if you have already paid.",
        [WhatsAppMessage.KindNotConfirmed] =
            "Dear {{1}}, {{2}} could not confirm your payment of {{3}} for {{4}}. Reason: {{5}}. Please contact the school office.",
        [WhatsAppMessage.KindAdmission] =
            "Dear {{1}}, welcome to {{2}}! The admission of {{3}} is confirmed. Admission no.: {{4}}. Date of admission: {{5}}. " +
            "Please quote the admission number in all school matters. Thank you for choosing us."
    };

    /// <summary>What each {{n}} is, for the settings page.</summary>
    public static readonly IReadOnlyDictionary<string, string[]> ValueNames = new Dictionary<string, string[]>
    {
        [WhatsAppMessage.KindReceipt] = new[] { "Parent's name", "School name", "Amount received", "Child / children", "Receipt no.", "Balance due now" },
        [WhatsAppMessage.KindDue] = new[] { "Parent's name", "School name", "Amount pending", "Child / children", "Due date (\"due since 10 Dec 2026\")" },
        [WhatsAppMessage.KindNotConfirmed] = new[] { "Parent's name", "School name", "Amount", "Child", "Reason" },
        [WhatsAppMessage.KindAdmission] = new[] { "Parent's name", "School name", "Child (class)", "Admission no.", "Date of admission" }
    };

    /// <summary>Reminders to the same parent about the same child aren't queued again within this time (a double click, two staff).</summary>
    public static readonly TimeSpan ReminderGap = TimeSpan.FromHours(12);

    private readonly HrmsDbContext _db;
    private readonly IWhatsAppApi _api;
    private readonly IWhatsAppKick _kick;
    private readonly ITenantContext _tenant;
    private readonly string _secret;
    private readonly ILogger<WhatsAppNotices>? _logger;
    private readonly SmsNotices? _sms;

    public WhatsAppNotices(HrmsDbContext db, IWhatsAppApi api, IWhatsAppKick kick, ITenantContext tenant, IConfiguration config,
        ILogger<WhatsAppNotices>? logger = null, SmsNotices? sms = null)
    {
        _db = db; _api = api; _kick = kick; _tenant = tenant; _logger = logger; _sms = sms;
        _secret = config["Jwt:Key"] ?? "";
    }

    // ════════════════════════════ Settings ════════════════════════════

    public Task<CompanySettings> SettingsAsync() =>
        _db.CompanySettings.FirstAsync(c => c.Id == CompanySettings.SingletonId);

    public static bool IsIndia(CompanySettings s) => Countries.For(s.Country).Code == Countries.IndiaCode;

    /// <summary>The school's connection, or null when not connected (or the token can't be read any more).</summary>
    public WhatsAppAccount? Account(CompanySettings s)
    {
        if (string.IsNullOrEmpty(s.WhatsAppPhoneNumberId)) return null;
        var token = SecretBox.TryDecrypt(s.WhatsAppTokenEncrypted, _secret, TokenPurpose);
        return token == null ? null : new WhatsAppAccount(s.WhatsAppPhoneNumberId, token);
    }

    // ── Delivery reports (Meta's webhook) ──

    private const string AppSecretPurpose = "whatsapp-app-secret";
    public string EncryptAppSecret(string value) => SecretBox.Encrypt(value, _secret, AppSecretPurpose);
    public string? AppSecret(CompanySettings s) => SecretBox.TryDecrypt(s.WhatsAppAppSecretEncrypted, _secret, AppSecretPurpose);

    /// <summary>The "Verify token" the school types in Meta beside the webhook address: always the same for a company, nothing to store.</summary>
    public string VerifyToken => Convert.ToHexString(System.Security.Cryptography.HMACSHA256.HashData(
        System.Text.Encoding.UTF8.GetBytes(_secret), System.Text.Encoding.UTF8.GetBytes("whatsapp-verify|" + (_tenant.Tenant?.Slug ?? ""))))[..32].ToLowerInvariant();

    public string Encrypt(string token) => SecretBox.Encrypt(token, _secret, TokenPurpose);
    public bool CanStoreSecrets => !string.IsNullOrEmpty(_secret);

    /// <summary>Messages go out automatically: India, switched on, connected.</summary>
    public bool AutoOn(CompanySettings s) => IsIndia(s) && s.WhatsAppEnabled && Account(s) != null;

    public static string? TemplateFor(CompanySettings s, string kind) => (kind switch
    {
        WhatsAppMessage.KindReceipt => s.WhatsAppReceiptTemplate,
        WhatsAppMessage.KindDue => s.WhatsAppDueTemplate,
        WhatsAppMessage.KindNotConfirmed => s.WhatsAppNotConfirmedTemplate,
        WhatsAppMessage.KindAdmission => s.WhatsAppAdmissionTemplate,
        _ => null
    }) is { Length: > 0 } t ? t : null;

    /// <summary>This kind of message goes out automatically on WhatsApp.</summary>
    public bool Sends(CompanySettings s, string kind) => AutoOn(s) && TemplateFor(s, kind) != null;

    /// <summary>This kind of message goes out automatically on WhatsApp or by SMS.</summary>
    public bool Reaches(CompanySettings s, string kind) => Sends(s, kind) || SmsMode(s, kind) != SmsNotices.Off;

    /// <summary>"Send" pressed in the office can send this on WhatsApp: connected and the template named (the automatic switch doesn't matter).</summary>
    public bool CanSend(CompanySettings s, string kind) => IsIndia(s) && Account(s) != null && TemplateFor(s, kind) != null;

    /// <summary>"Send" pressed in the office reaches the parents on WhatsApp or by SMS.</summary>
    public bool CanReach(CompanySettings s, string kind) => CanSend(s, kind) || SmsMode(s, kind) != SmsNotices.Off;

    private bool Reaches(CompanySettings s, string kind, bool byOffice) => byOffice ? CanReach(s, kind) : Reaches(s, kind);

    private string SmsMode(CompanySettings s, string kind) => _sms?.ModeFor(s, kind) ?? SmsNotices.Off;

    // ════════════════════════════ Money received ════════════════════════════

    /// <summary>A Fee Collection receipt (or a whole family receipt) — counter or online.</summary>
    public async Task<WhatsAppQueued> QueueReceiptAsync(int? receiptId, string? familyNo, string by, bool byOffice = false)
    {
        try
        {
            var s = await SettingsAsync();
            if (!Reaches(s, WhatsAppMessage.KindReceipt, byOffice)) return WhatsAppQueued.None;
            var msg = await ReceiptMessageAsync(s, receiptId, familyNo);
            if (msg == null) return WhatsAppQueued.None;
            return await QueueAsync(s, WhatsAppMessage.KindReceipt, msg.Value.studentIds, msg.Value.values, by,
                msg.Value.reference, msg.Value.firstReceiptId, familyNo, attach: s.WhatsAppAttachReceipt, byOffice: byOffice);
        }
        catch (Exception ex)
        {
            // Never undo the payment for a message
            _logger?.LogWarning(ex, "WhatsApp receipt message could not be queued");
            return WhatsAppQueued.None;
        }
    }

    /// <summary>A payment on one invoice (Fees → invoice → payment, or a confirmed "I've paid"), with that payment's receipt PDF.</summary>
    public async Task<WhatsAppQueued> QueueInvoicePaymentAsync(FeeInvoice inv, FeePayment payment, string by)
    {
        try
        {
            var s = await SettingsAsync();
            if (!Reaches(s, WhatsAppMessage.KindReceipt)) return WhatsAppQueued.None;
            var country = Countries.For(s.Country);
            var name = await StudentNamesAsync(new[] { inv.StudentId });
            var balance = await DueNowAsync(s, new[] { inv.StudentId });
            var values = new[]
            {
                "", SchoolName(s), country.Money(payment.Amount), name, payment.ReceiptNo, balance > 0 ? country.Money(balance) : "Nil"
            };
            return await QueueAsync(s, WhatsAppMessage.KindReceipt, new[] { inv.StudentId }, values, by, payment.ReceiptNo, null, null, attach: false,
                paymentId: s.WhatsAppAttachReceipt ? payment.Id : null);
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "WhatsApp payment message could not be queued");
            return WhatsAppQueued.None;
        }
    }

    private async Task<(List<int> studentIds, string[] values, string reference, int? firstReceiptId)?> ReceiptMessageAsync(
        CompanySettings s, int? receiptId, string? familyNo)
    {
        var receipts = await _db.FeeReceipts.IgnoreQueryFilters()
            .Where(r => familyNo != null ? r.FamilyReceiptNo == familyNo : r.Id == receiptId)
            .OrderBy(r => r.Id).ToListAsync();
        if (receipts.Count == 0 || receipts.Any(r => r.Status != FeeReceipt.Active)) return null;
        var amount = receipts.Sum(r => r.AmountReceived);
        if (amount <= 0) return null;   // only advance moved: nothing was handed over

        var country = Countries.For(s.Country);
        var studentIds = receipts.Select(r => r.StudentId).Distinct().ToList();
        var balance = await DueNowAsync(s, studentIds);
        var reference = familyNo ?? receipts[0].ReceiptNo;
        var values = new[]
        {
            "", SchoolName(s), country.Money(amount), await StudentNamesAsync(studentIds), reference,
            balance > 0 ? country.Money(balance) : "Nil"
        };
        return (studentIds, values, reference, receipts[0].Id);
    }

    // ════════════════════════════ Fees pending ════════════════════════════

    /// <summary>One invoice sent to parents or reminded by the office (Fees → Invoices); paid ones are skipped.</summary>
    public async Task<WhatsAppQueued> QueueInvoiceDueAsync(FeeInvoice inv, string by, bool reminder)
    {
        try
        {
            if (inv.Balance <= 0 || inv.Status == FeeInvoice.Void) return WhatsAppQueued.None;
            var s = await SettingsAsync();
            if (!CanReach(s, WhatsAppMessage.KindDue)) return WhatsAppQueued.None;
            var country = Countries.For(s.Country);
            var values = new[]
            {
                "", SchoolName(s), country.Money(inv.Balance), $"{await StudentNamesAsync(new[] { inv.StudentId })} — {inv.PeriodName}",
                WhenText(inv.DueDate, Today(s))
            };
            return await QueueAsync(s, WhatsAppMessage.KindDue, new[] { inv.StudentId }, values, by,
                reminder ? "Reminder " + inv.InvoiceNo : inv.InvoiceNo, null, null, attach: false, checkGap: reminder,
                invoiceIds: s.WhatsAppAttachInvoice ? new[] { inv.Id } : null, byOffice: true);
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "WhatsApp fee message could not be queued");
            return WhatsAppQueued.None;
        }
    }

    /// <summary>
    /// Fee Collection → "WhatsApp reminders": each student's pending fees — <paramref name="scope"/>
    /// "due" = due by today, "balance" = anything left this year — to their parents.
    /// </summary>
    public async Task<WhatsAppQueued> QueueRemindersAsync(IReadOnlyCollection<int> studentIds, string scope, string by)
    {
        var s = await SettingsAsync();
        if (!CanReach(s, WhatsAppMessage.KindDue)) return WhatsAppQueued.None;
        var country = Countries.For(s.Country);
        var today = Today(s);
        int queued = 0, noPhone = 0, already = 0, students = 0, sms = 0;
        foreach (var due in await PendingAsync(s, studentIds, scope))
        {
            var values = new[] { "", SchoolName(s), country.Money(due.Amount), due.Name, WhenText(due.Oldest, today) };
            var r = await QueueAsync(s, WhatsAppMessage.KindDue, new[] { due.StudentId }, values, by, "Reminder", null, null,
                attach: false, checkGap: true, kick: false, invoiceIds: s.WhatsAppAttachInvoice ? due.InvoiceIds : null, byOffice: true);
            queued += r.Queued; noPhone += r.NoPhone; already += r.AlreadySent; sms += r.Sms;
            if (r.Queued > 0 || r.Sms > 0) students++;
        }
        if (queued > 0 || sms > 0) Kick();
        return new WhatsAppQueued(queued, noPhone, already, students, sms);
    }

    /// <summary>A reminder's PDF has at most this many invoices (the oldest).</summary>
    private const int MaxInvoicesInPdf = 40;

    private sealed record Pending(int StudentId, string Name, decimal Amount, DateTime Oldest, IReadOnlyList<int> InvoiceIds);

    private async Task<List<Pending>> PendingAsync(CompanySettings s, IReadOnlyCollection<int> studentIds, string scope)
    {
        var today = Today(s);
        var ids = studentIds.Distinct().ToList();
        var rows = await _db.FeeInvoices.AsNoTracking()
            .Where(i => ids.Contains(i.StudentId) && i.Status != FeeInvoice.Void && i.Total - i.AmountPaid > 0
                        && (scope == FeeCallList.AnyBalance || i.DueDate <= today))
            .Select(i => new { i.Id, i.StudentId, balance = i.Total - i.AmountPaid, i.DueDate, name = i.Student.FullName, active = i.Student.IsActive })
            .ToListAsync();
        return rows.Where(r => r.active).GroupBy(r => r.StudentId)
            .Select(g => new Pending(g.Key, g.First().name, g.Sum(r => r.balance), g.Min(r => r.DueDate),
                g.OrderBy(r => r.DueDate).ThenBy(r => r.Id).Select(r => r.Id).ToList()))
            .Where(p => p.Amount > 0).ToList();
    }

    // ════════════════════════════ Payment not confirmed ════════════════════════════

    public async Task<WhatsAppQueued> QueueNotConfirmedAsync(FeePaymentClaim claim, FeeInvoice inv, string by)
    {
        try
        {
            var s = await SettingsAsync();
            if (!Reaches(s, WhatsAppMessage.KindNotConfirmed)) return WhatsAppQueued.None;
            var values = new[]
            {
                "", SchoolName(s), Countries.For(s.Country).Money(claim.Amount),
                $"{await StudentNamesAsync(new[] { inv.StudentId })} — {inv.PeriodName}", claim.RejectReason ?? "not received"
            };
            return await QueueAsync(s, WhatsAppMessage.KindNotConfirmed, new[] { inv.StudentId }, values, by, inv.InvoiceNo, null, null, attach: false);
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "WhatsApp message could not be queued");
            return WhatsAppQueued.None;
        }
    }

    // ════════════════════════════ Admission confirmed ════════════════════════════

    /// <summary>The reference that finds one child's admission messages ("Admission GMS/1024").</summary>
    public static string AdmissionReference(Student st) => "Admission " + (st.AdmissionNo ?? "#" + st.Id);

    /// <summary>
    /// A new child was admitted (New admission / Add child): welcome message to the parents linked to the
    /// child. Never undoes the admission; an inactive child gets nothing.
    /// </summary>
    public async Task<WhatsAppQueued> QueueAdmissionAsync(int studentId, string by, bool byOffice = false)
    {
        try
        {
            var s = await SettingsAsync();
            if (!Reaches(s, WhatsAppMessage.KindAdmission, byOffice)) return WhatsAppQueued.None;
            var msg = await AdmissionMessageAsync(s, studentId);
            if (msg == null) return WhatsAppQueued.None;
            return await QueueAsync(s, WhatsAppMessage.KindAdmission, new[] { studentId }, msg.Value.values, by,
                msg.Value.reference, null, null, attach: false, byOffice: byOffice);
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "WhatsApp admission message could not be queued");
            return WhatsAppQueued.None;
        }
    }

    private async Task<(string[] values, string reference)?> AdmissionMessageAsync(CompanySettings s, int studentId)
    {
        var st = await _db.Students.IgnoreQueryFilters().AsNoTracking().FirstOrDefaultAsync(x => x.Id == studentId);
        if (st == null || !st.IsActive) return null;
        var joined = (st.JoinedOn ?? Today(s)).Date;
        var values = new[]
        {
            "", SchoolName(s), await StudentNamesAsync(new[] { studentId }), st.AdmissionNo ?? "to be shared by the school office",
            $"{joined:d MMM yyyy}"
        };
        return (values, AdmissionReference(st));
    }

    // ════════════════════════════ By hand (not connected) ════════════════════════════

    /// <summary>The receipt message for each parent, to send by hand from the office's own WhatsApp.</summary>
    public async Task<List<WhatsAppManual>> ComposeReceiptAsync(int? receiptId, string? familyNo)
    {
        var s = await SettingsAsync();
        var msg = await ReceiptMessageAsync(s, receiptId, familyNo);
        return msg == null ? new() : await ManualAsync(WhatsAppMessage.KindReceipt, msg.Value.studentIds, msg.Value.values);
    }

    /// <summary>The reminder for each parent of one student, to send by hand.</summary>
    public async Task<List<WhatsAppManual>> ComposeDueAsync(int studentId, string scope)
    {
        var s = await SettingsAsync();
        var due = (await PendingAsync(s, new[] { studentId }, scope)).FirstOrDefault();
        if (due == null) return new();
        var values = new[] { "", SchoolName(s), Countries.For(s.Country).Money(due.Amount), due.Name, WhenText(due.Oldest, Today(s)) };
        return await ManualAsync(WhatsAppMessage.KindDue, new[] { studentId }, values);
    }

    /// <summary>Has the student fees pending (in the scope)?</summary>
    public async Task<bool> HasPendingAsync(int studentId, string scope) =>
        (await PendingAsync(await SettingsAsync(), new[] { studentId }, scope)).Count > 0;

    /// <summary>A student's latest receipt that took money (a family receipt counts), for a child with nothing pending.</summary>
    public async Task<(int receiptId, string? familyNo)?> LastReceiptAsync(int studentId)
    {
        var r = await _db.FeeReceipts.AsNoTracking()
            .Where(x => x.StudentId == studentId && x.Status == FeeReceipt.Active && x.AmountReceived > 0)
            .OrderByDescending(x => x.Id).Select(x => new { x.Id, x.FamilyReceiptNo }).FirstOrDefaultAsync();
        return r == null ? null : (r.Id, r.FamilyReceiptNo);
    }

    /// <summary>The admission message for each parent of a child, to send by hand.</summary>
    public async Task<List<WhatsAppManual>> ComposeAdmissionAsync(int studentId)
    {
        var s = await SettingsAsync();
        var msg = await AdmissionMessageAsync(s, studentId);
        return msg == null ? new() : await ManualAsync(WhatsAppMessage.KindAdmission, new[] { studentId }, msg.Value.values);
    }

    private async Task<List<WhatsAppManual>> ManualAsync(string kind, IReadOnlyCollection<int> studentIds, string[] values)
    {
        var list = new List<WhatsAppManual>();
        foreach (var p in (await RecipientsAsync(studentIds)).list)
        {
            var text = Fill(SuggestedText[kind], WithParent(values, p.Name));
            list.Add(new WhatsAppManual(p.ParentId, p.Name, p.Relationship, p.Phone, text,
                $"https://wa.me/{p.Phone.TrimStart('+')}?text={Uri.EscapeDataString(text)}"));
        }
        return list;
    }

    // ════════════════════════════ Queue ════════════════════════════

    private sealed record Recipient(int ParentId, string Name, string Relationship, string Phone);

    /// <summary>
    /// Active parents with a valid phone number, one message per number (siblings share parents), and how
    /// many parents have no usable number.
    /// </summary>
    private async Task<(List<Recipient> list, int noPhone)> RecipientsAsync(IReadOnlyCollection<int> studentIds)
    {
        var rows = await _db.StudentParents.IgnoreQueryFilters()
            .Where(sp => studentIds.Contains(sp.StudentId) && sp.Parent.IsActive)
            .Select(sp => new { sp.ParentId, sp.Parent.FullName, sp.Parent.Relationship, sp.Parent.Phone })
            .ToListAsync();
        var seen = new HashSet<string>();
        var list = new List<Recipient>();
        var noPhone = new HashSet<int>();
        foreach (var r in rows.OrderBy(r => r.Relationship == "Father" ? 0 : r.Relationship == "Mother" ? 1 : 2).ThenBy(r => r.ParentId))
        {
            var (phone, _) = PhoneNumbers.Normalize(r.Phone);
            if (phone == null) { noPhone.Add(r.ParentId); continue; }
            if (!seen.Add(phone)) continue;
            list.Add(new Recipient(r.ParentId, r.FullName, r.Relationship, phone));
        }
        return (list, noPhone.Count);
    }

    private async Task<WhatsAppQueued> QueueAsync(CompanySettings s, string kind, IReadOnlyCollection<int> studentIds, string[] values,
        string by, string? reference, int? receiptId, string? familyNo, bool attach, bool checkGap = false, bool kick = true,
        IReadOnlyList<int>? invoiceIds = null, bool byOffice = false, int? paymentId = null)
    {
        // WhatsApp when it sends this message; SMS instead when it doesn't (or as well, "Both")
        var wa = byOffice ? CanSend(s, kind) : Sends(s, kind);
        var smsMode = SmsMode(s, kind);
        var template = wa ? TemplateFor(s, kind)! : "";
        var (recipients, noPhone) = await RecipientsAsync(studentIds);
        var studentId = studentIds.First();
        var since = DateTime.UtcNow - ReminderGap;
        int queued = 0, already = 0, sms = 0;
        foreach (var p in recipients)
        {
            var mine = WithParent(values, p.Name);
            if (!wa)
            {
                if (smsMode == SmsNotices.Off) continue;
                if (await _sms!.AddAsync(s, kind, studentId, p.ParentId, p.Name, p.Phone, mine, by, reference, SmsMessage.WhyNoWhatsApp, checkGap: checkGap)) sms++;
                else if (checkGap && SmsNotices.CanText(p.Phone)) already++;
                continue;
            }
            if (checkGap && await _db.WhatsAppMessages.IgnoreQueryFilters().AnyAsync(m =>
                    m.Kind == kind && m.StudentId == studentId && m.Phone == p.Phone && m.CreatedAt >= since
                    && m.Status != WhatsAppMessage.Failed && m.Status != WhatsAppMessage.Skipped))
            {
                already++;
                continue;
            }
            if (smsMode == SmsNotices.Both
                && await _sms!.AddAsync(s, kind, studentId, p.ParentId, p.Name, p.Phone, mine, by, reference, SmsMessage.WhyAlso, checkGap: checkGap))
                sms++;
            _db.WhatsAppMessages.Add(new WhatsAppMessage
            {
                StudentId = studentId, ParentId = p.ParentId, ParentName = Cut(p.Name, 150), Phone = p.Phone, Kind = kind,
                Template = template, Language = s.WhatsAppLanguage,
                Variables = JsonSerializer.Serialize(mine), Preview = Cut(Fill(SuggestedText[kind], mine), 2000),
                FeeReceiptId = attach && familyNo == null ? receiptId : null,
                FamilyReceiptNo = attach ? familyNo : null,
                FeePaymentId = paymentId,
                FeeInvoiceIds = invoiceIds is { Count: > 0 } ? string.Join(",", invoiceIds.Take(MaxInvoicesInPdf)) : null,
                Reference = reference == null ? null : Cut(reference, 60), CreatedByName = Cut(by, 150), ByOffice = byOffice
            });
            queued++;
        }
        if (queued > 0 || sms > 0)
        {
            await _db.SaveChangesAsync();
            if (kick) Kick();
        }
        return new WhatsAppQueued(queued, noPhone, already, queued > 0 || sms > 0 ? 1 : 0, sms);
    }

    /// <summary>Wakes the background sender for this company.</summary>
    public void Kick() => _kick.Kick(_tenant.Tenant?.Slug);

    /// <summary>A failed message again (same text).</summary>
    public async Task<string?> RetryAsync(int id)
    {
        var m = await _db.WhatsAppMessages.FirstOrDefaultAsync(x => x.Id == id) ?? throw new KeyNotFoundException("Message not found.");
        if (m.Status is not (WhatsAppMessage.Failed or WhatsAppMessage.Skipped)) return "Only a message that failed can be sent again.";
        if (Account(await SettingsAsync()) == null) return "Connect WhatsApp first (Master → WhatsApp & SMS).";
        m.Status = WhatsAppMessage.Queued;
        m.Attempts = 0;
        m.NextTryAt = null;
        m.Error = null;
        m.ByOffice = true;
        m.ProviderMessageId = null;   // a late report about the old try no longer counts
        m.DeliveredAt = m.ReadAt = null;
        await _db.SaveChangesAsync();
        Kick();
        return null;
    }

    // ════════════════════════════ Sending (background) ════════════════════════════

    /// <summary>One sending run at a time (the kick and the 2-minute check can meet).</summary>
    private static readonly SemaphoreSlim SendLock = new(1, 1);

    /// <summary>Sends what's queued for the current company. Returns how many were sent.</summary>
    public async Task<int> ProcessQueuedAsync(CancellationToken ct = default)
    {
        if (!await SendLock.WaitAsync(0, ct)) return 0;
        try
        {
            var now = DateTime.UtcNow;
            // Stopped half-way (the app restarted while sending): we can't know if it arrived
            var stuck = await _db.WhatsAppMessages.IgnoreQueryFilters()
                .Where(m => m.Status == WhatsAppMessage.Sending && m.CreatedAt < now.AddMinutes(-10)).ToListAsync(ct);
            foreach (var m in stuck) { m.Status = WhatsAppMessage.Failed; m.Error = "Stopped while sending — it may not have arrived. Send it again if needed."; }
            if (stuck.Count > 0) await _db.SaveChangesAsync(ct);

            if (!await _db.WhatsAppMessages.IgnoreQueryFilters().AnyAsync(m => m.Status == WhatsAppMessage.Queued, ct)) return 0;

            var s = await SettingsAsync();
            SchoolClock.UseCountry(s.Country);
            var account = IsIndia(s) ? Account(s) : null;
            if (account == null || !s.WhatsAppEnabled)
            {
                // Switched off / disconnected meanwhile: don't send them later by surprise. Off only stops the
                // automatic ones: what the office sent itself still goes
                var waiting = await _db.WhatsAppMessages.IgnoreQueryFilters()
                    .Where(m => m.Status == WhatsAppMessage.Queued && (account == null || !m.ByOffice)).ToListAsync(ct);
                foreach (var m in waiting) { m.Status = WhatsAppMessage.Skipped; m.Error = "WhatsApp was switched off or disconnected before it was sent."; }
                await _db.SaveChangesAsync(ct);
                // "Only when WhatsApp can't deliver": these go by SMS instead
                if (_sms != null) foreach (var m in waiting) await _sms.FallbackAsync(s, m);
                if (account == null) return 0;
            }

            var media = new Dictionary<string, (string id, string name)?>();
            var sent = 0;
            for (var round = 0; round < 20 && !ct.IsCancellationRequested; round++)
            {
                now = DateTime.UtcNow;
                var batch = await _db.WhatsAppMessages.IgnoreQueryFilters()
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
                        var doc = await DocumentAsync(s, account, m, media, ct);
                        m.ProviderMessageId = await _api.SendTemplateAsync(account, m.Phone, m.Template, m.Language, values, doc, ct);
                        m.Status = WhatsAppMessage.Sent;
                        m.SentAt = DateTime.UtcNow;
                        m.Error = null;
                        sent++;
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
                    {
                        var retry = ex is not WhatsAppException w || w.Retry;
                        m.Error = Cut(ex is WhatsAppException ? ex.Message : "Could not send: " + ex.Message, 500);
                        if (retry && m.Attempts < WhatsAppMessage.MaxAttempts)
                        {
                            m.Status = WhatsAppMessage.Queued;
                            m.NextTryAt = DateTime.UtcNow.AddMinutes(m.Attempts * 5);
                        }
                        else m.Status = WhatsAppMessage.Failed;
                        _logger?.LogWarning("WhatsApp message {Id} not sent: {Error}", m.Id, m.Error);
                    }
                    await _db.SaveChangesAsync(CancellationToken.None);
                    // Failed for good: by SMS instead ("only when WhatsApp can't deliver")
                    if (m.Status == WhatsAppMessage.Failed && _sms != null) await _sms.FallbackAsync(s, m);
                }
            }
            // SMS queued in place of failed ones are sent by the same run (WhatsAppSender / school-day run call SmsNotices next)
            return sent;
        }
        finally
        {
            SendLock.Release();
        }
    }

    /// <summary>The receipt or invoice PDF for a message's document header (uploaded once per receipt / child in a run).</summary>
    private async Task<(string mediaId, string fileName)?> DocumentAsync(CompanySettings s, WhatsAppAccount account, WhatsAppMessage m,
        Dictionary<string, (string id, string name)?> cache, CancellationToken ct)
    {
        if (m.FeeInvoiceIds != null) return await InvoicesDocumentAsync(s, account, m, cache, ct);
        if (m.FeePaymentId is { } paymentId) return await PaymentDocumentAsync(s, account, m, paymentId, cache, ct);
        if (m.FeeReceiptId == null && m.FamilyReceiptNo == null) return null;
        var key = m.FamilyReceiptNo ?? "r" + m.FeeReceiptId;
        if (!cache.TryGetValue(key, out var hit))
        {
            var data = m.FamilyReceiptNo != null
                ? await FeeReceiptDocs.FamilyAsync(_db, m.FamilyReceiptNo)
                : await FeeReceiptDocs.ReceiptAsync(_db, m.FeeReceiptId!.Value);
            var header = await BranchNumbers.DocumentHeaderAsync(_db, s, data.Receipt.StudentId);
            var pdf = FeeReceiptPdf.Generate(header, data, "a5");
            var name = $"{m.FamilyReceiptNo ?? data.Receipt.ReceiptNo}.pdf";
            hit = (await _api.UploadPdfAsync(account, pdf, name, ct), name);
            cache[key] = hit;
        }
        return hit;
    }

    /// <summary>The receipt of one payment on an invoice, the same PDF as Fees → invoice → receipt.</summary>
    private async Task<(string mediaId, string fileName)?> PaymentDocumentAsync(CompanySettings s, WhatsAppAccount account, WhatsAppMessage m,
        int paymentId, Dictionary<string, (string id, string name)?> cache, CancellationToken ct)
    {
        var key = "p" + paymentId;
        if (cache.TryGetValue(key, out var hit)) return hit;
        var inv = await _db.FeeInvoices.IgnoreQueryFilters().AsNoTracking()
            .Include(i => i.Lines).Include(i => i.Payments).Include(i => i.Student).ThenInclude(x => x.Class)
            .FirstOrDefaultAsync(i => i.StudentId == m.StudentId && i.Payments.Any(p => p.Id == paymentId), ct)
            ?? throw new WhatsAppException("The payment was removed before it was sent.");
        var payment = inv.Payments.First(p => p.Id == paymentId);
        var header = await BranchNumbers.DocumentHeaderAsync(_db, s, m.StudentId);
        var name = $"{payment.ReceiptNo}.pdf";
        hit = (await _api.UploadPdfAsync(account, FeePdf.Receipt(header, inv, payment, await ActiveParentNamesAsync(m.StudentId, ct)), name, ct), name);
        cache[key] = hit;
        return hit;
    }

    private Task<List<string>> ActiveParentNamesAsync(int studentId, CancellationToken ct) =>
        _db.StudentParents.IgnoreQueryFilters().Where(sp => sp.StudentId == studentId && sp.Parent.IsActive)
            .Select(sp => sp.Parent.FullName).ToListAsync(ct);

    /// <summary>The pending invoices of a reminder as one PDF, with what is paid and left at the time of sending.</summary>
    private async Task<(string mediaId, string fileName)?> InvoicesDocumentAsync(CompanySettings s, WhatsAppAccount account, WhatsAppMessage m,
        Dictionary<string, (string id, string name)?> cache, CancellationToken ct)
    {
        var key = "i" + m.FeeInvoiceIds;
        if (cache.TryGetValue(key, out var hit)) return hit;
        var ids = m.FeeInvoiceIds!.Split(',').Select(int.Parse).ToList();
        var invoices = await _db.FeeInvoices.IgnoreQueryFilters().AsNoTracking()
            .Include(i => i.Lines).Include(i => i.Payments).Include(i => i.Student).ThenInclude(x => x.Class)
            .Where(i => ids.Contains(i.Id) && i.StudentId == m.StudentId && i.Status != FeeInvoice.Void)
            .OrderBy(i => i.DueDate).ThenBy(i => i.Id).ToListAsync(ct);
        if (invoices.Count == 0) throw new WhatsAppException("The invoices were cancelled or changed before it was sent. Send a new reminder.");
        var parents = await ActiveParentNamesAsync(m.StudentId, ct);
        var header = await BranchNumbers.DocumentHeaderAsync(_db, s, m.StudentId);
        var name = invoices.Count == 1 ? $"{invoices[0].InvoiceNo}.pdf" : "Fee-invoices.pdf";
        hit = (await _api.UploadPdfAsync(account, FeePdf.Invoices(header, invoices, parents), name, ct), name);
        cache[key] = hit;
        return hit;
    }

    // ════════════════════════════ Delivery reports ════════════════════════════

    /// <summary>
    /// Meta's reports about messages it had accepted: reached the phone, read, or failed (then the message is
    /// Failed with Meta's reason, and goes by SMS when that is set up). Reports can come twice or out of order.
    /// </summary>
    public async Task HandleDeliveriesAsync(IReadOnlyList<WhatsAppDelivery> reports, CancellationToken ct = default)
    {
        reports = reports.Where(r => r.Status is WhatsAppDelivery.Delivered or WhatsAppDelivery.Read or WhatsAppDelivery.Failed).ToList();
        if (reports.Count == 0) return;
        var ids = reports.Select(r => r.MessageId).Distinct().ToList();
        Task<List<WhatsAppMessage>> FindAsync() => _db.WhatsAppMessages.IgnoreQueryFilters()
            .Where(m => m.ProviderMessageId != null && ids.Contains(m.ProviderMessageId)).ToListAsync(ct);
        var rows = await FindAsync();
        if (ids.Any(id => rows.All(m => m.ProviderMessageId != id) && !WhatsAppTests.Knows(id)))
        {
            // The report can be faster than saving the message's id
            await Task.Delay(1500, ct);
            rows = await FindAsync();
        }

        var failed = new List<WhatsAppMessage>();
        foreach (var r in reports)
        {
            WhatsAppTests.Report(r);
            var m = rows.FirstOrDefault(x => x.ProviderMessageId == r.MessageId);
            if (m == null) continue;
            if (r.Status == WhatsAppDelivery.Failed)
            {
                if (m.Status != WhatsAppMessage.Sent || m.DeliveredAt != null) continue;
                m.Status = WhatsAppMessage.Failed;
                m.Error = Cut(r.Error ?? "WhatsApp could not deliver it.", 500);
                failed.Add(m);
            }
            else
            {
                m.DeliveredAt ??= r.At;
                if (r.Status == WhatsAppDelivery.Read) m.ReadAt ??= r.At;
            }
        }
        var s = await SettingsAsync();
        if (s.WhatsAppWebhookAt == null || s.WhatsAppWebhookAt < DateTime.UtcNow.AddHours(-1)) s.WhatsAppWebhookAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);

        var sms = false;
        if (_sms != null) foreach (var m in failed) sms |= await _sms.FallbackAsync(s, m);
        if (sms) Kick();
    }

    /// <summary>Sends one message now with made-up values (settings → "Send a test"); returns Meta's message id.</summary>
    public async Task<string> SendTestAsync(CompanySettings s, string kind, string phone, CancellationToken ct = default)
    {
        var account = Account(s) ?? throw new WhatsAppException("Connect WhatsApp first.");
        var template = TemplateFor(s, kind) ?? throw new WhatsAppException("Type this message's template name first.");
        var country = Countries.For(s.Country);
        var values = kind switch
        {
            WhatsAppMessage.KindReceipt => new[] { "Test Parent", SchoolName(s), country.Money(1000), "Test Student", "TEST-0001", "Nil" },
            WhatsAppMessage.KindDue => new[] { "Test Parent", SchoolName(s), country.Money(1000), "Test Student", WhenText(Today(s), Today(s)) },
            WhatsAppMessage.KindAdmission => new[] { "Test Parent", SchoolName(s), "Test Student (Class 1-A)", "TEST-1001", $"{Today(s):d MMM yyyy}" },
            _ => new[] { "Test Parent", SchoolName(s), country.Money(1000), "Test Student", "test message" }
        };
        (string, string)? doc = null;
        if (kind == WhatsAppMessage.KindReceipt && s.WhatsAppAttachReceipt || kind == WhatsAppMessage.KindDue && s.WhatsAppAttachInvoice)
            doc = (await _api.UploadPdfAsync(account, TestPdf(), "TEST-0001.pdf", ct), "TEST-0001.pdf");
        var id = await _api.SendTemplateAsync(account, phone, template, s.WhatsAppLanguage, values, doc, ct);
        WhatsAppTests.Add(id);
        return id;
    }

    /// <summary>A one-page PDF for the test message's document header.</summary>
    private static byte[] TestPdf()
    {
        QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community;
        return Document.Create(c => c.Page(p =>
    {
        p.Size(PageSizes.A6);
        p.Margin(30);
        p.Content().Text("Test document — sent from the school's settings. Not a real payment.");
    })).GeneratePdf();
    }

    // ════════════════════════════ Helpers ════════════════════════════

    private static DateTime Today(CompanySettings s) => (DateTime.UtcNow + Countries.For(s.Country).UtcOffset).Date;

    private static string SchoolName(CompanySettings s) => s.NameForDisplay;

    /// <summary>"due since 10 Dec 2026" / "due today" / "due by 15 Jan 2027".</summary>
    public static string WhenText(DateTime oldest, DateTime today) =>
        oldest.Date < today ? $"due since {oldest:d MMM yyyy}" : oldest.Date == today ? "due today" : $"due by {oldest:d MMM yyyy}";

    /// <summary>Still due by today for these children (any fee).</summary>
    private async Task<decimal> DueNowAsync(CompanySettings s, IReadOnlyCollection<int> studentIds)
    {
        var today = Today(s);
        var ids = studentIds.ToList();
        var balances = await _db.FeeInvoices.IgnoreQueryFilters()
            .Where(i => ids.Contains(i.StudentId) && i.Status != FeeInvoice.Void && i.DueDate <= today)
            .Select(i => i.Total - i.AmountPaid).ToListAsync();
        return balances.Where(b => b > 0).Sum();
    }

    private async Task<string> StudentNamesAsync(IReadOnlyCollection<int> studentIds)
    {
        var ids = studentIds.ToList();
        var names = await _db.Students.IgnoreQueryFilters().Where(x => ids.Contains(x.Id))
            .Select(x => new { x.Id, x.FullName, className = x.Class != null ? x.Class.Name : null }).ToListAsync();
        return string.Join(", ", ids.Select(id => names.FirstOrDefault(n => n.Id == id)).Where(n => n != null)
            .Select(n => n!.className != null ? $"{n.FullName} ({n.className})" : n.FullName));
    }

    private static string[] WithParent(string[] values, string parent)
    {
        var copy = (string[])values.Clone();
        copy[0] = string.IsNullOrWhiteSpace(parent) ? "Parent" : parent;
        return copy.Select(Clean).ToArray();
    }

    /// <summary>WhatsApp refuses values with new lines, tabs or 4+ spaces in a row.</summary>
    private static string Clean(string v)
    {
        v = Spaces().Replace((v ?? "").Replace('\r', ' ').Replace('\n', ' ').Replace('\t', ' '), " ").Trim();
        return v.Length == 0 ? "-" : Cut(v, 300);
    }

    [GeneratedRegex(@"\s{2,}")]
    private static partial Regex Spaces();

    public static string Fill(string text, IReadOnlyList<string> values) =>
        Placeholder().Replace(text, m => int.TryParse(m.Groups[1].Value, out var n) && n >= 1 && n <= values.Count ? values[n - 1] : m.Value);

    [GeneratedRegex(@"\{\{\s*(\d+)\s*\}\}")]
    private static partial Regex Placeholder();

    private static string Cut(string v, int max) => v.Length <= max ? v : v[..(max - 1)] + "…";
}

/// <summary>Wakes the WhatsApp sender for a company (null = the single database when companies are off).</summary>
public interface IWhatsAppKick
{
    void Kick(string? tenantSlug);
}

/// <summary>
/// Sends queued WhatsApp messages in the background as soon as they're queued (<see cref="IWhatsAppKick"/>),
/// one company at a time. Messages left over (a restart, a retry later) are picked up by the 2-minute
/// school-day run, which calls <see cref="WhatsAppNotices.ProcessQueuedAsync"/> for every company.
/// </summary>
public sealed class WhatsAppSender : BackgroundService, IWhatsAppKick
{
    private readonly Channel<string?> _channel = Channel.CreateUnbounded<string?>(new UnboundedChannelOptions { SingleReader = true });
    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<WhatsAppSender> _logger;

    public WhatsAppSender(IServiceScopeFactory scopes, ILogger<WhatsAppSender> logger)
    {
        _scopes = scopes; _logger = logger;
    }

    public void Kick(string? tenantSlug) => _channel.Writer.TryWrite(tenantSlug);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var slug in _channel.Reader.ReadAllAsync(stoppingToken))
        {
            try
            {
                // Let the request that queued it finish (and more kicks arrive), then send them together
                await Task.Delay(500, stoppingToken);
                while (_channel.Reader.TryPeek(out var next) && next == slug) _channel.Reader.TryRead(out _);

                using var scope = _scopes.CreateScope();
                var tenancy = scope.ServiceProvider.GetRequiredService<IOptions<TenancyOptions>>().Value;
                if (tenancy.Enabled)
                {
                    if (slug == null) continue;
                    var tenant = await scope.ServiceProvider.GetRequiredService<TenantCatalog>().FindAsync(slug);
                    if (tenant == null) continue;
                    scope.ServiceProvider.GetRequiredService<ITenantContext>().Use(tenant);
                }
                await scope.ServiceProvider.GetRequiredService<WhatsAppNotices>().ProcessQueuedAsync(stoppingToken);
                // SMS queued with the WhatsApp messages, or in place of ones that just failed
                await scope.ServiceProvider.GetRequiredService<SmsNotices>().ProcessQueuedAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "WhatsApp sending failed for {Company}", slug ?? "default");
            }
        }
    }
}

/// <summary>
/// Test messages of the last day and what Meta reported about them, so the settings page can say whether a test
/// arrived. Only in memory: a test isn't about a child, so it isn't in the message log.
/// </summary>
public static class WhatsAppTests
{
    private sealed record Test(DateTime SentAt, WhatsAppDelivery? Last);
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, Test> Tests = new();

    public static void Add(string id)
    {
        var old = DateTime.UtcNow.AddDays(-1);
        foreach (var t in Tests.Where(t => t.Value.SentAt < old)) Tests.TryRemove(t.Key, out _);
        if (id.Length > 0) Tests.TryAdd(id, new Test(DateTime.UtcNow, null));
    }

    public static bool Knows(string id) => Tests.ContainsKey(id);

    public static void Report(WhatsAppDelivery r)
    {
        while (Tests.TryGetValue(r.MessageId, out var t))
        {
            // "delivered" after "read" doesn't take it back
            if (t.Last?.Status == WhatsAppDelivery.Read) return;
            if (Tests.TryUpdate(r.MessageId, t with { Last = r }, t)) return;
        }
    }

    /// <summary>The last report about a test, or null when there is none yet.</summary>
    public static WhatsAppDelivery? Find(string id) => Tests.TryGetValue(id, out var t) ? t.Last : null;
}
