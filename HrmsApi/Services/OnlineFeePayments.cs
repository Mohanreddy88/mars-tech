using HrmsApi.Data;
using HrmsApi.Hubs;
using HrmsApi.Models;
using Microsoft.EntityFrameworkCore;

namespace HrmsApi.Services;

/// <summary>What a parent sees about paying online (null fields = off).</summary>
public sealed record OnlinePayOptions(bool Enabled, bool TestMode, bool AllowPart, decimal MinAmount);

/// <summary>
/// Online fee payments (India, Razorpay), for one company (the current database):
///   1. a parent picks invoices and an amount → <see cref="StartAsync"/> checks them and creates a
///      Razorpay order (the amount is always worked out / checked here, never trusted from the app);
///   2. the parent pays in Razorpay's checkout;
///   3. Razorpay tells us — the checkout's signed reply (<see cref="ConfirmFromCheckoutAsync"/>), the
///      webhook (<see cref="HandleWebhookPaymentAsync"/>) or the background check (<see cref="ReconcileAsync"/>),
///      whichever comes first — and <see cref="RecordAsync"/> records it once, like a counter collection
///      (method UPI / Card / Online, reference = Razorpay's payment id), so the receipt, the invoices'
///      balances and the reports are the usual ones. Money that no longer has a month to pay (the office
///      collected it meanwhile) is kept as the child's advance credit, never lost.
/// </summary>
public sealed class OnlineFeePayments
{
    public const string KeyPurpose = "razorpay-key-secret";
    public const string WebhookPurpose = "razorpay-webhook-secret";
    public const string RecordedBy = "Online payment";
    /// <summary>An order nobody paid is given up after this long.</summary>
    public static readonly TimeSpan ExpireAfter = TimeSpan.FromHours(24);

    /// <summary>One recording at a time (checkout reply and webhook often arrive together).</summary>
    private static readonly SemaphoreSlim RecordLock = new(1, 1);

    private readonly HrmsDbContext _db;
    private readonly IRazorpayApi _api;
    private readonly IPushService _push;
    private readonly IChatNotifier _live;
    private readonly string _secret;
    private readonly ILogger<OnlineFeePayments>? _logger;
    private readonly WhatsAppNotices? _whatsApp;

    public OnlineFeePayments(HrmsDbContext db, IRazorpayApi api, IPushService push, IChatNotifier live, IConfiguration config,
        ILogger<OnlineFeePayments>? logger = null, WhatsAppNotices? whatsApp = null)
    {
        _db = db; _api = api; _push = push; _live = live; _logger = logger; _whatsApp = whatsApp;
        _secret = config["Jwt:Key"] ?? "";
    }

    // ── Settings ──

    public Task<CompanySettings> SettingsAsync() =>
        _db.CompanySettings.FirstAsync(c => c.Id == CompanySettings.SingletonId);

    /// <summary>The company's keys, or null when not connected (or no longer readable).</summary>
    public RazorpayKeys? Keys(CompanySettings s)
    {
        if (string.IsNullOrEmpty(s.RazorpayKeyId)) return null;
        var secret = SecretBox.TryDecrypt(s.RazorpayKeySecretEncrypted, _secret, KeyPurpose);
        return secret == null ? null : new RazorpayKeys(s.RazorpayKeyId, secret);
    }

    public string? WebhookSecret(CompanySettings s) => SecretBox.TryDecrypt(s.RazorpayWebhookSecretEncrypted, _secret, WebhookPurpose);

    public string Encrypt(string value, string purpose) => SecretBox.Encrypt(value, _secret, purpose);
    public bool CanStoreSecrets => !string.IsNullOrEmpty(_secret);

    public OnlinePayOptions Options(CompanySettings s)
    {
        var on = s.OnlinePaymentsEnabled && Countries.For(s.Country).Code == Countries.IndiaCode && Keys(s) != null;
        return new OnlinePayOptions(on, on && s.RazorpayKeyId!.StartsWith("rzp_test_"), s.OnlinePartPayments, s.OnlinePaymentMinAmount);
    }

    // ── 1. Start: check what the parent picked, create the order ──

    public sealed record StartResult(OnlinePayment? Payment, RazorpayKeys? Keys, string? Error);

