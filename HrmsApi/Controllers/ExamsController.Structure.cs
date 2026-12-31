using System.ComponentModel.DataAnnotations;
using HrmsApi.Models;
using HrmsApi.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace HrmsApi.Controllers;

/// <summary>
/// The exam structure around the marks: co-curricular areas graded with letters (Art, Sports, Behaviour …), each
/// exam's weight in the yearly result, the yearly result itself, and copying last year's exams.
/// </summary>
public partial class ExamsController
{
    // ── Co-curricular areas ─────────────────────────────────────────

    /// <summary>
    /// PUT /api/school/exams/areas { areas: [{ id, name, isActive }], scale: ["A+", "A" …] } — the whole list in its order.
    /// An area left out is deleted; one with grades can only be switched off.
    /// </summary>
    [HttpPut("areas")]
    [HeadOfficeOnly]   // shared by every branch
    [Authorize(Roles = UserAccess.Admin)]
    public async Task<IActionResult> SaveAreas([FromBody] AreasRequest req)
    {
        var rows = (req.Areas ?? new()).Select(a => (a.Id, Name: (a.Name ?? "").Trim(), a.IsActive)).ToList();
        if (rows.Count > 20) return BadRequest(new { message = "Up to 20 areas." });
        if (rows.Any(r => r.Name.Length is 0 or > 60)) return BadRequest(new { message = "Each area needs a name (up to 60 characters)." });
        if (rows.Select(r => r.Name.ToLowerInvariant()).Distinct().Count() != rows.Count) return BadRequest(new { message = "Each area can appear only once." });
        var scale = (req.Scale ?? new()).Select(g => (g ?? "").Trim().ToUpperInvariant()).Where(g => g.Length > 0).ToList();
        if (scale.Count is < 2 or > 10) return BadRequest(new { message = "Enter 2 to 10 grades, best first, e.g. A+, A, B, C, D." });
        if (scale.Any(g => g.Length > 5 || g.Contains(',')) || scale.Distinct().Count() != scale.Count)
            return BadRequest(new { message = "Each grade is up to 5 characters and appears only once." });

        var existing = await _db.ExamAreas.ToListAsync();
        if (rows.Any(r => r.Id > 0 && existing.All(e => e.Id != r.Id))) return BadRequest(new { message = "The areas were changed meanwhile. Reload the page." });
        foreach (var gone in existing.Where(e => rows.All(r => r.Id != e.Id)).ToList())
        {
            // Every branch's grades count, whichever branch is picked
            if (await _db.ExamAreaGrades.IgnoreQueryFilters().AnyAsync(g => g.AreaId == gone.Id))
                return BadRequest(new { message = $"{gone.Name} has grades entered. Switch it off instead, so they are kept." });
            _db.ExamAreas.Remove(gone);
        }
        for (var i = 0; i < rows.Count; i++)
        {
            var area = existing.FirstOrDefault(e => e.Id == rows[i].Id && rows[i].Id > 0);
            if (area == null) _db.ExamAreas.Add(area = new ExamArea());
            area.Name = rows[i].Name; area.IsActive = rows[i].IsActive; area.SortOrder = i + 1;
        }
        var settings = await _db.CompanySettings.FirstAsync(c => c.Id == CompanySettings.SingletonId);
        settings.ExamAreaScale = string.Join(",", scale);
        settings.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();
        await Audit("Updated", "ExamArea", "0", $"Co-curricular areas: {string.Join(", ", rows.Select(r => r.Name))} (grades {settings.ExamAreaScale})");
        return Ok();
    }

    /// <summary>
    /// GET /api/school/exams/{examId}/area-grades?classId= — the class's children with their co-curricular grades. Subject
    /// teachers get the areas they take in the timetable (e.g. the sports teacher: Sports).
    /// </summary>
    [HttpGet("{examId:int}/area-grades")]
    public async Task<IActionResult> GetAreaGrades(int examId, [FromQuery] int classId)
    {
        var (exam, access, problem) = await CheckEntryAsync(examId, classId);
        if (problem != null) return problem;
        var areas = await EntryAreasAsync(access!, classId);
        if (areas.Count == 0 && !access!.Full(classId)) return Forbid();
        var students = await StudentsOfClassAsync(classId);
        var ids = students.Select(s => s.id).ToList();
        var areaIds = areas.Select(a => a.Id).ToList();
        var grades = await _db.ExamAreaGrades.AsNoTracking()
            .Where(g => g.ExamId == examId && ids.Contains(g.StudentId) && areaIds.Contains(g.AreaId)).ToListAsync();
        var photos = await PhotoVersionsAsync(ids);
        return Ok(new
        {
            exam = new { exam!.Id, exam.Name, exam.IsLocked, isPublished = await IsPublishedAsync(examId, classId) },
            scale = ExamResults.AreaScale(await _settings.GetAsync()),
            areas = areas.Select(a => new { a.Id, a.Name }),
            students = students.Select(s => new
            {
                s.id, s.name, s.admissionNo, s.roll, s.gender, photoUpdatedAt = photos.GetValueOrDefault(s.id),
                grades = grades.Where(g => g.StudentId == s.id).Select(g => new { g.AreaId, g.Grade })
            })
        });
    }

