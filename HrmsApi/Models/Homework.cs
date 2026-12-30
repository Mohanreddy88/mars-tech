namespace HrmsApi.Models;

// ── Homework / diary (school features, switched on per school: CompanySettings.HomeworkEnabled) ──

/// <summary>
/// One subject's homework for one class on one day. The same homework given to several sections is one
/// row per class, so each can be changed or removed on its own. Parents of the class see it from its date.
/// </summary>
public class Homework
{
    public const int MaxFiles = 5;
    public const long MaxFileBytes = 10L * 1024 * 1024;

    public int       Id              { get; set; }
    public int       ClassId         { get; set; }
    /// <summary>School date it is given (<c>SchoolClock</c>); later dates are hidden from parents until then.</summary>
    public DateTime  Date            { get; set; }
    /// <summary>The subject's name as typed or picked ("Maths"); Malaysian schools have no subjects list.</summary>
    public string    Subject         { get; set; } = string.Empty;
    public string    Text            { get; set; } = string.Empty;
    public DateTime  DueDate         { get; set; }
    public int       CreatedByUserId { get; set; }
    public string    CreatedByName   { get; set; } = string.Empty;
    public DateTime  CreatedAt       { get; set; } = DateTime.UtcNow;
    public DateTime? UpdatedAt       { get; set; }
    /// <summary>When the class's parents were told (one notice per class for everything not told yet).</summary>
    public DateTime? NotifiedAt      { get; set; }

    public SchoolClass Class { get; set; } = null!;
    public List<HomeworkFile> Files { get; set; } = new();
    public List<HomeworkDone> Done  { get; set; } = new();
}

/// <summary>A photo or PDF attached to homework. The file lives on disk (media volume), not in the database.</summary>
public class HomeworkFile
{
    public int      Id          { get; set; }
    public int      HomeworkId  { get; set; }
    public string   FileName    { get; set; } = string.Empty;
    public string   ContentType { get; set; } = string.Empty;
    public long     SizeBytes   { get; set; }
    public string   StoragePath { get; set; } = string.Empty;
    public DateTime CreatedAt   { get; set; } = DateTime.UtcNow;

    public Homework Homework { get; set; } = null!;
}

/// <summary>A parent ticked the homework as done for their child (for the family's own use; staff don't see it).</summary>
public class HomeworkDone
{
    public int      HomeworkId { get; set; }
    public int      StudentId  { get; set; }
    public DateTime DoneAt     { get; set; } = DateTime.UtcNow;

    public Homework Homework { get; set; } = null!;
    public Student  Student  { get; set; } = null!;
}
