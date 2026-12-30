namespace HrmsApi.Models;

// ── Admission enquiries (India): parents who asked about a seat, before the child is admitted ──

/// <summary>
/// One child's enquiry: added by the office, or by the parent on the school's public form. Each call or visit is a
/// <see cref="EnquiryFollowUp"/> with the date of the next one; saving the New admission form closes it as Admitted.
/// </summary>
public class Enquiry
{
    public const string New = "New", FollowingUp = "FollowingUp", Visited = "Visited", Admitted = "Admitted", NotJoining = "NotJoining";
    public static readonly string[] OpenStatuses = { New, FollowingUp, Visited };

    public const string Father = "Father", Mother = "Mother", Guardian = "Guardian";
    public static readonly string[] Relations = { Father, Mother, Guardian };

    public int       Id              { get; set; }
    /// <summary>School groups: the branch the parent asked about.</summary>
    public int?      BranchId        { get; set; }
    public string    ParentName      { get; set; } = string.Empty;
    public string    Relation        { get; set; } = Father;
    /// <summary>+91… (<c>PhoneNumbers</c>).</summary>
    public string    Mobile          { get; set; } = string.Empty;
    /// <summary>The standard asked for ("LKG", "6th"), not a section.</summary>
    public string    ClassWanted     { get; set; } = string.Empty;
    /// <summary>The academic year the seat is for ("2027-28").</summary>
    public string    ForYear         { get; set; } = string.Empty;
    public string?   ChildName       { get; set; }
    public DateTime? DateOfBirth     { get; set; }
    public string?   PresentSchool   { get; set; }
    /// <summary>How they heard about the school; null = not asked.</summary>
    public string?   Source          { get; set; }
    public string?   Notes           { get; set; }
    /// <summary>Sent by the parent on the public form.</summary>
    public bool      Online          { get; set; }

    public string    Status          { get; set; } = New;
    /// <summary>Not joining: why (one of <c>Enquiries.Reasons</c>).</summary>
    public string?   Reason          { get; set; }
    /// <summary>When to call next (school date); null once admitted or not joining.</summary>
    public DateTime? NextDate        { get; set; }
    public int?      HandledByUserId { get; set; }
    public string?   HandledByName   { get; set; }
    /// <summary>The child it became.</summary>
    public int?      StudentId       { get; set; }

    /// <summary>School date it came in.</summary>
    public DateTime  EnquiredOn      { get; set; }
    public string    CreatedByName   { get; set; } = string.Empty;
    public DateTime  CreatedAt       { get; set; } = DateTime.UtcNow;
    public DateTime? UpdatedAt       { get; set; }

    public Student? Student { get; set; }
    public User?    HandledBy { get; set; }
    public List<EnquiryFollowUp> FollowUps { get; set; } = new();

    public bool IsOpen => OpenStatuses.Contains(Status);
}

/// <summary>One call, visit or decision, in one line. Never edited: this is the history.</summary>
public class EnquiryFollowUp
{
    public int       Id        { get; set; }
    public int       EnquiryId { get; set; }
    public string    Note      { get; set; } = string.Empty;
    /// <summary>The enquiry's status after it.</summary>
    public string    Status    { get; set; } = string.Empty;
    public DateTime? NextDate  { get; set; }
    public string    ByName    { get; set; } = string.Empty;
    public DateTime  CreatedAt { get; set; } = DateTime.UtcNow;

    public Enquiry Enquiry { get; set; } = null!;
}

/// <summary>A staff login (e.g. the receptionist) the school lets work on enquiries. Admins always can.</summary>
public class EnquiryStaff
{
    public int  UserId { get; set; }
    public User User   { get; set; } = null!;
}
