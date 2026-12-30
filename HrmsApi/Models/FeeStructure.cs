namespace HrmsApi.Models;

// ── Fee Structure (India schools): an annual fee paid in terms ──
// One structure per academic year (per branch in a school group): the yearly tuition of each class,
// transport by distance slab, one-time fees (registration, prospectus) and a refundable caution
// deposit, plus the terms each is paid in ("Term 1 — 40% by 30 March"). At admission (or for the
// next year) a child gets a fee plan (StudentFeePlan): their tuition, discount and transport for the
// year. The plan becomes ordinary invoices (FeeInvoice) — one per term for tuition, one per term for
// transport, one for the admission fees — so Fee Collection, receipts, the parent app and "I've paid"
// work exactly as for monthly fees. Parents pay any amount at any time; it clears the earliest term first.

/// <summary>What an invoice is for, so tuition and transport are collected (and receipted) separately.</summary>
public static class FeeCategory
{
    /// <summary>Library: a lost or damaged book. Store: things bought in the school store. Admission: a one-time fee at admission (registration, prospectus); Deposit: the refundable caution deposit. One invoice each.</summary>
    public const string Tuition = "Tuition", Transport = "Transport", Admission = "Admission", Deposit = "Deposit", Library = "Library", Store = "Store";

    /// <summary>"Tuition fee", "Transport fee", else the invoice's own name ("Registration fee") — what a receipt says was paid for.</summary>
    public static string Label(FeeInvoice i) => i.Category switch
    {
        Tuition   => "Tuition fee",
        Transport => "Transport fee",
        Admission or Deposit => i.Title is { } t && t.LastIndexOf(" (", StringComparison.Ordinal) is var k and > 0 ? t[..k] : i.Title ?? "Admission fee",
        Library   => "Library book",
        Store     => "School store",
        _         => "Monthly fees"
    };
    /// <summary>Categories paid in terms (the others are one invoice).</summary>
    public static readonly string[] Termed = { Tuition, Transport };
}

/// <summary>A school's fees for one academic year ("Fee structure 2025-26").</summary>
public class FeeStructure
{
    public int       Id             { get; set; }
    public int       AcademicYearId { get; set; }
    /// <summary>School groups: null = every branch; otherwise this branch only (its own prices).</summary>
    public int?      BranchId       { get; set; }
    public string    Name           { get; set; } = string.Empty;
    /// <summary>Printed under the structure ("We do not collect capitation fee…").</summary>
    public string?   Notes          { get; set; }
    public DateTime  CreatedAt      { get; set; } = DateTime.UtcNow;
    public DateTime  UpdatedAt      { get; set; } = DateTime.UtcNow;

    public AcademicYear AcademicYear { get; set; } = null!;
    public List<FeeStructureClass> Classes { get; set; } = new();
    public List<FeeStructureItem>  Items   { get; set; } = new();
    public List<FeeStructureTerm>  Terms   { get; set; } = new();
}

/// <summary>A class's yearly tuition fee in a structure (LKG ₹1,50,000).</summary>
public class FeeStructureClass
{
    public int     FeeStructureId { get; set; }
    public int     ClassId        { get; set; }
    public decimal Amount         { get; set; }

    public FeeStructure FeeStructure { get; set; } = null!;
    public SchoolClass  Class        { get; set; } = null!;
}

/// <summary>A fee besides tuition: a transport slab, a one-time fee, or the refundable deposit.</summary>
public class FeeStructureItem
{
    /// <summary>A transport slab ("Up to 5 km"), yearly, paid in the transport terms (optional per child).</summary>
    public const string Transport = "Transport";
    /// <summary>Paid once at admission (registration, prospectus).</summary>
    public const string OneTime = "OneTime";
    /// <summary>Refundable caution deposit, paid once at admission and held until the child leaves.</summary>
    public const string Deposit = "Deposit";
    public static readonly string[] Kinds = { Transport, OneTime, Deposit };

    public int     Id             { get; set; }
    public int     FeeStructureId { get; set; }
    public string  Kind           { get; set; } = OneTime;
    public string  Name           { get; set; } = string.Empty;
    public decimal Amount         { get; set; }
    public int     SortOrder      { get; set; }

    public FeeStructure FeeStructure { get; set; } = null!;
}

/// <summary>One instalment of tuition or transport: "Term 1", 40%, due 30 March.</summary>
public class FeeStructureTerm
{
    public int      Id             { get; set; }
    public int      FeeStructureId { get; set; }
    /// <summary><see cref="FeeCategory.Tuition"/> or <see cref="FeeCategory.Transport"/>.</summary>
    public string   Category       { get; set; } = FeeCategory.Tuition;
    /// <summary>1, 2, 3 … in due-date order.</summary>
    public int      TermNo         { get; set; }
    public string   Name           { get; set; } = string.Empty;
    public DateTime DueDate        { get; set; }
    /// <summary>Share of the year's fee; the terms of a category add up to 100.</summary>
    public decimal  Percent        { get; set; }

    public FeeStructure FeeStructure { get; set; } = null!;
}

/// <summary>
/// A child's fees for one academic year: their tuition (from their class), discount (tuition only)
/// and transport slab. Changing it (a class change, a new discount) re-spreads what is still unpaid
/// over the terms; money already paid stays where it is.
/// </summary>
public class StudentFeePlan
{
    public int       Id               { get; set; }
    public int       StudentId        { get; set; }
    public int       AcademicYearId   { get; set; }
    public int?      FeeStructureId   { get; set; }
    /// <summary>The class the tuition was taken from.</summary>
    public int?      ClassId          { get; set; }
    /// <summary>Yearly tuition before the discount.</summary>
    public decimal   TuitionFee       { get; set; }
    /// <summary>Taken off the tuition (never off transport).</summary>
    public decimal   Discount         { get; set; }
    public string?   DiscountReason   { get; set; }
    /// <summary>Who gave the fee concession and when (it is given once and can't be changed afterwards).</summary>
    public string?   DiscountByName   { get; set; }
    public DateTime? DiscountAt       { get; set; }
    /// <summary>The transport slab chosen (null = no transport).</summary>
    public int?      TransportItemId  { get; set; }
    public string?   TransportName    { get; set; }
    /// <summary>Yearly transport fee (0 = no transport).</summary>
    public decimal   TransportFee     { get; set; }
    public string?   Notes            { get; set; }
    public string    CreatedByName    { get; set; } = string.Empty;
    public DateTime  CreatedAt        { get; set; } = DateTime.UtcNow;
    public DateTime  UpdatedAt        { get; set; } = DateTime.UtcNow;

    public decimal NetTuition => Math.Max(0, TuitionFee - Discount);

    public Student       Student      { get; set; } = null!;
    public AcademicYear  AcademicYear { get; set; } = null!;
}