    public async Task<StartResult> StartAsync(SchoolViewer parent, IReadOnlyCollection<int> invoiceIds, decimal? amount, CancellationToken ct = default)
    {
        var s = await SettingsAsync();
        var options = Options(s);
        var keys = Keys(s);
        if (!options.Enabled || keys == null) return new(null, null, "Online payment is not available. Please pay at the school office.");

        var ids = invoiceIds.Distinct().ToList();
        if (ids.Count == 0) return new(null, null, "Choose what to pay.");
        if (ids.Count > 60) return new(null, null, "Choose fewer fees at once.");
        var invoices = await _db.FeeInvoices.Include(i => i.Lines).Include(i => i.Payments)
            .Where(i => ids.Contains(i.Id)).ToListAsync(ct);
        if (invoices.Count != ids.Count || invoices.Any(i => !parent.ChildIds.Contains(i.StudentId) || i.SentAt == null))
            return new(null, null, "One of these fees is not your child's. Reload the page.");
        if (invoices.Any(i => i.Status == FeeInvoice.Void)) return new(null, null, "One of these fees was cancelled. Reload the page.");
        if (invoices.Any(i => i.Balance <= 0)) return new(null, null, "One of these fees is already paid. Reload the page.");

        var due = invoices.Sum(i => i.Balance);
        var pay = Math.Round(amount ?? due, 2);
        if (pay > due) return new(null, null, $"That's more than what's due ({Money(s, due)}).");
        if (pay < due)
        {
            if (!s.OnlinePartPayments) return new(null, null, $"Please pay the full amount ({Money(s, due)}).");
            if (pay < Math.Min(s.OnlinePaymentMinAmount, due)) return new(null, null, $"The smallest amount you can pay is {Money(s, Math.Min(s.OnlinePaymentMinAmount, due))}.");
        }
        if (pay < 1) return new(null, null, "Enter the amount to pay.");

        var studentIds = invoices.Select(i => i.StudentId).Distinct().OrderBy(id => id).ToList();
        var op = new OnlinePayment
        {
            StudentId = studentIds[0], StudentIds = string.Join(",", studentIds),
            InvoiceIds = string.Join(",", invoices.OrderBy(i => i.Year).ThenBy(i => i.Month).ThenBy(i => i.Id).Select(i => i.Id)),
            Amount = pay, TestMode = keys.TestMode, CreatedByUserId = parent.UserId, CreatedByName = parent.Name,
            OrderId = "pending-" + Guid.NewGuid().ToString("N")
        };
        _db.OnlinePayments.Add(op);
        await _db.SaveChangesAsync(ct);

        try
        {
            op.OrderId = await _api.CreateOrderAsync(keys, RazorpaySignature.Paise(pay), $"OP-{op.Id}",
                new Dictionary<string, string>
                {
                    ["onlinePaymentId"] = op.Id.ToString(), ["students"] = op.StudentIds, ["parent"] = Cut(parent.Name, 100)!
                }, ct);
        }
        catch (RazorpayException ex)
        {
            _db.OnlinePayments.Remove(op);
            await _db.SaveChangesAsync(CancellationToken.None);
            _logger?.LogWarning("Razorpay order failed: {Message}", ex.Message);
            return new(null, null, "Online payment can't start right now. Please try again in a few minutes.");
        }
        await _db.SaveChangesAsync(ct);
        return new(op, keys, null);
    }

    // ── 2./3. Razorpay says it was paid ──

    /// <summary>The checkout's reply: signature checked, then the payment is asked from Razorpay and recorded.</summary>
    public async Task<(OnlinePayment? payment, string? error)> ConfirmFromCheckoutAsync(int id, int userId, string orderId, string paymentId,
        string signature, CancellationToken ct = default)
    {
        var op = await _db.OnlinePayments.FirstOrDefaultAsync(p => p.Id == id && p.CreatedByUserId == userId, ct);
        if (op == null) return (null, "Payment not found.");
        var keys = Keys(await SettingsAsync());
        if (keys == null) return (op, "Online payment is switched off.");
        if (op.OrderId != orderId || !RazorpaySignature.CheckoutIsValid(orderId, paymentId, signature, keys.KeySecret))
            return (op, "This payment couldn't be verified. If money was taken, the school will see it within a few minutes.");

        var payment = await _api.PaymentAsync(keys, paymentId, ct);
        return (await RecordAsync(op, payment, keys, ct), null);
    }

