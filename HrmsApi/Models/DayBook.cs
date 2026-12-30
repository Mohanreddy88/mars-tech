namespace HrmsApi.Models;

// ── Expenses and day book (India): money the school spends or gets besides fees, and one page per day with the cash box.
// Fee receipts, online payments and deposit refunds stay where they are; the day book copies them as lines (Services/DayBook.cs). ──

/// <summary>What an expense is for ("Diesel") or where other money comes from ("Donation"). Shared by every branch.</summary>
public class MoneyType
{
    public int    Id        { get; set; }
    /// <summary><see cref="MoneyEntry.Expense"/> or <see cref="MoneyEntry.Income"/>.</summary>
    public string Kind      { get; set; } = MoneyEntry.Expense;
    public string Name      { get; set; } = string.Empty;
    /// <summary>Comes every month (rent, internet): offered by "Repeat last month".</summary>
    public bool   Monthly   { get; set; }
    public bool   IsActive  { get; set; } = true;
    public int    SortOrder { get; set; }
}

/// <summary>
/// Money typed in by the office: an expense, other money in, or cash moved to / from the bank. Never deleted and its
/// money never edited: a mistake is cancelled with a reason and entered again.
/// </summary>
public class MoneyEntry
{
    public const string Expense = "Expense", Income = "Income", ToBank = "ToBank", FromBank = "FromBank";
    public static readonly string[] Kinds = { Expense, Income, ToBank, FromBank };
    public const string Active = "Active", Cancelled = "Cancelled";
    public const string Cash = "Cash", Bank = "Bank transfer";
    public static readonly string[] Methods = { Cash, "UPI", Bank, "Cheque", "Card" };
    public const long MaxFileBytes = 10 * 1024 * 1024;

    public int       Id              { get; set; }
    public int?      BranchId        { get; set; }
    public string    Kind            { get; set; } = Expense;
    /// <summary>"EXP-202612-0001" (INC-, TRF-), with the branch's code in front.</summary>
    public string    VoucherNo       { get; set; } = string.Empty;
    public DateTime  Date            { get; set; }
    /// <summary>Null for cash moved to / from the bank.</summary>
    public int?      TypeId          { get; set; }
    public decimal   Amount          { get; set; }
    /// <summary>Paid to, or received from.</summary>
    public string?   Party           { get; set; }
    public string    Method          { get; set; } = Cash;
    public string?   Reference       { get; set; }
    public string?   Note            { get; set; }
    /// <summary>Diesel, repairs…: the school bus it was for.</summary>
    public int?      BusId           { get; set; }

    /// <summary>Photo or PDF of the bill (media store).</summary>
    public string?   FileName        { get; set; }
    public string?   FileType        { get; set; }
    public string?   StoragePath     { get; set; }

    public string    Status          { get; set; } = Active;
    public string?   CancelReason    { get; set; }
    public string?   CancelledByName { get; set; }
    public DateTime? CancelledAt     { get; set; }
    public int       CreatedByUserId { get; set; }
    public string    CreatedByName   { get; set; } = string.Empty;
    public DateTime  CreatedAt       { get; set; } = DateTime.UtcNow;

    public MoneyType? Type { get; set; }
    public TransportBus? Bus { get; set; }
}

/// <summary>A staff login the school lets add expenses (and see its own). Admins always can.</summary>
public class ExpenseStaff
{
    public int  UserId { get; set; }
    public User User   { get; set; } = null!;
}

/// <summary>Where a cash box begins: the day and the cash counted that morning. One per branch.</summary>
public class DayBookStart
{
    public int      Id          { get; set; }
    public int?     BranchId    { get; set; }
    public DateTime StartDate   { get; set; }
    public decimal  OpeningCash { get; set; }
    public string   SetByName   { get; set; } = string.Empty;
    public DateTime UpdatedAt   { get; set; } = DateTime.UtcNow;
}

/// <summary>
/// One line of the day book: + money in, − money out. Written only by <c>Services/DayBook.cs</c> from the receipts, refunds
/// and entries. Lines up to the last closed day never change; a later correction is a line of its own on the day it is made.
/// </summary>
public class DayBookLine
{
    public const string Fees = "Fees", Online = "Online", Income = "Income", Expense = "Expense", Refund = "Refund", Transfer = "Transfer", Store = "Store";

    public int       Id         { get; set; }
    public int?      BranchId   { get; set; }
    public DateTime  Date       { get; set; }
    public string    Kind       { get; set; } = Fees;
    /// <summary>What it was made from: "R12|Cash" = receipt 12's cash.</summary>
    public string    SourceKey  { get; set; } = string.Empty;
    public int       Seq        { get; set; }
    public decimal   Amount     { get; set; }
    public string    Method     { get; set; } = MoneyEntry.Cash;
    public string    Title      { get; set; } = string.Empty;
    public string?   RefNo      { get; set; }
    /// <summary>The <see cref="MoneyEntry"/> it comes from, for the type and bus.</summary>
    public int?      EntryId    { get; set; }
    /// <summary>The day it really belongs to, when that day was closed already.</summary>
    public DateTime? ForDate    { get; set; }
    public string    ByName     { get; set; } = string.Empty;
    public DateTime  CreatedAt  { get; set; } = DateTime.UtcNow;
}

/// <summary>The cash counted at the end of a day. That day and every day before it can't change any more.</summary>
public class DayBookClose
{
    public int       Id             { get; set; }
    public int?      BranchId       { get; set; }
    public DateTime  Date           { get; set; }
    /// <summary>What the app worked out, and what was in the box.</summary>
    public decimal   ExpectedCash   { get; set; }
    public decimal   CountedCash    { get; set; }
    /// <summary>Counted − expected: − short, + extra. The next day opens with the counted cash.</summary>
    public decimal   Difference     { get; set; }
    public string?   Reason         { get; set; }
    public string    ClosedByName   { get; set; } = string.Empty;
    public DateTime  ClosedAt       { get; set; } = DateTime.UtcNow;
    public DateTime? ReopenedAt     { get; set; }
    public string?   ReopenedByName { get; set; }
    public string?   ReopenReason   { get; set; }
}
