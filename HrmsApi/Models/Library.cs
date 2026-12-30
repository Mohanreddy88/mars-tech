namespace HrmsApi.Models;

// ── School library (India, off until CompanySettings.LibraryEnabled): titles, their copies, who has which copy, reservations and stock checks. ──

/// <summary>A kind of book ("Story", "Reference"). Shared by every branch; the school changes the list.</summary>
public class LibraryCategory
{
    public int    Id        { get; set; }
    public string Name      { get; set; } = string.Empty;
    public bool   IsActive  { get; set; } = true;
    public int    SortOrder { get; set; }
}

/// <summary>One title. The books on the shelf are its <see cref="Copies"/>.</summary>
public class LibraryBook
{
    public int      Id         { get; set; }
    public int?     BranchId   { get; set; }
    public string   Title      { get; set; } = string.Empty;
    public string?  Author     { get; set; }
    public string?  Publisher  { get; set; }
    public string?  Subject    { get; set; }
    public string?  Language   { get; set; }
    /// <summary>Which classes it suits ("3 to 5").</summary>
    public string?  ClassLevel { get; set; }
    public string?  Isbn       { get; set; }
    public decimal? Price      { get; set; }
    public string?  Shelf      { get; set; }
    public int?     CategoryId { get; set; }
    public DateTime CreatedAt  { get; set; } = DateTime.UtcNow;

    public LibraryCategory? Category { get; set; }
    public List<LibraryCopy> Copies { get; set; } = new();
}

/// <summary>One book on the shelf, with its accession number. Never deleted: it is marked withdrawn.</summary>
public class LibraryCopy
{
    public const string In = "In", Out = "Out", Lost = "Lost", Damaged = "Damaged", Withdrawn = "Withdrawn";
    /// <summary>What the office can set by hand; "Out" comes only from giving the book to someone.</summary>
    public static readonly string[] Settable = { In, Lost, Damaged, Withdrawn };

    public int      Id          { get; set; }
    public int      BookId      { get; set; }
    /// <summary>The book's branch (accession numbers are unique within it).</summary>
    public int?     BranchId    { get; set; }
    public string   AccessionNo { get; set; } = string.Empty;
    /// <summary>Two people giving out the same copy at once: only the first one is saved.</summary>
    public string   Status      { get; set; } = In;
    public DateTime AddedOn     { get; set; }
    public string?  Note        { get; set; }

    public LibraryBook Book { get; set; } = null!;
}

/// <summary>A copy given to a child or a staff member. Open while <see cref="ClosedOn"/> is null.</summary>
public class LibraryLoan
{
    public const string Returned = "Returned", Lost = "Lost", Damaged = "Damaged";
    /// <summary>What happens with the amount for a lost or damaged book: the office bills it or leaves it.</summary>
    public const string Waiting = "Waiting", Billed = "Billed", Dropped = "Dropped";

    public int       Id            { get; set; }
    public int       CopyId        { get; set; }
    public int?      StudentId     { get; set; }
    public int?      EmployeeId    { get; set; }
    /// <summary>Kept, so the record stays readable after the child or staff member is removed.</summary>
    public string    PersonName    { get; set; } = string.Empty;
    public DateTime  GivenOn       { get; set; }
    public DateTime  DueOn         { get; set; }
    public int       Renewals      { get; set; }
    public string    GivenByName   { get; set; } = string.Empty;
    public DateTime? ClosedOn      { get; set; }
    /// <summary>Returned, Lost or Damaged.</summary>
    public string?   Outcome       { get; set; }
    public string?   ClosedByName  { get; set; }
    public string?   Note          { get; set; }

    public decimal?  Charge        { get; set; }
    public string?   ChargeStatus  { get; set; }
    public int?      InvoiceId     { get; set; }

    public LibraryCopy Copy { get; set; } = null!;
    public Student? Student { get; set; }
    public Employee? Employee { get; set; }
}

/// <summary>Someone waits for a title; the oldest waiting one is next.</summary>
public class LibraryReservation
{
    public const string Waiting = "Waiting", Done = "Done", Cancelled = "Cancelled";

    public int      Id         { get; set; }
    public int      BookId     { get; set; }
    public int?     StudentId  { get; set; }
    public int?     EmployeeId { get; set; }
    public string   PersonName { get; set; } = string.Empty;
    public string   Status     { get; set; } = Waiting;
    public string   ByName     { get; set; } = string.Empty;
    public DateTime CreatedAt  { get; set; } = DateTime.UtcNow;

    public LibraryBook Book { get; set; } = null!;
    public Student? Student { get; set; }
    public Employee? Employee { get; set; }
}

/// <summary>A stock check: the shelves are scanned, and what should be there but wasn't seen is missing.</summary>
public class LibraryStockCheck
{
    public int       Id           { get; set; }
    public int?      BranchId     { get; set; }
    public DateTime  StartedOn    { get; set; }
    public string    StartedBy    { get; set; } = string.Empty;
    public DateTime? FinishedOn   { get; set; }
    public string?   FinishedBy   { get; set; }

    public List<LibraryStockCopy> Copies { get; set; } = new();
}

/// <summary>A copy seen in a stock check; the missing ones are written (Seen = false) when it is finished.</summary>
public class LibraryStockCopy
{
    public int  CheckId { get; set; }
    public int  CopyId  { get; set; }
    public bool Seen    { get; set; } = true;

    public LibraryStockCheck Check { get; set; } = null!;
    public LibraryCopy Copy { get; set; } = null!;
}

/// <summary>A staff login that runs the library. Admins always can.</summary>
public class LibraryStaff
{
    public int  UserId { get; set; }
    public User User   { get; set; } = null!;
}
