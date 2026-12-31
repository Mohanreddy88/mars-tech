using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Security.Claims;
using ClosedXML.Excel;
using HrmsApi.Data;
using HrmsApi.Hubs;
using HrmsApi.Models;
using HrmsApi.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace HrmsApi.Controllers;

/// <summary>
/// Exams and progress reports (India schools). Admins set up subjects (and which classes take them),
/// the exams of an academic year and the grade scale; admins and class teachers (their own classes)
/// enter marks and remarks and print results, progress cards and hall tickets. Subject teachers (timetable) enter the
/// marks of their own subjects only. Co-curricular grades, weights, copying a year: ExamsController.Structure.cs.
/// </summary>
[ApiController]
[Route("api/school/exams")]
[Authorize]
[RequiresSchoolFeatures]
[RequiresIndia]
[BranchAdminAllowed]   // school groups: branch admins use this (data limited to their branch)
public partial class ExamsController : ControllerBase
{
    private readonly HrmsDbContext _db;
    private readonly ICompanySettingsService _settings;
    private readonly IAuditService _audit;
    private readonly IMediaStore? _media;
    private readonly IPushService? _push;
    private readonly IChatNotifier? _live;

    public ExamsController(HrmsDbContext db, ICompanySettingsService settings, IAuditService audit, IMediaStore? media = null,
        IPushService? push = null, IChatNotifier? live = null)
    {
        _db = db; _settings = settings; _audit = audit; _media = media; _push = push; _live = live;
    }

    // ── Setup (admin) ───────────────────────────────────────────────

    /// <summary>GET /api/school/exams/setup — subjects (with their classes), classes, the current year's exams, the grade scale.</summary>
    [HttpGet("setup")]
    [Authorize(Roles = UserAccess.Admin)]
    public async Task<IActionResult> Setup()
    {
        var year = await _db.AcademicYears.AsNoTracking().FirstOrDefaultAsync(y => y.IsCurrent);
        return Ok(new
        {
            currentYear = year == null ? null : new { year.Id, year.Name },
            subjects = await _db.Subjects.AsNoTracking().OrderBy(s => s.SortOrder).ThenBy(s => s.Name)
                .Select(s => new { s.Id, s.Name, s.Code, s.SortOrder, s.IsActive, s.MaxPercent, s.CountsInTotal,
                    classIds = s.Classes.Select(c => c.ClassId).ToList() }).ToListAsync(),
            passPercent = (await _settings.GetAsync()).ExamPassPercent,
            classes = await ClassListAsync(),
            exams = year == null ? new List<ExamDto>() : await ExamsOfYearAsync(year.Id),
            grades = (await ExamResults.ScaleAsync(_db)).Select(b => new { b.Grade, b.MinPercent, b.GradePoint, b.Remark }),
            standardSubjects = ExamResults.StandardSubjects,
            areas = await _db.ExamAreas.AsNoTracking().OrderBy(a => a.SortOrder).ThenBy(a => a.Id).Select(a => new { a.Id, a.Name, a.IsActive }).ToListAsync(),
            areaScale = ExamResults.AreaScale(await _settings.GetAsync()),
            standardAreas = ExamResults.StandardAreas,
            copyFrom = year == null ? null : await CopyableAsync(year)
        });
    }

    [HttpPost("subjects")]
    [HeadOfficeOnly]   // shared by every branch
    [Authorize(Roles = UserAccess.Admin)]
    public async Task<IActionResult> CreateSubject([FromBody] SubjectRequest req)
    {
        var error = await ValidateSubjectAsync(req, null);
        if (error != null) return BadRequest(error);
        var s = new Subject { SortOrder = (await _db.Subjects.MaxAsync(x => (int?)x.SortOrder) ?? 0) + 1 };
        ApplySubject(s, req);
        _db.Subjects.Add(s);
        await _db.SaveChangesAsync();
        await SetSubjectClassesAsync(s.Id, req.ClassIds);
        await Audit("Created", "Subject", s.Id.ToString(), $"Added subject {s.Name}");
        return Ok(new { s.Id });
    }

    [HttpPut("subjects/{id:int}")]
    [HeadOfficeOnly]   // shared by every branch
    [Authorize(Roles = UserAccess.Admin)]
    public async Task<IActionResult> UpdateSubject(int id, [FromBody] SubjectRequest req)
    {
        var s = await _db.Subjects.FindAsync(id) ?? throw new KeyNotFoundException("Subject not found.");
        var error = await ValidateSubjectAsync(req, id);
        if (error != null) return BadRequest(error);
        ApplySubject(s, req);
        if (req.SortOrder != null) s.SortOrder = req.SortOrder.Value;
        await _db.SaveChangesAsync();
        await SetSubjectClassesAsync(id, req.ClassIds);
        await Audit("Updated", "Subject", id.ToString(), $"Updated subject {s.Name}");
        return Ok(new { s.Id });
    }

    /// <summary>DELETE /api/school/exams/subjects/{id} — only a subject without marks (otherwise mark it inactive).</summary>
    [HttpDelete("subjects/{id:int}")]
    [HeadOfficeOnly]   // shared by every branch
    [Authorize(Roles = UserAccess.Admin)]
    public async Task<IActionResult> DeleteSubject(int id)
    {
        var s = await _db.Subjects.FindAsync(id) ?? throw new KeyNotFoundException("Subject not found.");
        if (await _db.ExamMarks.AnyAsync(m => m.SubjectId == id))
            return BadRequest(new { message = $"{s.Name} has marks entered. Mark it inactive instead, so the results are kept." });
        _db.ExamSchedules.RemoveRange(await _db.ExamSchedules.IgnoreQueryFilters().Where(x => x.SubjectId == id).ToListAsync());
        _db.Subjects.Remove(s);
        await _db.SaveChangesAsync();
        await Audit("Deleted", "Subject", id.ToString(), $"Deleted subject {s.Name}");
        return NoContent();
    }

