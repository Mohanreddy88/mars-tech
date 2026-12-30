using HrmsApi.Hubs;
using HrmsApi.Models;
using HrmsApi.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace HrmsApi.Controllers;

/// <summary>
/// Results for parents. The office publishes an exam class by class; from then on the parents of that class see
/// their own child's result and progress card (current academic year), and the class's marks are closed until it is
/// unpublished. A school may hold results back while fees are due (<see cref="CompanySettings.ResultsFeeRule"/>),
/// with exceptions per child. Every rule is checked here for the marks and for the PDF alike.
/// </summary>
public partial class ExamsController
{
    public const string FeesDueNow = "DueNow", FeesYear = "Year";

    // ── Office ──────────────────────────────────────────────────────

    /// <summary>GET /api/school/exams/{examId}/publishing — every class that sits the exam: complete results, and published when.</summary>
    [HttpGet("{examId:int}/publishing")]
    [Authorize(Roles = UserAccess.Admin)]
    public async Task<IActionResult> PublishingOverview(int examId)
    {
        var exam = await _db.Exams.AsNoTracking().FirstOrDefaultAsync(e => e.Id == examId) ?? throw new KeyNotFoundException("Exam not found.");
        var classes = await _db.ExamClasses.AsNoTracking().Where(x => x.ExamId == examId && x.Class.IsActive)
            .OrderBy(x => x.Class.SortOrder).ThenBy(x => x.Class.Name).Select(x => new { x.ClassId, x.Class.Name }).ToListAsync();
        var published = await _db.ExamPublications.AsNoTracking().Where(p => p.ExamId == examId).ToDictionaryAsync(p => p.ClassId);
        var rows = new List<object>();
        foreach (var c in classes)
        {
            var (_, results) = await ResultsAsync(new[] { exam }, c.ClassId, withRemarks: null);
            rows.Add(new
            {
                c.ClassId, c.Name, children = results.Count, complete = results.Count(r => r.Complete),
                publishedAt = published.GetValueOrDefault(c.ClassId)?.PublishedAt
            });
        }
        return Ok(rows);
    }

    /// <summary>
    /// POST /api/school/exams/{examId}/publish { classId, notify } — the class's parents can see the results. Children
    /// with missing marks show as "not ready". notify = tell the parents of the children with a complete result.
    /// </summary>
    [HttpPost("{examId:int}/publish")]
    [Authorize(Roles = UserAccess.Admin)]
    public async Task<IActionResult> Publish(int examId, [FromBody] PublishRequest req)
    {
        var (exam, problem) = await CheckAccessAsync(examId, req.ClassId);
        if (problem != null) return problem;
        if (!await _db.AcademicYears.AnyAsync(y => y.Id == exam!.AcademicYearId && y.IsCurrent))
            return BadRequest(new { message = "Only exams of the current academic year can be published." });
        var cls = await _db.SchoolClasses.AsNoTracking().Where(c => c.Id == req.ClassId).Select(c => c.Name).FirstAsync();
        if (await IsPublishedAsync(examId, req.ClassId)) return BadRequest(new { message = $"{exam!.Name} of {cls} is already published." });
        var (_, results) = await ResultsAsync(new[] { exam! }, req.ClassId, withRemarks: null);
        var ready = results.Where(r => r.Complete).ToList();
        if (ready.Count == 0) return BadRequest(new { message = $"No child of {cls} has all marks entered for {exam!.Name} yet." });

        _db.ExamPublications.Add(new ExamPublication { ExamId = examId, ClassId = req.ClassId, PublishedByName = await MyNameAsync() });
        await _db.SaveChangesAsync();
        await Audit("Published", "Exam", examId.ToString(), $"Published {exam!.Name} results of {cls} to parents ({ready.Count} of {results.Count} complete)");

        var told = req.Notify ? await TellParentsAsync(exam, ready) : 0;
        return Ok(new { ready = ready.Count, notReady = results.Count - ready.Count, told });
    }

    /// <summary>DELETE /api/school/exams/{examId}/publish?classId= — hide the results from parents again; marks can be changed.</summary>
    [HttpDelete("{examId:int}/publish")]
    [Authorize(Roles = UserAccess.Admin)]
    public async Task<IActionResult> Unpublish(int examId, [FromQuery] int classId)
    {
        var (exam, problem) = await CheckAccessAsync(examId, classId);
        if (problem != null) return problem;
        var row = await _db.ExamPublications.FirstOrDefaultAsync(p => p.ExamId == examId && p.ClassId == classId);
        if (row == null) return NoContent();
        _db.ExamPublications.Remove(row);
        await _db.SaveChangesAsync();
        var cls = await _db.SchoolClasses.Where(c => c.Id == classId).Select(c => c.Name).FirstAsync();
        await Audit("Unpublished", "Exam", examId.ToString(), $"Unpublished {exam!.Name} results of {cls}");
        return NoContent();
    }