    /// <summary>A webhook's payment (signature already checked by the caller).</summary>
    public async Task HandleWebhookPaymentAsync(RazorpayPayment payment, CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(payment.OrderId)) return;
        var op = await _db.OnlinePayments.IgnoreQueryFilters().FirstOrDefaultAsync(p => p.OrderId == payment.OrderId, ct);
        if (op == null) return;   // not ours (another app on the same Razorpay account)
        var keys = Keys(await SettingsAsync());
        if (keys == null) return;
        await RecordAsync(op, payment, keys, ct);
    }

    /// <summary>
    /// Records a captured payment once (capturing an authorized one first); a failed one marks the
    /// order failed unless something was already paid. Returns the (reloaded) row.
    /// </summary>
    public async Task<OnlinePayment> RecordAsync(OnlinePayment op, RazorpayPayment payment, RazorpayKeys keys, CancellationToken ct = default)
    {
        await RecordLock.WaitAsync(ct);
        try
        {
            await _db.Entry(op).ReloadAsync(ct);
            if (op.Status is OnlinePayment.Paid or OnlinePayment.Refunded) return op;
            if (payment.OrderId != op.OrderId) return op;

            if (payment.Failed)
            {
                if (op.Status is OnlinePayment.Created or OnlinePayment.Expired)
                {
                    op.Status = OnlinePayment.Failed;
                    op.Error = Cut(payment.Error ?? "The payment failed.", 500);
                    await _db.SaveChangesAsync(ct);
                }
                return op;
            }

            if (payment.Authorized)
            {
                try { payment = await _api.CaptureAsync(keys, payment.Id, payment.AmountPaise, ct); }
                catch (RazorpayException ex) { _logger?.LogWarning("Razorpay capture of {Payment} failed: {Message}", payment.Id, ex.Message); }
            }
            if (!payment.Captured) return op;

            // Another payment of the same order already recorded? (unique PaymentId keeps it to one)
            if (await _db.OnlinePayments.IgnoreQueryFilters().AnyAsync(p => p.PaymentId == payment.Id && p.Id != op.Id, ct)) return op;

            op.PaymentId = payment.Id;
            op.MethodDetail = Cut(payment.Detail, 100);
            op.Method = payment.Method switch { "upi" => "UPI", "card" => "Card", _ => "Online" };
            op.PaidAt = DateTime.UtcNow;

            var paidRupees = payment.AmountPaise / 100m;
            if (RazorpaySignature.Paise(op.Amount) != payment.AmountPaise)
                return await ProblemAsync(op, $"Razorpay received {paidRupees:0.00}, but this payment was for {op.Amount:0.00}. Check it in Razorpay.", ct);

            var s = await SettingsAsync();
            var country = Countries.For(s.Country);
            var today = (DateTime.UtcNow + country.UtcOffset).Date;

            // Only invoices that still exist and aren't cancelled; anything left over becomes advance credit
            var wanted = op.InvoiceIdList;
            var invoiceIds = await _db.FeeInvoices.IgnoreQueryFilters()
                .Where(i => wanted.Contains(i.Id) && i.Status != FeeInvoice.Void).Select(i => i.Id).ToListAsync(ct);
            var students = op.StudentIdList;
            var money = new List<CollectedMoney> { new(op.Method, op.Amount, payment.Id) };
            var note = $"Paid online by {op.CreatedByName}" + (op.TestMode ? " (TEST — no real money)" : "");

            // Saved together with the receipt (CollectAsync's first save), so a receipt never exists without it
            op.Status = OnlinePayment.Paid;
            op.Error = null;

            string? error;
            if (students.Count > 1)
            {
                var (receipts, familyNo, e) = await FeeCollectionService.CollectFamilyAsync(_db, students, invoiceIds, money,
                    useAdvance: false, advanceStudentId: students[0], today, RecordedBy, note, country);
                error = e;
                if (e == null)
                {
                    op.FamilyReceiptNo = familyNo;
                    var first = receipts.FirstOrDefault(r => r.StudentId == op.StudentId) ?? receipts[0];
                    op.FeeReceiptId = first.Id;
                    op.ReceiptNo = first.ReceiptNo;
                }
            }
            else
            {
                var (receipt, e) = await FeeCollectionService.CollectAsync(_db, students.FirstOrDefault(op.StudentId), invoiceIds, money,
                    useAdvance: false, today, RecordedBy, note, country);
                error = e;
                if (receipt != null) { op.FeeReceiptId = receipt.Id; op.ReceiptNo = receipt.ReceiptNo; }
            }
            if (error != null) return await ProblemAsync(op, error, ct);
            await _db.SaveChangesAsync(ct);

            await TellAsync(op, country, s);
            return op;
        }
        finally
        {
            RecordLock.Release();
        }
    }

    private async Task<OnlinePayment> ProblemAsync(OnlinePayment op, string error, CancellationToken ct)
    {
        op.Status = OnlinePayment.Problem;
        op.Error = Cut(error, 500);
        await _db.SaveChangesAsync(ct);
        _logger?.LogWarning("Online payment {Id} ({Payment}) needs checking: {Error}", op.Id, op.PaymentId, error);
        var admins = await AdminIdsAsync();
        await SchoolAlerts.SendAsync(_db, _push, _live, admins, "Online payment needs checking",
            $"{op.CreatedByName} paid online ({op.PaymentId}) but it couldn't be recorded: {error}",
            "school_fees_online", "/school/fees?tab=online", "fees", new { studentId = op.StudentId });
        return op;
    }

    private async Task TellAsync(OnlinePayment op, CountryProfile country, CompanySettings s)
    {
        var names = await _db.Students.IgnoreQueryFilters().Where(x => op.StudentIdList.Contains(x.Id))
            .Select(x => x.FullName).ToListAsync();
        var who = string.Join(", ", names);
        var test = op.TestMode ? " (test payment)" : "";
        var receipt = op.FamilyReceiptNo ?? op.ReceiptNo;

        var parents = new HashSet<int>();
        foreach (var sid in op.StudentIdList) parents.UnionWith(await SchoolParticipants.ParentUserIdsAsync(_db, sid));
        parents.Add(op.CreatedByUserId);
        await SchoolAlerts.SendAsync(_db, _push, _live, parents, $"Payment received{test}",
            $"{country.Money(op.Amount)} for {who} — thank you! Receipt {receipt}.", "school_fees", "/parent/fees", "fees",
            new { studentId = op.StudentId });

        await SchoolAlerts.SendAsync(_db, _push, _live, await AdminIdsAsync(), $"Online payment{test}: {who}",
            $"{op.CreatedByName} paid {country.Money(op.Amount)} by {op.MethodDetail ?? op.Method}. Receipt {receipt}.",
            "school_fees_online", "/school/fees?tab=online", "fees", new { studentId = op.StudentId });

        // WhatsApp to the parents too (when the school connected it); test payments are only in the app
        if (_whatsApp != null && !op.TestMode) await _whatsApp.QueueReceiptAsync(op.FeeReceiptId, op.FamilyReceiptNo, RecordedBy);
    }

    private Task<List<int>> AdminIdsAsync() =>
        _db.Users.Where(u => u.Role == UserAccess.Admin && u.IsActive).Select(u => u.Id).ToListAsync();

    /// <summary>The parent closed the checkout or a try failed: shown to the office; Razorpay may still report a success later.</summary>
    public async Task<OnlinePayment?> MarkFailedAsync(int id, int userId, string? reason)
    {
        var op = await _db.OnlinePayments.FirstOrDefaultAsync(p => p.Id == id && p.CreatedByUserId == userId);
        if (op == null) return null;
        if (op.Status == OnlinePayment.Created)
        {
            op.Status = OnlinePayment.Failed;
            op.Error = Cut(string.IsNullOrWhiteSpace(reason) ? "Closed without paying." : reason.Trim(), 500);
            await _db.SaveChangesAsync();
        }
        return op;
    }

    // ── Check with Razorpay (background, or the office's "Check now") ──

    /// <summary>Asks Razorpay about one order and records it if it was paid. Returns the row.</summary>
    public async Task<OnlinePayment> CheckAsync(OnlinePayment op, CancellationToken ct = default)
    {
        var keys = Keys(await SettingsAsync()) ?? throw new RazorpayException("Online payment is not connected.");
        op.CheckedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);

        if (op.Status == OnlinePayment.Problem && op.PaymentId != null)
        {
            // Try recording again (e.g. after the office fixed a cancelled invoice)
            op.Status = OnlinePayment.Created;
            await _db.SaveChangesAsync(ct);
            return await RecordAsync(op, await _api.PaymentAsync(keys, op.PaymentId, ct), keys, ct);
        }
        if (op.Status is OnlinePayment.Paid or OnlinePayment.Refunded) return op;

        var payments = await _api.OrderPaymentsAsync(keys, op.OrderId, ct);
        var good = payments.FirstOrDefault(p => p.Captured) ?? payments.FirstOrDefault(p => p.Authorized);
        if (good != null) return await RecordAsync(op, good, keys, ct);
        var failed = payments.FirstOrDefault(p => p.Failed);
        if (failed != null) op = await RecordAsync(op, failed, keys, ct);

        if (op.Status is OnlinePayment.Created or OnlinePayment.Failed && DateTime.UtcNow - op.CreatedAt > ExpireAfter)
        {
            op.Status = OnlinePayment.Expired;
            await _db.SaveChangesAsync(ct);
        }
        return op;
    }

    /// <summary>
    /// Background check (every few minutes): orders still open after 5 minutes are asked about,
    /// each at most every 10 minutes, until they're paid or a day old.
    /// </summary>
    public async Task ReconcileAsync(CancellationToken ct = default)
    {
        var s = await _db.CompanySettings.AsNoTracking().FirstOrDefaultAsync(ct);
        if (s == null || Keys(s) == null) return;
        var now = DateTime.UtcNow;
        var open = await _db.OnlinePayments.IgnoreQueryFilters()
            .Where(p => (p.Status == OnlinePayment.Created || p.Status == OnlinePayment.Failed)
                        && p.CreatedAt < now.AddMinutes(-5)
                        && (p.CheckedAt == null || p.CheckedAt < now.AddMinutes(-10)))
            .OrderBy(p => p.CreatedAt).Take(20).ToListAsync(ct);
        foreach (var op in open)
        {
            try { await CheckAsync(op, ct); }
            catch (RazorpayException ex) { _logger?.LogInformation("Online payment {Id} check: {Message}", op.Id, ex.Message); }
        }
    }

    // ── Refund (the office) ──

    public async Task<string?> RefundAsync(OnlinePayment op, string reason, string byName, CancellationToken ct = default)
    {
        if (op.Status != OnlinePayment.Paid || op.PaymentId == null) return "Only a paid online payment can be refunded.";
        if (string.IsNullOrWhiteSpace(reason)) return "Write why the money is sent back.";
        var keys = Keys(await SettingsAsync());
        if (keys == null) return "Online payment is not connected.";
        if (op.FeeReceiptId != null)
        {
            var problem = await FeeCollectionService.CancelProblemAsync(_db, op.FeeReceiptId.Value);
            if (problem != null) return problem;
        }

        string refundId;
        try { refundId = await _api.RefundAsync(keys, op.PaymentId, reason.Trim(), ct); }
        catch (RazorpayException ex) { return ex.Message; }

        op.Status = OnlinePayment.Refunded;
        op.RefundId = refundId;
        op.RefundReason = Cut(reason.Trim(), 300);
        op.RefundedByName = Cut(byName, 150);
        op.RefundedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(CancellationToken.None);
        if (op.FeeReceiptId != null)
        {
            var error = await FeeCollectionService.CancelAsync(_db, op.FeeReceiptId.Value, $"Refunded online: {reason.Trim()}", byName);
            if (error != null) return $"The money was refunded, but the receipt couldn't be cancelled: {error} Cancel receipt {op.ReceiptNo} by hand.";
        }
        return null;
    }

    private static string Money(CompanySettings s, decimal v) => Countries.For(s.Country).Money(v);

    private static string? Cut(string? v, int max) => v == null ? null : v.Length > max ? v[..max] : v;
}
