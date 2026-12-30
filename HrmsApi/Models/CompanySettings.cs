using System.ComponentModel.DataAnnotations;

namespace HrmsApi.Models;

/// <summary>
/// The employer's own details: one row (Id = 1) per database, so each client's
/// database carries its own name, logo and statutory numbers. Used on payslips,
/// EA forms, emails and the UI.
/// </summary>
public class CompanySettings
{
    public const int SingletonId = 1;

    public int Id { get; set; } = SingletonId;

    /// <summary>Registered name, e.g. "ABC TECHNOLOGIES SDN. BHD." (payslips, EA form)</summary>
    [MaxLength(200)] public string LegalName { get; set; } = "";

    /// <summary>Short name for the UI and email signatures, e.g. "ABC Technologies"</summary>
    [MaxLength(100)] public string DisplayName { get; set; } = "";

    /// <summary>SSM company registration number, e.g. "201901012345 (1234567-A)"</summary>
    [MaxLength(50)] public string? RegistrationNo { get; set; }

    /// <summary>LHDN employer tax number ("E" number), e.g. "E 1234567890" (EA form)</summary>
    [MaxLength(50)] public string? EmployerTaxNo { get; set; }

    /// <summary>LHDN branch the employer files with, e.g. "SELANGOR" (EA form)</summary>
    [MaxLength(100)] public string? TaxBranch { get; set; }

    [MaxLength(500)] public string? Address { get; set; }
    [MaxLength(50)]  public string? Phone { get; set; }
    [MaxLength(150)] public string? Website { get; set; }

    /// <summary>Officer named on the EA form (Part F)</summary>
    [MaxLength(100)] public string? HrOfficerName { get; set; }
    [MaxLength(100)] public string? HrOfficerPosition { get; set; }

    /// <summary>Hex colour for the company name on payslips and the UI accent, e.g. "#C62828"</summary>
    [MaxLength(7)] public string BrandColor { get; set; } = "#C62828";

    public byte[]? LogoData { get; set; }
    [MaxLength(50)] public string? LogoContentType { get; set; }

    // Schools: printed on hall tickets, date sheets and progress cards (PNG/JPEG, see DetectLogoType)
    public byte[]? PrincipalSignatureData { get; set; }
    public byte[]? SchoolSealData { get; set; }

    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    /// <summary>
    /// Country code ("MY", "IN") — currency, local time, phone prefix (HrmsApi.Services.Countries).
    /// Set by the Super Admin portal. Defaults to Malaysia, so older companies are unchanged.
    /// </summary>
    [MaxLength(2)] public string Country { get; set; } = HrmsApi.Services.Countries.MalaysiaCode;

    /// <summary>
    /// Staff work Saturdays (Monday–Saturday week) for payroll working days, leave, timesheets and
    /// attendance. Null = the country's default (India Mon–Sat, Malaysia Mon–Fri) — see WorkWeek.
    /// </summary>
    public bool? SaturdayWorkday { get; set; }

    /// <summary>The day the automatic Fees Master step last ran (once a day).</summary>
    public DateTime? FeeHeadsAutoRunOn { get; set; }

    /// <summary>"Both" (default), "Company" or "School" — which menus show (HrmsApi.Services.CompanyTypes).</summary>
    [MaxLength(10)] public string CompanyType { get; set; } = HrmsApi.Services.CompanyTypes.Both;

    /// <summary>Classes, children, parents, announcements and parent messages (schools only).</summary>
    public bool SchoolFeaturesEnabled { get; set; }

    /// <summary>
    /// The school arranged its classes by hand (Classes → order). Off: automatic order — see
    /// HrmsApi.Services.ClassOrder.
    /// </summary>
    public bool ClassOrderManual { get; set; }

