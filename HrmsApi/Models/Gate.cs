namespace HrmsApi.Models;

/// <summary>
/// One visit to the school (India, Visitors &amp; Gate): announced before by the person visited (<see cref="Expected"/>) or written down at the
/// gate. Never deleted; only the photo is, after <see cref="Services.Gate.PhotoDays"/> days.
/// </summary>
public class GateVisit
{
    /// <summary>Waiting: the person visited is asked. Wait: they said "please wait". Approved: "send in". Refused: "can't meet". Blocked: on the school's list.</summary>
    public const string Expected = "Expected", Waiting = "Waiting", Wait = "Wait", Approved = "Approved", Refused = "Refused", Blocked = "Blocked",
        Inside = "Inside", Left = "Left", Cancelled = "Cancelled";
    /// <summary>At the gate, not inside yet.</summary>
    public static readonly string[] AtGate = { Waiting, Wait, Approved, Refused, Blocked };
    public static readonly string[] Purposes = { "Meeting", "Admission", "Fees", "Collect a child", "Delivery", "Repair or service", "Interview", "Other" };
    public const string Office = "Office";

    public int       Id             { get; set; }
    public int?      BranchId       { get; set; }
    public string    PassNo         { get; set; } = "";
    public DateTime  Date           { get; set; }
    public string    Status         { get; set; } = Waiting;
    public string    Name           { get; set; } = "";
    public string    Phone          { get; set; } = "";
    /// <summary>Company or place they come from.</summary>
    public string?   From           { get; set; }
    public string    Purpose        { get; set; } = "Meeting";
    /// <summary>Whom they meet; null = the office.</summary>
    public int?      HostEmployeeId { get; set; }
    public string    HostName       { get; set; } = Office;
    /// <summary>The child the visit is about, when a parent comes.</summary>
    public int?      StudentId      { get; set; }
    public string?   StudentName    { get; set; }
    public int       People         { get; set; } = 1;
    public string?   VehicleNo      { get; set; }
    /// <summary>Number of the visitor card the school hands out (never an Aadhaar number).</summary>
    public string?   CardNo         { get; set; }
    public string?   Note           { get; set; }
    public string?   PhotoPath      { get; set; }
    /// <summary>"15:30", when they are expected.</summary>
    public string?   ExpectedAt     { get; set; }
    /// <summary>The person visited has a login and was asked.</summary>
    public bool      Asked          { get; set; }
    public string?   AnsweredByName { get; set; }
    public DateTime? AnsweredAt     { get; set; }
    public string?   Answer         { get; set; }
    /// <summary>The gate let them in though nobody had answered.</summary>
    public bool      NoAnswer       { get; set; }
    public DateTime? InAt           { get; set; }
    public string?   InByName       { get; set; }
    /// <summary>Left the school; for a refused visitor: sent away.</summary>
    public DateTime? OutAt          { get; set; }
    public string?   OutByName      { get; set; }
    public string?   ClientKey      { get; set; }
    public int       CreatedByUserId { get; set; }
    public string    CreatedByName  { get; set; } = "";
    public DateTime  CreatedAt      { get; set; } = DateTime.UtcNow;

    public Employee? Host    { get; set; }
    public Student?  Student { get; set; }
}

/// <summary>A child leaving during school (with whom, and who allowed it) or a staff member going out for a while. For the day it is made.</summary>
public class GatePass
{
    public const string Child = "Child", Staff = "Staff";
    /// <summary>Pending: someone the school doesn't know collects the child, an admin decides.</summary>
    public const string Pending = "Pending", Approved = "Approved", Refused = "Refused", Out = "Out", Back = "Back", Cancelled = "Cancelled";
    public static readonly string[] Open = { Pending, Approved };

    public int       Id              { get; set; }
    public int?      BranchId        { get; set; }
    public string    PassNo          { get; set; } = "";
    public DateTime  Date            { get; set; }
    public string    Kind            { get; set; } = Child;
    public string    Status          { get; set; } = Approved;
    public int?      StudentId       { get; set; }
    public int?      EmployeeId      { get; set; }
    public string    PersonName      { get; set; } = "";
    public string?   ClassName       { get; set; }
    public string    Reason          { get; set; } = "";
    public string?   CollectorName   { get; set; }
    public string?   CollectorPhone  { get; set; }
    /// <summary>"Father", "Grandmother", "Pick-up note" …</summary>
    public string?   CollectorAs     { get; set; }
    /// <summary>Not a parent, approved pick-up person or on today's note.</summary>
    public bool      CollectorOther  { get; set; }
    /// <summary>Who allowed it: the admin who approved, or for staff the name given at the gate.</summary>
    public string?   AllowedByName   { get; set; }
    public string?   DecisionNote    { get; set; }
    public bool      WillReturn      { get; set; }
    /// <summary>"13:30".</summary>
    public string?   ReturnBy        { get; set; }
    public DateTime? OutAt           { get; set; }
    public string?   OutByName       { get; set; }
    public DateTime? BackAt          { get; set; }
    public string?   BackByName      { get; set; }
    /// <summary>Leaving also checked the child out of attendance (undone when they come back).</summary>
    public bool      CheckedOut      { get; set; }
    public string?   ClientKey       { get; set; }
    public int       CreatedByUserId { get; set; }
    public string    CreatedByName   { get; set; } = "";
    public DateTime  CreatedAt       { get; set; } = DateTime.UtcNow;

    public Student?  Student  { get; set; }
    public Employee? Employee { get; set; }
}

/// <summary>Someone who must not come in, found by mobile number. Without a branch it counts for the whole school.</summary>
public class GateBlock
{
    public int       Id            { get; set; }
    public int?      BranchId      { get; set; }
    public string    Name          { get; set; } = "";
    public string    Phone         { get; set; } = "";
    public string    Reason        { get; set; } = "";
    public string    CreatedByName { get; set; } = "";
    public DateTime  CreatedAt     { get; set; } = DateTime.UtcNow;
    /// <summary>The block was taken off.</summary>
    public DateTime? LiftedAt      { get; set; }
    public string?   LiftedByName  { get; set; }
}

/// <summary>A staff login that works at the gate.</summary>
public class GateStaff
{
    public int  UserId { get; set; }
    public User User   { get; set; } = null!;
}
