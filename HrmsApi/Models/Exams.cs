namespace HrmsApi.Models;

// ── Exams and progress reports (India schools; see Services/ExamResults.cs) ──
// Subjects, which classes take them, exams of an academic year (FA-1 … SA-2) with their maximum
// marks and classes, the marks per child and subject, a remark per child and exam, and the grade
// scale (Telangana A1–E by default, editable).

/// <summary>A subject taught at the school, e.g. "Telugu", "Mathematics".</summary>
public class Subject
{
    public int      Id        { get; set; }
    public string   Name      { get; set; } = string.Empty;
    /// <summary>Short name for narrow tables, e.g. "TEL", "MAT".</summary>
    public string?  Code      { get; set; }
    public int      SortOrder { get; set; }
    public bool     IsActive  { get; set; } = true;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public List<ClassSubject> Classes { get; set; } = new();
}

/// <summary>A subject a class takes.</summary>
public class ClassSubject
{
    public int ClassId   { get; set; }
    public int SubjectId { get; set; }

    public SchoolClass Class   { get; set; } = null!;
    public Subject     Subject { get; set; } = null!;
}

/// <summary>An exam of an academic year, e.g. "FA-1" (formative) or "SA-1" (summative).</summary>
public class Exam
{
    public const string Formative = "Formative", Summative = "Summative", Other = "Other";
    public static readonly string[] Kinds = { Formative, Summative, Other };

    public int       Id             { get; set; }
    public int       AcademicYearId { get; set; }
    public string    Name           { get; set; } = string.Empty;
    public string    Kind           { get; set; } = Formative;
    /// <summary>Maximum marks of each subject in this exam.</summary>
    public decimal   MaxMarks       { get; set; } = 50;
    public DateTime? StartDate      { get; set; }
    public DateTime? EndDate        { get; set; }
    public int       SortOrder      { get; set; }
    /// <summary>Results finished: marks can no longer be changed (until unlocked).</summary>
    public bool      IsLocked       { get; set; }
    public DateTime  CreatedAt      { get; set; } = DateTime.UtcNow;

    // Printed on the hall tickets and the date sheet
    /// <summary>Where the exam is held, e.g. "Main block, Hyderabad". Empty = the school itself.</summary>
    public string?   Centre         { get; set; }
    /// <summary>When the children must be at school on an exam day.</summary>
    public TimeSpan? ReportingTime  { get; set; }
    /// <summary>Rules for the children, one per line.</summary>
    public string?   Instructions   { get; set; }

    public AcademicYear     AcademicYear { get; set; } = null!;
    public List<ExamClass>  Classes      { get; set; } = new();
}

/// <summary>
/// The date sheet (exam timetable): when a class writes one subject of an exam. Classes may write a
/// subject on different days. Rows for a class that no longer sits the exam, or no longer takes the
/// subject, are removed with that change.
/// </summary>
public class ExamSchedule
{
    public int       Id        { get; set; }
    public int       ExamId    { get; set; }
    public int       ClassId   { get; set; }
    public int       SubjectId { get; set; }
    /// <summary>School date (<c>SchoolClock</c>).</summary>
    public DateTime  Date      { get; set; }
    public TimeSpan? StartTime { get; set; }
    public TimeSpan? EndTime   { get; set; }

    public Exam        Exam    { get; set; } = null!;
    public SchoolClass Class   { get; set; } = null!;
    public Subject     Subject { get; set; } = null!;
}

/// <summary>A class that sits an exam.</summary>
public class ExamClass
{
    public int ExamId  { get; set; }
    public int ClassId { get; set; }

    public Exam        Exam  { get; set; } = null!;
    public SchoolClass Class { get; set; } = null!;
}

/// <summary>A child's marks in one subject of one exam (or absent).</summary>
public class ExamMark
{
    public int      Id          { get; set; }
    public int      ExamId      { get; set; }
    public int      StudentId   { get; set; }
    public int      SubjectId   { get; set; }
    public decimal? Marks       { get; set; }
    public bool     IsAbsent    { get; set; }
    public string   EnteredBy   { get; set; } = string.Empty;
    public DateTime UpdatedAt   { get; set; } = DateTime.UtcNow;

    public Exam    Exam    { get; set; } = null!;
    public Student Student { get; set; } = null!;
    public Subject Subject { get; set; } = null!;
}

/// <summary>The class teacher's remark on a child's progress card for one exam.</summary>
public class ExamRemark
{
    public int      ExamId    { get; set; }
    public int      StudentId { get; set; }
    public string   Remark    { get; set; } = string.Empty;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    public Exam    Exam    { get; set; } = null!;
    public Student Student { get; set; } = null!;
}

/// <summary>One row of the grade scale: from this percentage up, e.g. A1 from 91% = 10 grade points.</summary>
public class GradeBand
{
    public int     Id          { get; set; }
    public string  Grade       { get; set; } = string.Empty;
    public decimal MinPercent  { get; set; }
    public decimal GradePoint  { get; set; }
    /// <summary>e.g. "Outstanding"; printed on the progress card.</summary>
    public string? Remark      { get; set; }
}
