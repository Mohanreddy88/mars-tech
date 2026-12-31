namespace HrmsApi.Models;

// ── Admission and academic years (India schools; see Services/IndiaSchool.cs) ──
// The Student row stays the one record every feature uses (Student.ClassId = the class now).
// India adds: the details of the admission form (StudentAdmission, one per child), uploaded
// documents, academic years and each child's class + roll number per year (StudentEnrolment),
// which the year-end promotion moves forward.

/// <summary>A school year, e.g. "2026-27". Exactly one is current (the year the school is in now).</summary>
public class AcademicYear
{
    public int      Id        { get; set; }
    public string   Name      { get; set; } = string.Empty;
    public DateTime StartDate { get; set; }
    public DateTime EndDate   { get; set; }
    public bool     IsCurrent { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public List<StudentEnrolment> Enrolments { get; set; } = new();
}

/// <summary>A child's class and roll number in one academic year, and how the year ended for them.</summary>
public class StudentEnrolment
{
    public const string Studying = "Studying", Promoted = "Promoted", Detained = "Detained", Left = "Left";
    public static readonly string[] Statuses = { Studying, Promoted, Detained, Left };

    public int      Id             { get; set; }
    public int      StudentId      { get; set; }
    public int      AcademicYearId { get; set; }
    public int?     ClassId        { get; set; }
    public int?     RollNo         { get; set; }
    public string   Status         { get; set; } = Studying;
    public DateTime CreatedAt      { get; set; } = DateTime.UtcNow;

    public Student       Student      { get; set; } = null!;
    public AcademicYear  AcademicYear { get; set; } = null!;
    public SchoolClass?  Class        { get; set; }
}

/// <summary>
/// The admission form's details of a child (India): identity numbers, category, address, previous
/// school. The Aadhaar number is kept encrypted (SecretBox); only its last 4 digits are stored plain.
/// </summary>
public class StudentAdmission
{
    public int     StudentId          { get; set; }

    // Personal
    public string? BloodGroup         { get; set; }
    public string? Religion           { get; set; }
    /// <summary>Social category: OC, BC-A … BC-E, SC, ST (IndiaSchool.Categories).</summary>
    public string? Category           { get; set; }
    public string? SubCaste           { get; set; }
    /// <summary>Economically Weaker Section.</summary>
    public bool    IsEws              { get; set; }
    public string? MotherTongue       { get; set; }
    public string? Nationality        { get; set; }
    /// <summary>Child with special needs: the disability, or null.</summary>
    public string? Cwsn               { get; set; }
    public string? IdentificationMark1 { get; set; }
    public string? IdentificationMark2 { get; set; }

    // Identity numbers
    /// <summary>SecretBox-encrypted 12-digit Aadhaar number.</summary>
    public string? AadhaarEncrypted   { get; set; }
    public string? AadhaarLast4       { get; set; }
    /// <summary>UDISE+ Permanent Education Number (11 digits).</summary>
    public string? Pen                { get; set; }
    /// <summary>APAAR ID ("One Nation One Student ID", 12 digits).</summary>
    public string? ApaarId            { get; set; }
    /// <summary>Telangana Child Info ID, if the school has one.</summary>
    public string? ChildInfoId        { get; set; }

    // Admission and previous school
    /// <summary>The class the child was admitted to (kept as text: classes are renamed and promoted).</summary>
    public string? AdmittedClass      { get; set; }
    public string? PreviousSchool     { get; set; }
    public string? PreviousClass      { get; set; }
    public string? PreviousTcNo       { get; set; }
    public DateTime? PreviousTcDate   { get; set; }

    // Address
    public string? AddressLine        { get; set; }
    public string? Village            { get; set; }
    public string? Mandal             { get; set; }
    public string? District           { get; set; }
    public string? State              { get; set; }
    public string? PinCode            { get; set; }

    // Leaving (year-end promotion "Left", later the TC)
    public DateTime? LeftOn           { get; set; }
    public string?   LeavingReason    { get; set; }

    public DateTime UpdatedAt         { get; set; } = DateTime.UtcNow;

    public Student Student { get; set; } = null!;
}

/// <summary>A scanned document of a child (birth certificate, Aadhaar card, TC …), stored with IMediaStore.</summary>
public class StudentDocument
{
    public int      Id          { get; set; }
    public int      StudentId   { get; set; }
    public string   DocType     { get; set; } = string.Empty;
    public string   FileName    { get; set; } = string.Empty;
    public string   ContentType { get; set; } = string.Empty;
    public string   StoragePath { get; set; } = string.Empty;
    public long     SizeBytes   { get; set; }
    public string   UploadedBy  { get; set; } = string.Empty;
    public DateTime UploadedAt  { get; set; } = DateTime.UtcNow;

