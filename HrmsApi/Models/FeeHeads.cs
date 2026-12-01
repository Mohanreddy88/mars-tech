namespace HrmsApi.Models;

// ── Fees Master (India schools): fee heads ──
// A fee head is something every child of some classes pays: tuition every month, an ID card once,
// an annual charge every August, a Mumbai trip once. Generating a month adds each head that falls
// due that month as a line on the child's monthly invoice (FeeInvoice) — so receipts, the parent
// app and payment claims work exactly as for other fees. A head is never added twice to the same
// child's month (FeeInvoiceLine.FeeHeadId), so generating again is always safe.

/// <summary>A fee the school charges, e.g. "Tuition fee" (monthly) or "Annual charge" (every August).</summary>
public class FeeHead
{
    /// <summary>Every month (tuition, transport).</summary>
    public const string Monthly = "Monthly";
    /// <summary>Every year in the month of <see cref="DueDate"/> (annual charge, ID card).</summary>
    public const string Yearly = "Yearly";
    /// <summary>Once, in the month of <see cref="DueDate"/> (a trip, an event).</summary>
    public const string OneTime = "OneTime";
    public static readonly string[] Frequencies = { Monthly, Yearly, OneTime };

    public int       Id          { get; set; }
    public string    Name        { get; set; } = string.Empty;
    public string    Frequency   { get; set; } = Monthly;
    /// <summary>Yearly / one-time: the date it falls due (yearly: the same day every year). Null for monthly.</summary>
    public DateTime? DueDate     { get; set; }
    /// <summary>True: the same <see cref="Amount"/> for every class. False: only the classes in <see cref="Classes"/>, each with its own amount.</summary>
    public bool      AllClasses  { get; set; } = true;
    public decimal   Amount      { get; set; }
    /// <summary>Added to invoices by itself (monthly: on the 1st; yearly / one-time: in its month).</summary>
    public bool      AutoGenerate { get; set; } = true;
    public bool      IsActive    { get; set; } = true;
    /// <summary>Null = every branch; otherwise only children of that branch.</summary>
    public int?      BranchId    { get; set; }
    public int       SortOrder   { get; set; }
    public DateTime  CreatedAt   { get; set; } = DateTime.UtcNow;
    public DateTime  UpdatedAt   { get; set; } = DateTime.UtcNow;

    public List<FeeHeadClass> Classes { get; set; } = new();

    /// <summary>Whether the head falls due in this month.</summary>
    public bool IsDueIn(int year, int month) => Frequency switch
    {
        Monthly => true,
        Yearly  => DueDate is { } d && d.Month == month && year >= d.Year,
        OneTime => DueDate is { } d && d.Year == year && d.Month == month,
        _       => false
    };

    /// <summary>What a child of this class pays (null = the head doesn't apply to the class).</summary>
    public decimal? AmountFor(int? classId) =>
        AllClasses ? Amount
        : classId == null ? null
        : Classes.FirstOrDefault(c => c.ClassId == classId)?.Amount;
}

/// <summary>A class a fee head applies to, with that class's amount (tuition per class).</summary>
public class FeeHeadClass
{
    public int     FeeHeadId { get; set; }
    public int     ClassId   { get; set; }
    public decimal Amount    { get; set; }

    public FeeHead     FeeHead { get; set; } = null!;
    public SchoolClass Class   { get; set; } = null!;
}
