namespace HrmsApi.Models;

// ── Fee Collection (India schools): one receipt for one visit to the counter ──
// The office picks a child, ticks the months being paid (several at once, also months ahead),
// and records what the parent handed over — possibly split, e.g. part cash and part UPI. Each
// month's share becomes an ordinary FeePayment on that month's invoice (so Fee Invoices, the parent
// app and reports stay right), all under one FeeReceipt. Money beyond the months ticked is kept as
// advance credit (StudentCredit) and used first at the child's next collection.

/// <summary>One collection at the counter: what was received, how, and which months it paid.</summary>
public class FeeReceipt
{
    public const string Active = "Active", Cancelled = "Cancelled";

    public int       Id             { get; set; }
    /// <summary>"RCT-202611-0001".</summary>
    public string    ReceiptNo      { get; set; } = string.Empty;
    /// <summary>Family payment: the receipts of brothers and sisters paid together share this number ("FAM-202611-0001").</summary>
    public string?   FamilyReceiptNo { get; set; }
    public int       StudentId      { get; set; }
    public DateTime  PaidOn         { get; set; }
    /// <summary>Money received at the counter (all methods together).</summary>
    public decimal   AmountReceived { get; set; }
    /// <summary>Earlier advance credit used towards the months paid.</summary>
    public decimal   AdvanceUsed    { get; set; }
    /// <summary>Money received beyond the months paid, kept as advance credit.</summary>
    public decimal   AdvanceAdded   { get; set; }
    /// <summary>How that advance was paid, "Cash=500.00;UPI=200.00" (day book); null on older receipts.</summary>
    public string?   AdvanceMethods { get; set; }
    /// <summary>How it was paid, e.g. "Cash 10,000.00; UPI 5,400.00 (ref 4471)".</summary>
    public string    Methods        { get; set; } = string.Empty;
    public string?   Note           { get; set; }
    public string    Status         { get; set; } = Active;
    public string?   CancelReason   { get; set; }
    public DateTime? CancelledAt    { get; set; }
    public string?   CancelledByName { get; set; }
    public string    RecordedByName { get; set; } = string.Empty;
    public DateTime  CreatedAt      { get; set; } = DateTime.UtcNow;

    public Student Student { get; set; } = null!;
    public List<FeePayment> Payments { get; set; } = new();
}

/// <summary>
/// A child's advance credit, as a ledger: + money kept from a collection, − credit used at a later
/// one. The balance is the sum of the rows.
/// </summary>
public class StudentCredit
{
    public int       Id             { get; set; }
    public int       StudentId      { get; set; }
    public decimal   Amount         { get; set; }
    public string    Description    { get; set; } = string.Empty;
    public int?      FeeReceiptId   { get; set; }
    public string    CreatedByName  { get; set; } = string.Empty;
    public DateTime  CreatedAt      { get; set; } = DateTime.UtcNow;

    public Student Student { get; set; } = null!;
}