    public Student Student { get; set; } = null!;
}

/// <summary>
/// A Transfer Certificate issued to a child (India; Telangana format). Kept so it can be printed
/// again ("duplicate") and its number is never used twice. The child's own details (name, date of
/// birth, parents, category …) are printed from the child's record.
/// </summary>
public class TransferCertificate
{
    public int       Id             { get; set; }
    public string    TcNo           { get; set; } = string.Empty;
    public int       StudentId      { get; set; }
    public DateTime  IssueDate      { get; set; }
    /// <summary>Last day the child attended.</summary>
    public DateTime  LeavingDate    { get; set; }
    /// <summary>Class studying in when leaving, e.g. "6th" (printed with its words: "Sixth").</summary>
    public string    ClassAtLeaving { get; set; } = string.Empty;
    /// <summary>"Yes", "No" or e.g. "Appeared for the annual examination".</summary>
    public string    Promotion      { get; set; } = string.Empty;
    public bool      FeesPaid       { get; set; } = true;
    /// <summary>Scholarship or fee concession received, if any.</summary>
    public string?   Concession     { get; set; }
    public string    Conduct        { get; set; } = "Good";
    public string    Reason         { get; set; } = string.Empty;
    public string?   Remarks        { get; set; }
    public bool      IsCancelled    { get; set; }
    public string?   CancelReason   { get; set; }
    /// <summary>The child's details as printed on the day of issue (<c>CertificateDetails</c> JSON); null on TCs from before 2027 (printed from the child).</summary>
    public string?   Details        { get; set; }
    public string    CreatedBy      { get; set; } = string.Empty;
    public DateTime  CreatedAt      { get; set; } = DateTime.UtcNow;

    public Student Student { get; set; } = null!;
}

/// <summary>
/// A kind of certificate: one of the school's own (heading and wording with fields in square brackets, see
/// <c>CertificateWording</c>), or the number style of one that comes with the app (a row only once it is changed).
/// </summary>
public class CertificateKind
{
    public const string OwnPrefix = "Own";

    public int      Id            { get; set; }
    /// <summary><see cref="IssuedCertificate.Type"/>: "Bonafide"… or "Own1", "Own2"….</summary>
    public string   Type          { get; set; } = string.Empty;
    public string   Name          { get; set; } = string.Empty;
    public string?  Title         { get; set; }
    public string?  Body          { get; set; }
    public bool     Landscape     { get; set; }
    /// <summary>A second signature on the left, e.g. "Sports teacher".</summary>
    public string?  SignLeft      { get; set; }
    /// <summary>"BON/[YEAR]/[NO]".</summary>
    public string   NumberPattern { get; set; } = string.Empty;
    public int      Digits        { get; set; } = 3;
    /// <summary>In <see cref="StartYear"/> the numbers start here (earlier ones were given on paper).</summary>
    public int?     StartNo       { get; set; }
    public string?  StartYear     { get; set; }
    public bool     IsActive      { get; set; } = true;
    public DateTime CreatedAt     { get; set; } = DateTime.UtcNow;

    public bool IsOwn => Type.StartsWith(OwnPrefix);
}

/// <summary>
/// A numbered certificate given to a child, other than the TC. Never deleted: one given by mistake is
/// cancelled and its number stays used. Numbers start again every academic year ("BON/2026-27/001").
/// </summary>
public class IssuedCertificate
{
    public const string Bonafide = "Bonafide", Conduct = "Conduct", FeePaid = "FeePaid", BirthDate = "BirthDate";
    public static readonly string[] Types = { Bonafide, Conduct, FeePaid, BirthDate };

    public int       Id           { get; set; }
    public string    Type         { get; set; } = Bonafide;
    public string    Number       { get; set; } = string.Empty;
    /// <summary>The academic year it was given in, e.g. "2026-27", and its place in that year's numbers.</summary>
    public string    YearName     { get; set; } = string.Empty;
    public int       Seq          { get; set; }
    public int       StudentId    { get; set; }
    public DateTime  IssueDate    { get; set; }
    /// <summary>The child's class on the day of issue.</summary>
    public string?   ClassName    { get; set; }
    public string?   Purpose      { get; set; }
    /// <summary>The child's details as printed (<c>CertificateDetails</c> JSON), so a duplicate says the same.</summary>
    public string    Details      { get; set; } = string.Empty;
    public bool      IsCancelled  { get; set; }
    public string?   CancelReason { get; set; }
    public string    CreatedBy    { get; set; } = string.Empty;
    public DateTime  CreatedAt    { get; set; } = DateTime.UtcNow;

    public Student Student { get; set; } = null!;
}