    /// <summary>PUT /api/school/exams/{examId}/fee-waiver { studentId, allow } — show (or hold back again) a child's result although fees are due.</summary>
    [HttpPut("{examId:int}/fee-waiver")]
    [Authorize(Roles = UserAccess.Admin)]
    public async Task<IActionResult> SetFeeWaiver(int examId, [FromBody] FeeWaiverRequest req)
    {
        var child = await _db.Students.AsNoTracking().Where(s => s.Id == req.StudentId && s.IsActive).Select(s => new { s.FullName, s.ClassId }).FirstOrDefaultAsync()
                    ?? throw new KeyNotFoundException("Child not found.");
        if (child.ClassId == null) return BadRequest(new { message = "The child is not in a class." });
        var (exam, problem) = await CheckAccessAsync(examId, child.ClassId.Value);
        if (problem != null) return problem;
        var row = await _db.ExamFeeWaivers.FirstOrDefaultAsync(w => w.ExamId == examId && w.StudentId == req.StudentId);
        if (req.Allow == (row != null)) return NoContent();
        if (req.Allow) _db.ExamFeeWaivers.Add(new ExamFeeWaiver { ExamId = examId, StudentId = req.StudentId, AllowedByName = await MyNameAsync() });
        else _db.ExamFeeWaivers.Remove(row!);
        await _db.SaveChangesAsync();
        await Audit("Updated", "Exam", examId.ToString(), req.Allow
            ? $"{exam!.Name}: {child.FullName}'s parents may see the result although fees are due"
            : $"{exam!.Name}: {child.FullName}'s result is held back while fees are due");
        return NoContent();
    }

    /// <summary>PUT /api/school/exams/results-settings { feeRule, showRank } — what parents need to see results, and whether they see the rank.</summary>
    [HttpPut("results-settings")]
    [HeadOfficeOnly]   // shared by every branch
    [Authorize(Roles = UserAccess.Admin)]
    public async Task<IActionResult> SaveResultsSettings([FromBody] ResultsSettingsRequest req)
    {
        var rule = string.IsNullOrWhiteSpace(req.FeeRule) ? null : req.FeeRule;
        if (rule is not (null or FeesDueNow or FeesYear)) return BadRequest(new { message = "Choose one of the fee rules." });
        var settings = await _db.CompanySettings.FirstAsync(c => c.Id == CompanySettings.SingletonId);
        settings.ResultsFeeRule = rule;
        settings.ResultsShowRank = req.ShowRank;
        settings.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();
        await Audit("Updated", "CompanySettings", "0", "Results for parents: " +
            (rule switch { FeesDueNow => "only when fees due up to today are paid", FeesYear => "only when the whole year's fees are paid", _ => "no fees rule" }) +
            (req.ShowRank ? ", rank shown" : ", rank hidden"));
        return Ok(new { feeRule = rule, showRank = req.ShowRank });
    }

    // ── Parents ─────────────────────────────────────────────────────

    /// <summary>
    /// GET /api/school/exams/my-results?studentId= — a parent's own child: the published exams of the current year, newest
    /// first. state: Ready (with the result), NotReady (marks missing) or FeesDue (no marks are sent, only the amount due).
    /// </summary>
    [HttpGet("my-results")]
    public async Task<IActionResult> MyResults([FromQuery] int studentId)
    {
        var classId = await MyChildClassAsync(studentId);
        if (classId == null) return Forbid();
        var showRank = (await _settings.GetAsync()).ResultsShowRank;
        var rows = classId == 0 ? new() : await ParentExamsAsync(studentId, classId.Value);
        rows.Reverse();
        return Ok(new
        {
            year = await _db.AcademicYears.Where(y => y.IsCurrent).Select(y => y.Name).FirstOrDefaultAsync(),
            exams = rows.Select(r => new
            {
                r.Exam.Id, r.Exam.Name, r.PublishedAt, r.State,
                feesDue = r.State == ResultState.FeesDue ? r.Dues!.Due : (decimal?)null,
                // False = nothing of it is in the parent's Fees page yet (invoice not sent): ask the office
                canPay = r.State == ResultState.FeesDue && r.Dues!.Sent,
                result = r.State == ResultState.Ready ? (showRank ? r.Result : r.Result with { Rank = null }) : null
            })
        });
    }