    // School day timings ("HH:mm", school local time) — see HrmsApi.Services.SchoolTimes
    [MaxLength(5)] public string SchoolStart      { get; set; } = "08:30";
    /// <summary>Checked in after this = "Late"; parents of children not in yet are asked.</summary>
    [MaxLength(5)] public string SchoolLateAfter  { get; set; } = "09:00";
    /// <summary>Not checked in by this = marked absent automatically.</summary>
    [MaxLength(5)] public string SchoolAbsentAfter { get; set; } = "09:30";
    [MaxLength(5)] public string SchoolHalfDayEnd { get; set; } = "12:30";
    [MaxLength(5)] public string SchoolFullDayEnd { get; set; } = "16:30";
    [MaxLength(5)] public string SchoolDaycareEnd { get; set; } = "18:30";
    /// <summary>Children still checked in by this time are checked out automatically (at their session's end).</summary>
    [MaxLength(5)] public string SchoolAutoCheckOutAt { get; set; } = "19:00";
    /// <summary>The automatic reminder / absent / check-out steps run (school days only).</summary>
    public bool SchoolAutoAttendance { get; set; } = true;
    // The day each automatic step last ran (so it runs once a day)
    public DateTime? SchoolRemindedOn     { get; set; }
    public DateTime? SchoolAutoAbsentOn   { get; set; }
    public DateTime? SchoolAutoCheckOutOn { get; set; }

    /// <summary>Homework / diary for this school: off until the office switches it on.</summary>
    public bool HomeworkEnabled { get; set; }
    /// <summary>"HH:mm", school time: when the parents of each class are told about the day's homework.</summary>
    [MaxLength(5)] public string HomeworkNoticeAt { get; set; } = "16:30";

    /// <summary>Admission enquiries (India): the public form (…/enquiry) takes enquiries from parents.</summary>
    public bool EnquiryFormEnabled { get; set; }
    /// <summary>School date the morning notice "parents to call today" was last sent.</summary>
    public DateTime? EnquiryNoticeOn { get; set; }

    /// <summary>School bus (India): drivers and attendants mark who gets on and off in the app, and parents are told. Off until switched on.</summary>
    public bool BusAttendanceEnabled { get; set; }
    /// <summary>Parents also see the driver's number (the attendant's is always shown).</summary>
    public bool BusShowDriverPhone { get; set; }
    /// <summary>School date the bus papers were last checked for reminders.</summary>
    public DateTime? TransportNoticeOn { get; set; }

    /// <summary>Expenses (India): admins are told when a staff login adds one of this amount or more; 0 = never.</summary>
    public decimal ExpenseNotifyFrom { get; set; } = 5000;

    /// <summary>School library (India). Off until switched on (Company Settings → School features).</summary>
    public bool LibraryEnabled { get; set; }
    /// <summary>Library rules: books at a time and days to keep, for children and staff; how often a loan can be renewed.</summary>
    public int LibraryStudentBooks { get; set; } = 2;
    public int LibraryStaffBooks { get; set; } = 5;
    public int LibraryStudentDays { get; set; } = 7;
    public int LibraryStaffDays { get; set; } = 30;
    public int LibraryRenewals { get; set; } = 1;
    /// <summary>School date the library's due and late notices were last sent.</summary>
    public DateTime? LibraryNoticeOn { get; set; }

    /// <summary>School store (India): uniforms, books and stationery. Off until switched on (Company Settings → School features).</summary>
    public bool StoreEnabled { get; set; }

    /// <summary>Visitors &amp; Gate (India): visitors, gate passes and early leaving. Off until switched on (Company Settings → School features).</summary>
    public bool GateEnabled { get; set; }
    /// <summary>The person visited is asked before a visitor goes in.</summary>
    public bool GateApproval { get; set; } = true;
    public bool GatePhotoRequired { get; set; }
    /// <summary>"17:00": when the gate hears who is still inside.</summary>
    [MaxLength(5)] public string GateCloseAt { get; set; } = "17:00";
    /// <summary>School date that notice was last sent.</summary>
    public DateTime? GateNoticeOn { get; set; }

    /// <summary>
    /// Help chatbot answers with AI (Claude) when the server has an API key: personal questions
    /// ("how much do I owe?") and anything the FAQ list can't answer. Off = FAQ answers only.
    /// </summary>
    public bool AssistantAiEnabled { get; set; }

    /// <summary>
    /// The company's own Anthropic API key (Chatbot → Connect AI), encrypted with
    /// <see cref="HrmsApi.Services.SecretBox"/>; null = use the server's key, if any.
    /// </summary>
    [MaxLength(1000)] public string? AssistantAiKeyEncrypted { get; set; }
    /// <summary>The key's last characters, to show which key is connected ("…a1b2").</summary>
    [MaxLength(20)] public string? AssistantAiKeyHint { get; set; }
    public DateTime? AssistantAiKeySetAt { get; set; }

