namespace HrmsApi.Models;

/// <summary>
/// An SMS to a parent (India schools, the school's own MSG91 account with DLT-approved templates; see
/// HrmsApi.Services.SmsNotices). Sent instead of WhatsApp when WhatsApp can't deliver (not connected, no
/// template for that message, or it failed), or as well as WhatsApp when the school chose "always".
/// Same life as <see cref="WhatsAppMessage"/>: queued, sent in the background, tried 3 times, kept as the log.
/// </summary>
public class SmsMessage
{
    /// <summary>Why it went by SMS.</summary>
    public const string WhyNoWhatsApp = "NoWhatsApp", WhyWhatsAppFailed = "WhatsAppFailed", WhyAlso = "Also";

    public int       Id               { get; set; }
    /// <summary>The (first) child it is about; also limits it to the child's branch.</summary>
    public int       StudentId        { get; set; }
    public int?      ParentId         { get; set; }
    public string    ParentName       { get; set; } = string.Empty;
    /// <summary>"+919876543210" (Indian mobiles only).</summary>
    public string    Phone            { get; set; } = string.Empty;
    /// <summary>Same kinds as WhatsApp: <see cref="WhatsAppMessage.KindReceipt"/>, Due, NotConfirmed, Admission.</summary>
    public string    Kind             { get; set; } = WhatsAppMessage.KindReceipt;
    /// <summary>MSG91's template ID (linked there to the DLT template), as it was when queued.</summary>
    public string    TemplateId       { get; set; } = string.Empty;
    /// <summary>The template's values (var1, var2…), as a JSON array of strings.</summary>
    public string    Variables        { get; set; } = "[]";
    /// <summary>The message as the parent reads it (from our suggested wording; for the log).</summary>
    public string    Preview          { get; set; } = string.Empty;
    public string?   Reference        { get; set; }
    /// <summary><see cref="WhyNoWhatsApp"/>, <see cref="WhyWhatsAppFailed"/> or <see cref="WhyAlso"/>.</summary>
    public string    Why              { get; set; } = WhyNoWhatsApp;
    /// <summary>The WhatsApp message this SMS stands in for (after it failed), so it's sent only once.</summary>
    public int?      WhatsAppMessageId { get; set; }

    public string    Status           { get; set; } = WhatsAppMessage.Queued;
    public int       Attempts         { get; set; }
    /// <summary>MSG91's request id once accepted.</summary>
    public string?   ProviderRequestId { get; set; }
    public string?   Error            { get; set; }
    public string    CreatedByName    { get; set; } = string.Empty;
    public DateTime  CreatedAt        { get; set; } = DateTime.UtcNow;
    public DateTime? SentAt           { get; set; }
    public DateTime? NextTryAt        { get; set; }

    public Student Student { get; set; } = null!;
}