    /// <summary>GET /api/school/exams/{examId}/my-card?studentId= — a parent's own child's progress card (PDF), under the same rules.</summary>
    [HttpGet("{examId:int}/my-card")]
    public async Task<IActionResult> MyCard(int examId, [FromQuery] int studentId)
    {
        var classId = await MyChildClassAsync(studentId);
        if (classId == null) return Forbid();
        var rows = classId == 0 ? new() : await ParentExamsAsync(studentId, classId.Value);
        var row = rows.FirstOrDefault(r => r.Exam.Id == examId);
        if (row == null) return NotFound(new { message = "This result is not published." });
        if (row.State == ResultState.FeesDue) return BadRequest(new { message = $"Please clear the fees due to see the {row.Exam.Name} results." });
        if (row.State != ResultState.Ready) return BadRequest(new { message = $"The {row.Exam.Name} result is not ready yet." });
        var (subjects, results) = await ResultsAsync(new[] { row.Exam }, classId.Value, withRemarks: examId);
        return await CardsPdfAsync(new[] { row.Exam }, classId.Value, studentId, subjects, results, row.Exam.Name,
            chartOnly: rows.Where(r => r.State == ResultState.Ready).Select(r => r.Exam.Id).ToHashSet());
    }

    // ── helpers ─────────────────────────────────────────────────────

    private static class ResultState { public const string Ready = "Ready", NotReady = "NotReady", FeesDue = "FeesDue"; }

    /// <summary>What holds a result back: the amount due, and whether the parent can see any of it on the Fees page.</summary>
    private sealed record ResultDues(decimal Due, bool Sent);

    private sealed record ParentExam(Exam Exam, DateTime PublishedAt, string State, StudentResult Result, ResultDues? Dues);

    private static string PublishedMessage(Exam exam) =>
        $"{exam.Name} results of this class are published to parents. The office must unpublish them before anything is changed.";

    private Task<bool> IsPublishedAsync(int examId, int classId) =>
        _db.ExamPublications.AnyAsync(p => p.ExamId == examId && p.ClassId == classId);

    private async Task<string> MyNameAsync() => (await SchoolViewer.LoadAsync(_db, User))?.Name ?? User.Identity?.Name ?? "Office";

    /// <summary>The class of the signed-in parent's child (0 = no class); null when it isn't their child.</summary>
    private async Task<int?> MyChildClassAsync(int studentId)
    {
        var me = await SchoolViewer.LoadAsync(_db, User);
        if (me is not { IsParent: true } || !me.ChildIds.Contains(studentId)) return null;
        return await _db.Students.Where(s => s.Id == studentId).Select(s => s.ClassId).FirstOrDefaultAsync() ?? 0;
    }

    /// <summary>The published exams of the child's class this year, in exam order, each with what the parents may see.</summary>
    private async Task<List<ParentExam>> ParentExamsAsync(int studentId, int classId)
    {
        var published = await _db.ExamPublications.AsNoTracking().Include(p => p.Exam)
            .Where(p => p.ClassId == classId && p.Exam.AcademicYear.IsCurrent && p.Exam.Classes.Any(c => c.ClassId == classId))
            .OrderBy(p => p.Exam.SortOrder).ThenBy(p => p.ExamId).ToListAsync();
        if (published.Count == 0) return new();
        var dues = (await ResultDuesAsync(new[] { studentId }, published[0].Exam.AcademicYearId)).GetValueOrDefault(studentId);
        var waived = dues == null ? new() : (await _db.ExamFeeWaivers.Where(w => w.StudentId == studentId).Select(w => w.ExamId).ToListAsync()).ToHashSet();
        var rows = new List<ParentExam>();
        foreach (var p in published)
        {
            var (_, results) = await ResultsAsync(new[] { p.Exam }, classId, withRemarks: p.ExamId);
            var mine = results.FirstOrDefault(r => r.StudentId == studentId);
            if (mine == null) continue;
            var state = !mine.Complete ? ResultState.NotReady
                : dues != null && !waived.Contains(p.ExamId) ? ResultState.FeesDue : ResultState.Ready;
            rows.Add(new ParentExam(p.Exam, p.PublishedAt, state, mine, dues));
        }
        return rows;
    }