    // School fees (School → Fees → Settings)
    /// <summary>Taken off the 2nd and later child of a family (children who share a parent), e.g. 10.</summary>
    public decimal SiblingDiscountPercent { get; set; }
    /// <summary>Day of the month the fees are due (1–28).</summary>
    public int FeeDueDay { get; set; } = 7;
    /// <summary>How to pay, printed on invoices and shown to parents (bank account, DuitNow…).</summary>
    [MaxLength(1000)] public string? FeePaymentInstructions { get; set; }

    // Online fee payments (India, Razorpay: School → Fees → Online payments). The school's own
    // Razorpay account: its bank account is set there (KYC), not here. Secrets are SecretBox-encrypted.
    /// <summary>Parents see "Pay online" (needs the keys below).</summary>
    public bool OnlinePaymentsEnabled { get; set; }
    /// <summary>"rzp_test_…" (test mode, no real money) or "rzp_live_…".</summary>
    [MaxLength(50)] public string? RazorpayKeyId { get; set; }
    [MaxLength(1000)] public string? RazorpayKeySecretEncrypted { get; set; }
    /// <summary>The secret typed when adding the webhook in Razorpay (checks that webhook calls are real).</summary>
    [MaxLength(1000)] public string? RazorpayWebhookSecretEncrypted { get; set; }
    public DateTime? RazorpayConnectedAt { get; set; }
    /// <summary>Parents may pay part of what's due (at least <see cref="OnlinePaymentMinAmount"/>).</summary>
    public bool OnlinePartPayments { get; set; } = true;
    /// <summary>Smallest part payment (₹); paying everything that's due is always allowed.</summary>
    public decimal OnlinePaymentMinAmount { get; set; } = 500;

    // WhatsApp messages to parents (India: School → Fees → WhatsApp). The school's own WhatsApp
    // Business account (Meta Cloud API); messages use templates the school had approved in WhatsApp
    // Manager. The access token is SecretBox-encrypted. Without it the office sends by hand ("Open in WhatsApp").
    /// <summary>Send automatically (needs the connection and at least one template). "Send" pressed in the office works without it.</summary>
    public bool WhatsAppEnabled { get; set; }
    /// <summary>WhatsApp Manager → API setup → "Phone number ID".</summary>
    [MaxLength(50)] public string? WhatsAppPhoneNumberId { get; set; }
    [MaxLength(2000)] public string? WhatsAppTokenEncrypted { get; set; }
    /// <summary>The number parents see, as Meta reported it when connecting ("+91 98765 43210").</summary>
    [MaxLength(30)] public string? WhatsAppDisplayNumber { get; set; }
    [MaxLength(150)] public string? WhatsAppVerifiedName { get; set; }
    public DateTime? WhatsAppConnectedAt { get; set; }
    /// <summary>The Meta app's "App secret" (SecretBox): proves delivery reports sent to our webhook are Meta's. Null = no delivery reports.</summary>
    [MaxLength(500)] public string? WhatsAppAppSecretEncrypted { get; set; }
    /// <summary>When Meta last reported a delivery (shows the webhook works; to the hour).</summary>
    public DateTime? WhatsAppWebhookAt { get; set; }
    /// <summary>The templates' language code, e.g. "en", "en_US", "te", "hi".</summary>
    [MaxLength(10)] public string WhatsAppLanguage { get; set; } = "en";
    /// <summary>Template names (empty = that message is not sent): money received, fees pending, payment not confirmed.</summary>
    [MaxLength(100)] public string? WhatsAppReceiptTemplate { get; set; }
    [MaxLength(100)] public string? WhatsAppDueTemplate { get; set; }
    [MaxLength(100)] public string? WhatsAppNotConfirmedTemplate { get; set; }
    /// <summary>"Admission confirmed": sent to the parents when a new child is admitted (empty = not sent).</summary>
    [MaxLength(100)] public string? WhatsAppAdmissionTemplate { get; set; }
    /// <summary>The receipt template has a document header: the receipt PDF is attached.</summary>
    public bool WhatsAppAttachReceipt { get; set; }
    /// <summary>The "fees pending" template has a document header: the pending invoices are attached as one PDF.</summary>
    public bool WhatsAppAttachInvoice { get; set; }

