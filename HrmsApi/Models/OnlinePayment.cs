namespace HrmsApi.Models;

/// <summary>
/// A parent paying school fees online (India, Razorpay). One row per "Pay online" press: the server
/// works out the amount, creates a Razorpay order and keeps it here. When Razorpay says it was paid
/// (the checkout's signed reply, the webhook, or the background check — whichever comes first), the
/// money is recorded like a counter collection (<see cref="FeeReceipt"/>, see
/// HrmsApi.Services.OnlineFeePayments), so receipts, balances and reports are shared.
/// </summary>
public class OnlinePayment
{
    /// <summary>Waiting for the parent to pay (the checkout is open, or was closed).</summary>
    public const string Created = "Created";
    /// <summary>The last try failed (declined card, UPI timed out); Razorpay may still report a later success.</summary>
    public const string Failed = "Failed";
    /// <summary>Paid and recorded: <see cref="FeeReceiptId"/> is the receipt.</summary>
    public const string Paid = "Paid";
    /// <summary>Paid at Razorpay, but it couldn't be recorded (see <see cref="Error"/>); the office checks it.</summary>
    public const string Problem = "Problem";
    /// <summary>Never paid; given up after a day.</summary>
    public const string Expired = "Expired";
    /// <summary>The money was sent back; the receipt is cancelled.</summary>
    public const string Refunded = "Refunded";

    public const string Razorpay = "Razorpay";

    public int       Id               { get; set; }
    /// <summary>The first child (for the branch filter); see <see cref="StudentIds"/> for a family payment.</summary>
    public int       StudentId        { get; set; }
    /// <summary>Every child paid for, "12,15".</summary>
    public string    StudentIds       { get; set; } = string.Empty;
    /// <summary>The invoices ticked, "101,102,140" (paid oldest first).</summary>
    public string    InvoiceIds       { get; set; } = string.Empty;
    /// <summary>In rupees (Razorpay is sent paise).</summary>
    public decimal   Amount           { get; set; }
    public string    Currency         { get; set; } = "INR";
    public string    Provider         { get; set; } = Razorpay;
    /// <summary>Test keys were used: no real money.</summary>
    public bool      TestMode         { get; set; }
    /// <summary>Razorpay's "order_…".</summary>
    public string    OrderId          { get; set; } = string.Empty;
    /// <summary>Razorpay's "pay_…" of the successful payment.</summary>
    public string?   PaymentId        { get; set; }
    /// <summary>How it was paid, as the receipt says: "UPI", "Card" or "Online" (net banking, wallet).</summary>
    public string?   Method           { get; set; }
    /// <summary>Razorpay's method and detail, e.g. "upi · name@okhdfc" or "card · Visa ••4242".</summary>
    public string?   MethodDetail     { get; set; }
    public string    Status           { get; set; } = Created;
    /// <summary>Why the last try failed, or why it couldn't be recorded.</summary>
    public string?   Error            { get; set; }

    public int?      FeeReceiptId     { get; set; }
    public string?   ReceiptNo        { get; set; }
    public string?   FamilyReceiptNo  { get; set; }

    public int       CreatedByUserId  { get; set; }
    public string    CreatedByName    { get; set; } = string.Empty;
    public DateTime  CreatedAt        { get; set; } = DateTime.UtcNow;
    public DateTime? PaidAt           { get; set; }
    /// <summary>Last time the background check asked Razorpay about it.</summary>
    public DateTime? CheckedAt        { get; set; }

    public string?   RefundId         { get; set; }
    public string?   RefundReason     { get; set; }
    public string?   RefundedByName   { get; set; }
    public DateTime? RefundedAt       { get; set; }

    public Student Student { get; set; } = null!;

    public List<int> InvoiceIdList => Ids(InvoiceIds);
    public List<int> StudentIdList => Ids(StudentIds);

    public static List<int> Ids(string csv) =>
        csv.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(s => int.TryParse(s, out var n) ? n : 0).Where(n => n > 0).ToList();
}
