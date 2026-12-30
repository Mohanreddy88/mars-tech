using HrmsApi.Data;
using HrmsApi.Models;
using Microsoft.EntityFrameworkCore;

namespace HrmsApi.Services;

/// <summary>
/// Who may give homework and enter marks: the office and every teacher named on the class (any subject); teachers
/// who only take a subject in the class's timetable, for their own subjects there.
/// </summary>
public sealed class TeachingAccess
{
    private readonly SchoolViewer _me;
    /// <summary>Classes where the user only takes subjects → those subjects (names from the timetable).</summary>
    private readonly Dictionary<int, List<string>> _own;

    private TeachingAccess(SchoolViewer me, Dictionary<int, List<string>> own) { _me = me; _own = own; }

    public static async Task<TeachingAccess> LoadAsync(HrmsDbContext db, SchoolViewer me)
    {
        if (me.IsAdmin || me.IsParent || me.EmployeeId == null) return new(me, new());
        var today = SchoolClock.Today;
        var slots = await db.TimetableSlots.AsNoTracking()
            .Where(s => s.TeacherEmployeeId == me.EmployeeId && s.Class.IsActive && (s.RemovedOn == null || s.RemovedOn > today)
                        && !me.TeacherClassIds.Contains(s.ClassId))
            .Select(s => new { s.ClassId, s.Subject }).ToListAsync();
        return new(me, slots.GroupBy(s => s.ClassId).ToDictionary(g => g.Key,
            g => g.Select(s => s.Subject.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(s => s).ToList()));
    }

    /// <summary>May use the staff Homework / Marks pages at all.</summary>
    public bool Any => _me.IsAdmin || _me.IsTeacher || _own.Count > 0;
    /// <summary>Any subject of the class (office, teachers named on it).</summary>
    public bool Full(int classId) => _me.IsAdmin || _me.TeacherClassIds.Contains(classId);
    public bool CanSee(int classId) => Full(classId) || _own.ContainsKey(classId);
    public IReadOnlyList<string> OwnSubjects(int classId) => _own.TryGetValue(classId, out var s) ? s : Array.Empty<string>();
    public bool CanGive(int classId, string subject) =>
        Full(classId) || OwnSubjects(classId).Contains(subject.Trim(), StringComparer.OrdinalIgnoreCase);
    /// <summary>May enter an exam subject's marks (or a co-curricular area's grades): the timetable's name matches its name or code.</summary>
    public bool Enters(int classId, string name, string? code = null) =>
        Full(classId) || OwnSubjects(classId).Any(own => SubjectNames.Same(own, name) || SubjectNames.Same(own, code));
    /// <summary>The office changes any homework; a teacher their own, while they still teach it.</summary>
    public bool CanEdit(Homework h) => _me.IsAdmin || (h.CreatedByUserId == _me.UserId && CanGive(h.ClassId, h.Subject));
    /// <summary>Class ids a non-admin may see.</summary>
    public List<int> ClassIds => _me.TeacherClassIds.Concat(_own.Keys).Distinct().ToList();
}

/// <summary>
/// Compares a subject typed in the timetable with an exam subject: spaces, dots and capitals don't matter, and the
/// usual short forms are the same subject ("Maths" = "Mathematics"). Never a partial match, so nobody gets another
/// teacher's subject.
/// </summary>
public static class SubjectNames
{
    private static readonly Dictionary<string, string> Usual = new()
    {
        ["math"] = "mathematics", ["maths"] = "mathematics",
        ["social"] = "socialstudies", ["socialscience"] = "socialstudies",
        ["computer"] = "computers", ["computerscience"] = "computers",
        ["environmentalstudies"] = "evs", ["environmentalscience"] = "evs",
        ["pt"] = "physicaleducation", ["pe"] = "physicaleducation", ["pet"] = "physicaleducation",
        ["games"] = "sports", ["drawing"] = "art",
    };

    public static bool Same(string? a, string? b)
    {
        var x = Key(a);
        return x.Length > 0 && x == Key(b);
    }

    private static string Key(string? s)
    {
        var k = new string((s ?? "").Where(c => !char.IsWhiteSpace(c) && !char.IsPunctuation(c)).ToArray()).ToLowerInvariant();
        return Usual.GetValueOrDefault(k, k);
    }
}