    // SMS to parents (India, the school's own MSG91 account; DLT-approved templates). Auth key SecretBox-encrypted.
    /// <summary>"Off", "Fallback" (only when WhatsApp can't deliver) or "Both" (always, as well as WhatsApp).</summary>
    [MaxLength(10)] public string SmsMode { get; set; } = "Off";
    [MaxLength(1000)] public string? SmsAuthKeyEncrypted { get; set; }
    public DateTime? SmsConnectedAt { get; set; }
    /// <summary>MSG91 template IDs (empty = that message isn't sent by SMS).</summary>
    [MaxLength(50)] public string? SmsReceiptTemplateId { get; set; }
    [MaxLength(50)] public string? SmsDueTemplateId { get; set; }
    [MaxLength(50)] public string? SmsNotConfirmedTemplateId { get; set; }
    [MaxLength(50)] public string? SmsAdmissionTemplateId { get; set; }

    // Admission numbers (India: School → Admission → Settings)
    /// <summary>Give each new child the next admission number when the office leaves it empty.</summary>
    public bool AdmissionNoAuto { get; set; }
    /// <summary>Put before the number, e.g. "GMS/" → "GMS/1001".</summary>
    [MaxLength(20)] public string? AdmissionNoPrefix { get; set; }
    /// <summary>The next number to give (numbers already used are skipped).</summary>
    public int AdmissionNoNext { get; set; } = 1;
    /// <summary>Exams (India): a subject below this percentage is a fail ("*" on the progress card); 35 by default.</summary>
    public decimal ExamPassPercent { get; set; } = 35;
    /// <summary>Exams (India): parents see published results only when fees are paid — null = no rule, "DueNow" = fees due up to today, "Year" = the whole year's.</summary>
    [MaxLength(10)] public string? ResultsFeeRule { get; set; }
    /// <summary>Exams (India): parents also see the child's rank in the class.</summary>
    public bool ResultsShowRank { get; set; }
    /// <summary>Exams (India): the letters for co-curricular grades, best first, comma-separated; null = A+,A,B,C,D.</summary>
    [MaxLength(60)] public string? ExamAreaScale { get; set; }
    /// <summary>The school's 11-digit UDISE+ code, printed on certificates and the UDISE+ export (India).</summary>
    [MaxLength(11)] public string? SchoolUdiseCode { get; set; }

    /// <summary>True once an admin has entered at least the legal name.</summary>
    public bool IsConfigured => !string.IsNullOrWhiteSpace(LegalName);

    /// <summary>Name to print: the legal name, or a visible reminder that it's missing.</summary>
    public string NameForDocuments => IsConfigured ? LegalName : "COMPANY NAME NOT SET";

    public const int MaxLogoBytes = 1024 * 1024; // 1 MB
    public const int MaxSignatureBytes = 300 * 1024; // principal's signature / school seal

    /// <summary>"image/png" or "image/jpeg" judged from the file's content (not its name), else null.</summary>
    public static string? DetectLogoType(byte[] bytes) =>
        bytes.Length > 8 && bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47 ? "image/png"
      : bytes.Length > 3 && bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF ? "image/jpeg"
      : null;

    /// <summary>Name for the UI and email signatures.</summary>
    /// <summary>
    /// School groups: a copy for one branch's invoices and receipts — the school's name with the
    /// branch, and the branch's own address and phone when it has them. Never saved.
    /// </summary>
    public CompanySettings ForBranch(Branch? branch)
    {
        if (branch == null) return this;
        var copy = (CompanySettings)MemberwiseClone();
        if (IsConfigured) copy.LegalName = $"{LegalName} — {branch.Name}";
        if (!string.IsNullOrWhiteSpace(branch.Address)) copy.Address = branch.Address;
        if (!string.IsNullOrWhiteSpace(branch.Phone)) copy.Phone = branch.Phone;
        return copy;
    }

    public string NameForDisplay =>
        !string.IsNullOrWhiteSpace(DisplayName) ? DisplayName : IsConfigured ? LegalName : "HR & Payroll";
}
