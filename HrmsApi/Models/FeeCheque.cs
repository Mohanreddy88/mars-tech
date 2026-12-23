namespace HrmsApi.Models;

/// <summary>
/// A cheque a parent handed over for fees (India). It is not a payment yet: the parent gets an
/// acknowledgement slip and the fees stay due. When the bank confirms the money it is marked cleared,
/// and only then the ordinary <see cref="FeeReceipt"/> is made. A returned cheque is marked bounced:
/// no receipt was made, so there is nothing to undo. See HrmsApi.Services.FeeCheques.
/// </summary>
public class FeeCheque
{
    /// <summary>Pending = with the bank; Removed = entered by mistake.</summary>
    public const string Pending = "Pending", Cleared = "Cleared", Bounced = "Bounced", Removed = "Removed";
    public static readonly string[] Statuses = { Pending, Cleared, Bounced, Removed };

    public int       Id               { get; set; }
    /// <summary>The acknowledgement slip's number: "CHQ-202612-0001".</summary>
    public string    SlipNo           { get; set; } = string.Empty;
    /// <summary>The child at the counter (the first one of a family payment).</summary>
    public int       StudentId        { get; set; }
    /// <summary>Every child it is for, as ",1,2," (so one child can be searched for).</summary>
    public string    StudentIds       { get; set; } = string.Empty;
    /// <summary>The invoices it is for, as ",10,11,"; "," = none ticked (advance).</summary>
    public string    InvoiceIds       { get; set; } = string.Empty;
    /// <summary>Family payment: who keeps money left over as advance.</summary>
    public int?      AdvanceStudentId { get; set; }
    /// <summary>Use the child's advance first when the receipt is made.</summary>
    public bool      UseAdvance       { get; set; }
    public decimal   Amount           { get; set; }
    public string    ChequeNo         { get; set; } = string.Empty;
    public string?   BankName         { get; set; }
    /// <summary>The date written on the cheque.</summary>
    public DateTime  ChequeDate       { get; set; }
    public DateTime  ReceivedOn       { get; set; }
    public string?   Note             { get; set; }
    /// <summary>Guards against two people deciding the same cheque at once (concurrency token).</summary>
    public string    Status           { get; set; } = Pending;
    /// <summary>The day the bank confirmed or returned it.</summary>
    public DateTime? DecidedOn        { get; set; }
    /// <summary>Why it bounced or was removed.</summary>
    public string?   Reason           { get; set; }
    /// <summary>Cleared: the receipt made (the first one of a family receipt) and its number.</summary>
    public int?      FeeReceiptId     { get; set; }
    public string?   ReceiptNo        { get; set; }
    public string    CreatedByName    { get; set; } = string.Empty;
    public DateTime  CreatedAt        { get; set; } = DateTime.UtcNow;
    public string?   DecidedByName    { get; set; }
    public DateTime? DecidedAt        { get; set; }

    public Student Student { get; set; } = null!;
    public FeeReceipt? FeeReceipt { get; set; }

    public static string Join(IEnumerable<int> ids) => "," + string.Concat(ids.Distinct().Select(i => i + ","));
    public static List<int> Split(string csv) => csv.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(int.Parse).ToList();
}