    /// <summary>PUT /api/school/exams/{examId}/area-grades { classId, cells: [{ studentId, areaId, grade }] } — only the cells sent; no grade = removed.</summary>
    [HttpPut("{examId:int}/area-grades")]
    public async Task<IActionResult> SaveAreaGrades(int examId, [FromBody] AreaGradesRequest req)
    {
        var (exam, access, problem) = await CheckEntryAsync(examId, req.ClassId);
        if (problem != null) return problem;
        if (exam!.IsLocked) return BadRequest(new { message = $"{exam.Name} is locked: results are final. Ask the office to unlock it." });
        if (await IsPublishedAsync(examId, req.ClassId)) return BadRequest(new { message = PublishedMessage(exam) });
        var cells = (req.Cells ?? new()).DistinctBy(c => (c.StudentId, c.AreaId)).ToList();
        if (cells.Count > 5000) return BadRequest(new { message = "Too many grades at once." });
        var areaIds = (await EntryAreasAsync(access!, req.ClassId)).Select(a => a.Id).ToHashSet();
        if (cells.Any(c => !areaIds.Contains(c.AreaId)))
            return access!.Full(req.ClassId) ? BadRequest(new { message = "One of the areas is no longer used. Reload the page." }) : Forbid();
        var childIds = (await StudentsOfClassAsync(req.ClassId)).Select(s => s.id).ToHashSet();
        if (cells.Any(c => !childIds.Contains(c.StudentId))) return BadRequest(new { message = "One of the children is not in this class. Reload the page." });
        var scale = ExamResults.AreaScale(await _settings.GetAsync());
        var wrong = cells.FirstOrDefault(c => !string.IsNullOrWhiteSpace(c.Grade) && !scale.Contains(c.Grade.Trim().ToUpperInvariant()));
        if (wrong != null) return BadRequest(new { message = $"Grades are {string.Join(", ", scale)}.", wrong.StudentId, wrong.AreaId });

        var by = await MyNameAsync();
        var sent = cells.Select(c => c.StudentId).Distinct().ToList();
        var existing = await _db.ExamAreaGrades.Where(g => g.ExamId == examId && sent.Contains(g.StudentId)).ToListAsync();
        var changed = 0;
        foreach (var c in cells)
        {
            var row = existing.FirstOrDefault(g => g.StudentId == c.StudentId && g.AreaId == c.AreaId);
            var grade = string.IsNullOrWhiteSpace(c.Grade) ? null : c.Grade.Trim().ToUpperInvariant();
            if (row?.Grade == grade) continue;
            if (grade == null) _db.ExamAreaGrades.Remove(row!);
            else if (row == null) _db.ExamAreaGrades.Add(new ExamAreaGrade { ExamId = examId, StudentId = c.StudentId, AreaId = c.AreaId, Grade = grade, EnteredBy = by });
            else { row.Grade = grade; row.EnteredBy = by; row.UpdatedAt = DateTime.UtcNow; }
            changed++;
        }
        await _db.SaveChangesAsync();
        if (changed > 0)
        {
            var cls = await _db.SchoolClasses.Where(c => c.Id == req.ClassId).Select(c => c.Name).FirstAsync();
            await Audit("Updated", "ExamAreaGrade", examId.ToString(), $"{exam.Name} co-curricular grades of {cls}: {changed} change(s)");
        }
        return Ok(new { changed });
    }

    private async Task<List<ExamArea>> EntryAreasAsync(TeachingAccess access, int classId) =>
        (await _db.ExamAreas.AsNoTracking().Where(a => a.IsActive).OrderBy(a => a.SortOrder).ThenBy(a => a.Id).ToListAsync())
        .Where(a => access.Enters(classId, a.Name)).ToList();

    // ── Weights and the yearly result ───────────────────────────────

