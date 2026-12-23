using System.Text.Json;
using FluentAssertions;
using HrmsApi.Data;
using HrmsApi.Models;
using HrmsApi.Platform;
using HrmsApi.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace HrmsApi.Tests;

/// <summary>
/// SMS to parents (India, MSG91, fake API) next to WhatsApp: "only when WhatsApp can't deliver" (not
/// connected, no template, failed for good, switched off) and "always"; one SMS per WhatsApp failure; DLT
/// values (no ₹, at most 30 characters); Indian mobiles only.
///   Diya (1): mother Swathi +91 98765 43210, father Ravi +60 12-345 6789 (not Indian), admission no. GMS/1024.
/// </summary>
[Collection("Message sending")]   // one sender at a time (a shared lock), so never beside WhatsAppTests
public class SmsTests
{
    private const string JwtKey = "test-jwt-key-for-sms-messages-0123456789abc";

    private static (HrmsDbContext db, FakeWa wa, FakeSms sms, WhatsAppNotices notices, SmsNotices smsNotices) Setup(
        bool whatsApp = true, string mode = SmsNotices.Fallback)
    {
        var db = new HrmsDbContext(new DbContextOptionsBuilder<HrmsDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        db.CompanySettings.Add(new CompanySettings
        {
            LegalName = "Sloka School", DisplayName = "Sloka School", Country = Countries.IndiaCode,
            WhatsAppEnabled = whatsApp, WhatsAppPhoneNumberId = "1234567890",
            WhatsAppTokenEncrypted = SecretBox.Encrypt("EAAG-test-token-abcdefghijkl", JwtKey, WhatsAppNotices.TokenPurpose),
            WhatsAppAdmissionTemplate = "admission_confirmed", WhatsAppReceiptTemplate = null,
            SmsMode = mode, SmsAuthKeyEncrypted = SecretBox.Encrypt("msg91-test-auth-key-123", JwtKey, SmsNotices.KeyPurpose),
            SmsAdmissionTemplateId = "65f0admission01", SmsNotConfirmedTemplateId = "65f0notconfirm1"
        });
        db.Students.Add(new Student { Id = 1, FullName = "Diya Rao", AdmissionNo = "GMS/1024", JoinedOn = new DateTime(2026, 6, 12) });
        db.Parents.AddRange(
            new Parent { Id = 1, FullName = "Swathi Rao", Relationship = "Mother", Phone = "+919876543210" },
            new Parent { Id = 2, FullName = "Ravi Rao", Relationship = "Father", Phone = "+60123456789" });
        db.StudentParents.AddRange(new StudentParent { StudentId = 1, ParentId = 1 }, new StudentParent { StudentId = 1, ParentId = 2 });
        db.SaveChanges();

        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Jwt:Key"] = JwtKey }).Build();
        var wa = new FakeWa();
        var sms = new FakeSms();
        var smsNotices = new SmsNotices(db, sms, config);
        return (db, wa, sms, new WhatsAppNotices(db, wa, new NoKick(), new NoTenant(), config, null, smsNotices), smsNotices);
    }

    private static string[] Values(SmsMessage m) => JsonSerializer.Deserialize<string[]>(m.Variables)!;

    [Fact]
    public async Task Fallback_mode_sends_nothing_by_SMS_while_WhatsApp_delivers()
    {
        var (db, wa, sms, notices, smsNotices) = Setup();
        var r = await notices.QueueAdmissionAsync(1, "Office");
        r.Queued.Should().Be(2);
        r.Sms.Should().Be(0);
        await notices.ProcessQueuedAsync();
        await smsNotices.ProcessQueuedAsync();
        wa.Sent.Should().HaveCount(2);
        sms.Sent.Should().BeEmpty();
        db.SmsMessages.Should().BeEmpty();
    }

    [Fact]
    public async Task Without_WhatsApp_the_message_goes_by_SMS_to_Indian_mobiles_only()
    {
        var (db, _, sms, notices, smsNotices) = Setup(whatsApp: false);
        var r = await notices.QueueAdmissionAsync(1, "Office");
        r.Queued.Should().Be(0);
        r.Sms.Should().Be(1);   // Ravi's Malaysian number gets none
        var m = db.SmsMessages.Single();
        m.Phone.Should().Be("+919876543210");
        m.Why.Should().Be(SmsMessage.WhyNoWhatsApp);
        m.TemplateId.Should().Be("65f0admission01");
        Values(m).Should().Equal("Diya Rao", "GMS/1024", "12 Jun 2026");
        m.Preview.Should().Be("Dear Parent, the admission of Diya Rao is confirmed. Admission No. GMS/1024, date of admission 12 Jun 2026. Welcome! - Sloka School");

        (await smsNotices.ProcessQueuedAsync()).Should().Be(1);
        sms.Sent.Single().Should().Be(("msg91-test-auth-key-123", "65f0admission01", "+919876543210", "Diya Rao|GMS/1024|12 Jun 2026"));
        db.SmsMessages.Single().Status.Should().Be(WhatsAppMessage.Sent);
    }

    [Fact]
    public async Task A_message_with_no_WhatsApp_template_goes_by_SMS()
    {
        var (db, _, _, notices, _) = Setup();
        var claim = new FeePaymentClaim { Amount = 2500, RejectReason = "Not in the bank statement — please check" };
        var inv = new FeeInvoice { Id = 5, InvoiceNo = "INV-5", StudentId = 1, Year = 2026, Month = 12 };
        var r = await notices.QueueNotConfirmedAsync(claim, inv, "Office");
        r.Queued.Should().Be(0);
        r.Sms.Should().Be(1);
        var v = Values(db.SmsMessages.Single());
        v[0].Should().Be("Rs.2,500.00").And.NotContain("₹");
        v[2].Should().HaveLength(30).And.NotContain("—");   // cut to DLT's 30 characters, plain letters
    }

    [Fact]
    public async Task A_WhatsApp_message_that_fails_for_good_goes_by_SMS_once()
    {
        var (db, wa, sms, notices, smsNotices) = Setup();
        await notices.QueueAdmissionAsync(1, "Office");
        wa.Throw = new WhatsAppException("Template not approved");   // not worth retrying
        await notices.ProcessQueuedAsync();
        db.WhatsAppMessages.Should().OnlyContain(m => m.Status == WhatsAppMessage.Failed);
        var m = db.SmsMessages.Single();   // the Malaysian father's failure has no SMS
        m.Why.Should().Be(SmsMessage.WhyWhatsAppFailed);
        m.WhatsAppMessageId.Should().Be(db.WhatsAppMessages.Single(x => x.ParentId == 1).Id);

        // Sent again on WhatsApp and failed again: still one SMS
        var failed = db.WhatsAppMessages.Single(x => x.ParentId == 1);
        (await notices.RetryAsync(failed.Id)).Should().BeNull();
        await notices.ProcessQueuedAsync();
        db.SmsMessages.Should().ContainSingle();

        await smsNotices.ProcessQueuedAsync();
        sms.Sent.Should().ContainSingle();
    }

    [Fact]
    public async Task Messages_dropped_when_WhatsApp_is_switched_off_go_by_SMS()
    {
        var (db, _, _, notices, _) = Setup();
        await notices.QueueAdmissionAsync(1, "Office");
        db.CompanySettings.Single().WhatsAppEnabled = false;
        await db.SaveChangesAsync();
        await notices.ProcessQueuedAsync();
        db.WhatsAppMessages.Should().OnlyContain(m => m.Status == WhatsAppMessage.Skipped);
        db.SmsMessages.Single().Why.Should().Be(SmsMessage.WhyWhatsAppFailed);
    }

    [Fact]
    public async Task Both_mode_sends_WhatsApp_and_SMS()
    {
        var (db, _, _, notices, _) = Setup(mode: SmsNotices.Both);
        var r = await notices.QueueAdmissionAsync(1, "Office");
        r.Queued.Should().Be(2);
        r.Sms.Should().Be(1);
        db.SmsMessages.Single().Why.Should().Be(SmsMessage.WhyAlso);
    }

    [Fact]
    public async Task Off_or_a_failing_SMS_never_sends_and_a_lasting_MSG91_error_fails()
    {
        var (db, _, sms, notices, smsNotices) = Setup(whatsApp: false, mode: SmsNotices.Off);
        (await notices.QueueAdmissionAsync(1, "Office")).Should().Be(WhatsAppQueued.None);

        db.CompanySettings.Single().SmsMode = SmsNotices.Fallback;
        await db.SaveChangesAsync();
        await notices.QueueAdmissionAsync(1, "Office");
        sms.Throw = new SmsException("No SMS credits left");
        await smsNotices.ProcessQueuedAsync();
        var m = db.SmsMessages.Single();
        m.Status.Should().Be(WhatsAppMessage.Failed);
        m.Error.Should().Be("No SMS credits left");
    }

    [Fact]
    public void Suggested_wording_matches_the_values_and_MSG91_numbers_its_variables()
    {
        foreach (var (kind, text) in SmsNotices.SuggestedText)
        {
            System.Text.RegularExpressions.Regex.Matches(text, @"\{#var#\}").Count.Should().Be(SmsNotices.ValueNames[kind].Length);
            WhatsAppNotices.ValueNames[kind].Length.Should().Be(SmsNotices.ValueNames[kind].Length + 2);   // without parent and school
        }
        SmsNotices.ForMsg91("A {#var#} B {#var#}.").Should().Be("A ##var1## B ##var2##.");
        SmsNotices.Value("₹1,000 — Term 1").Should().Be("Rs.1,000 - Term 1");
    }

    // ── Fakes ──

    private sealed class FakeSms : ISmsApi
    {
        public List<(string key, string template, string to, string values)> Sent { get; } = new();
        public Exception? Throw { get; set; }
        public Task<decimal?> CheckAsync(string authKey, CancellationToken ct = default) => Task.FromResult<decimal?>(100);
        public Task<string> SendAsync(string authKey, string templateId, string toE164, IReadOnlyList<string> values, CancellationToken ct = default)
        {
            if (Throw != null) throw Throw;
            Sent.Add((authKey, templateId, toE164, string.Join("|", values)));
            return Task.FromResult($"req{Sent.Count}");
        }
    }

    private sealed class FakeWa : IWhatsAppApi
    {
        public List<string> Sent { get; } = new();
        public Exception? Throw { get; set; }
        public Task<WhatsAppNumberInfo> CheckAsync(WhatsAppAccount account, CancellationToken ct = default) =>
            Task.FromResult(new WhatsAppNumberInfo("+91 90000 00000", null));
        public Task<string> UploadPdfAsync(WhatsAppAccount account, byte[] pdf, string fileName, CancellationToken ct = default) => Task.FromResult("m");
        public Task<string> SendTemplateAsync(WhatsAppAccount account, string toE164, string template, string language,
            IReadOnlyList<string> bodyValues, (string mediaId, string fileName)? document, CancellationToken ct = default)
        {
            if (Throw != null) throw Throw;
            Sent.Add(toE164);
            return Task.FromResult($"wamid.{Sent.Count}");
        }
    }

    private sealed class NoKick : IWhatsAppKick { public void Kick(string? tenantSlug) { } }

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
}
