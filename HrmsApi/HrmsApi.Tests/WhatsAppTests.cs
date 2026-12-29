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
/// WhatsApp messages to parents (India) with a fake Meta API: who gets a message when money is received
/// (counter, family, invoice payment), reminders for pending fees (and not twice in a row), sending in
/// the background with the receipt PDF, retries and failures, and the texts the office sends by hand.
///   Lasya (1) and Arjun (2) share their mother Swathi (+91 98765 43210); Lasya's father Ravi has no phone.
///   Lasya: ₹2,000 overdue + ₹2,000 due next month. Arjun: ₹1,500 overdue.
/// </summary>
[Collection("Message sending")]   // one sender at a time (a shared lock), so never beside SmsTests
public class WhatsAppTests
{
    private const int Lasya = 1, Arjun = 2;
    private const string JwtKey = "test-jwt-key-for-whatsapp-messages-0123456789";
    private static readonly DateTime Today = (DateTime.UtcNow + Countries.For(Countries.IndiaCode).UtcOffset).Date;

    private static (HrmsDbContext db, FakeWhatsApp api, WhatsAppNotices wa, Kicks kicks) Setup(
        string country = Countries.IndiaCode, bool enabled = true, bool attach = false)
    {
        var db = new HrmsDbContext(new DbContextOptionsBuilder<HrmsDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        db.CompanySettings.Add(new CompanySettings
        {
            LegalName = "Sloka School", DisplayName = "Sloka School", Country = country,
            WhatsAppEnabled = enabled, WhatsAppPhoneNumberId = "1234567890",
            WhatsAppTokenEncrypted = SecretBox.Encrypt("EAAG-test-token-abcdefghijkl", JwtKey, WhatsAppNotices.TokenPurpose),
            WhatsAppReceiptTemplate = "fee_receipt", WhatsAppDueTemplate = "fee_due", WhatsAppNotConfirmedTemplate = "fee_not_confirmed",
            WhatsAppAdmissionTemplate = "admission_confirmed", WhatsAppLanguage = "en", WhatsAppAttachReceipt = attach
        });
        db.Students.AddRange(new Student { Id = Lasya, FullName = "Lasya Reddy" }, new Student { Id = Arjun, FullName = "Arjun Reddy" });
        db.Parents.AddRange(
            new Parent { Id = 1, FullName = "Swathi Reddy", Relationship = "Mother", Phone = "+919876543210" },
            new Parent { Id = 2, FullName = "Ravi Reddy", Relationship = "Father", Phone = null });
        db.StudentParents.AddRange(new StudentParent { StudentId = Lasya, ParentId = 1 }, new StudentParent { StudentId = Arjun, ParentId = 1 },
            new StudentParent { StudentId = Lasya, ParentId = 2 });
        void Inv(int id, int student, DateTime due, decimal amount)
        {
            var inv = new FeeInvoice { Id = id, InvoiceNo = $"INV-{id}", StudentId = student, Year = due.Year, Month = due.Month,
                IssueDate = due.AddDays(-10), DueDate = due, CreatedByName = "Office", SentAt = due.AddDays(-10) };
            inv.Lines.Add(new FeeInvoiceLine { Description = "Tuition fee", Amount = amount });
            inv.Recalculate();
            db.FeeInvoices.Add(inv);
        }
        Inv(10, Lasya, Today.AddDays(-20), 2000); Inv(11, Lasya, Today.AddDays(25), 2000); Inv(20, Arjun, Today.AddDays(-20), 1500);
        db.SaveChanges();

        var api = new FakeWhatsApp();
        var kicks = new Kicks();
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Jwt:Key"] = JwtKey }).Build();
        return (db, api, new WhatsAppNotices(db, api, kicks, new NoTenant(), config), kicks);
    }

    private static readonly CountryProfile India = Countries.For(Countries.IndiaCode);

    private static async Task<FeeReceipt> CollectAsync(HrmsDbContext db, int student, int[] invoices, decimal amount)
    {
        var (receipt, error) = await FeeCollectionService.CollectAsync(db, student, invoices,
            new List<CollectedMoney> { new("Cash", amount, null) }, useAdvance: false, Today, "Office", null, India);
        error.Should().BeNull();
        return receipt!;
    }

    private static string[] Values(WhatsAppMessage m) => JsonSerializer.Deserialize<string[]>(m.Variables)!;

    // ── Money received ──

    [Fact]
    public async Task A_counter_receipt_queues_one_message_per_parent_with_a_phone()
    {
        var (db, _, wa, kicks) = Setup();
        var receipt = await CollectAsync(db, Lasya, new[] { 10 }, 2000);

        var r = await wa.QueueReceiptAsync(receipt.Id, null, "Office");
        r.Queued.Should().Be(1);
        r.NoPhone.Should().Be(1);   // Ravi has no number
        kicks.Count.Should().Be(1);

        var m = db.WhatsAppMessages.Single();
        m.Phone.Should().Be("+919876543210");
        m.Kind.Should().Be(WhatsAppMessage.KindReceipt);
        m.Template.Should().Be("fee_receipt");
        m.Status.Should().Be(WhatsAppMessage.Queued);
        m.Reference.Should().Be(receipt.ReceiptNo);
        var v = Values(m);
        v.Should().HaveCount(6);
        v[0].Should().Be("Swathi Reddy");
        v[1].Should().Be("Sloka School");
        v[2].Should().Be(India.Money(2000));
        v[3].Should().Be("Lasya Reddy");
        v[4].Should().Be(receipt.ReceiptNo);
        v[5].Should().Be("Nil");   // next month's fee isn't due yet
        m.Preview.Should().StartWith("Dear Swathi Reddy, Sloka School has received");
        m.FeeReceiptId.Should().BeNull();   // no PDF unless the template has a document header
    }

    [Fact]
    public async Task A_family_receipt_messages_the_shared_parent_once_naming_both_children()
    {
        var (db, _, wa, _) = Setup(attach: true);
        var (receipts, familyNo, error) = await FeeCollectionService.CollectFamilyAsync(db, new[] { Lasya, Arjun }, new[] { 10, 20 },
            new List<CollectedMoney> { new("UPI", 3000, "4471") }, useAdvance: false, Lasya, Today, "Office", null, India);
        error.Should().BeNull();

        (await wa.QueueReceiptAsync(null, familyNo, "Office")).Queued.Should().Be(1);
        var m = db.WhatsAppMessages.Single();
        Values(m)[3].Should().Be("Lasya Reddy, Arjun Reddy");
        Values(m)[2].Should().Be(India.Money(3000));
        Values(m)[5].Should().Be(India.Money(500));   // Arjun still owes 500
        m.FamilyReceiptNo.Should().Be(familyNo);
        m.Reference.Should().Be(familyNo);
    }

    [Fact]
    public async Task Nothing_is_queued_for_Malaysia_when_off_or_without_the_template()
    {
        var (myDb, _, my, _) = Setup(country: Countries.MalaysiaCode);
        var r1 = await CollectAsync(myDb, Lasya, new[] { 10 }, 2000);
        (await my.QueueReceiptAsync(r1.Id, null, "Office")).Queued.Should().Be(0);

        var (offDb, _, off, _) = Setup(enabled: false);
        var r2 = await CollectAsync(offDb, Lasya, new[] { 10 }, 2000);
        (await off.QueueReceiptAsync(r2.Id, null, "Office")).Queued.Should().Be(0);

        var (db, _, wa, _) = Setup();
        db.CompanySettings.Single().WhatsAppReceiptTemplate = null;
        db.SaveChanges();
        var r3 = await CollectAsync(db, Lasya, new[] { 10 }, 2000);
        (await wa.QueueReceiptAsync(r3.Id, null, "Office")).Queued.Should().Be(0);
        db.WhatsAppMessages.Should().BeEmpty();
    }

    [Fact]
    public async Task A_cancelled_receipt_sends_nothing()
    {
        var (db, _, wa, _) = Setup();
        var receipt = await CollectAsync(db, Lasya, new[] { 10 }, 2000);
        (await FeeCollectionService.CancelAsync(db, receipt.Id, "mistake", "Office")).Should().BeNull();
        (await wa.QueueReceiptAsync(receipt.Id, null, "Office")).Queued.Should().Be(0);
    }

    // ── Sending ──

    [Fact]
    public async Task Queued_messages_are_sent_with_the_receipt_pdf_uploaded_once()
    {
        var (db, api, wa, _) = Setup(attach: true);
        db.Parents.Single(p => p.Id == 2).Phone = "+919000000001";   // the father has a phone now
        db.SaveChanges();
        var receipt = await CollectAsync(db, Lasya, new[] { 10 }, 2000);
        (await wa.QueueReceiptAsync(receipt.Id, null, "Office")).Queued.Should().Be(2);

        (await wa.ProcessQueuedAsync()).Should().Be(2);
        api.Uploads.Should().ContainSingle().Which.Should().Be($"{receipt.ReceiptNo}.pdf");
        api.Sent.Should().HaveCount(2);
        api.Sent.Select(s => s.to).Should().BeEquivalentTo("+919000000001", "+919876543210");
        api.Sent.Should().OnlyContain(s => s.template == "fee_receipt" && s.document != null && s.values.Count == 6);
        db.WhatsAppMessages.Should().OnlyContain(m => m.Status == WhatsAppMessage.Sent && m.ProviderMessageId != null && m.SentAt != null);
    }

    [Fact]
    public async Task A_reminder_has_the_pending_invoices_as_one_pdf_uploaded_once()
    {
        var (db, api, wa, _) = Setup();
        db.CompanySettings.Single().WhatsAppAttachInvoice = true;
        db.Parents.Single(p => p.Id == 2).Phone = "+919000000001";
        db.SaveChanges();
        // Due by today: one invoice, both parents get the same file
        (await wa.QueueRemindersAsync(new[] { Lasya }, FeeCallList.DueNow, "Office")).Queued.Should().Be(2);
        db.WhatsAppMessages.Should().OnlyContain(m => m.FeeInvoiceIds == "10");
        (await wa.ProcessQueuedAsync()).Should().Be(2);
        api.Uploads.Should().Equal("INV-10.pdf");
        api.Sent.Should().OnlyContain(s => s.template == "fee_due" && s.document != null);
    }

    [Fact]
    public async Task Any_balance_attaches_every_unpaid_invoice_and_a_cancelled_one_is_not_sent()
    {
        var (db, api, wa, _) = Setup();
        db.CompanySettings.Single().WhatsAppAttachInvoice = true;
        db.SaveChanges();
        await wa.QueueRemindersAsync(new[] { Lasya, Arjun }, FeeCallList.AnyBalance, "Office");
        db.WhatsAppMessages.Single(m => m.StudentId == Lasya).FeeInvoiceIds.Should().Be("10,11");
        db.FeeInvoices.Single(i => i.Id == 20).Status = FeeInvoice.Void;
        db.SaveChanges();
        await wa.ProcessQueuedAsync();
        api.Uploads.Should().Equal("Fee-invoices.pdf");
        api.Sent.Should().ContainSingle();
        db.WhatsAppMessages.Single(m => m.StudentId == Arjun).Error.Should().Contain("cancelled");
    }

    [Fact]
    public async Task Without_the_tick_a_reminder_has_no_pdf()
    {
        var (db, api, wa, _) = Setup();
        await wa.QueueRemindersAsync(new[] { Lasya }, FeeCallList.DueNow, "Office");
        await wa.ProcessQueuedAsync();
        api.Uploads.Should().BeEmpty();
        api.Sent.Single().document.Should().BeNull();
    }

    [Fact]
    public async Task The_receipt_window_shows_only_the_last_message_to_each_parent()
    {
        var (db, api, wa, _) = Setup();
        db.Parents.Single(p => p.Id == 2).Phone = "+919876500000";
        db.SaveChanges();
        var receipt = await CollectAsync(db, Lasya, new[] { 10 }, 2000);
        for (var i = 0; i < 3; i++) await wa.QueueReceiptAsync(receipt.Id, null, "Office", byOffice: true);
        db.WhatsAppMessages.Should().HaveCount(6);   // all kept for the log

        var controller = new HrmsApi.Controllers.WhatsAppController(db, wa, api, null!, new NoTenant());
        var ok = (Microsoft.AspNetCore.Mvc.OkObjectResult)await controller.Receipt(receipt.Id, null);
        var shown = JsonSerializer.SerializeToElement(ok.Value).GetProperty("messages").EnumerateArray()
            .Select(m => m.GetProperty("Id").GetInt32()).ToList();
        shown.Should().Equal(db.WhatsAppMessages.OrderBy(m => m.Id).Select(m => m.Id).ToList().TakeLast(2));
    }

    [Fact]
    public async Task A_passing_problem_is_tried_again_and_a_lasting_one_fails()
    {
        var (db, api, wa, _) = Setup();
        var receipt = await CollectAsync(db, Lasya, new[] { 10 }, 2000);
        await wa.QueueReceiptAsync(receipt.Id, null, "Office");

        api.Throw = new WhatsAppException("WhatsApp can't be reached right now.", retry: true);
        await wa.ProcessQueuedAsync();
        var m = db.WhatsAppMessages.Single();
        m.Status.Should().Be(WhatsAppMessage.Queued);
        m.Attempts.Should().Be(1);
        m.NextTryAt.Should().BeAfter(DateTime.UtcNow);

        api.Throw = new WhatsAppException("This number is not on WhatsApp (or can't receive messages).");
        m.NextTryAt = null;
        db.SaveChanges();
        await wa.ProcessQueuedAsync();
        m.Status.Should().Be(WhatsAppMessage.Failed);
        m.Error.Should().Contain("not on WhatsApp");

        // The office sends it again from the log
        api.Throw = null;
        (await wa.RetryAsync(m.Id)).Should().BeNull();
        await wa.ProcessQueuedAsync();
        m.Status.Should().Be(WhatsAppMessage.Sent);
    }

    [Fact]
    public async Task Messages_still_waiting_are_skipped_when_WhatsApp_is_switched_off()
    {
        var (db, api, wa, _) = Setup();
        var receipt = await CollectAsync(db, Lasya, new[] { 10 }, 2000);
        await wa.QueueReceiptAsync(receipt.Id, null, "Office");
        db.CompanySettings.Single().WhatsAppEnabled = false;
        db.SaveChanges();

        await wa.ProcessQueuedAsync();
        api.Sent.Should().BeEmpty();
        db.WhatsAppMessages.Single().Status.Should().Be(WhatsAppMessage.Skipped);
    }

    // ── Fees pending ──

    [Fact]
    public async Task Reminders_go_to_parents_with_fees_due_and_not_twice_within_hours()
    {
        var (db, _, wa, _) = Setup();
        var r = await wa.QueueRemindersAsync(new[] { Lasya, Arjun }, FeeCallList.DueNow, "Office");
        r.Queued.Should().Be(2);     // the mother, once per child
        r.Students.Should().Be(2);
        var lasya = db.WhatsAppMessages.Single(m => m.StudentId == Lasya);
        lasya.Kind.Should().Be(WhatsAppMessage.KindDue);
        Values(lasya)[2].Should().Be(India.Money(2000));   // only what's due by today
        Values(lasya)[4].Should().Be($"due since {Today.AddDays(-20):d MMM yyyy}");

        var again = await wa.QueueRemindersAsync(new[] { Lasya, Arjun }, FeeCallList.DueNow, "Office");
        again.Queued.Should().Be(0);
        again.AlreadySent.Should().Be(2);

        // "Any balance" counts next month's fee too (a separate run on a fresh school)
        var (db2, _, wa2, _) = Setup();
        await wa2.QueueRemindersAsync(new[] { Lasya }, FeeCallList.AnyBalance, "Office");
        Values(db2.WhatsAppMessages.Single())[2].Should().Be(India.Money(4000));
    }

    [Fact]
    public async Task A_paid_up_child_gets_no_reminder()
    {
        var (db, _, wa, _) = Setup();
        await CollectAsync(db, Arjun, new[] { 20 }, 1500);
        (await wa.QueueRemindersAsync(new[] { Arjun }, FeeCallList.DueNow, "Office")).Queued.Should().Be(0);
    }

    [Fact]
    public async Task An_invoice_payment_and_a_rejected_claim_are_messaged()
    {
        var (db, _, wa, _) = Setup();
        var inv = db.FeeInvoices.Include(i => i.Payments).Include(i => i.Lines).Single(i => i.Id == 10);
        var payment = new FeePayment { ReceiptNo = "RCP-1", Amount = 500, PaidOn = Today, Method = "Cash", RecordedByName = "Office" };
        inv.Payments.Add(payment);
        inv.Recalculate();
        db.SaveChanges();
        (await wa.QueueInvoicePaymentAsync(inv, payment, "Office")).Queued.Should().Be(1);
        Values(db.WhatsAppMessages.Single())[5].Should().Be(India.Money(1500));

        var claim = new FeePaymentClaim { InvoiceId = 10, Amount = 1500, PaidOn = Today, Method = "UPI", RejectReason = "Not received yet",
            CreatedByName = "Swathi Reddy" };
        (await wa.QueueNotConfirmedAsync(claim, inv, "Office")).Queued.Should().Be(1);
        var m = db.WhatsAppMessages.Single(x => x.Kind == WhatsAppMessage.KindNotConfirmed);
        m.Template.Should().Be("fee_not_confirmed");
        Values(m)[4].Should().Be("Not received yet");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task An_invoice_payment_has_its_receipt_pdf_only_with_the_tick(bool attach)
    {
        var (db, api, wa, _) = Setup(attach: attach);
        var inv = db.FeeInvoices.Include(i => i.Payments).Include(i => i.Lines).Single(i => i.Id == 10);
        var payment = new FeePayment { ReceiptNo = "RCP-1", Amount = 500, PaidOn = Today, Method = "UPI", RecordedByName = "Office" };
        inv.Payments.Add(payment);
        inv.Recalculate();
        db.SaveChanges();

        await wa.QueueInvoicePaymentAsync(inv, payment, "Office");
        await wa.ProcessQueuedAsync();

        db.WhatsAppMessages.Single().Status.Should().Be(WhatsAppMessage.Sent);
        api.Uploads.Should().HaveCount(attach ? 1 : 0);
        (api.Sent.Single().document != null).Should().Be(attach);   // must match the template's header, or Meta refuses it
    }

    // ── Admission confirmed ──

    [Fact]
    public async Task A_new_admission_welcomes_the_parents_with_a_phone_and_the_admission_number()
    {
        var (db, api, wa, kicks) = Setup();
        db.Students.Add(new Student { Id = 3, FullName = "Diya Rao", AdmissionNo = "GMS/1024", JoinedOn = new DateTime(2026, 6, 12) });
        db.Parents.Add(new Parent { Id = 3, FullName = "Kiran Rao", Relationship = "Father", Phone = "+919988776655" });
        db.StudentParents.AddRange(new StudentParent { StudentId = 3, ParentId = 3 }, new StudentParent { StudentId = 3, ParentId = 2 });
        await db.SaveChangesAsync();

        var r = await wa.QueueAdmissionAsync(3, "Office");
        r.Queued.Should().Be(1);
        r.NoPhone.Should().Be(1);   // Ravi has no phone
        var m = db.WhatsAppMessages.Single();
        m.Kind.Should().Be(WhatsAppMessage.KindAdmission);
        m.Template.Should().Be("admission_confirmed");
        m.Phone.Should().Be("+919988776655");
        m.Reference.Should().Be("Admission GMS/1024");
        Values(m).Should().Equal("Kiran Rao", "Sloka School", "Diya Rao", "GMS/1024", "12 Jun 2026");
        m.Preview.Should().StartWith("Dear Kiran Rao, welcome to Sloka School!");
        kicks.Count.Should().Be(1);

        await wa.ProcessQueuedAsync();
        api.Sent.Should().ContainSingle(s => s.template == "admission_confirmed");
    }

    [Fact]
    public async Task No_admission_message_without_its_template_or_for_an_inactive_child()
    {
        var (db, _, wa, _) = Setup();
        db.Students.Add(new Student { Id = 3, FullName = "Old Pupil", IsActive = false });
        db.StudentParents.Add(new StudentParent { StudentId = 3, ParentId = 1 });
        await db.SaveChangesAsync();
        (await wa.QueueAdmissionAsync(3, "Office")).Queued.Should().Be(0);

        db.CompanySettings.Single().WhatsAppAdmissionTemplate = null;
        await db.SaveChangesAsync();
        (await wa.QueueAdmissionAsync(Lasya, "Office")).Queued.Should().Be(0);
        db.WhatsAppMessages.Should().BeEmpty();
    }

    [Fact]
    public async Task Without_a_connection_the_admission_message_is_ready_to_send_by_hand()
    {
        var (db, _, wa, _) = Setup(enabled: false);
        (await wa.QueueAdmissionAsync(Lasya, "Office")).Queued.Should().Be(0);
        var manual = await wa.ComposeAdmissionAsync(Lasya);
        manual.Single().Text.Should().Contain("admission of Lasya Reddy is confirmed")
            .And.Contain("to be shared by the school office");   // no admission number yet
        db.WhatsAppMessages.Should().BeEmpty();
    }

    // ── By hand ──

    [Fact]
    public async Task Without_a_connection_the_office_gets_wa_me_links_with_the_text()
    {
        var (db, _, wa, _) = Setup(enabled: false);
        var receipt = await CollectAsync(db, Lasya, new[] { 10 }, 2000);
        var manual = await wa.ComposeReceiptAsync(receipt.Id, null);
        manual.Should().ContainSingle();
        manual[0].Phone.Should().Be("+919876543210");
        manual[0].Text.Should().Contain("Lasya Reddy").And.Contain(receipt.ReceiptNo);
        manual[0].Link.Should().StartWith("https://wa.me/919876543210?text=Dear%20Swathi%20Reddy");

        var due = await wa.ComposeDueAsync(Arjun, FeeCallList.DueNow);
        due.Single().Text.Should().Contain(India.Money(1500)).And.Contain("Arjun Reddy");
        db.WhatsAppMessages.Should().BeEmpty();
    }

    [Fact]
    public async Task A_child_with_nothing_pending_has_the_latest_receipt_to_send()
    {
        var (db, _, wa, _) = Setup(enabled: false);
        (await wa.HasPendingAsync(Arjun, FeeCallList.DueNow)).Should().BeTrue();
        (await wa.LastReceiptAsync(Arjun)).Should().BeNull();
        var receipt = await CollectAsync(db, Arjun, new[] { 20 }, 1500);
        (await wa.HasPendingAsync(Arjun, FeeCallList.AnyBalance)).Should().BeFalse();
        var last = await wa.LastReceiptAsync(Arjun);
        last!.Value.receiptId.Should().Be(receipt.Id);
        (await wa.ComposeReceiptAsync(last.Value.receiptId, last.Value.familyNo)).Single().Text
            .Should().Contain(receipt.ReceiptNo).And.Contain("Nil");
    }

    [Fact]
    public void Values_fill_the_template_and_dates_read_naturally()
    {
        WhatsAppNotices.Fill("Dear {{1}}, {{ 2 }} and {{3}}", new[] { "A", "B" }).Should().Be("Dear A, B and {{3}}");
        var today = new DateTime(2026, 12, 21);
        WhatsAppNotices.WhenText(today.AddDays(-1), today).Should().Be("due since 20 Dec 2026");
        WhatsAppNotices.WhenText(today, today).Should().Be("due today");
        WhatsAppNotices.WhenText(today.AddDays(9), today).Should().Be("due by 30 Dec 2026");
        // Every suggested template has as many values as we send, and doesn't start or end with one
        foreach (var (kind, text) in WhatsAppNotices.SuggestedText)
        {
            System.Text.RegularExpressions.Regex.Matches(text, @"\{\{\d+\}\}").Count.Should().Be(WhatsAppNotices.ValueNames[kind].Length);
            text.TrimStart().Should().NotStartWith("{{");
            text.TrimEnd().Should().NotEndWith("}}");
        }
    }

    // ── "Send" pressed in the office, and delivery reports ──

    [Fact]
    public async Task Send_in_the_office_goes_directly_even_when_automatic_is_off()
    {
        var (db, api, wa, _) = Setup(enabled: false);
        var receipt = await CollectAsync(db, Lasya, new[] { 10 }, 2000);
        (await wa.QueueReceiptAsync(receipt.Id, null, "Office")).Queued.Should().Be(0);                    // by itself: off
        (await wa.QueueReceiptAsync(receipt.Id, null, "Office", byOffice: true)).Queued.Should().Be(1);    // pressed Send
        (await wa.QueueRemindersAsync(new[] { Arjun }, FeeCallList.DueNow, "Office")).Queued.Should().Be(1);
        // One that was waiting from before the switch went off is still not sent
        db.WhatsAppMessages.Add(new WhatsAppMessage { StudentId = Arjun, Phone = "+919876543210", Template = "fee_receipt" });
        db.SaveChanges();

        await wa.ProcessQueuedAsync();
        api.Sent.Should().HaveCount(2);
        db.WhatsAppMessages.Count(m => m.Status == WhatsAppMessage.Skipped && !m.ByOffice).Should().Be(1);

        // Not connected, or no template: can't
        var s = db.CompanySettings.Single();
        s.WhatsAppReceiptTemplate = null;
        wa.CanSend(s, WhatsAppMessage.KindReceipt).Should().BeFalse();
        s.WhatsAppPhoneNumberId = null;
        wa.CanSend(s, WhatsAppMessage.KindDue).Should().BeFalse();
    }

    private static string Report(string id, string status, string extra = "") =>
        "{\"object\":\"whatsapp_business_account\",\"entry\":[{\"id\":\"1\",\"changes\":[{\"field\":\"messages\",\"value\":{\"messaging_product\":\"whatsapp\"," +
        $"\"statuses\":[{{\"id\":\"{id}\",\"status\":\"{status}\",\"timestamp\":\"1798099200\",\"recipient_id\":\"919876543210\"{extra}}}]}}}}]}}]}}";

    private static List<WhatsAppDelivery> Parse(string json) => WhatsAppCloudApi.ParseDeliveries(JsonDocument.Parse(json).RootElement);

    [Fact]
    public async Task Delivery_reports_mark_messages_delivered_read_or_failed()
    {
        var (db, _, wa, _) = Setup();
        await wa.QueueRemindersAsync(new[] { Lasya, Arjun }, FeeCallList.DueNow, "Office");
        await wa.ProcessQueuedAsync();
        var first = db.WhatsAppMessages.OrderBy(m => m.Id).First();
        var second = db.WhatsAppMessages.OrderBy(m => m.Id).Last();

        // Out of order: read first, then delivered; a "failed" after that is ignored
        await wa.HandleDeliveriesAsync(Parse(Report(first.ProviderMessageId!, "read")));
        await wa.HandleDeliveriesAsync(Parse(Report(first.ProviderMessageId!, "delivered")));
        await wa.HandleDeliveriesAsync(Parse(Report(first.ProviderMessageId!, "failed")));
        first.Status.Should().Be(WhatsAppMessage.Sent);
        first.DeliveredAt.Should().Be(DateTimeOffset.FromUnixTimeSeconds(1798099200).UtcDateTime);
        first.ReadAt.Should().NotBeNull();
        db.CompanySettings.Single().WhatsAppWebhookAt.Should().NotBeNull();

        await wa.HandleDeliveriesAsync(Parse(Report(second.ProviderMessageId!, "failed",
            ",\"errors\":[{\"code\":131049,\"title\":\"x\",\"message\":\"y\"}]")));
        second.Status.Should().Be(WhatsAppMessage.Failed);
        second.Error.Should().Contain("marketing");

        // Send again starts clean, so a late report about the old try can't touch it
        (await wa.RetryAsync(second.Id)).Should().BeNull();
        second.ProviderMessageId.Should().BeNull();
        second.Status.Should().Be(WhatsAppMessage.Queued);
    }

    [Fact]
    public void Webhook_calls_without_delivery_reports_are_ignored()
    {
        Parse("{}").Should().BeEmpty();
        Parse("[1]").Should().BeEmpty();
        Parse("{\"entry\":[{\"changes\":[{\"value\":{\"messages\":[{\"id\":\"wamid.in\",\"text\":{\"body\":\"hi\"}}]}}]}]}").Should().BeEmpty();
        Parse(Report("wamid.z", "failed")).Single().Error.Should().NotBeNullOrEmpty();
    }

    [Fact]
    public async Task The_webhook_only_accepts_calls_signed_by_Meta()
    {
        var (db, _, wa, _) = Setup();
        await wa.QueueRemindersAsync(new[] { Arjun }, FeeCallList.DueNow, "Office");
        await wa.ProcessQueuedAsync();
        var m = db.WhatsAppMessages.Single();
        var body = Report(m.ProviderMessageId!, "delivered");
        const string secret = "0123456789abcdef0123456789abcdef";

        async Task<int?> Post(string signature)
        {
            var http = new Microsoft.AspNetCore.Http.DefaultHttpContext();
            http.Request.Body = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(body));
            http.Request.Headers["X-Hub-Signature-256"] = signature;
            var ctl = new HrmsApi.Controllers.WhatsAppWebhookController(wa, Microsoft.Extensions.Logging.Abstractions.NullLogger<HrmsApi.Controllers.WhatsAppWebhookController>.Instance)
                { ControllerContext = new() { HttpContext = http } };
            return ((Microsoft.AspNetCore.Mvc.StatusCodeResult)await ctl.Receive()).StatusCode;
        }

        var good = "sha256=" + RazorpaySignature.Sign(body, secret);
        (await Post(good)).Should().Be(401);   // no App secret saved
        db.CompanySettings.Single().WhatsAppAppSecretEncrypted = wa.EncryptAppSecret(secret);
        db.SaveChanges();
        (await Post("")).Should().Be(401);
        (await Post("sha256=" + RazorpaySignature.Sign(body, "another"))).Should().Be(401);
        m.DeliveredAt.Should().BeNull();
        (await Post(good)).Should().Be(200);
        m.DeliveredAt.Should().NotBeNull();

        var verify = new HrmsApi.Controllers.WhatsAppWebhookController(wa, Microsoft.Extensions.Logging.Abstractions.NullLogger<HrmsApi.Controllers.WhatsAppWebhookController>.Instance);
        ((Microsoft.AspNetCore.Mvc.ContentResult)verify.Verify("subscribe", wa.VerifyToken, "12345")).Content.Should().Be("12345");
        ((Microsoft.AspNetCore.Mvc.StatusCodeResult)verify.Verify("subscribe", "wrong", "12345")).StatusCode.Should().Be(403);
    }

    [Fact]
    public async Task A_test_message_shows_what_Meta_reported()
    {
        var (db, _, wa, _) = Setup();
        var id = await wa.SendTestAsync(db.CompanySettings.Single(), WhatsAppMessage.KindReceipt, "+919876543210");
        await wa.HandleDeliveriesAsync(new[] { new WhatsAppDelivery(id, WhatsAppDelivery.Failed, DateTime.UtcNow, "why") });
        HrmsApi.Services.WhatsAppTests.Find(id)!.Error.Should().Be("why");
        HrmsApi.Services.WhatsAppTests.Find("wamid.unknown").Should().BeNull();
    }

    // ── Fakes ──

    private sealed class FakeWhatsApp : IWhatsAppApi
    {
        public List<string> Uploads { get; } = new();
        public List<(string to, string template, IReadOnlyList<string> values, (string, string)? document)> Sent { get; } = new();
        public Exception? Throw { get; set; }

        public Task<WhatsAppNumberInfo> CheckAsync(WhatsAppAccount account, CancellationToken ct = default) =>
            Task.FromResult(new WhatsAppNumberInfo("+91 90000 00000", "Sloka School"));

        public Task<string> UploadPdfAsync(WhatsAppAccount account, byte[] pdf, string fileName, CancellationToken ct = default)
        {
            pdf.Should().NotBeEmpty();
            Uploads.Add(fileName);
            return Task.FromResult($"media_{Uploads.Count}");
        }

        public Task<string> SendTemplateAsync(WhatsAppAccount account, string toE164, string template, string language,
            IReadOnlyList<string> bodyValues, (string mediaId, string fileName)? document, CancellationToken ct = default)
        {
            if (Throw != null) throw Throw;
            account.AccessToken.Should().Be("EAAG-test-token-abcdefghijkl");
            Sent.Add((toE164, template, bodyValues, document));
            return Task.FromResult($"wamid.{Guid.NewGuid():N}");
        }
    }

    private sealed class Kicks : IWhatsAppKick
    {
        public int Count { get; private set; }
        public void Kick(string? tenantSlug) => Count++;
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
}