    /// <summary>
    /// PUT /api/school/exams/weights { rows: [{ examId, percent }] } — each exam's share of the yearly result: every exam of
    /// the current year, adding up to 100. All empty = no weights (the yearly result adds up all marks).
    /// </summary>
    [HttpPut("weights")]
    [HeadOfficeOnly]   // exams are shared by every branch
    [Authorize(Roles = UserAccess.Admin)]
    public async Task<IActionResult> SaveWeights([FromBody] WeightsRequest req)
    {
        var exams = await _db.Exams.Where(e => e.AcademicYear.IsCurrent).ToListAsync();
        var rows = (req.Rows ?? new()).DistinctBy(r => r.ExamId).ToDictionary(r => r.ExamId, r => r.Percent);
        if (rows.Keys.Any(id => exams.All(e => e.Id != id)) || exams.Any(e => !rows.ContainsKey(e.Id)))
            return BadRequest(new { message = "The exams were changed meanwhile. Reload the page." });
        if (rows.Values.Any(p => p is < 0 or > 100)) return BadRequest(new { message = "A weight is 0% to 100%." });
        var total = rows.Values.Sum(p => p ?? 0);
        var clear = rows.Values.All(p => p is null or 0);
        // Thirds don't add up exactly: 6.67 × 3 = 20.01
        if (!clear && Math.Abs(total - 100) > 0.1m) return BadRequest(new { message = $"The weights add up to {total:0.##}%. They must be 100% together." });
        foreach (var e in exams) e.WeightPercent = clear ? null : Math.Round(rows[e.Id] ?? 0, 2);
        await _db.SaveChangesAsync();
        await Audit("Updated", "Exam", "0", clear ? "Yearly result: marks added up (no weights)"
            : $"Yearly result weights: {string.Join(", ", exams.OrderBy(e => e.SortOrder).Select(e => $"{e.Name} {e.WeightPercent:0.##}%"))}");
        return Ok();
    }

    /// <summary>GET /api/school/exams/annual-results?classId= — the class's yearly result (current year) with rank, and how it is made up.</summary>
    [HttpGet("annual-results")]
    public async Task<IActionResult> AnnualResults([FromQuery] int classId)
    {
        var (year, exams, problem) = await YearExamsAsync(classId);
        if (problem != null) return problem;
        var (subjects, results) = await ResultsAsync(exams, classId, withRemarks: null);
        var shares = ExamResults.YearlyShares(exams);
        return Ok(new
        {
            year = year!.Name,
            exams = exams.Select(e => new { e.Id, e.Name, share = shares == null ? (decimal?)null : Math.Round(shares[e.Id], 2) }),
            subjects = subjects.Select(s => new { s.Id, s.Name, s.Code }),
            results
        });
    }

    /// <summary>The exams of the current year a class sits, in order (admin and the class's teachers).</summary>
    private async Task<(AcademicYear? year, List<Exam> exams, IActionResult? problem)> YearExamsAsync(int classId)
    {
        var me = await SchoolViewer.LoadAsync(_db, User);
        if (me == null || !(me.IsAdmin || me.TeacherClassIds.Contains(classId))) return (null, new(), Forbid());
        var year = await _db.AcademicYears.AsNoTracking().FirstOrDefaultAsync(y => y.IsCurrent);
        if (year == null) return (null, new(), BadRequest(new { message = "Add the academic year first." }));
        var exams = await _db.Exams.AsNoTracking().Where(e => e.AcademicYearId == year.Id && e.Classes.Any(c => c.ClassId == classId))
            .OrderBy(e => e.SortOrder).ThenBy(e => e.Id).ToListAsync();
        return exams.Count == 0 ? (year, exams, BadRequest(new { message = "This class has no exams this year." })) : (year, exams, null);
    }

    // ── Copy last year's exams ──────────────────────────────────────

    /// <summary>
    /// POST /api/school/exams/copy-previous — the previous year's exams for the current year: type, maximum, internal %,
    /// classes (still active), centre, reporting time, instructions and weights. Not the days, date sheets or marks.
    /// Exams whose name is already there are skipped.
    /// </summary>
    [HttpPost("copy-previous")]
    [HeadOfficeOnly]   // shared by every branch
    [Authorize(Roles = UserAccess.Admin)]
    public async Task<IActionResult> CopyPrevious()
    {
        var year = await _db.AcademicYears.FirstOrDefaultAsync(y => y.IsCurrent);
        if (year == null) return BadRequest(new { message = "Add the academic year first (Academic Year in the menu)." });
        var from = await PreviousYearAsync(year);
        if (from == null) return BadRequest(new { message = "There is no earlier year with exams to copy." });
        var old = await _db.Exams.AsNoTracking().Where(e => e.AcademicYearId == from.Id).OrderBy(e => e.SortOrder).ThenBy(e => e.Id).ToListAsync();
        var oldIds = old.Select(e => e.Id).ToList();
        // Every branch's classes, also when the head office has one branch picked
        var classes = await _db.ExamClasses.IgnoreQueryFilters().Where(x => oldIds.Contains(x.ExamId) && x.Class.IsActive)
            .Select(x => new { x.ExamId, x.ClassId }).ToListAsync();
        var current = await _db.Exams.Where(e => e.AcademicYearId == year.Id).ToListAsync();
        var hadWeights = current.Any(e => e.WeightPercent != null);
        var order = current.Count == 0 ? 0 : current.Max(e => e.SortOrder);
        var added = new List<Exam>();
        foreach (var o in old.Where(o => !current.Any(c => string.Equals(c.Name, o.Name, StringComparison.OrdinalIgnoreCase))))
        {
            var e = new Exam
            {
                AcademicYearId = year.Id, Name = o.Name, Kind = o.Kind, MaxMarks = o.MaxMarks, InternalPercent = o.InternalPercent,
                Centre = o.Centre, ReportingTime = o.ReportingTime, Instructions = o.Instructions, SortOrder = ++order
            };
            foreach (var c in classes.Where(c => c.ExamId == o.Id)) e.Classes.Add(new ExamClass { ClassId = c.ClassId });
            added.Add(e);
        }
        if (added.Count == 0) return Ok(new { added = 0, year = from.Name });
        _db.Exams.AddRange(added);
        // Weights only as a complete set: last year's, when this year has none and the exams are the same
        if (!hadWeights)
        {
            var now = current.Concat(added).ToList();
            decimal? Weight(Exam e) => old.FirstOrDefault(o => string.Equals(o.Name, e.Name, StringComparison.OrdinalIgnoreCase))?.WeightPercent;
            if (Math.Abs(now.Sum(e => Weight(e) ?? 0) - 100) <= 0.1m)
                foreach (var e in now) e.WeightPercent = Weight(e) ?? 0;
        }
        await _db.SaveChangesAsync();
        await Audit("Created", "Exam", "0", $"Copied {added.Count} exam(s) from {from.Name} to {year.Name}: {string.Join(", ", added.Select(e => e.Name))}");
        return Ok(new { added = added.Count, year = from.Name });
    }

    /// <summary>The latest year before this one that has exams.</summary>
    private Task<AcademicYear?> PreviousYearAsync(AcademicYear year) =>
        _db.AcademicYears.AsNoTracking().Where(y => y.StartDate < year.StartDate && _db.Exams.Any(e => e.AcademicYearId == y.Id))
            .OrderByDescending(y => y.StartDate).FirstOrDefaultAsync();

    /// <summary>What "Copy last year's exams" would add; null = nothing to copy.</summary>
    private async Task<object?> CopyableAsync(AcademicYear year)
    {
        var from = await PreviousYearAsync(year);
        if (from == null) return null;
        var have = (await _db.Exams.Where(e => e.AcademicYearId == year.Id).Select(e => e.Name).ToListAsync()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var names = (await _db.Exams.Where(e => e.AcademicYearId == from.Id).OrderBy(e => e.SortOrder).ThenBy(e => e.Id).Select(e => e.Name).ToListAsync())
            .Where(n => !have.Contains(n)).ToList();
        return names.Count == 0 ? null : new { year = from.Name, names };
    }
}

public class AreasRequest
{
    public List<AreaRow>? Areas { get; set; }
    /// <summary>The letters, best first.</summary>
    public List<string>? Scale { get; set; }
}

public class AreaRow
{
    /// <summary>0 = new.</summary>
    public int Id { get; set; }
    public string? Name { get; set; }
    public bool IsActive { get; set; } = true;
}

public class AreaGradesRequest
{
    public int ClassId { get; set; }
    public List<AreaGradeCell>? Cells { get; set; }
}

public class AreaGradeCell
{
    public int StudentId { get; set; }
    public int AreaId { get; set; }
    /// <summary>Empty = not graded (removed).</summary>
    [StringLength(10)] public string? Grade { get; set; }
}

public class WeightsRequest
{
    public List<WeightRow>? Rows { get; set; }
}

public class WeightRow
{
    public int ExamId { get; set; }
    public decimal? Percent { get; set; }
}
