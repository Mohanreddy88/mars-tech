namespace HrmsApi.Models;

/// <summary>
/// A WhatsApp message to a parent about fees or a new admission (India schools; the school's own WhatsApp Business
/// account, see HrmsApi.Services.WhatsAppNotices). Written as <see cref="Queued"/> when something
/// happens (a payment is recorded, a reminder is sent) and sent by the background sender, so a slow
/// or unreachable WhatsApp never holds up the payment itself. Kept as the log the office sees
/// (Fees → WhatsApp), with Meta's answer when it failed.
/// </summary>
public class WhatsAppMessage
{
    public const string Queued = "Queued", Sending = "Sending", Sent = "Sent", Failed = "Failed", Skipped = "Skipped";

    /// <summary>Money received: a counter receipt, an online payment or a confirmed "I've paid".</summary>
    public const string KindReceipt = "Receipt";
    /// <summary>Fees pending: an invoice sent, a reminder, or "WhatsApp reminders" on Fee Collection.</summary>
    public const string KindDue = "Due";
    /// <summary>A parent's "I've paid" could not be confirmed.</summary>
    public const string KindNotConfirmed = "NotConfirmed";
    /// <summary>A new admission was saved: welcome, with the admission number.</summary>
    public const string KindAdmission = "Admission";
    public static readonly string[] Kinds = { KindReceipt, KindDue, KindNotConfirmed, KindAdmission };

    /// <summary>Tries before it is given up (Meta was down, a rate limit).</summary>
    public const int MaxAttempts = 3;

    public int       Id               { get; set; }
    /// <summary>The (first) child it is about; also limits it to the child's branch.</summary>
    public int       StudentId        { get; set; }
    public int?      ParentId         { get; set; }
    public string    ParentName       { get; set; } = string.Empty;
    /// <summary>"+919876543210".</summary>
    public string    Phone            { get; set; } = string.Empty;
    public string    Kind             { get; set; } = KindReceipt;
    /// <summary>The approved template's name in WhatsApp Manager, as it was when queued.</summary>
    public string    Template         { get; set; } = string.Empty;
    public string    Language         { get; set; } = "en";
    /// <summary>The template's {{1}}, {{2}}… values, as a JSON array of strings.</summary>
    public string    Variables        { get; set; } = "[]";
    /// <summary>The message as the parent reads it (for the log).</summary>
    public string    Preview          { get; set; } = string.Empty;
    /// <summary>Attach this receipt's PDF (a counter / online receipt; a family payment uses <see cref="FamilyReceiptNo"/>).</summary>
    public int?      FeeReceiptId     { get; set; }
    public string?   FamilyReceiptNo  { get; set; }
    /// <summary>Attach the receipt of this payment on an invoice (Fees → invoice → payment, or a confirmed "I've paid").</summary>
    public int?      FeePaymentId     { get; set; }
    /// <summary>Fees pending: attach these invoices as one PDF ("12,15"); null = none.</summary>
    public string?   FeeInvoiceIds    { get; set; }
    /// <summary>What it is about, e.g. "RCP-202612-0007", "Reminder" or "Admission 1024", to find the messages of one receipt / admission.</summary>
    public string?   Reference        { get; set; }

    public string    Status           { get; set; } = Queued;
    public int       Attempts         { get; set; }
    /// <summary>Meta's "wamid.…" once accepted.</summary>
    public string?   ProviderMessageId { get; set; }
    /// <summary>Reached the parent's phone / was read, as Meta reported to our webhook (null = not known). Status stays <see cref="Sent"/>.</summary>
    public DateTime? DeliveredAt      { get; set; }
    public DateTime? ReadAt           { get; set; }
    /// <summary>Someone in the office pressed Send: goes out even when "Send automatically" is off.</summary>
    public bool      ByOffice         { get; set; }
    public string?   Error            { get; set; }
    public string    CreatedByName    { get; set; } = string.Empty;
    public DateTime  CreatedAt        { get; set; } = DateTime.UtcNow;
    public DateTime? SentAt           { get; set; }
    /// <summary>Not tried again before this (after a failed try).</summary>
    public DateTime? NextTryAt        { get; set; }

    public Student Student { get; set; } = null!;
}
