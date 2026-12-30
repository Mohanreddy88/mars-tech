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
    /// <summary>
    /// Share of the exam's maximum this subject is marked out of: 100 = full, 50 = a half paper (e.g.
    /// Physical Science out of 50 when the exam is out of 100; out of 25 in a 50-mark FA).
    /// </summary>
    public int      MaxPercent { get; set; } = 100;
    /// <summary>False = shown on the card (marked "#") but not added to the total, percentage or GPA (e.g. Computers, GK).</summary>
    public bool     CountsInTotal { get; set; } = true;

    public List<ClassSubject> Classes { get; set; } = new();

    /// <summary>What this subject is marked out of in an exam.</summary>
    public decimal MaxIn(Exam exam) => Math.Round(exam.MaxMarks * MaxPercent / 100m, 2);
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
    /// <summary>Maximum marks of each (full) subject in this exam; a half paper is out of half (<see cref="Subject.MaxPercent"/>).</summary>
    public decimal   MaxMarks       { get; set; } = 50;
    /// <summary>
    /// Summative exams (Telangana CCE): this share of each subject's marks is internal assessment (FA,
    /// default 20%) and the rest the written paper (80%); 0 = one mark per subject.
    /// </summary>
    public int       InternalPercent { get; set; }
    public DateTime? StartDate      { get; set; }
    public DateTime? EndDate        { get; set; }
    public int       SortOrder      { get; set; }
    /// <summary>Results finished: marks can no longer be changed (until unlocked).</summary>
    public bool      IsLocked       { get; set; }
    public DateTime  CreatedAt      { get; set; } = DateTime.UtcNow;
    /// <summary>
    /// Share of the yearly result, e.g. 5 (%); the exams of a year add up to 100. Null on every exam = the yearly
    /// result simply adds up all marks; null on this one only = shown on the yearly card but not counted.
    /// </summary>
    public decimal?  WeightPercent  { get; set; }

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
    /// <summary>The subject's marks; in an exam with internal assessment, Internal + Written.</summary>
    public decimal? Marks       { get; set; }
    /// <summary>Exams with <see cref="Exam.InternalPercent"/>: the internal (FA) part, e.g. 9 of 20.</summary>
    public decimal? Internal    { get; set; }
    /// <summary>Exams with <see cref="Exam.InternalPercent"/>: the written paper, e.g. 47 of 80.</summary>
    public decimal? Written     { get; set; }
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

/// <summary>
/// A child's attendance typed on the marks sheet for one exam, e.g. present 90 of 100 working days (from the
/// start of the year up to the exam). Printed on the progress card instead of the daily attendance register's count.
/// </summary>
public class ExamAttendance
{
    public const int MaxDays = 366;

    public int      ExamId      { get; set; }
    public int      StudentId   { get; set; }
    public int      WorkingDays { get; set; }
    public int      PresentDays { get; set; }
    public string   EnteredBy   { get; set; } = string.Empty;
    public DateTime UpdatedAt   { get; set; } = DateTime.UtcNow;

    public Exam    Exam    { get; set; } = null!;
    public Student Student { get; set; } = null!;
}

/// <summary>
/// An exam's results shown to the parents of one class ("Publish to parents"). While the row exists the class's
/// marks, attendance and remarks for the exam can't be changed; unpublishing removes it.
/// </summary>
public class ExamPublication
{
    public int      ExamId          { get; set; }
    public int      ClassId         { get; set; }
    public DateTime PublishedAt     { get; set; } = DateTime.UtcNow;
    public string   PublishedByName { get; set; } = string.Empty;

    public Exam        Exam  { get; set; } = null!;
    public SchoolClass Class { get; set; } = null!;
}

/// <summary>
/// The office lets a child's parents see one exam's result although fees are due
/// (<see cref="CompanySettings.ResultsFeeRule"/>).
/// </summary>
public class ExamFeeWaiver
{
    public int      ExamId        { get; set; }
    public int      StudentId     { get; set; }
    public DateTime AllowedAt     { get; set; } = DateTime.UtcNow;
    public string   AllowedByName { get; set; } = string.Empty;

    public Exam    Exam    { get; set; } = null!;
    public Student Student { get; set; } = null!;
}

/// <summary>A co-curricular area graded with a letter instead of marks, e.g. "Art", "Sports", "Behaviour" (every class).</summary>
public class ExamArea
{
    public int    Id        { get; set; }
    public string Name      { get; set; } = string.Empty;
    public int    SortOrder { get; set; }
    public bool   IsActive  { get; set; } = true;
}

/// <summary>
/// A child's grade in a co-curricular area for one exam, e.g. "A+" (one of the school's
/// <see cref="CompanySettings.ExamAreaScale"/>). Not part of the total, GPA or rank.
/// </summary>
public class ExamAreaGrade
{
    public int      ExamId    { get; set; }
    public int      StudentId { get; set; }
    public int      AreaId    { get; set; }
    public string   Grade     { get; set; } = string.Empty;
    public string   EnteredBy { get; set; } = string.Empty;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    public Exam     Exam    { get; set; } = null!;
    public Student  Student { get; set; } = null!;
    public ExamArea Area    { get; set; } = null!;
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

/// <summary>
/// A hall ticket given to a child for an exam: generated once (Exams &amp; Subjects → Hall tickets), after
/// which the child leaves the "to issue" list; reprints keep the same code. The code (e.g. "T4K7Q2") is
/// printed on the ticket so the office can tell a genuine one.
/// </summary>
public class HallTicketIssue
{
    public int      Id            { get; set; }
    public int      ExamId        { get; set; }
    public int      StudentId     { get; set; }
    public string   Code          { get; set; } = string.Empty;
    public DateTime IssuedAt      { get; set; } = DateTime.UtcNow;
    public string   IssuedByName  { get; set; } = string.Empty;

    public Exam    Exam    { get; set; } = null!;
    public Student Student { get; set; } = null!;
}
