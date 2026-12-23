using FluentAssertions;
using HrmsApi.Data;
using HrmsApi.Hubs;
using HrmsApi.Models;
using HrmsApi.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace HrmsApi.Tests;

/// <summary>
/// Online fee payments (India, Razorpay) with a fake Razorpay: the amount is checked on the server,
/// a payment is recorded once as an ordinary receipt (whether the checkout reply, the webhook or the
/// background check comes first), family payments, failures, money that has no month left, refunds.
///   Lasya (1) and Arjun (2) share their mother (parent login 50). Lasya: Oct ₹2,000, Nov ₹2,000. Arjun: Nov ₹1,500.
/// </summary>
public class OnlinePaymentsTests
{
    private const int Lasya = 1, Arjun = 2, ParentUser = 50;
    private const string JwtKey = "test-jwt-key-for-online-payments-0123456789";
    private const string KeySecret = "secret_abcdefghij";
    private static readonly DateTime Issued = new(2026, 10, 1);

    private static (HrmsDbContext db, FakeRazorpay api, OnlineFeePayments online) Setup(bool allowPart = true, decimal min = 500)
    {
        var db = new HrmsDbContext(new DbContextOptionsBuilder<HrmsDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        db.CompanySettings.Add(new CompanySettings
        {
            LegalName = "Sloka School", Country = Countries.IndiaCode, OnlinePaymentsEnabled = true,
            RazorpayKeyId = "rzp_test_ABC", RazorpayKeySecretEncrypted = SecretBox.Encrypt(KeySecret, JwtKey, OnlineFeePayments.KeyPurpose),
            OnlinePartPayments = allowPart, OnlinePaymentMinAmount = min
        });
        db.Students.AddRange(new Student { Id = Lasya, FullName = "Lasya Reddy" }, new Student { Id = Arjun, FullName = "Arjun Reddy" });
        db.Parents.Add(new Parent { Id = 1, FullName = "Swathi Reddy", Relationship = "Mother", UserId = ParentUser });
        db.StudentParents.AddRange(new StudentParent { StudentId = Lasya, ParentId = 1 }, new StudentParent { StudentId = Arjun, ParentId = 1 });
        void Inv(int id, int student, int month, decimal amount)
        {
            var inv = new FeeInvoice { Id = id, InvoiceNo = $"INV-{id}", StudentId = student, Year = 2026, Month = month,
                IssueDate = Issued, DueDate = new DateTime(2026, month, 10), CreatedByName = "Office", SentAt = Issued };
            inv.Lines.Add(new FeeInvoiceLine { Description = "Tuition fee", Amount = amount });
            inv.Recalculate();
            db.FeeInvoices.Add(inv);
        }
        Inv(10, Lasya, 10, 2000); Inv(11, Lasya, 11, 2000); Inv(20, Arjun, 11, 1500);
        db.SaveChanges();

        var api = new FakeRazorpay();
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Jwt:Key"] = JwtKey }).Build();
        return (db, api, new OnlineFeePayments(db, api, new NoPush(), new Live(), config));
    }

    private static SchoolViewer Mother => new() { UserId = ParentUser, Name = "Swathi Reddy", ParentId = 1, ChildIds = new() { Lasya, Arjun } };

    private static FeeInvoice Inv(HrmsDbContext db, int id) => db.FeeInvoices.Include(i => i.Payments).Include(i => i.Lines).Single(i => i.Id == id);

    private static RazorpayPayment Captured(OnlinePayment op, string id = "pay_1", long? paise = null, string method = "upi") =>
        new(id, op.OrderId, "captured", paise ?? RazorpaySignature.Paise(op.Amount), method, method == "upi" ? "UPI · swathi@okhdfc" : "Card · Visa ••1111", null);

    // ── Signatures ──

    [Fact]
    public void Checkout_and_webhook_signatures_are_checked()
    {
        var sig = RazorpaySignature.Sign("order_1|pay_1", KeySecret);
        RazorpaySignature.CheckoutIsValid("order_1", "pay_1", sig, KeySecret).Should().BeTrue();
        RazorpaySignature.CheckoutIsValid("order_1", "pay_2", sig, KeySecret).Should().BeFalse();
        RazorpaySignature.CheckoutIsValid("order_1", "pay_1", sig, "other_secret").Should().BeFalse();
        RazorpaySignature.CheckoutIsValid("order_1", "pay_1", "", KeySecret).Should().BeFalse();

        const string body = "{\"event\":\"payment.captured\"}";
        RazorpaySignature.WebhookIsValid(body, RazorpaySignature.Sign(body, "whsec"), "whsec").Should().BeTrue();
        RazorpaySignature.WebhookIsValid(body + " ", RazorpaySignature.Sign(body, "whsec"), "whsec").Should().BeFalse();
        RazorpaySignature.Paise(1234.565m).Should().Be(123457);
    }

    // ── Starting: the server decides the amount ──

    [Fact]
    public async Task Start_creates_an_order_for_what_is_due()
    {
        var (db, api, online) = Setup();
        var r = await online.StartAsync(Mother, new[] { 10, 11 }, null);
        r.Error.Should().BeNull();
        r.Payment!.Amount.Should().Be(4000);
        r.Payment.TestMode.Should().BeTrue();
        r.Payment.OrderId.Should().Be("order_1");
        api.Orders.Single().paise.Should().Be(400000);
        db.OnlinePayments.Single().Status.Should().Be(OnlinePayment.Created);
    }

    [Fact]
    public async Task Start_refuses_wrong_amounts_and_other_childrens_fees()
    {
        var (db, _, online) = Setup();
        (await online.StartAsync(Mother, new[] { 10 }, 2500)).Error.Should().Contain("more than what's due");
        (await online.StartAsync(Mother, new[] { 10 }, 300)).Error.Should().Contain("smallest amount");
        (await online.StartAsync(Mother, new[] { 10 }, 500)).Error.Should().BeNull();

        var stranger = new SchoolViewer { UserId = 99, Name = "X", ParentId = 9, ChildIds = new() { 77 } };
        (await online.StartAsync(stranger, new[] { 10 }, null)).Error.Should().Contain("not your child");

        var (_, _, strict) = Setup(allowPart: false);
        (await strict.StartAsync(Mother, new[] { 10 }, 1000)).Error.Should().Contain("full amount");

        db.CompanySettings.Single().OnlinePaymentsEnabled = false;
        db.SaveChanges();
        (await online.StartAsync(Mother, new[] { 10 }, null)).Error.Should().Contain("not available");
    }

    [Fact]
    public async Task A_small_balance_can_be_paid_even_below_the_minimum()
    {
        var (db, _, online) = Setup(min: 5000);
        var r = await online.StartAsync(Mother, new[] { 20 }, 1500);
        r.Error.Should().BeNull();
    }

    // ── Recording ──

    [Fact]
    public async Task Checkout_reply_records_a_receipt_and_the_webhook_does_not_record_it_again()
    {
        var (db, api, online) = Setup();
        var op = (await online.StartAsync(Mother, new[] { 10, 11 }, null)).Payment!;
        api.Payments["pay_1"] = Captured(op);

        var (paid, error) = await online.ConfirmFromCheckoutAsync(op.Id, ParentUser, op.OrderId, "pay_1",
            RazorpaySignature.Sign($"{op.OrderId}|pay_1", KeySecret));
        error.Should().BeNull();
        paid!.Status.Should().Be(OnlinePayment.Paid);
        paid.Method.Should().Be("UPI");
        paid.MethodDetail.Should().Be("UPI · swathi@okhdfc");
        paid.ReceiptNo.Should().StartWith("RCT-");

        // The webhook arrives too
        await online.HandleWebhookPaymentAsync(Captured(op));

        db.FeeReceipts.Should().ContainSingle();
        var receipt = db.FeeReceipts.Single();
        receipt.AmountReceived.Should().Be(4000);
        receipt.RecordedByName.Should().Be(OnlineFeePayments.RecordedBy);
        receipt.Methods.Should().Contain("UPI").And.Contain("pay_1");
        Inv(db, 10).Status.Should().Be(FeeInvoice.Paid);
        Inv(db, 11).Status.Should().Be(FeeInvoice.Paid);
        // Parent and office were told
        db.Notifications.Should().Contain(n => n.UserId == ParentUser && n.Title.StartsWith("Payment received"));
    }

    [Fact]
    public async Task A_forged_checkout_reply_records_nothing()
    {
        var (db, api, online) = Setup();
        var op = (await online.StartAsync(Mother, new[] { 10 }, null)).Payment!;
        api.Payments["pay_1"] = Captured(op);
        var (_, error) = await online.ConfirmFromCheckoutAsync(op.Id, ParentUser, op.OrderId, "pay_1", "deadbeef");
        error.Should().Contain("couldn't be verified");
        db.FeeReceipts.Should().BeEmpty();
        // Someone else's payment row can't be confirmed
        (await online.ConfirmFromCheckoutAsync(op.Id, 12345, op.OrderId, "pay_1", "x")).payment.Should().BeNull();
    }

    [Fact]
    public async Task Part_payment_pays_the_oldest_month_first()
    {
        var (db, _, online) = Setup();
        var op = (await online.StartAsync(Mother, new[] { 11, 10 }, 2500)).Payment!;
        await online.HandleWebhookPaymentAsync(Captured(op));
        Inv(db, 10).Status.Should().Be(FeeInvoice.Paid);
        Inv(db, 11).Status.Should().Be(FeeInvoice.Partial);
        Inv(db, 11).Balance.Should().Be(1500);
    }

    [Fact]
    public async Task Brother_and_sister_paid_together_get_a_family_receipt()
    {
        var (db, _, online) = Setup();
        var op = (await online.StartAsync(Mother, new[] { 11, 20 }, null)).Payment!;
        op.StudentIds.Should().Be("1,2");
        await online.HandleWebhookPaymentAsync(Captured(op, method: "card"));

        var row = db.OnlinePayments.Single();
        row.Status.Should().Be(OnlinePayment.Paid);
        row.Method.Should().Be("Card");
        row.FamilyReceiptNo.Should().StartWith("FAM-");
        db.FeeReceipts.Should().HaveCount(2).And.OnlyContain(r => r.FamilyReceiptNo == row.FamilyReceiptNo);
        Inv(db, 11).Status.Should().Be(FeeInvoice.Paid);
        Inv(db, 20).Status.Should().Be(FeeInvoice.Paid);
    }

    [Fact]
    public async Task Money_for_a_month_paid_meanwhile_at_the_counter_becomes_advance()
    {
        var (db, _, online) = Setup();
        var op = (await online.StartAsync(Mother, new[] { 10 }, null)).Payment!;
        // The office collects October in cash while the parent is in the checkout
        await FeeCollectionService.CollectAsync(db, Lasya, new[] { 10 }, new[] { new CollectedMoney("Cash", 2000, null) },
            false, new DateTime(2026, 11, 1), "Office", null, Countries.India);

        await online.HandleWebhookPaymentAsync(Captured(op));
        db.OnlinePayments.Single().Status.Should().Be(OnlinePayment.Paid);
        (await FeeCollectionService.CreditBalanceAsync(db, Lasya)).Should().Be(2000);
    }

    [Fact]
    public async Task A_wrong_amount_is_flagged_for_the_office()
    {
        var (db, _, online) = Setup();
        db.Users.Add(new User { Id = 7, Username = "admin", Role = UserAccess.Admin, IsActive = true });
        db.SaveChanges();
        var op = (await online.StartAsync(Mother, new[] { 10 }, null)).Payment!;
        await online.HandleWebhookPaymentAsync(Captured(op, paise: 100));
        var row = db.OnlinePayments.Single();
        row.Status.Should().Be(OnlinePayment.Problem);
        db.FeeReceipts.Should().BeEmpty();
        db.Notifications.Should().Contain(n => n.UserId == 7 && n.Title == "Online payment needs checking");
    }

    [Fact]
    public async Task A_failed_try_then_a_success_is_recorded()
    {
        var (db, _, online) = Setup();
        var op = (await online.StartAsync(Mother, new[] { 10 }, null)).Payment!;
        await online.HandleWebhookPaymentAsync(new RazorpayPayment("pay_0", op.OrderId, "failed", 200000, "card", null, "Card declined"));
        db.OnlinePayments.Single().Status.Should().Be(OnlinePayment.Failed);
        db.OnlinePayments.Single().Error.Should().Be("Card declined");

        await online.HandleWebhookPaymentAsync(Captured(op, "pay_2"));
        db.OnlinePayments.Single().Status.Should().Be(OnlinePayment.Paid);
        db.OnlinePayments.Single().PaymentId.Should().Be("pay_2");
    }

    [Fact]
    public async Task Background_check_records_a_payment_whose_app_was_closed_and_expires_old_ones()
    {
        var (db, api, online) = Setup();
        var paid = (await online.StartAsync(Mother, new[] { 10 }, null)).Payment!;
        var never = (await online.StartAsync(Mother, new[] { 20 }, null)).Payment!;
        paid.CreatedAt = DateTime.UtcNow.AddMinutes(-20);
        never.CreatedAt = DateTime.UtcNow.AddDays(-2);
        db.SaveChanges();
        api.OrderPayments[paid.OrderId] = new() { Captured(paid) };

        await online.ReconcileAsync();
        db.OnlinePayments.Single(p => p.Id == paid.Id).Status.Should().Be(OnlinePayment.Paid);
        db.OnlinePayments.Single(p => p.Id == never.Id).Status.Should().Be(OnlinePayment.Expired);
    }

    [Fact]
    public async Task An_authorized_payment_is_captured_first()
    {
        var (db, api, online) = Setup();
        var op = (await online.StartAsync(Mother, new[] { 10 }, null)).Payment!;
        await online.HandleWebhookPaymentAsync(Captured(op) with { Status = "authorized" });
        api.Captures.Should().ContainSingle();
        db.OnlinePayments.Single().Status.Should().Be(OnlinePayment.Paid);
    }

    [Fact]
    public async Task Refund_sends_the_money_back_and_cancels_the_receipt()
    {
        var (db, api, online) = Setup();
        var op = (await online.StartAsync(Mother, new[] { 10 }, null)).Payment!;
        await online.HandleWebhookPaymentAsync(Captured(op));
        Inv(db, 10).Status.Should().Be(FeeInvoice.Paid);

        (await online.RefundAsync(op, "", "Office")).Should().Contain("why");
        var error = await online.RefundAsync(op, "Paid twice", "Office");
        error.Should().BeNull();
        api.Refunds.Should().Equal("pay_1");
        op.Status.Should().Be(OnlinePayment.Refunded);
        db.FeeReceipts.Single().Status.Should().Be(FeeReceipt.Cancelled);
        Inv(db, 10).Status.Should().Be(FeeInvoice.Unpaid);
        (await online.RefundAsync(op, "Again", "Office")).Should().NotBeNull();
    }

    // ── Fakes ──

    private sealed class FakeRazorpay : IRazorpayApi
    {
        public List<(long paise, string receipt)> Orders { get; } = new();
        public Dictionary<string, RazorpayPayment> Payments { get; } = new();
        public Dictionary<string, List<RazorpayPayment>> OrderPayments { get; } = new();
        public List<string> Captures { get; } = new();
        public List<string> Refunds { get; } = new();

        public Task<string?> CheckKeysAsync(RazorpayKeys keys, CancellationToken ct = default) => Task.FromResult<string?>(null);

        public Task<string> CreateOrderAsync(RazorpayKeys keys, long amountPaise, string receipt, IDictionary<string, string> notes, CancellationToken ct = default)
        {
            Orders.Add((amountPaise, receipt));
            return Task.FromResult($"order_{Orders.Count}");
        }

        public Task<List<RazorpayPayment>> OrderPaymentsAsync(RazorpayKeys keys, string orderId, CancellationToken ct = default) =>
            Task.FromResult(OrderPayments.TryGetValue(orderId, out var list) ? list : new List<RazorpayPayment>());

        public Task<RazorpayPayment> PaymentAsync(RazorpayKeys keys, string paymentId, CancellationToken ct = default) =>
            Task.FromResult(Payments[paymentId]);

        public Task<RazorpayPayment> CaptureAsync(RazorpayKeys keys, string paymentId, long amountPaise, CancellationToken ct = default)
        {
            Captures.Add(paymentId);
            return Task.FromResult(new RazorpayPayment(paymentId, Orders.Count > 0 ? "order_1" : "", "captured", amountPaise, "upi", "UPI", null));
        }

        public Task<string> RefundAsync(RazorpayKeys keys, string paymentId, string reason, CancellationToken ct = default)
        {
            Refunds.Add(paymentId);
            return Task.FromResult("rfnd_1");
        }
    }

    private sealed class NoPush : IPushService
    {
        public bool Enabled => false;
        public Task SendToUsersAsync(HrmsDbContext db, IReadOnlyCollection<int> userIds, string title, string body, string type, string? link = null) => Task.CompletedTask;
    }

    private sealed class Live : IChatNotifier
    {
        public Task SendAsync(IEnumerable<int> userIds, string eventName, object payload) => Task.CompletedTask;
    }
}