    /// <summary>
    /// Children whose results the school's fees rule holds back, with the amount; empty without a rule. "DueNow" = invoices
    /// due up to today; "Year" = everything billed up to the exam's academic year (next year's fees don't count).
    /// </summary>
    private async Task<Dictionary<int, ResultDues>> ResultDuesAsync(IReadOnlyCollection<int> studentIds, int academicYearId)
    {
        var rule = (await _settings.GetAsync()).ResultsFeeRule;
        if (rule is not (FeesDueNow or FeesYear)) return new();
        var open = _db.FeeInvoices.AsNoTracking()
            .Where(i => studentIds.Contains(i.StudentId) && i.Status != FeeInvoice.Void && i.Total > i.AmountPaid);
        if (rule == FeesDueNow)
        {
            var today = SchoolClock.Today;
            open = open.Where(i => i.DueDate <= today);
        }
        else
        {
            var end = await _db.AcademicYears.Where(y => y.Id == academicYearId).Select(y => y.EndDate).FirstAsync();
            var later = _db.StudentFeePlans.Where(p => p.AcademicYear.StartDate > end).Select(p => (int?)p.Id);
            open = open.Where(i => i.StudentFeePlanId == null ? i.DueDate <= end : !later.Contains(i.StudentFeePlanId));
        }
        return (await open.Select(i => new { i.StudentId, due = i.Total - i.AmountPaid, sent = i.SentAt != null }).ToListAsync())
            .GroupBy(i => i.StudentId).ToDictionary(g => g.Key, g => new ResultDues(g.Sum(i => i.due), g.Any(i => i.sent)));
    }

    /// <summary>The publishing part of the staff results page.</summary>
    private async Task<object> PublishingAsync(Exam exam, int classId, List<StudentResult> results)
    {
        var ids = results.Select(r => r.StudentId).ToList();
        var row = await _db.ExamPublications.AsNoTracking().FirstOrDefaultAsync(p => p.ExamId == exam.Id && p.ClassId == classId);
        var isAdmin = User.IsInRole(UserAccess.Admin);
        var dues = isAdmin ? await ResultDuesAsync(ids, exam.AcademicYearId) : new();
        var waived = dues.Count == 0 ? new() : await _db.ExamFeeWaivers.Where(w => w.ExamId == exam.Id && ids.Contains(w.StudentId)).Select(w => w.StudentId).ToListAsync();
        var settings = await _settings.GetAsync();
        return new
        {
            feeRule = settings.ResultsFeeRule, showRank = settings.ResultsShowRank,
            canPublish = isAdmin && await _db.AcademicYears.AnyAsync(y => y.Id == exam.AcademicYearId && y.IsCurrent),
            row?.PublishedAt, publishedBy = row?.PublishedByName,
            held = dues.Select(d => new { studentId = d.Key, due = d.Value.Due, allowed = waived.Contains(d.Key) })
        };
    }

    /// <summary>A notification (and phone push) to each child's parents. No marks are put in it.</summary>
    private async Task<int> TellParentsAsync(Exam exam, List<StudentResult> ready)
    {
        if (_push == null || _live == null) return 0;
        var ids = ready.Select(r => r.StudentId).ToList();
        var logins = (await _db.StudentParents.AsNoTracking()
                .Where(sp => ids.Contains(sp.StudentId) && sp.Parent.IsActive && sp.Parent.UserId != null)
                .Select(sp => new { sp.StudentId, UserId = sp.Parent.UserId!.Value }).ToListAsync())
            .ToLookup(x => x.StudentId, x => x.UserId);
        foreach (var r in ready.Where(r => logins[r.StudentId].Any()))
            await SchoolAlerts.SendAsync(_db, _push, _live, logins[r.StudentId].ToList(), $"{exam.Name} results: {r.FullName}",
                $"The school has published the {exam.Name} results. Tap to open.", "school_results",
                $"/parent/child/{r.StudentId}?view=results", "results", new { studentId = r.StudentId, examId = exam.Id });
        return logins.SelectMany(g => g).Distinct().Count();
    }
}

public class PublishRequest
{
    public int ClassId { get; set; }
    /// <summary>Tell the parents in the app.</summary>
    public bool Notify { get; set; } = true;
}

public class FeeWaiverRequest
{
    public int StudentId { get; set; }
    public bool Allow { get; set; }
}

public class ResultsSettingsRequest
{
    /// <summary>Null / empty = no rule, "DueNow" or "Year".</summary>
    public string? FeeRule { get; set; }
    public bool ShowRank { get; set; }
}