    /// <summary>POST /api/school/exams/subjects/standard — adds the usual subjects (names already there are skipped), for every active class.</summary>
    [HttpPost("subjects/standard")]
    [HeadOfficeOnly]   // shared by every branch
    [Authorize(Roles = UserAccess.Admin)]
    public async Task<IActionResult> StandardSubjects([FromBody] StandardSubjectsRequest req)
    {
        var names = (req.Names ?? new()).Where(n => ExamResults.StandardSubjects.Contains(n)).Distinct().ToList();
        if (names.Count == 0) return BadRequest(new { message = "Choose at least one subject." });
        var existing = (await _db.Subjects.Select(s => s.Name).ToListAsync()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var classIds = await _db.SchoolClasses.Where(c => c.IsActive).Select(c => c.Id).ToListAsync();
        var order = (await _db.Subjects.MaxAsync(x => (int?)x.SortOrder) ?? 0) + 1;
        var added = 0;
        foreach (var name in names.Where(n => !existing.Contains(n)).OrderBy(n => Array.IndexOf(ExamResults.StandardSubjects, n)))
        {
            var s = new Subject { Name = name, Code = name.Length <= 4 ? name.ToUpperInvariant() : name[..3].ToUpperInvariant(), SortOrder = order++ };
            foreach (var c in classIds) s.Classes.Add(new ClassSubject { ClassId = c });
            _db.Subjects.Add(s);
            added++;
        }
        await _db.SaveChangesAsync();
        if (added > 0) await Audit("Created", "Subject", "0", $"Added {added} standard subject(s)");
        return Ok(new { added, skipped = names.Count - added });
    }

    private async Task<object?> ValidateSubjectAsync(SubjectRequest req, int? id)
    {
        var name = (req.Name ?? "").Trim();
        if (name.Length == 0) return new { message = "Enter the subject's name.", field = "name" };
        if (await _db.Subjects.AnyAsync(s => s.Id != (id ?? 0) && s.Name.ToLower() == name.ToLower()))
            return new { message = $"There is already a subject called {name}.", field = "name" };
        if (req.MaxPercent is < 10 or > 100) return new { message = "A subject is marked out of 10% to 100% of the exam's maximum.", field = "maxPercent" };
        if (id != null && req.MaxPercent != null)
        {
            // Making a subject a half paper must not leave marks above its new maximum
            var current = await _db.Subjects.AsNoTracking().Where(s => s.Id == id).Select(s => s.MaxPercent).FirstAsync();
            if (req.MaxPercent < current)
            {
                var over = await _db.ExamMarks.Where(m => m.SubjectId == id && m.Marks != null)
                    .AnyAsync(m => m.Marks > m.Exam.MaxMarks * req.MaxPercent.Value / 100m);
                if (over) return new { message = "Marks above the new maximum are already entered for this subject. Correct them first.", field = "maxPercent" };
            }
        }
        if (req.ClassIds is { Count: > 0 } && await _db.SchoolClasses.CountAsync(c => req.ClassIds.Contains(c.Id)) != req.ClassIds.Distinct().Count())
            return new { message = "One of the classes no longer exists. Reload the page.", field = "classIds" };
        return null;
    }

    private static void ApplySubject(Subject s, SubjectRequest req)
    {
        s.Name = req.Name!.Trim();
        s.Code = string.IsNullOrWhiteSpace(req.Code) ? null : req.Code.Trim().ToUpperInvariant();
        s.IsActive = req.IsActive;
        if (req.MaxPercent != null) s.MaxPercent = req.MaxPercent.Value;
        if (req.CountsInTotal != null) s.CountsInTotal = req.CountsInTotal.Value;
    }

    /// <summary>The subject is taken by exactly these classes; null = unchanged.</summary>
    private async Task SetSubjectClassesAsync(int subjectId, List<int>? classIds)
    {
        if (classIds == null) return;
        var wanted = classIds.ToHashSet();
        var links = await _db.ClassSubjects.Where(x => x.SubjectId == subjectId).ToListAsync();
        _db.ClassSubjects.RemoveRange(links.Where(l => !wanted.Contains(l.ClassId)));
        _db.ExamSchedules.RemoveRange(await _db.ExamSchedules.Where(x => x.SubjectId == subjectId && !wanted.Contains(x.ClassId)).ToListAsync());
        foreach (var c in wanted.Where(w => links.All(l => l.ClassId != w)))
            _db.ClassSubjects.Add(new ClassSubject { ClassId = c, SubjectId = subjectId });
        await _db.SaveChangesAsync();
    }

    // ── Exams (admin) ───────────────────────────────────────────────

    [HttpPost]
    [HeadOfficeOnly]   // shared by every branch
    [Authorize(Roles = UserAccess.Admin)]
    public async Task<IActionResult> CreateExam([FromBody] ExamRequest req)
    {
        var year = await _db.AcademicYears.FirstOrDefaultAsync(y => y.IsCurrent);
        if (year == null) return BadRequest(new { message = "Add the academic year first (Academic Year in the menu)." });
        var error = await ValidateExamAsync(req, null, year.Id);
        if (error != null) return BadRequest(error);
        var e = new Exam { AcademicYearId = year.Id, SortOrder = (await _db.Exams.Where(x => x.AcademicYearId == year.Id).MaxAsync(x => (int?)x.SortOrder) ?? 0) + 1 };
        ApplyExam(e, req);
        _db.Exams.Add(e);
        await _db.SaveChangesAsync();
        await SetExamClassesAsync(e.Id, req.ClassIds);
        await Audit("Created", "Exam", e.Id.ToString(), $"Added exam {e.Name} ({year.Name})");
        return Ok(new { e.Id });
    }

    [HttpPut("{id:int}")]
    [HeadOfficeOnly]   // shared by every branch
    [Authorize(Roles = UserAccess.Admin)]
    public async Task<IActionResult> UpdateExam(int id, [FromBody] ExamRequest req)
    {
        var e = await _db.Exams.FindAsync(id) ?? throw new KeyNotFoundException("Exam not found.");
        var error = await ValidateExamAsync(req, id, e.AcademicYearId);
        if (error != null) return BadRequest(error);
        // Lowering the maximum below marks already entered would make them wrong
        var over = await _db.ExamMarks.Where(m => m.ExamId == id && m.Marks != null)
            .AnyAsync(m => m.Marks > req.MaxMarks * m.Subject.MaxPercent / 100m);
        if (over)
            return BadRequest(new { message = "Some marks already entered are above this maximum. The maximum can't be lower.", field = "maxMarks" });
        if (await _db.ExamMarks.AnyAsync(m => m.ExamId == id && m.Internal != null) && (req.InternalPercent ?? e.InternalPercent) != e.InternalPercent)
            return BadRequest(new { message = "Internal marks are already entered, so the internal % can't change.", field = "internalPercent" });
        ApplyExam(e, req);
        e.IsLocked = req.IsLocked;
        await _db.SaveChangesAsync();
        await SetExamClassesAsync(id, req.ClassIds);
        await Audit("Updated", "Exam", id.ToString(), $"Updated exam {e.Name}{(e.IsLocked ? " (locked)" : "")}");
        return Ok(new { e.Id });
    }

    /// <summary>DELETE /api/school/exams/{id} — only an exam without marks.</summary>
    [HttpDelete("{id:int}")]
    [HeadOfficeOnly]   // shared by every branch
    [Authorize(Roles = UserAccess.Admin)]
    public async Task<IActionResult> DeleteExam(int id)
    {
        var e = await _db.Exams.FindAsync(id) ?? throw new KeyNotFoundException("Exam not found.");
        if (await _db.ExamMarks.AnyAsync(m => m.ExamId == id))
            return BadRequest(new { message = $"{e.Name} has marks entered, so it can't be deleted." });
        _db.Exams.Remove(e);
        await _db.SaveChangesAsync();
        await Audit("Deleted", "Exam", id.ToString(), $"Deleted exam {e.Name}");
        return NoContent();
    }

    /// <summary>POST /api/school/exams/standard — FA-1 … FA-4 and SA-1, SA-2 for the current year, for every class that has subjects.</summary>
    [HttpPost("standard")]
    [HeadOfficeOnly]   // shared by every branch
    [Authorize(Roles = UserAccess.Admin)]
    public async Task<IActionResult> StandardExams()
    {
        var year = await _db.AcademicYears.FirstOrDefaultAsync(y => y.IsCurrent);
        if (year == null) return BadRequest(new { message = "Add the academic year first (Academic Year in the menu)." });
        var classIds = await _db.ClassSubjects.Where(cs => cs.Class.IsActive).Select(cs => cs.ClassId).Distinct().ToListAsync();
        if (classIds.Count == 0) return BadRequest(new { message = "Add the subjects of the classes first." });
        var existing = (await _db.Exams.Where(e => e.AcademicYearId == year.Id).Select(e => e.Name).ToListAsync()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var order = (await _db.Exams.Where(x => x.AcademicYearId == year.Id).MaxAsync(x => (int?)x.SortOrder) ?? 0) + 1;
        var added = 0;
        foreach (var (name, kind, max) in ExamResults.StandardExams.Where(x => !existing.Contains(x.name)))
        {
            var e = new Exam { AcademicYearId = year.Id, Name = name, Kind = kind, MaxMarks = max, SortOrder = order++,
                InternalPercent = kind == Exam.Summative ? 20 : 0 };
            foreach (var c in classIds) e.Classes.Add(new ExamClass { ClassId = c });
            _db.Exams.Add(e);
            added++;
        }
        await _db.SaveChangesAsync();
        if (added > 0) await Audit("Created", "Exam", "0", $"Added {added} standard exam(s) for {year.Name}");
        return Ok(new { added });
    }

    private async Task<object?> ValidateExamAsync(ExamRequest req, int? id, int yearId)
    {
        var name = (req.Name ?? "").Trim();
        if (name.Length == 0) return new { message = "Enter the exam's name, e.g. FA-1.", field = "name" };
        if (await _db.Exams.AnyAsync(e => e.Id != (id ?? 0) && e.AcademicYearId == yearId && e.Name.ToLower() == name.ToLower()))
            return new { message = $"There is already an exam called {name} this year.", field = "name" };
        if (!Exam.Kinds.Contains(req.Kind)) return new { message = "Choose formative, summative or other.", field = "kind" };
        if (req.MaxMarks is <= 0 or > 1000) return new { message = "Maximum marks must be between 1 and 1000.", field = "maxMarks" };
        if (req.InternalPercent is < 0 or > 50) return new { message = "Internal assessment is 0% to 50% of the marks (usually 20%).", field = "internalPercent" };
        if (req.StartDate != null && req.EndDate != null && req.EndDate < req.StartDate)
            return new { message = "The last day can't be before the first day.", field = "endDate" };
        if (req.ClassIds == null || req.ClassIds.Count == 0) return new { message = "Choose the classes that sit this exam.", field = "classIds" };
        if (await _db.SchoolClasses.CountAsync(c => req.ClassIds.Contains(c.Id)) != req.ClassIds.Distinct().Count())
            return new { message = "One of the classes no longer exists. Reload the page.", field = "classIds" };
        if (!TryTime(req.ReportingTime, out _)) return new { message = "Enter the reporting time as hh:mm, e.g. 08:30.", field = "reportingTime" };
        if (req.Centre?.Trim().Length > 120) return new { message = "The exam centre can have up to 120 characters.", field = "centre" };
        if (req.Instructions?.Trim().Length > 1500) return new { message = "The instructions can have up to 1500 characters.", field = "instructions" };
        // Papers already on the date sheet must stay inside the exam's days
        if (id != null && (req.StartDate != null || req.EndDate != null))
        {
            var from = req.StartDate?.Date ?? DateTime.MinValue;
            var to = req.EndDate?.Date ?? DateTime.MaxValue;
            if (await _db.ExamSchedules.AnyAsync(x => x.ExamId == id && (x.Date < from || x.Date > to)))
                return new { message = "Some papers on the date sheet fall outside these days. Change the date sheet first.", field = "startDate" };
        }
        return null;
    }

    private static void ApplyExam(Exam e, ExamRequest req)
    {
        e.Name = req.Name!.Trim();
        e.Kind = req.Kind;
        e.MaxMarks = req.MaxMarks;
        // Summative exams: 20% internal (FA) + 80% written unless the school says otherwise
        e.InternalPercent = req.InternalPercent ?? (e.Id == 0 && req.Kind == Exam.Summative ? 20 : e.InternalPercent);
        e.StartDate = req.StartDate?.Date;
        e.EndDate = req.EndDate?.Date;
        e.Centre = string.IsNullOrWhiteSpace(req.Centre) ? null : req.Centre.Trim();
        TryTime(req.ReportingTime, out var reporting);
        e.ReportingTime = reporting;
        e.Instructions = string.IsNullOrWhiteSpace(req.Instructions) ? null : req.Instructions.Trim().Replace("\r\n", "\n");
    }

    /// <summary>"HH:mm" → time of day; empty is fine (null). False only for text that isn't a time.</summary>
    private static bool TryTime(string? text, out TimeSpan? time)
    {
        time = null;
        if (string.IsNullOrWhiteSpace(text)) return true;
        if (!TimeOnly.TryParseExact(text.Trim(), "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var t)) return false;
        time = t.ToTimeSpan();
        return true;
    }

    private static string? Hm(TimeSpan? t) => t == null ? null : TimeOnly.FromTimeSpan(t.Value).ToString("HH:mm", CultureInfo.InvariantCulture);

    private async Task SetExamClassesAsync(int examId, List<int>? classIds)
    {
        if (classIds == null) return;
        var wanted = classIds.ToHashSet();
        var links = await _db.ExamClasses.Where(x => x.ExamId == examId).ToListAsync();
        _db.ExamClasses.RemoveRange(links.Where(l => !wanted.Contains(l.ClassId)));
        _db.ExamPublications.RemoveRange(await _db.ExamPublications.Where(x => x.ExamId == examId && !wanted.Contains(x.ClassId)).ToListAsync());
        _db.ExamSchedules.RemoveRange(await _db.ExamSchedules.Where(x => x.ExamId == examId && !wanted.Contains(x.ClassId)).ToListAsync());
        foreach (var c in wanted.Where(w => links.All(l => l.ClassId != w)))
            _db.ExamClasses.Add(new ExamClass { ExamId = examId, ClassId = c });
        await _db.SaveChangesAsync();
    }

    // ── Grade scale (admin) ─────────────────────────────────────────

    /// <summary>PUT /api/school/exams/grades — replaces the grade scale (e.g. A1 from 91% = 10 points …).</summary>
    [HttpPut("grades")]
    [HeadOfficeOnly]   // shared by every branch
    [Authorize(Roles = UserAccess.Admin)]
    public async Task<IActionResult> SaveGrades([FromBody] List<GradeBandRequest> req)
    {
        var rows = req.Select(r => new { grade = (r.Grade ?? "").Trim().ToUpperInvariant(), r.MinPercent, r.GradePoint, remark = string.IsNullOrWhiteSpace(r.Remark) ? null : r.Remark.Trim() }).ToList();
        if (rows.Count == 0) return BadRequest(new { message = "Add at least one grade." });
        if (rows.Any(r => r.grade.Length is 0 or > 5)) return BadRequest(new { message = "Each grade needs a short name, e.g. A1." });
        if (rows.Any(r => r.MinPercent is < 0 or > 100)) return BadRequest(new { message = "Percentages are between 0 and 100." });
        if (rows.Any(r => r.GradePoint is < 0 or > 100)) return BadRequest(new { message = "Grade points are between 0 and 100." });
        if (rows.Select(r => r.grade).Distinct().Count() != rows.Count || rows.Select(r => r.MinPercent).Distinct().Count() != rows.Count)
            return BadRequest(new { message = "Each grade and each starting percentage can appear only once." });
        if (!rows.Any(r => r.MinPercent == 0)) return BadRequest(new { message = "The lowest grade must start at 0%." });
        if (rows.Any(r => r.remark?.Length > 40)) return BadRequest(new { message = "A remark can have up to 40 characters." });

        _db.GradeBands.RemoveRange(await _db.GradeBands.ToListAsync());
        _db.GradeBands.AddRange(rows.Select(r => new GradeBand { Grade = r.grade, MinPercent = r.MinPercent, GradePoint = r.GradePoint, Remark = r.remark }));
        await _db.SaveChangesAsync();
        await Audit("Updated", "GradeBand", "0", $"Grade scale: {string.Join(", ", rows.OrderByDescending(r => r.MinPercent).Select(r => $"{r.grade} {r.MinPercent:0.##}%+"))}");
        return Ok();
    }

    // ── Marks entry (admin, class teacher; subject teachers: their own subjects) ──────────────────────────

    /// <summary>GET /api/school/exams/mine — the exams, classes and subjects this login may enter marks for.</summary>
    [HttpGet("mine")]
    public async Task<IActionResult> Mine()
    {
        var me = await SchoolViewer.LoadAsync(_db, User);
        if (me == null || me.IsParent) return Forbid();
        var access = await TeachingAccess.LoadAsync(_db, me);
        if (!access.Any) return Forbid();
        var year = await _db.AcademicYears.AsNoTracking().FirstOrDefaultAsync(y => y.IsCurrent);
        var mine = (await ClassListAsync()).Where(c => access.CanSee(c.Id)).ToList();
        var mineIds = mine.Select(c => c.Id).ToList();
        var subjects = (await _db.ClassSubjects.AsNoTracking().Where(cs => mineIds.Contains(cs.ClassId) && cs.Subject.IsActive)
                .OrderBy(cs => cs.Subject.SortOrder).ThenBy(cs => cs.Subject.Name)
                .Select(cs => new { cs.ClassId, cs.SubjectId, cs.Subject.Name, cs.Subject.Code, cs.Subject.MaxPercent, cs.Subject.CountsInTotal }).ToListAsync())
            .Where(s => access.Enters(s.ClassId, s.Name, s.Code)).ToList();
        var areas = await _db.ExamAreas.AsNoTracking().Where(a => a.IsActive).Select(a => a.Name).ToListAsync();
        // full = every subject, results and cards (office, teachers named on the class); areas = may give co-curricular grades
        var classes = mine.Select(c => new { c.Id, c.Name, c.Children, full = access.Full(c.Id), areas = areas.Any(a => access.Enters(c.Id, a)) })
            .Where(c => c.full || c.areas || subjects.Any(s => s.ClassId == c.Id)).ToList();
        var ids = classes.Select(c => c.Id).ToList();
        return Ok(new
        {
            currentYear = year == null ? null : new { year.Id, year.Name },
            isAdmin = me.IsAdmin,
            classes,
            exams = year == null ? new List<ExamDto>() : (await ExamsOfYearAsync(year.Id)).Where(e => e.ClassIds.Any(ids.Contains)).ToList(),
            subjects,
            // Timetable subjects of a subject teacher that no exam subject or area is called: the office must use the same name
            unmatched = mine.SelectMany(c => access.OwnSubjects(c.Id).Where(own =>
                    !areas.Any(a => SubjectNames.Same(own, a))
                    && !subjects.Any(s => s.ClassId == c.Id && (SubjectNames.Same(own, s.Name) || SubjectNames.Same(own, s.Code))))
                .Select(own => $"{own} ({c.Name})")).ToList()
        });
    }

    /// <summary>GET /api/school/exams/{examId}/marks?classId=&amp;subjectId= — the class's children with their marks in the subject.</summary>
    [HttpGet("{examId:int}/marks")]
    public async Task<IActionResult> GetMarks(int examId, [FromQuery] int classId, [FromQuery] int subjectId)
    {
        var (exam, access, problem) = await CheckEntryAsync(examId, classId);
        if (problem != null) return problem;
        if (!await _db.ClassSubjects.AnyAsync(cs => cs.ClassId == classId && cs.SubjectId == subjectId))
            return BadRequest(new { message = "This class doesn't take that subject." });
        if (!await EntersAsync(access!, classId, subjectId)) return Forbid();
        var students = await StudentsOfClassAsync(classId);
        var ids = students.Select(s => s.id).ToList();
        var marks = await _db.ExamMarks.AsNoTracking().Where(m => m.ExamId == examId && m.SubjectId == subjectId && ids.Contains(m.StudentId)).ToListAsync();
        var subject = await _db.Subjects.AsNoTracking().FirstAsync(x => x.Id == subjectId);
        var photoVersions = await PhotoVersionsAsync(ids);
        return Ok(new
        {
            // maxMarks: this subject's maximum (a half paper is out of half the exam's)
            exam = new { exam!.Id, exam.Name, MaxMarks = subject.MaxIn(exam), exam.IsLocked, isPublished = await IsPublishedAsync(examId, classId) },
            students = students.Select(s =>
            {
                var m = marks.FirstOrDefault(x => x.StudentId == s.id);
                return new { s.id, s.name, s.admissionNo, s.roll, s.gender, photoUpdatedAt = photoVersions.GetValueOrDefault(s.id),
                    marks = m?.Marks, absent = m?.IsAbsent ?? false, enteredBy = m?.EnteredBy };
            })
        });
    }

    /// <summary>PUT /api/school/exams/{examId}/marks — saves a subject's marks for the class (empty = not entered).</summary>
    [HttpPut("{examId:int}/marks")]
    public async Task<IActionResult> SaveMarks(int examId, [FromBody] MarksRequest req)
    {
        var (exam, access, problem) = await CheckEntryAsync(examId, req.ClassId);
        if (problem != null) return problem;
        if (exam!.IsLocked) return BadRequest(new { message = $"{exam.Name} is locked: results are final. Ask the office to unlock it." });
        if (await IsPublishedAsync(examId, req.ClassId)) return BadRequest(new { message = PublishedMessage(exam!) });
        if (!await _db.ClassSubjects.AnyAsync(cs => cs.ClassId == req.ClassId && cs.SubjectId == req.SubjectId))
            return BadRequest(new { message = "This class doesn't take that subject." });
        if (!await EntersAsync(access!, req.ClassId, req.SubjectId)) return Forbid();

        var rows = req.Rows ?? new();
        var classIds = (await StudentsOfClassAsync(req.ClassId)).Select(s => s.id).ToHashSet();
        if (rows.Any(r => !classIds.Contains(r.StudentId))) return BadRequest(new { message = "One of the children is not in this class. Reload the page." });
        var subjectMax = (await _db.Subjects.AsNoTracking().FirstAsync(x => x.Id == req.SubjectId)).MaxIn(exam);
        var bad = rows.FirstOrDefault(r => !r.Absent && r.Marks is { } m && (m < 0 || m > subjectMax || decimal.Round(m, 2) != m));
        if (bad != null) return BadRequest(new { message = $"Marks must be between 0 and {subjectMax:0.##} (up to 2 decimals).", studentId = bad.StudentId });

        var by = (await SchoolViewer.LoadAsync(_db, User))?.Name ?? User.Identity?.Name ?? "unknown";
        var existing = await _db.ExamMarks.Where(m => m.ExamId == examId && m.SubjectId == req.SubjectId && classIds.Contains(m.StudentId)).ToListAsync();
        var changed = 0;
        foreach (var r in rows.DistinctBy(r => r.StudentId))
        {
            var row = existing.FirstOrDefault(m => m.StudentId == r.StudentId);
            var marks = r.Absent ? null : r.Marks;
            if (marks == null && !r.Absent)
            {
                if (row != null) { _db.ExamMarks.Remove(row); changed++; }
                continue;
            }
            if (row == null)
            {
                _db.ExamMarks.Add(new ExamMark { ExamId = examId, StudentId = r.StudentId, SubjectId = req.SubjectId, Marks = marks, IsAbsent = r.Absent, EnteredBy = by });
                changed++;
            }
            else if (row.Marks != marks || row.IsAbsent != r.Absent)
            {
                // A total typed here replaces the internal / written parts (entered on the whole-class sheet)
                row.Marks = marks; row.IsAbsent = r.Absent; row.EnteredBy = by; row.UpdatedAt = DateTime.UtcNow;
                row.Internal = null; row.Written = null;
                changed++;
            }
        }
        await _db.SaveChangesAsync();
        if (changed > 0)
        {
            var subject = await _db.Subjects.Where(s => s.Id == req.SubjectId).Select(s => s.Name).FirstAsync();
            var cls = await _db.SchoolClasses.Where(c => c.Id == req.ClassId).Select(c => c.Name).FirstAsync();
            await Audit("Updated", "ExamMark", examId.ToString(), $"{exam.Name} {subject} marks of {cls}: {changed} change(s)");
        }
        return Ok(new { changed });
    }

    /// <summary>
    /// GET /api/school/exams/{examId}/marks/grid?classId= — the whole class at once: every child with every
    /// subject's marks (internal + written in a summative with internal assessment, and the internal marks
    /// suggested from the term's FA exams), each subject's maximum, the pass mark and the grade scale.
    /// </summary>
    [HttpGet("{examId:int}/marks/grid")]
    public async Task<IActionResult> GetGrid(int examId, [FromQuery] int classId)
    {
        var (exam, access, problem) = await CheckEntryAsync(examId, classId);
        if (problem != null) return problem;
        // Subject teachers: only their own subjects (and no attendance)
        var full = access!.Full(classId);
        var subjects = (await SubjectsOfClassAsync(classId)).Where(s => access.Enters(classId, s.Name, s.Code)).ToList();
        var students = await StudentsOfClassAsync(classId);
        var ids = students.Select(s => s.id).ToList();

        // Summative with internal assessment: the FA exams of the term feed the suggested internal marks
        var formatives = new List<Exam>();
        if (exam!.InternalPercent > 0)
        {
            var year = await _db.Exams.AsNoTracking().Where(e => e.AcademicYearId == exam.AcademicYearId && e.Classes.Any(c => c.ClassId == classId)).ToListAsync();
            formatives = ExamResults.FormativesFor(exam, year);
        }
        var examIds = formatives.Select(f => f.Id).Append(examId).ToList();
        var marks = await _db.ExamMarks.AsNoTracking().Where(m => examIds.Contains(m.ExamId) && ids.Contains(m.StudentId)).ToListAsync();

        // Attendance for the progress card: what was typed, and the daily register's count (used while nothing is typed)
        var attendance = await _db.ExamAttendances.AsNoTracking().Where(a => a.ExamId == examId && ids.Contains(a.StudentId)).ToDictionaryAsync(a => a.StudentId);
        var examYear = await _db.AcademicYears.AsNoTracking().FirstOrDefaultAsync(y => y.Id == exam.AcademicYearId);
        var register = examYear == null ? new() : await ExamResults.RegisterAttendanceAsync(_db, ids, examYear, new[] { exam });

        var photoVersions = await PhotoVersionsAsync(students.Select(st => st.id).ToList());
        return Ok(new
        {
            exam = new { exam.Id, exam.Name, exam.Kind, exam.MaxMarks, exam.IsLocked, isPublished = await IsPublishedAsync(examId, classId), exam.InternalPercent },
            full,
            internalFrom = formatives.Select(f => f.Name),
            passPercent = (await _settings.GetAsync()).ExamPassPercent,
            subjects = subjects.Select(s => new
            {
                s.Id, s.Name, s.Code, s.CountsInTotal, maxMarks = s.MaxIn(exam),
                internalMax = ExamResults.InternalMax(exam, s), writtenMax = s.MaxIn(exam) - ExamResults.InternalMax(exam, s)
            }),
            grades = (await ExamResults.ScaleAsync(_db)).Select(b => new { b.Grade, b.MinPercent, b.GradePoint, b.Remark }),
            students = students.Select(st => new
            {
                st.id, st.name, st.admissionNo, st.roll, st.gender,
                photoUpdatedAt = photoVersions.GetValueOrDefault(st.id),
                workingDays = attendance.GetValueOrDefault(st.id)?.WorkingDays, presentDays = attendance.GetValueOrDefault(st.id)?.PresentDays,
                registerWorkingDays = register.GetValueOrDefault(st.id)?.WorkingDays ?? 0, registerPresentDays = register.GetValueOrDefault(st.id)?.PresentDays ?? 0,
                cells = subjects.Select(sub =>
                {
                    var m = marks.FirstOrDefault(x => x.ExamId == examId && x.StudentId == st.id && x.SubjectId == sub.Id);
                    return new
                    {
                        subjectId = sub.Id, marks = m?.Marks, @internal = m?.Internal, written = m?.Written, absent = m?.IsAbsent ?? false,
                        suggestedInternal = exam.InternalPercent > 0 ? ExamResults.SuggestedInternal(exam, sub, formatives, marks, st.id) : null
                    };
                })
            })
        });
    }

    /// <summary>
    /// PUT /api/school/exams/{examId}/marks/grid { classId, cells } — saves the cells sent (any children, any
    /// subjects of the class). A cell: marks, or internal + written in an exam with internal assessment, or
    /// absent; nothing = not entered (removed). attendance: working days and days present per child, for the
    /// progress card; both empty = removed (the card then counts from the daily register).
    /// </summary>
    [HttpPut("{examId:int}/marks/grid")]
    public async Task<IActionResult> SaveGrid(int examId, [FromBody] GridMarksRequest req)
    {
        var (exam, access, problem) = await CheckEntryAsync(examId, req.ClassId);
        if (problem != null) return problem;
        if (exam!.IsLocked) return BadRequest(new { message = $"{exam.Name} is locked: results are final. Ask the office to unlock it." });
        if (await IsPublishedAsync(examId, req.ClassId)) return BadRequest(new { message = PublishedMessage(exam!) });
        var cells = (req.Cells ?? new()).DistinctBy(c => (c.StudentId, c.SubjectId)).ToList();
        if (cells.Count > 5000) return BadRequest(new { message = "Too many marks at once." });

        var subjects = (await SubjectsOfClassAsync(req.ClassId)).ToDictionary(s => s.Id);
        // Subject teachers: their own subjects only, and not the attendance
        if (!access!.Full(req.ClassId) && (req.Attendance is { Count: > 0 }
                || cells.Any(c => subjects.TryGetValue(c.SubjectId, out var x) && !access.Enters(req.ClassId, x.Name, x.Code)))) return Forbid();
        var classIds = (await StudentsOfClassAsync(req.ClassId)).Select(s => s.id).ToHashSet();
        if (cells.Any(c => !classIds.Contains(c.StudentId))) return BadRequest(new { message = "One of the children is not in this class. Reload the page." });
        var days = (req.Attendance ?? new()).DistinctBy(a => a.StudentId).ToList();
        if (days.Any(a => !classIds.Contains(a.StudentId))) return BadRequest(new { message = "One of the children is not in this class. Reload the page." });
        foreach (var a in days.Where(a => a.WorkingDays != null || a.PresentDays != null))
        {
            if (a.WorkingDays is not (>= 1 and <= ExamAttendance.MaxDays) || a.PresentDays is not >= 0)
                return BadRequest(new { message = $"Attendance: enter both the working days (1 to {ExamAttendance.MaxDays}) and the days present.", a.StudentId });
            if (a.PresentDays > a.WorkingDays)
                return BadRequest(new { message = "Attendance: the days present can't be more than the working days.", a.StudentId });
        }
        if (cells.Any(c => !subjects.ContainsKey(c.SubjectId))) return BadRequest(new { message = "This class doesn't take one of the subjects. Reload the page." });

        static bool Bad(decimal? v, decimal max) => v is { } x && (x < 0 || x > max || decimal.Round(x, 2) != x);
        var split = exam.InternalPercent > 0;
        foreach (var c in cells.Where(c => !c.Absent))
        {
            var sub = subjects[c.SubjectId];
            var max = sub.MaxIn(exam);
            if (split)
            {
                var im = ExamResults.InternalMax(exam, sub);
                if (Bad(c.Internal, im)) return BadRequest(new { message = $"{sub.Name}: internal marks are 0 to {im:0.##}.", c.StudentId, c.SubjectId });
                if (Bad(c.Written, max - im)) return BadRequest(new { message = $"{sub.Name}: written marks are 0 to {max - im:0.##}.", c.StudentId, c.SubjectId });
            }
            else if (Bad(c.Marks, max)) return BadRequest(new { message = $"{sub.Name}: marks are 0 to {max:0.##}.", c.StudentId, c.SubjectId });
        }

        var by = (await SchoolViewer.LoadAsync(_db, User))?.Name ?? User.Identity?.Name ?? "unknown";
        var studentIds = cells.Select(c => c.StudentId).Distinct().ToList();
        var existing = await _db.ExamMarks.Where(m => m.ExamId == examId && studentIds.Contains(m.StudentId)).ToListAsync();
        var changed = 0;
        foreach (var c in cells)
        {
            var row = existing.FirstOrDefault(m => m.StudentId == c.StudentId && m.SubjectId == c.SubjectId);
            decimal? internalPart = null, written = null, marks;
            if (c.Absent) marks = null;
            else if (split)
            {
                internalPart = c.Internal; written = c.Written;
                // Complete once the written paper is in (a missing internal counts as 0)
                marks = written == null ? null : (internalPart ?? 0) + written;
            }
            else marks = c.Marks;

            if (!c.Absent && marks == null && internalPart == null)
            {
                if (row != null) { _db.ExamMarks.Remove(row); changed++; }
                continue;
            }
            if (row == null)
            {
                _db.ExamMarks.Add(new ExamMark { ExamId = examId, StudentId = c.StudentId, SubjectId = c.SubjectId, Marks = marks,
                    Internal = internalPart, Written = written, IsAbsent = c.Absent, EnteredBy = by });
                changed++;
            }
            else if (row.Marks != marks || row.Internal != internalPart || row.Written != written || row.IsAbsent != c.Absent)
            {
                row.Marks = marks; row.Internal = internalPart; row.Written = written; row.IsAbsent = c.Absent;
                row.EnteredBy = by; row.UpdatedAt = DateTime.UtcNow;
                changed++;
            }
        }
        var dayIds = days.Select(a => a.StudentId).ToList();
        var savedDays = await _db.ExamAttendances.Where(a => a.ExamId == examId && dayIds.Contains(a.StudentId)).ToDictionaryAsync(a => a.StudentId);
        foreach (var a in days)
        {
            var row = savedDays.GetValueOrDefault(a.StudentId);
            if (a.WorkingDays == null)
            {
                if (row != null) { _db.ExamAttendances.Remove(row); changed++; }
            }
            else if (row == null)
            {
                _db.ExamAttendances.Add(new ExamAttendance { ExamId = examId, StudentId = a.StudentId, WorkingDays = a.WorkingDays.Value,
                    PresentDays = a.PresentDays!.Value, EnteredBy = by });
                changed++;
            }
            else if (row.WorkingDays != a.WorkingDays || row.PresentDays != a.PresentDays)
            {
                row.WorkingDays = a.WorkingDays.Value; row.PresentDays = a.PresentDays!.Value;
                row.EnteredBy = by; row.UpdatedAt = DateTime.UtcNow;
                changed++;
            }
        }
        await _db.SaveChangesAsync();
        if (changed > 0)
        {
            var cls = await _db.SchoolClasses.Where(x => x.Id == req.ClassId).Select(x => x.Name).FirstAsync();
            await Audit("Updated", "ExamMark", examId.ToString(), $"{exam.Name} marks / attendance of {cls}: {changed} change(s) (whole-class sheet)");
        }
        return Ok(new { changed });
    }

    /// <summary>PUT /api/school/exams/pass-mark { percent } — below this a subject is a fail ("*").</summary>
    [HttpPut("pass-mark")]
    [HeadOfficeOnly]
    [Authorize(Roles = UserAccess.Admin)]
    public async Task<IActionResult> SavePassMark([FromBody] PassMarkRequest req)
    {
        if (req.Percent is < 0 or > 100) return BadRequest(new { message = "The pass mark is a percentage from 0 to 100." });
        var settings = await _db.CompanySettings.FirstAsync(c => c.Id == CompanySettings.SingletonId);
        settings.ExamPassPercent = Math.Round(req.Percent, 2);
        settings.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();
        await Audit("Updated", "GradeBand", "0", $"Exam pass mark: {settings.ExamPassPercent:0.##}%");
        return Ok(new { passPercent = settings.ExamPassPercent });
    }

    // ── Results ─────────────────────────────────────────────────────

    /// <summary>GET /api/school/exams/{examId}/results?classId= — every child's result in the exam, with rank and remark.</summary>
    [HttpGet("{examId:int}/results")]
    public async Task<IActionResult> Results(int examId, [FromQuery] int classId)
    {
        var (exam, problem) = await CheckAccessAsync(examId, classId);
        if (problem != null) return problem;
        var (subjects, results) = await ResultsAsync(new[] { exam! }, classId, withRemarks: exam!.Id);
        return Ok(new
        {
            exam = new { exam.Id, exam.Name, exam.MaxMarks, exam.IsLocked },
            subjects = subjects.Select(s => new { s.Id, s.Name, s.Code }),
            results,
            // Shown to parents? (and, for the office, children whose result is held back for fees)
            publishing = await PublishingAsync(exam, classId, results),
            // Each child's photo version (null = no photo), for the picture beside the name
            photos = await PhotoVersionsAsync(results.Select(r => r.StudentId).ToList()),
            grades = (await ExamResults.ScaleAsync(_db)).Select(b => new { b.Grade, b.MinPercent, b.GradePoint, b.Remark })
        });
    }

    /// <summary>PUT /api/school/exams/{examId}/remarks — the class teacher's remark per child (empty removes it).</summary>
    [HttpPut("{examId:int}/remarks")]
    public async Task<IActionResult> SaveRemarks(int examId, [FromBody] RemarksRequest req)
    {
        var (exam, problem) = await CheckAccessAsync(examId, req.ClassId);
        if (problem != null) return problem;
        if (await IsPublishedAsync(examId, req.ClassId)) return BadRequest(new { message = PublishedMessage(exam!) });
        var classIds = (await StudentsOfClassAsync(req.ClassId)).Select(s => s.id).ToHashSet();
        var rows = (req.Rows ?? new()).Where(r => classIds.Contains(r.StudentId)).DistinctBy(r => r.StudentId).ToList();
        if (rows.Any(r => r.Remark?.Trim().Length > 300)) return BadRequest(new { message = "A remark can have up to 300 characters." });
        var existing = await _db.ExamRemarks.Where(r => r.ExamId == examId && classIds.Contains(r.StudentId)).ToListAsync();
        foreach (var r in rows)
        {
            var text = r.Remark?.Trim() ?? "";
            var row = existing.FirstOrDefault(x => x.StudentId == r.StudentId);
            if (text.Length == 0) { if (row != null) _db.ExamRemarks.Remove(row); }
            else if (row == null) _db.ExamRemarks.Add(new ExamRemark { ExamId = examId, StudentId = r.StudentId, Remark = text });
            else if (row.Remark != text) { row.Remark = text; row.UpdatedAt = DateTime.UtcNow; }
        }
        await _db.SaveChangesAsync();
        return Ok();
    }

    /// <summary>GET /api/school/exams/{examId}/progress-cards?classId=&amp;studentId= — progress cards (PDF) of the class or one child.</summary>
    [HttpGet("{examId:int}/progress-cards")]
    public async Task<IActionResult> ProgressCards(int examId, [FromQuery] int classId, [FromQuery] int? studentId)
    {
        var (exam, problem) = await CheckAccessAsync(examId, classId);
        if (problem != null) return problem;
        var (subjects, results) = await ResultsAsync(new[] { exam! }, classId, withRemarks: exam!.Id);
        return await CardsPdfAsync(new[] { exam }, classId, studentId, subjects, results, exam.Name);
    }

    /// <summary>
    /// GET /api/school/exams/annual-cards?classId=&amp;studentId= — the year's progress card: every exam of the
    /// current year the class sat, side by side, and the overall result (with the exams' weights when they are set).
    /// </summary>
    [HttpGet("annual-cards")]
    public async Task<IActionResult> AnnualCards([FromQuery] int classId, [FromQuery] int? studentId)
    {
        var (year, exams, problem) = await YearExamsAsync(classId);
        if (problem != null) return problem;
        var (subjects, results) = await ResultsAsync(exams, classId, withRemarks: null);
        // The class teacher's words from the latest exam that has a remark (the grade's word only when none was written)
        var latest = await ExamResults.LatestRemarksAsync(_db, exams);
        results = results.Select(r => latest.TryGetValue(r.StudentId, out var text) ? r with { Remark = text } : r).ToList();
        return await CardsPdfAsync(exams, classId, studentId, subjects, results, $"Annual {year!.Name}");
    }

    /// <summary>
    /// GET /api/school/exams/{examId}/hall-tickets?classId=&amp;studentId= — hall tickets of the class, or of one
    /// child (2 per A4 page), with each subject's date and time from the date sheet.
    /// </summary>
    [HttpGet("{examId:int}/hall-tickets")]
    public async Task<IActionResult> HallTickets(int examId, [FromQuery] int classId, [FromQuery] int? studentId)
    {
        var (exam, problem) = await CheckAccessAsync(examId, classId);
        if (problem != null) return problem;
        var cls = await _db.SchoolClasses.AsNoTracking().FirstAsync(c => c.Id == classId);
        var papers = await PapersAsync(examId, classId);
        var students = await StudentsOfClassAsync(classId);
        if (studentId != null) students = students.Where(s => s.id == studentId).ToList();
        if (students.Count == 0) return BadRequest(new { message = studentId == null ? "No children in this class." : "The child is not in this class." });
        var ids = students.Select(s => s.id).ToList();
        var parents = await ExamResults.CardParentsAsync(_db, ids);
        var photos = await HallTicketPhotosAsync(ids);
        var codes = await _db.HallTicketIssues.AsNoTracking().Where(x => x.ExamId == examId && ids.Contains(x.StudentId))
            .ToDictionaryAsync(x => x.StudentId, x => x.Code);
        var births = await BirthDatesAsync(ids);
        var tickets = students.Select(s => new HallTicket(s.name, parents.GetValueOrDefault(s.id), s.admissionNo, cls.Name, s.roll,
            photos.GetValueOrDefault(s.id) ?? DefaultAvatars.ForStudent(s.gender), codes.GetValueOrDefault(s.id), births.GetValueOrDefault(s.id))).ToList();
        var pdf = ExamsPdf.HallTickets(await _settings.GetAsync(), exam!, tickets, papers, await YearNameAsync(exam!));
        var who = studentId == null ? cls.Name : students[0].name;
        return File(pdf, "application/pdf", $"Hall-Tickets-{Safe(exam!.Name)}-{Safe(who)}.pdf");
    }

    /// <summary>
    /// GET /api/school/exams/{examId}/hall-ticket-list?classId= — Exams &amp; Subjects → Hall tickets (admin):
    /// the class's children with their whole-year fee position (everything billed, what is still due)
    /// and the hall ticket already given for this exam (code, when), if any.
    /// </summary>
    [HttpGet("{examId:int}/hall-ticket-list")]
    [Authorize(Roles = UserAccess.Admin)]
    public async Task<IActionResult> HallTicketList(int examId, [FromQuery] int classId)
    {
        var (exam, problem) = await CheckAccessAsync(examId, classId);
        if (problem != null) return problem;
        var students = await StudentsOfClassAsync(classId);
        var ids = students.Select(s => s.id).ToList();
        var invoices = await _db.FeeInvoices.AsNoTracking()
            .Where(i => ids.Contains(i.StudentId) && i.Status != FeeInvoice.Void)
            .Select(i => new
            {
                i.StudentId, i.Total, i.AmountPaid, i.TermNo,
                planYear = _db.StudentFeePlans.Where(p => p.Id == i.StudentFeePlanId).Select(p => (int?)p.AcademicYearId).FirstOrDefault()
            }).ToListAsync();
        var fees = invoices.GroupBy(i => i.StudentId)
            .ToDictionary(g => g.Key, g => (total: g.Sum(i => i.Total), due: g.Sum(i => Math.Max(0, i.Total - i.AmountPaid))));
        // Term-wise: what is still due in each term of the exam's year (tuition + transport of that term), and in the
        // one-time fees (admission, deposit, monthly invoices) — "paid up to Term 2" = terms 1 and 2 and the one-time fees cleared
        var termDues = invoices.Where(i => i.TermNo != null && i.planYear == exam!.AcademicYearId)
            .GroupBy(i => i.StudentId)
            .ToDictionary(g => g.Key, g => g.GroupBy(i => i.TermNo!.Value)
                .Select(t => new TermDue(t.Key, t.Sum(i => Math.Max(0, i.Total - i.AmountPaid)))).OrderBy(t => t.TermNo).ToList());
        var oneTimeDue = invoices.Where(i => i.TermNo == null && (i.planYear == null || i.planYear == exam!.AcademicYearId))
            .GroupBy(i => i.StudentId).ToDictionary(g => g.Key, g => g.Sum(i => Math.Max(0, i.Total - i.AmountPaid)));
        var terms = (await _db.FeeStructureTerms.AsNoTracking()
                .Where(t => t.FeeStructure.AcademicYearId == exam!.AcademicYearId && t.Category == FeeCategory.Tuition)
                .Select(t => new { t.TermNo, t.Name, t.DueDate }).ToListAsync())
            .GroupBy(t => t.TermNo).OrderBy(g => g.Key)
            .Select(g => new { termNo = g.Key, name = g.First().Name, dueDate = g.Min(t => t.DueDate) }).ToList();
        // Any term number billed without a structure term (kept so the filter still works)
        foreach (var n in termDues.Values.SelectMany(x => x).Select(x => x.TermNo).Distinct().Where(n => terms.All(t => t.termNo != n)).ToList())
            terms.Add(new { termNo = n, name = $"Term {n}", dueDate = DateTime.MaxValue });
        terms = terms.OrderBy(t => t.termNo).ToList();
        var issued = await _db.HallTicketIssues.AsNoTracking().Where(x => x.ExamId == examId && ids.Contains(x.StudentId))
            .ToDictionaryAsync(x => x.StudentId);
        var parents = await ExamResults.CardParentsAsync(_db, ids);
        var photoVersions = await PhotoVersionsAsync(ids);
        return Ok(new
        {
            exam = new { exam!.Id, exam.Name, exam.StartDate },
            terms = terms.Select(t => new { t.termNo, t.name, dueDate = t.dueDate == DateTime.MaxValue ? (DateTime?)null : t.dueDate }),
            students = students.Select(s =>
            {
                var f = fees.GetValueOrDefault(s.id);
                var t = issued.GetValueOrDefault(s.id);
                return new
                {
                    studentId = s.id, fullName = s.name, s.admissionNo, rollNo = s.roll, s.gender,
                    photoUpdatedAt = photoVersions.GetValueOrDefault(s.id),
                    parentName = parents.GetValueOrDefault(s.id)?.Name,
                    feesTotal = f.total, feesDue = f.due,
                    termDues = termDues.GetValueOrDefault(s.id) ?? new List<TermDue>(),
                    oneTimeDue = oneTimeDue.GetValueOrDefault(s.id),
                    ticketCode = t?.Code, issuedAt = t?.IssuedAt, issuedBy = t?.IssuedByName
                };
            })
        });
    }

    /// <summary>
    /// POST /api/school/exams/{examId}/hall-tickets/issue — the hall tickets of the chosen children of a class as
    /// one PDF. A child getting a first ticket for this exam gets a ticket code and leaves the "to issue" list;
    /// a child who already has one gets the same code again (a reprint).
    /// </summary>
    [HttpPost("{examId:int}/hall-tickets/issue")]
    [Authorize(Roles = UserAccess.Admin)]
    public async Task<IActionResult> IssueHallTickets(int examId, [FromBody] IssueHallTicketsRequest req)
    {
        var (exam, problem) = await CheckAccessAsync(examId, req.ClassId);
        if (problem != null) return problem;
        var wanted = (req.StudentIds ?? new()).ToHashSet();
        if (wanted.Count == 0) return BadRequest(new { message = "Tick the children who get a hall ticket." });
        var students = (await StudentsOfClassAsync(req.ClassId)).Where(s => wanted.Contains(s.id)).ToList();
        if (students.Count != wanted.Count) return BadRequest(new { message = "Some of the children are not in this class any more. Reload the list." });

        var ids = students.Select(s => s.id).ToList();
        var existing = await _db.HallTicketIssues.Where(x => x.ExamId == examId && ids.Contains(x.StudentId)).ToDictionaryAsync(x => x.StudentId);
        var used = (await _db.HallTicketIssues.Where(x => x.ExamId == examId).Select(x => x.Code).ToListAsync()).ToHashSet();
        var by = (await SchoolViewer.LoadAsync(_db, User))?.Name ?? User.Identity?.Name ?? "unknown";
        var fresh = 0;
        foreach (var s in students.Where(s => !existing.ContainsKey(s.id)))
        {
            string code;
            do code = HallTicketCodes.New(); while (!used.Add(code));
            var row = new HallTicketIssue { ExamId = examId, StudentId = s.id, Code = code, IssuedByName = by };
            _db.HallTicketIssues.Add(row);
            existing[s.id] = row;
            fresh++;
        }
        if (fresh > 0)
        {
            await _db.SaveChangesAsync();
            await Audit("Created", "HallTicket", examId.ToString(), $"Hall tickets of {exam!.Name}: {fresh} issued, {students.Count - fresh} reprinted");
        }

        var cls = await _db.SchoolClasses.AsNoTracking().FirstAsync(c => c.Id == req.ClassId);
        var papers = await PapersAsync(examId, req.ClassId);
        var parents = await ExamResults.CardParentsAsync(_db, ids);
        var photos = await HallTicketPhotosAsync(ids);
        var births = await BirthDatesAsync(ids);
        var tickets = students.Select(s => new HallTicket(s.name, parents.GetValueOrDefault(s.id), s.admissionNo, cls.Name, s.roll,
            photos.GetValueOrDefault(s.id) ?? DefaultAvatars.ForStudent(s.gender), existing[s.id].Code, births.GetValueOrDefault(s.id))).ToList();
        var pdf = ExamsPdf.HallTickets(await _settings.GetAsync(), exam!, tickets, papers, await YearNameAsync(exam!));
        var who = students.Count == 1 ? students[0].name : cls.Name;
        return File(pdf, "application/pdf", $"Hall-Tickets-{Safe(exam!.Name)}-{Safe(who)}.pdf");
    }

    /// <summary>
    /// DELETE /api/school/exams/{examId}/hall-tickets/{studentId} — takes back a hall ticket given by mistake:
    /// the child returns to the "to issue" list and gets a new code next time.
    /// </summary>
    [HttpDelete("{examId:int}/hall-tickets/{studentId:int}")]
    [Authorize(Roles = UserAccess.Admin)]
    public async Task<IActionResult> CancelHallTicket(int examId, int studentId)
    {
        var row = await _db.HallTicketIssues.FirstOrDefaultAsync(x => x.ExamId == examId && x.StudentId == studentId)
            ?? throw new KeyNotFoundException("This child has no hall ticket for the exam.");
        _db.HallTicketIssues.Remove(row);
        await _db.SaveChangesAsync();
        await Audit("Deleted", "HallTicket", examId.ToString(), $"Hall ticket {row.Code} taken back (student {studentId})");
        return Ok();
    }

    /// <summary>
    /// GET /api/school/exams/{examId}/blank-marks?classId=&amp;subjectId=&amp;format=pdf|xlsx — the empty marks list a
    /// teacher fills in by hand: roll no., admission no., name and empty marks boxes (one subject, or every
    /// subject of the class side by side when no subject is chosen).
    /// </summary>
    [HttpGet("{examId:int}/blank-marks")]
    public async Task<IActionResult> BlankMarks(int examId, [FromQuery] int classId, [FromQuery] int? subjectId, [FromQuery] string? format)
    {
        var (exam, access, problem) = await CheckEntryAsync(examId, classId);
        if (problem != null) return problem;
        var cls = await _db.SchoolClasses.AsNoTracking().FirstAsync(c => c.Id == classId);
        var subjects = (await SubjectsOfClassAsync(classId)).Where(s => access!.Enters(classId, s.Name, s.Code)).ToList();
        if (subjectId != null) subjects = subjects.Where(s => s.Id == subjectId).ToList();
        if (subjects.Count == 0) return BadRequest(new { message = subjectId == null ? "This class has no subjects yet." : "The class doesn't take this subject." });
        var students = await StudentsOfClassAsync(classId);
        if (students.Count == 0) return BadRequest(new { message = "No children in this class." });
        var teacher = await _db.SchoolClasses.Where(c => c.Id == classId).Select(c => c.ClassTeacher != null ? c.ClassTeacher.Name : null).FirstOrDefaultAsync();
        var rows = students.Select(s => new BlankMarksRow(s.roll, s.admissionNo, s.name)).ToList();
        var names = subjects.Select(s => (s.Name, s.MaxIn(exam!))).ToList();

        var label = subjectId == null ? cls.Name : $"{cls.Name}-{subjects[0].Name}";
        if (string.Equals(format, "xlsx", StringComparison.OrdinalIgnoreCase))
            return File(ExamsPdf.BlankMarksExcel(exam, cls.Name, teacher, names, rows),
                "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", $"Marks-List-{Safe(exam.Name)}-{Safe(label)}.xlsx");
        return File(ExamsPdf.BlankMarks(await _settings.GetAsync(), exam, cls.Name, teacher, names, rows),
            "application/pdf", $"Marks-List-{Safe(exam.Name)}-{Safe(label)}.pdf");
    }

    // ── Date sheet ──────────────────────────────────────────────────

    /// <summary>
    /// GET /api/school/exams/{examId}/schedule — the date sheet for editing: every class that sits the exam,
    /// with each subject it takes and that paper's date and times (null = not set).
    /// </summary>
    [HttpGet("{examId:int}/schedule")]
    [Authorize(Roles = UserAccess.Admin)]
    public async Task<IActionResult> GetSchedule(int examId)
    {
        var exam = await _db.Exams.AsNoTracking().FirstOrDefaultAsync(e => e.Id == examId) ?? throw new KeyNotFoundException("Exam not found.");
        var classIds = await _db.ExamClasses.Where(x => x.ExamId == examId).Select(x => x.ClassId).ToListAsync();
        var classes = (await ClassListAsync()).Where(c => classIds.Contains(c.Id)).ToList();
        var subjects = await _db.ClassSubjects.AsNoTracking().Where(cs => classIds.Contains(cs.ClassId) && cs.Subject.IsActive)
            .OrderBy(cs => cs.Subject.SortOrder).ThenBy(cs => cs.Subject.Name)
            .Select(cs => new { cs.ClassId, cs.SubjectId, cs.Subject.Name, cs.Subject.Code }).ToListAsync();
        var rows = await _db.ExamSchedules.AsNoTracking().Where(x => x.ExamId == examId).ToListAsync();
        return Ok(new
        {
            exam = new { exam.Id, exam.Name, exam.StartDate, exam.EndDate },
            classes = classes.Select(c => new
            {
                c.Id, c.Name,
                subjects = subjects.Where(s => s.ClassId == c.Id).Select(s =>
                {
                    var r = rows.FirstOrDefault(x => x.ClassId == c.Id && x.SubjectId == s.SubjectId);
                    return new { s.SubjectId, s.Name, s.Code, date = r?.Date, startTime = Hm(r?.StartTime), endTime = Hm(r?.EndTime) };
                })
            })
        });
    }

    /// <summary>
    /// PUT /api/school/exams/{examId}/schedule — sets the date sheet of one or more classes to the same papers
    /// (a subject without a date is taken off). Subjects a class doesn't take are skipped for that class.
    /// Two papers of a class on one day need times that don't overlap.
    /// </summary>
    [HttpPut("{examId:int}/schedule")]
    [HeadOfficeOnly]   // exams are shared by every branch
    [Authorize(Roles = UserAccess.Admin)]
    public async Task<IActionResult> SaveSchedule(int examId, [FromBody] ScheduleRequest req)
    {
        var exam = await _db.Exams.FirstOrDefaultAsync(e => e.Id == examId) ?? throw new KeyNotFoundException("Exam not found.");
        var classIds = (req.ClassIds ?? new()).Distinct().ToList();
        if (classIds.Count == 0) return BadRequest(new { message = "Choose the class(es) this date sheet is for." });
        var sitting = await _db.ExamClasses.Where(x => x.ExamId == examId && classIds.Contains(x.ClassId)).Select(x => x.ClassId).ToListAsync();
        if (sitting.Count != classIds.Count) return BadRequest(new { message = $"One of the classes doesn't sit {exam.Name}. Reload the page." });

        // Read and check the papers
        var papers = new List<(int subjectId, DateTime date, TimeSpan? start, TimeSpan? end)>();
        foreach (var r in (req.Rows ?? new()).Where(r => r.Date != null).DistinctBy(r => r.SubjectId))
        {
            if (!TryTime(r.StartTime, out var start) || !TryTime(r.EndTime, out var end))
                return BadRequest(new { message = "Enter times as hh:mm, e.g. 09:30.", subjectId = r.SubjectId });
            if (start == null && end != null) return BadRequest(new { message = "Enter the start time too.", subjectId = r.SubjectId });
            if (start != null && end != null && end <= start) return BadRequest(new { message = "The end time must be after the start time.", subjectId = r.SubjectId });
            var date = r.Date!.Value.Date;
            if ((exam.StartDate != null && date < exam.StartDate) || (exam.EndDate != null && date > exam.EndDate))
                return BadRequest(new { message = $"{exam.Name} runs {exam.StartDate:dd-MM-yyyy} to {exam.EndDate:dd-MM-yyyy}: choose a date in between, or change the exam's days.", subjectId = r.SubjectId });
            papers.Add((r.SubjectId, date, start, end));
        }
        var names = await _db.Subjects.Where(x => papers.Select(p => p.subjectId).Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.Name);
        if (names.Count != papers.Count) return BadRequest(new { message = "One of the subjects no longer exists. Reload the page." });
        foreach (var day in papers.GroupBy(p => p.date).Where(g => g.Count() > 1))
        {
            var list = day.OrderBy(p => p.start).ToList();
            if (list.Any(p => p.start == null))
                return BadRequest(new { message = $"{string.Join(" and ", list.Select(p => names[p.subjectId]))} are both on {day.Key:dd-MM-yyyy}: give their times." });
            for (var i = 1; i < list.Count; i++)
                if (list[i].start < (list[i - 1].end ?? list[i - 1].start))
                    return BadRequest(new { message = $"{names[list[i - 1].subjectId]} and {names[list[i].subjectId]} overlap on {day.Key:dd-MM-yyyy}." });
        }

        var takes = await _db.ClassSubjects.Where(cs => classIds.Contains(cs.ClassId)).Select(cs => new { cs.ClassId, cs.SubjectId }).ToListAsync();
        var existing = await _db.ExamSchedules.Where(x => x.ExamId == examId && classIds.Contains(x.ClassId)).ToListAsync();
        var skipped = 0;
        foreach (var classId in classIds)
        {
            var own = takes.Where(t => t.ClassId == classId).Select(t => t.SubjectId).ToHashSet();
            skipped += papers.Count(p => !own.Contains(p.subjectId));
            var mine = papers.Where(p => own.Contains(p.subjectId)).ToList();
            foreach (var row in existing.Where(x => x.ClassId == classId && mine.All(p => p.subjectId != x.SubjectId)))
                _db.ExamSchedules.Remove(row);
            foreach (var p in mine)
            {
                var row = existing.FirstOrDefault(x => x.ClassId == classId && x.SubjectId == p.subjectId);
                if (row == null) _db.ExamSchedules.Add(row = new ExamSchedule { ExamId = examId, ClassId = classId, SubjectId = p.subjectId });
                row.Date = p.date; row.StartTime = p.start; row.EndTime = p.end;
            }
        }
        await _db.SaveChangesAsync();
        var classNames = await _db.SchoolClasses.Where(c => classIds.Contains(c.Id)).OrderBy(c => c.SortOrder).Select(c => c.Name).ToListAsync();
        await Audit("Updated", "ExamSchedule", examId.ToString(), $"{exam.Name} date sheet of {string.Join(", ", classNames)}: {papers.Count} paper(s)");
        return Ok(new { saved = papers.Count, skipped });
    }

    /// <summary>
    /// GET /api/school/exams/{examId}/date-sheet?classId= — the date sheet (PDF) of every class that sits the exam,
    /// or of one class (class teachers: their own). Classes with the same days and times share a table.
    /// </summary>
    [HttpGet("{examId:int}/date-sheet")]
    public async Task<IActionResult> DateSheet(int examId, [FromQuery] int? classId)
    {
        Exam exam;
        List<int> classIds;
        if (classId != null)
        {
            var (e, problem) = await CheckAccessAsync(examId, classId.Value);
            if (problem != null) return problem;
            exam = e!;
            classIds = new() { classId.Value };
        }
        else
        {
            var me = await SchoolViewer.LoadAsync(_db, User);
            if (me == null || !me.IsAdmin) return Forbid();
            exam = await _db.Exams.AsNoTracking().FirstOrDefaultAsync(e => e.Id == examId) ?? throw new KeyNotFoundException("Exam not found.");
            classIds = await _db.ExamClasses.Where(x => x.ExamId == examId).Select(x => x.ClassId).ToListAsync();
        }
        var classes = (await ClassListAsync()).Where(c => classIds.Contains(c.Id)).ToList();
        var groups = new List<(List<string> classes, List<ExamPaper> papers, string key)>();
        foreach (var c in classes)
        {
            var papers = (await PapersAsync(examId, c.Id)).Where(p => p.Date != null).ToList();
            if (papers.Count == 0) continue;
            var key = string.Join("|", papers.Select(p => $"{p.Subject}@{p.Date:yyyyMMdd}{p.Start}{p.End}"));
            var same = groups.FirstOrDefault(g => g.key == key);
            if (same.classes != null) same.classes.Add(c.Name);
            else groups.Add((new List<string> { c.Name }, papers, key));
        }
        if (groups.Count == 0)
            return BadRequest(new { message = $"No dates are set for {exam.Name} yet. Fill in the date sheet under Exams & Subjects → Exams." });

        var year = await _db.AcademicYears.AsNoTracking().FirstAsync(y => y.Id == exam.AcademicYearId);
        var pdf = ExamsPdf.DateSheet(await _settings.GetAsync(), exam, year.Name, groups.Select(g => new DateSheetGroup(g.classes, g.papers)).ToList());
        var who = classId == null ? "All" : classes.First().Name;
        return File(pdf, "application/pdf", $"Date-Sheet-{Safe(exam.Name)}-{Safe(who)}.pdf");
    }

    /// <summary>The class's subjects in this exam with their date sheet rows, dated papers first.</summary>
    private async Task<List<ExamPaper>> PapersAsync(int examId, int classId)
    {
        var subjects = await SubjectsOfClassAsync(classId);
        var rows = await _db.ExamSchedules.AsNoTracking().Where(x => x.ExamId == examId && x.ClassId == classId).ToListAsync();
        return ExamPaper.InOrder(subjects.Select(s =>
        {
            var r = rows.FirstOrDefault(x => x.SubjectId == s.Id);
            return new ExamPaper(s.Name, r?.Date, r?.StartTime, r?.EndTime);
        }));
    }

    // ── Principal's signature and school seal (printed on hall tickets, date sheets, progress cards) ──

    /// <summary>GET /api/school/exams/signatures — whether each image is uploaded.</summary>
    [HttpGet("signatures")]
    [Authorize(Roles = UserAccess.Admin)]
    public async Task<IActionResult> Signatures()
    {
        var s = await _settings.GetAsync();
        return Ok(new { signature = s.PrincipalSignatureData != null, seal = s.SchoolSealData != null, version = s.UpdatedAt.Ticks });
    }

    /// <summary>GET /api/school/exams/signatures/{kind} — the image itself (kind = signature | seal), for the preview.</summary>
    [HttpGet("signatures/{kind}")]
    [Authorize(Roles = UserAccess.Admin)]
    public async Task<IActionResult> SignatureImage(string kind)
    {
        var s = await _settings.GetAsync();
        var bytes = kind == "signature" ? s.PrincipalSignatureData : kind == "seal" ? s.SchoolSealData : null;
        if (bytes == null) return NotFound();
        return File(bytes, CompanySettings.DetectLogoType(bytes) ?? "application/octet-stream");
    }

    /// <summary>POST /api/school/exams/signatures/{kind} — PNG or JPEG, up to 300 KB (a PNG with a clear background looks best).</summary>
    [HttpPost("signatures/{kind}")]
    [HeadOfficeOnly]
    [Authorize(Roles = UserAccess.Admin)]
    [RequestSizeLimit(CompanySettings.MaxSignatureBytes + 64 * 1024)]
    public async Task<IActionResult> UploadSignature(string kind, IFormFile? file)
    {
        if (kind is not ("signature" or "seal")) return NotFound();
        if (file == null || file.Length == 0) return BadRequest(new { message = "Choose a PNG or JPEG image." });
        if (file.Length > CompanySettings.MaxSignatureBytes) return BadRequest(new { message = "The image must be 300 KB or smaller." });
        using var ms = new MemoryStream();
        await file.CopyToAsync(ms);
        var bytes = ms.ToArray();
        if (CompanySettings.DetectLogoType(bytes) == null) return BadRequest(new { message = "The image must be a PNG or JPEG." });
        if (CertificatesPdf.SafeImage(bytes) == null) return BadRequest(new { message = "This image can't be read. Save it again as PNG or JPEG." });

        var s = await _settings.GetAsync();
        if (kind == "signature") s.PrincipalSignatureData = bytes; else s.SchoolSealData = bytes;
        s.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();
        await Audit("Updated", "CompanySettings", "0", kind == "signature" ? "Uploaded the principal's signature" : "Uploaded the school seal");
        return Ok();
    }

    [HttpDelete("signatures/{kind}")]
    [HeadOfficeOnly]
    [Authorize(Roles = UserAccess.Admin)]
    public async Task<IActionResult> DeleteSignature(string kind)
    {
        if (kind is not ("signature" or "seal")) return NotFound();
        var s = await _settings.GetAsync();
        if (kind == "signature") s.PrincipalSignatureData = null; else s.SchoolSealData = null;
        s.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();
        await Audit("Deleted", "CompanySettings", "0", kind == "signature" ? "Removed the principal's signature" : "Removed the school seal");
        return NoContent();
    }

    /// <summary>GET /api/school/exams/{examId}/results/excel?classId= — the class result sheet as Excel.</summary>
    [HttpGet("{examId:int}/results/excel")]
    public async Task<IActionResult> ResultsExcel(int examId, [FromQuery] int classId)
    {
        var (exam, problem) = await CheckAccessAsync(examId, classId);
        if (problem != null) return problem;
        var cls = await _db.SchoolClasses.AsNoTracking().FirstAsync(c => c.Id == classId);
        var (subjects, results) = await ResultsAsync(new[] { exam! }, classId, withRemarks: exam!.Id);
        var company = await _settings.GetAsync();

        using var wb = new XLWorkbook();
        var ws = wb.AddWorksheet("Results");
        ws.Cell(1, 1).Value = $"{company.NameForDocuments} — {exam.Name} results, {cls.Name} (max {exam.MaxMarks:0.##} per subject)";
        ws.Cell(1, 1).Style.Font.Bold = true;
        var headers = new List<string> { "Roll", "Admission No", "Student" };
        headers.AddRange(subjects.Select(s => s.Name));
        headers.AddRange(new[] { "Total", "Max", "%", "Grade", "GPA", "Rank", "Remark" });
        // Co-curricular grades given in this exam
        var graded = results.SelectMany(r => r.Areas ?? new()).Select(a => a.AreaId).ToHashSet();
        var areas = await _db.ExamAreas.AsNoTracking().Where(a => graded.Contains(a.Id)).OrderBy(a => a.SortOrder).ThenBy(a => a.Id).ToListAsync();
        headers.AddRange(areas.Select(a => a.Name));
        for (var c = 0; c < headers.Count; c++)
        {
            ws.Cell(3, c + 1).Value = headers[c];
            ws.Cell(3, c + 1).Style.Font.Bold = true;
            ws.Cell(3, c + 1).Style.Fill.BackgroundColor = XLColor.FromHtml("#E8EEF7");
        }
        var row = 4;
        foreach (var r in results)
        {
            var col = 1;
            if (r.RollNo != null) ws.Cell(row, col).Value = r.RollNo.Value;
            col++;
            ws.Cell(row, col++).Value = r.AdmissionNo ?? "";
            ws.Cell(row, col++).Value = r.FullName;
            foreach (var s in r.Subjects)
            {
                var cell = ws.Cell(row, col++);
                if (s.Absent) cell.Value = "AB";
                else if (s.Marks != null) cell.Value = s.Marks.Value;
            }
            ws.Cell(row, col++).Value = r.Total;
            ws.Cell(row, col++).Value = r.MaxTotal;
            if (r.Percent != null) ws.Cell(row, col).Value = r.Percent.Value;
            col++;
            ws.Cell(row, col++).Value = r.Grade ?? "";
            if (r.Gpa != null) ws.Cell(row, col).Value = r.Gpa.Value;
            col++;
            if (r.Rank != null) ws.Cell(row, col).Value = r.Rank.Value;
            col++;
            ws.Cell(row, col++).Value = r.Remark ?? "";
            foreach (var a in areas) ws.Cell(row, col++).Value = r.Areas?.FirstOrDefault(x => x.AreaId == a.Id)?.Grade ?? "";
            row++;
        }
        ws.SheetView.FreezeRows(3);
        ws.Columns().AdjustToContents(3, Math.Max(3, row), 6, 40);
        using var stream = new MemoryStream();
        wb.SaveAs(stream);
        return File(stream.ToArray(), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            $"Results-{Safe(exam.Name)}-{Safe(cls.Name)}.xlsx");
    }

    // ── helpers ─────────────────────────────────────────────────────

    /// <summary>Each child's photo version (null = no photo uploaded).</summary>
    private Task<Dictionary<int, DateTime?>> PhotoVersionsAsync(IReadOnlyCollection<int> ids) =>
        _db.Students.AsNoTracking().Where(s => ids.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => s.PhotoUpdatedAt);

    /// <summary>
    /// Hall tickets: each child's photo — the profile photo, else the newest admission document of type "Photo"
    /// that is a picture (schools often upload the photo with the admission papers only).
    /// </summary>
    private async Task<Dictionary<int, byte[]>> HallTicketPhotosAsync(IReadOnlyCollection<int> ids)
    {
        var photos = await _db.ProfilePhotos.AsNoTracking().Where(p => p.StudentId != null && ids.Contains(p.StudentId.Value))
            .ToDictionaryAsync(p => p.StudentId!.Value, p => p.Data);
        var missing = ids.Where(id => !photos.ContainsKey(id)).ToList();
        if (_media == null || missing.Count == 0) return photos;
        var docs = await _db.StudentDocuments.AsNoTracking()
            .Where(d => missing.Contains(d.StudentId) && d.DocType == "Photo" && d.ContentType.StartsWith("image/"))
            .OrderByDescending(d => d.UploadedAt).Select(d => new { d.StudentId, d.StoragePath }).ToListAsync();
        foreach (var d in docs.DistinctBy(d => d.StudentId))
        {
            var full = _media.FullPath(d.StoragePath);
            if (full != null) photos[d.StudentId] = await System.IO.File.ReadAllBytesAsync(full);
        }
        return photos;
    }

    /// <summary>Hall tickets: each child's date of birth.</summary>
    private Task<Dictionary<int, DateTime?>> BirthDatesAsync(IReadOnlyCollection<int> ids) =>
        _db.Students.AsNoTracking().Where(s => ids.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => s.DateOfBirth);

    /// <summary>"2026-27": the exam's academic year.</summary>
    private Task<string?> YearNameAsync(Exam exam) =>
        _db.AcademicYears.AsNoTracking().Where(y => y.Id == exam.AcademicYearId).Select(y => (string?)y.Name).FirstOrDefaultAsync();

    /// <summary>Hall ticket list: what a child still owes in one fee term.</summary>
    private sealed record TermDue(int TermNo, decimal Due);

    /// <summary>The exam, if it exists, the class sits it and this login may see the class (admin or its teacher).</summary>
    private async Task<(Exam? exam, IActionResult? problem)> CheckAccessAsync(int examId, int classId)
    {
        var me = await SchoolViewer.LoadAsync(_db, User);
        if (me == null || !(me.IsAdmin || me.TeacherClassIds.Contains(classId))) return (null, Forbid());
        var exam = await _db.Exams.AsNoTracking().FirstOrDefaultAsync(e => e.Id == examId) ?? throw new KeyNotFoundException("Exam not found.");
        if (!await _db.ExamClasses.AnyAsync(x => x.ExamId == examId && x.ClassId == classId))
            return (null, BadRequest(new { message = $"This class doesn't sit {exam.Name}." }));
        return (exam, null);
    }

    /// <summary>
    /// Like <see cref="CheckAccessAsync"/>, for entering marks: subject teachers (timetable) get in too, but only for what
    /// <see cref="TeachingAccess.Enters"/> allows — every caller must check it.
    /// </summary>
    private async Task<(Exam? exam, TeachingAccess? access, IActionResult? problem)> CheckEntryAsync(int examId, int classId)
    {
        var me = await SchoolViewer.LoadAsync(_db, User);
        if (me == null || me.IsParent) return (null, null, Forbid());
        var access = await TeachingAccess.LoadAsync(_db, me);
        if (!access.CanSee(classId)) return (null, null, Forbid());
        var exam = await _db.Exams.AsNoTracking().FirstOrDefaultAsync(e => e.Id == examId) ?? throw new KeyNotFoundException("Exam not found.");
        if (!await _db.ExamClasses.AnyAsync(x => x.ExamId == examId && x.ClassId == classId))
            return (null, null, BadRequest(new { message = $"This class doesn't sit {exam.Name}." }));
        return (exam, access, null);
    }

    private async Task<bool> EntersAsync(TeachingAccess access, int classId, int subjectId)
    {
        if (access.Full(classId)) return true;
        var s = await _db.Subjects.AsNoTracking().FirstAsync(x => x.Id == subjectId);
        return access.Enters(classId, s.Name, s.Code);
    }

    private async Task<List<(int id, string name, string? admissionNo, int? roll, string? gender)>> StudentsOfClassAsync(int classId)
    {
        var rows = await _db.Students.AsNoTracking().Where(s => s.ClassId == classId && s.IsActive)
            .Select(s => new
            {
                s.Id, s.FullName, s.AdmissionNo, s.Gender,
                roll = _db.StudentEnrolments.Where(e => e.StudentId == s.Id && e.AcademicYear.IsCurrent).Select(e => e.RollNo).FirstOrDefault()
            }).ToListAsync();
        return rows.OrderBy(r => r.roll ?? int.MaxValue).ThenBy(r => r.FullName)
            .Select(r => (r.Id, r.FullName, r.AdmissionNo, r.roll, r.Gender)).ToList();
    }

    private Task<List<Subject>> SubjectsOfClassAsync(int classId) =>
        _db.ClassSubjects.AsNoTracking().Where(cs => cs.ClassId == classId && cs.Subject.IsActive)
            .Select(cs => cs.Subject).OrderBy(s => s.SortOrder).ThenBy(s => s.Name).ToListAsync();

    private async Task<(List<Subject> subjects, List<StudentResult> results)> ResultsAsync(IReadOnlyList<Exam> exams, int classId, int? withRemarks)
    {
        var subjects = await SubjectsOfClassAsync(classId);
        var students = await StudentsOfClassAsync(classId);
        var ids = students.Select(s => s.id).ToList();
        var examIds = exams.Select(e => e.Id).ToList();
        var marks = await _db.ExamMarks.AsNoTracking().Where(m => examIds.Contains(m.ExamId) && ids.Contains(m.StudentId)).ToListAsync();
        var remarks = withRemarks == null ? null
            : await _db.ExamRemarks.AsNoTracking().Where(r => r.ExamId == withRemarks && ids.Contains(r.StudentId)).ToDictionaryAsync(r => r.StudentId, r => r.Remark);
        var results = ExamResults.Calculate(students, subjects, exams, marks, await ExamResults.ScaleAsync(_db), remarks,
            (await _settings.GetAsync()).ExamPassPercent);
        var areas = await ExamResults.AreaGradesAsync(_db, ids, exams);
        return (subjects, results.Select(r => areas.TryGetValue(r.StudentId, out var a) ? r with { Areas = a } : r).ToList());
    }

    private async Task<IActionResult> CardsPdfAsync(IReadOnlyList<Exam> exams, int classId, int? studentId, List<Subject> subjects,
        List<StudentResult> results, string title, IReadOnlySet<int>? chartOnly = null)
    {
        var cls = await _db.SchoolClasses.AsNoTracking().FirstAsync(c => c.Id == classId);
        var chosen = studentId == null ? results : results.Where(r => r.StudentId == studentId).ToList();
        if (chosen.Count == 0) return BadRequest(new { message = studentId == null ? "No children in this class." : "The child is not in this class." });
        var ids = chosen.Select(r => r.StudentId).ToList();

        var year = await _db.AcademicYears.AsNoTracking().FirstAsync(y => y.Id == exams[0].AcademicYearId);
        var attendance = await ExamResults.CardAttendanceAsync(_db, ids, year, exams);
        var parents = await ExamResults.CardParentsAsync(_db, ids);
        // The progress chart: every exam of the year up to this one, then the next one by name only (annual card: the card's exams), and
        // per exam results for the annual card's columns
        var chartExams = exams.ToList();
        string? nextExam = null;
        if (exams.Count == 1)
        {
            var ofYear = await _db.Exams.AsNoTracking().Where(e => e.AcademicYearId == year.Id && e.Classes.Any(c => c.ClassId == classId))
                .OrderBy(e => e.SortOrder).ThenBy(e => e.Id).ToListAsync();
            var at = ofYear.FindIndex(e => e.Id == exams[0].Id);
            if (at >= 0)
            {
                chartExams = ofYear.Take(at + 1).ToList();
                nextExam = ofYear.ElementAtOrDefault(at + 1)?.Name;
            }
            // A parent's card: only the exams that parent may see
            if (chartOnly != null) chartExams = chartExams.Where(e => chartOnly.Contains(e.Id)).ToList();
        }
        var perExam = new Dictionary<int, List<StudentResult>>();
        foreach (var e in chartExams)
            perExam[e.Id] = exams.Count == 1 && e.Id == exams[0].Id ? results : (await ResultsAsync(new[] { e }, classId, withRemarks: null)).results;

        var kids = await _db.Students.AsNoTracking().Where(s => ids.Contains(s.Id))
            .Select(s => new { s.Id, s.DateOfBirth, s.Gender }).ToDictionaryAsync(s => s.Id);
        var addresses = await _db.StudentAdmissions.AsNoTracking().Where(a => ids.Contains(a.StudentId)).ToDictionaryAsync(a => a.StudentId);
        string? Address(int id) => addresses.TryGetValue(id, out var a)
            ? string.Join(", ", new[] { a.AddressLine, a.Village, a.Mandal, a.District, a.State }.Where(x => !string.IsNullOrWhiteSpace(x)))
              + (string.IsNullOrWhiteSpace(a.PinCode) ? "" : $" - {a.PinCode}")
            : null;

        var className = string.IsNullOrWhiteSpace(cls.Standard) ? cls.Name : cls.Standard;
        var cards = chosen.Select(r => new ProgressCard(r, className, parents.GetValueOrDefault(r.StudentId), attendance[r.StudentId],
            exams.Count > 1 ? exams.Select(e => (e.Name, perExam[e.Id].First(x => x.StudentId == r.StudentId))).ToList() : null,
            kids.TryGetValue(r.StudentId, out var k) ? new CardChild(k.DateOfBirth, k.Gender, Address(r.StudentId)) : null,
            chartExams.Select(e => perExam[e.Id].FirstOrDefault(x => x.StudentId == r.StudentId) is { } x
                ? new ChartBar(e.Name, x.Gpa, x.Passed) : new ChartBar(e.Name, null, null))
                .Concat(nextExam == null ? Array.Empty<ChartBar>() : new[] { new ChartBar(nextExam, null, null) }).ToList())).ToList();
        var settings = await _settings.GetAsync();
        var pdf = ExamsPdf.ProgressCards(settings, title, year.Name, cards, await ExamResults.ScaleAsync(_db),
            exams.Count == 1 ? exams[0] : null, string.IsNullOrWhiteSpace(cls.Standard) ? null : cls.Section, settings.ExamPassPercent,
            ExamResults.YearlyShares(exams) is { } shares ? exams.Select(e => shares[e.Id]).ToList() : null);
        var name = studentId == null ? cls.Name : chosen[0].FullName;
        await Audit("Printed", "Exam", exams[0].Id.ToString(), $"Printed {title} progress card(s): {name}");
        return File(pdf, "application/pdf", $"Progress-{Safe(title)}-{Safe(name)}.pdf");
    }

    private Task<List<ClassItem>> ClassListAsync() =>
        _db.SchoolClasses.AsNoTracking().Where(c => c.IsActive).OrderBy(c => c.SortOrder).ThenBy(c => c.Name)
            .Select(c => new ClassItem(c.Id, c.Name, c.Students.Count(s => s.IsActive))).ToListAsync();

    private async Task<List<ExamDto>> ExamsOfYearAsync(int yearId) =>
        (await _db.Exams.AsNoTracking().Where(e => e.AcademicYearId == yearId).OrderBy(e => e.SortOrder).ThenBy(e => e.Id)
            .Select(e => new { e.Id, e.Name, e.Kind, e.MaxMarks, e.InternalPercent, e.StartDate, e.EndDate, e.IsLocked, e.SortOrder, e.WeightPercent,
                e.Centre, e.ReportingTime, e.Instructions,
                classIds = e.Classes.Select(c => c.ClassId).ToList(), marks = _db.ExamMarks.Count(m => m.ExamId == e.Id),
                papers = _db.ExamSchedules.Count(x => x.ExamId == e.Id) })
            .ToListAsync())
        .Select(e => new ExamDto(e.Id, e.Name, e.Kind, e.MaxMarks, e.StartDate, e.EndDate, e.IsLocked, e.SortOrder, e.classIds, e.marks,
            e.Centre, Hm(e.ReportingTime), e.Instructions, e.papers, e.InternalPercent, e.WeightPercent)).ToList();

    private static string Safe(string s) => new string(s.Select(ch => char.IsLetterOrDigit(ch) ? ch : '-').ToArray()).Trim('-');

    private Task Audit(string action, string entity, string id, string description) =>
        _audit.LogAsync(action, entity, id, description, User.Identity?.Name ?? "unknown",
            int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var uid) ? uid : null,
            null, null, HttpContext.Connection.RemoteIpAddress?.ToString());
}

public sealed record ClassItem(int Id, string Name, int Children);

public sealed record ExamDto(int Id, string Name, string Kind, decimal MaxMarks, DateTime? StartDate, DateTime? EndDate,
    bool IsLocked, int SortOrder, List<int> ClassIds, int Marks,
    string? Centre, string? ReportingTime, string? Instructions,
    /// <summary>Papers on the date sheet (all classes).</summary>
    int Papers,
    /// <summary>Summative: internal (FA) share of the marks, e.g. 20; 0 = one mark per subject.</summary>
    int InternalPercent = 0,
    /// <summary>Share (%) of the yearly result; null = not set.</summary>
    decimal? WeightPercent = null);

public class SubjectRequest
{
    [StringLength(60)] public string? Name { get; set; }
    [StringLength(10)] public string? Code { get; set; }
    public bool IsActive { get; set; } = true;
    public int? SortOrder { get; set; }
    /// <summary>100 = full paper, 50 = half paper; null = unchanged (new subjects: 100).</summary>
    public int? MaxPercent { get; set; }
    /// <summary>False = not added to totals ("#"); null = unchanged.</summary>
    public bool? CountsInTotal { get; set; }
    /// <summary>The classes that take the subject; null = unchanged.</summary>
    public List<int>? ClassIds { get; set; }
}

public class StandardSubjectsRequest
{
    public List<string>? Names { get; set; }
}

public class ExamRequest
{
    [StringLength(40)] public string? Name { get; set; }
    public string Kind { get; set; } = Exam.Formative;
    public decimal MaxMarks { get; set; } = 50;
    /// <summary>Internal (FA) % of a summative's marks, e.g. 20; null = 20 for a new summative, else unchanged.</summary>
    public int? InternalPercent { get; set; }
    public DateTime? StartDate { get; set; }
    public DateTime? EndDate { get; set; }
    public List<int>? ClassIds { get; set; }
    /// <summary>Results are final: no more changes to marks.</summary>
    public bool IsLocked { get; set; }
    [StringLength(120)] public string? Centre { get; set; }
    /// <summary>"HH:mm"; empty = not printed.</summary>
    public string? ReportingTime { get; set; }
    /// <summary>One rule per line.</summary>
    [StringLength(1500)] public string? Instructions { get; set; }
}

public class ScheduleRequest
{
    /// <summary>The classes that get these papers (the same days and times).</summary>
    public List<int>? ClassIds { get; set; }
    public List<ScheduleRow>? Rows { get; set; }
}

public class ScheduleRow
{
    public int SubjectId { get; set; }
    /// <summary>Null = no paper (taken off the date sheet).</summary>
    public DateTime? Date { get; set; }
    /// <summary>"HH:mm".</summary>
    public string? StartTime { get; set; }
    public string? EndTime { get; set; }
}

public class IssueHallTicketsRequest
{
    public int ClassId { get; set; }
    public List<int>? StudentIds { get; set; }
}

public class GradeBandRequest
{
    public string? Grade { get; set; }
    public decimal MinPercent { get; set; }
    public decimal GradePoint { get; set; }
    public string? Remark { get; set; }
}

public class MarksRequest
{
    public int ClassId { get; set; }
    public int SubjectId { get; set; }
    public List<MarkRow>? Rows { get; set; }
}

public class MarkRow
{
    public int StudentId { get; set; }
    /// <summary>Null (and not absent) = not entered.</summary>
    public decimal? Marks { get; set; }
    public bool Absent { get; set; }
}

public class GridMarksRequest
{
    public int ClassId { get; set; }
    public List<GridCell>? Cells { get; set; }
    /// <summary>Attendance for the progress card, only the children changed.</summary>
    public List<GridAttendance>? Attendance { get; set; }
}

public class GridAttendance
{
    public int StudentId { get; set; }
    public int? WorkingDays { get; set; }
    public int? PresentDays { get; set; }
}

public class GridCell
{
    public int StudentId { get; set; }
    public int SubjectId { get; set; }
    /// <summary>Exams without internal assessment; null (and not absent) = not entered.</summary>
    public decimal? Marks { get; set; }
    /// <summary>Exams with internal assessment: the internal (FA) part and the written paper.</summary>
    public decimal? Internal { get; set; }
    public decimal? Written { get; set; }
    public bool Absent { get; set; }
}

public class PassMarkRequest
{
    public decimal Percent { get; set; } = 35;
}

public class RemarksRequest
{
    public int ClassId { get; set; }
    public List<RemarkRow>? Rows { get; set; }
}

public class RemarkRow
{
    public int StudentId { get; set; }
    [StringLength(300)] public string? Remark { get; set; }
}
