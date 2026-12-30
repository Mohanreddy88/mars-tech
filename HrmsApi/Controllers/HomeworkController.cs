using HrmsApi.Data;
using HrmsApi.Models;
using HrmsApi.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Net.Http.Headers;

namespace HrmsApi.Controllers;

/// <summary>
/// Homework / diary: teachers give homework per class and subject (photos or PDFs attached), parents see it on their
/// child's page and tick it done. Off until the school switches it on. Access: <see cref="TeachingAccess"/>;
/// the parents' daily notice: <see cref="HomeworkNotices"/>.
/// </summary>
[ApiController]
[Route("api/school/homework")]
[Authorize]
[RequiresSchoolFeatures]
[BranchAdminAllowed]   // school groups: branch admins use this (data limited to their branch)
public class HomeworkController : ControllerBase
{
    private const string FileKind = "homework";
    private const int MaxDaysAhead = 30, ParentDays = 60;
    private static readonly TimeSpan LinkLifetime = TimeSpan.FromHours(12);

    private readonly HrmsDbContext _db;
    private readonly ICompanySettingsService _settings;
    private readonly IMediaStore _media;
    private readonly IAuditService _audit;

    public HomeworkController(HrmsDbContext db, ICompanySettingsService settings, IMediaStore media, IAuditService audit)
    {
        _db = db; _settings = settings; _media = media; _audit = audit;
    }

    // ── Settings (Company Settings) ──

    [HttpGet("settings")]
    [Authorize(Roles = UserAccess.Admin)]
    public async Task<IActionResult> GetSettings() => Ok(SettingsDto(await _settings.GetAsync()));

    /// <summary>PUT /api/school/homework/settings — switch homework on or off and set the time parents are told.</summary>
    [HttpPut("settings")]
    [HeadOfficeOnly]   // shared by every branch
    [Authorize(Roles = UserAccess.Admin)]
    public async Task<IActionResult> SaveSettings([FromBody] HomeworkSettingsRequest req)
    {
        if (!SchoolTimes.IsValid(req.NoticeAt)) return BadRequest(new { message = "Tell parents at: enter a time like 16:30." });
        var s = await _settings.GetAsync();
        s.HomeworkEnabled = req.Enabled;
        s.HomeworkNoticeAt = req.NoticeAt!.Trim();
        s.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();
        await AuditAsync("Updated", "CompanySettings", "1", $"Homework {(req.Enabled ? "on" : "off")}, parents told at {s.HomeworkNoticeAt}");
        return Ok(SettingsDto(s));
    }

    private static object SettingsDto(CompanySettings s) => new
    {
        enabled = s.HomeworkEnabled,
        noticeAt = SchoolTimes.Parse(s.HomeworkNoticeAt, HomeworkNotices.DefaultAt).ToString("HH:mm")
    };

    // ── Staff ──

    /// <summary>
    /// GET /api/school/homework?date= — one day's homework of the classes this user may see, with those classes
    /// (their subjects to choose from) and the next school day (the usual due date).
    /// </summary>
    [HttpGet]
    public async Task<IActionResult> Day([FromQuery] DateTime? date)
    {
        var (me, access, denied) = await StaffAsync();
        if (denied != null) return denied;
        var today = SchoolClock.Today;
        var day = (date ?? today).Date;

        var classes = _db.SchoolClasses.AsNoTracking().Where(c => c.IsActive);
        if (!me!.IsAdmin) { var ids = access!.ClassIds; classes = classes.Where(c => ids.Contains(c.Id)); }
        var list = await classes.OrderBy(c => c.SortOrder).ThenBy(c => c.Name)
            .Select(c => new { c.Id, c.Name, children = c.Students.Count(s => s.IsActive) }).ToListAsync();
        var classIds = list.Select(c => c.Id).ToList();
        var subjects = await SubjectsAsync(classIds.Where(access!.Full).ToList());
        var rows = await _db.Homework.AsNoTracking().Where(h => h.Date == day && classIds.Contains(h.ClassId))
            .Include(h => h.Files).OrderBy(h => h.Id).ToListAsync();

        return Ok(new
        {
            date = Ymd(day), today = Ymd(today), nextSchoolDay = Ymd(await NextSchoolDayAsync(day)),
            maxDate = Ymd(today.AddDays(MaxDaysAhead)),
            isSchoolDay = await IsSchoolDayAsync(day),
            noticeAt = SchoolTimes.Parse((await _settings.GetAsync()).HomeworkNoticeAt, HomeworkNotices.DefaultAt).ToString("HH:mm"),
            me.IsAdmin,
            classes = list.Select(c => new
            {
                c.Id, c.Name, c.children,
                // Teachers who only take a subject here choose from their own subjects
                anySubject = access.Full(c.Id),
                subjects = access.Full(c.Id) ? subjects[c.Id].ToList() : access.OwnSubjects(c.Id).ToList(),
                rows = rows.Where(h => h.ClassId == c.Id).Select(h => Dto(h, access.CanEdit(h))).ToList()
            })
        });
    }

    /// <summary>POST /api/school/homework — the same homework for one or more classes; returns one id per class.</summary>
    [HttpPost]
    public async Task<IActionResult> Create([FromBody] HomeworkRequest req)
    {
        var (me, access, denied) = await StaffAsync();
        if (denied != null) return denied;
        var today = SchoolClock.Today;
        var day = (req.Date ?? today).Date;
        var classIds = (req.ClassIds ?? new()).Distinct().ToList();
        if (classIds.Count == 0) return BadRequest(new { message = "Choose a class." });
        if (day < today) return BadRequest(new { message = "Homework can be added for today or a later day, not an earlier one." });
        if (day > today.AddDays(MaxDaysAhead)) return BadRequest(new { message = $"Homework can be planned up to {MaxDaysAhead} days ahead." });
        var due = (req.DueDate ?? await NextSchoolDayAsync(day)).Date;
        if (Check(req, day, due) is { } error) return BadRequest(new { message = error });

        var classes = await _db.SchoolClasses.AsNoTracking().Where(c => classIds.Contains(c.Id) && c.IsActive)
            .Select(c => new { c.Id, c.Name }).ToListAsync();
        if (classes.Count != classIds.Count) return BadRequest(new { message = "Choose a class." });
        var subject = req.Subject!.Trim();
        var refused = classes.FirstOrDefault(c => !access!.CanGive(c.Id, subject));
        if (refused != null)
            return access!.CanSee(refused.Id)
                ? BadRequest(new { message = $"You can give homework only for your own subjects in {refused.Name}." })
                : Forbid();

        var rows = classIds.Select(id => new Homework
        {
            ClassId = id, Date = day, Subject = subject, Text = req.Text!.Trim(), DueDate = due,
            CreatedByUserId = me!.UserId, CreatedByName = me.Name, CreatedAt = DateTime.UtcNow
        }).ToList();
        _db.Homework.AddRange(rows);
        await _db.SaveChangesAsync();
        return Ok(new { ids = rows.Select(h => h.Id).ToList() });
    }

    /// <summary>PUT /api/school/homework/{id} — change the subject, text or due date (its author or the office).</summary>
    [HttpPut("{id:int}")]
    public async Task<IActionResult> Update(int id, [FromBody] HomeworkRequest req)
    {
        var (_, access, h, denied) = await EditableAsync(id);
        if (denied != null) return denied;
        var due = (req.DueDate ?? h!.DueDate).Date;
        if (Check(req, h!.Date, due) is { } error) return BadRequest(new { message = error });
        if (!access!.CanGive(h.ClassId, req.Subject!)) return BadRequest(new { message = "You can give homework only for your own subjects in this class." });
        h.Subject = req.Subject!.Trim(); h.Text = req.Text!.Trim(); h.DueDate = due; h.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();
        return Ok(new { h.Id });
    }

    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Delete(int id)
    {
        var (_, _, h, denied) = await EditableAsync(id);
        if (denied != null) return denied;
        var className = await _db.SchoolClasses.Where(c => c.Id == h!.ClassId).Select(c => c.Name).FirstOrDefaultAsync();
        _db.Homework.Remove(h!);
        await _db.SaveChangesAsync();
        _media.DeleteFolder(Folder(id));
        await AuditAsync("Deleted", "Homework", id.ToString(), $"Deleted {h!.Subject} homework of {className}, {Ymd(h.Date)}");
        return NoContent();
    }

    // ── Files ──

    /// <summary>POST /api/school/homework/files?ids=1&amp;ids=2 (multipart "file") — one photo or PDF for the homework just given (each class keeps its own copy).</summary>
    [HttpPost("files")]
    [RequestSizeLimit(Homework.MaxFileBytes + 1024 * 1024)]
    public async Task<IActionResult> AddFile([FromQuery] List<int> ids, IFormFile file, CancellationToken ct)
    {
        ids = ids.Distinct().ToList();
        if (ids.Count == 0) return BadRequest(new { message = "Choose the homework." });
        if (file == null || file.Length == 0) return BadRequest(new { message = "Choose a photo or PDF." });
        if (file.Length > Homework.MaxFileBytes) return BadRequest(new { message = "Each file must be 10 MB or smaller." });
        var (_, access, denied) = await StaffAsync();
        if (denied != null) return denied;
        var rows = await _db.Homework.Include(h => h.Files).Where(h => ids.Contains(h.Id)).ToListAsync(ct);
        if (rows.Count != ids.Count) return NotFound(new { message = "Homework not found." });
        if (rows.Any(h => !access!.CanEdit(h))) return Forbid();
        if (rows.Any(h => h.Files.Count >= Homework.MaxFiles)) return BadRequest(new { message = $"Homework can have at most {Homework.MaxFiles} files." });

        // Type from the file's first bytes, never from its name
        var head = new byte[8];
        await using (var peek = file.OpenReadStream()) { _ = await peek.ReadAtLeastAsync(head, head.Length, false, ct); }
        var (type, ext) = Detect(head);
        if (type == null) return BadRequest(new { message = "Attach a photo (JPG, PNG) or a PDF." });

        var name = Path.GetFileNameWithoutExtension(file.FileName ?? "");
        name = (string.IsNullOrWhiteSpace(name) ? "homework" : name.Length > 150 ? name[..150] : name) + ext;
        var saved = new List<HomeworkFile>();
        try
        {
            foreach (var h in rows)
            {
                await using var stream = file.OpenReadStream();
                var (path, size) = await _media.SaveAsync(Folder(h.Id), ext!, stream, Homework.MaxFileBytes, ct);
                saved.Add(new HomeworkFile { HomeworkId = h.Id, FileName = name, ContentType = type, SizeBytes = size, StoragePath = path, CreatedAt = DateTime.UtcNow });
            }
            _db.HomeworkFiles.AddRange(saved);
            await _db.SaveChangesAsync(ct);
        }
        catch
        {
            foreach (var f in saved) _media.Delete(f.StoragePath);   // no files without a record
            throw;
        }
        return Ok(saved.Select(FileDto));
    }

    [HttpDelete("files/{fileId:int}")]
    public async Task<IActionResult> DeleteFile(int fileId)
    {
        var f = await _db.HomeworkFiles.FirstOrDefaultAsync(x => x.Id == fileId) ?? throw new KeyNotFoundException("File not found.");
        var (_, _, _, denied) = await EditableAsync(f.HomeworkId);
        if (denied != null) return denied;
        _db.HomeworkFiles.Remove(f);
        await _db.SaveChangesAsync();
        _media.Delete(f.StoragePath);
        return NoContent();
    }

    /// <summary>GET /api/school/homework/files/{fileId}[?exp=&amp;sig=] — the file: a signed link from a response, or a login that may see it.</summary>
    [HttpGet("files/{fileId:int}")]
    [AllowAnonymous]
    public async Task<IActionResult> GetFile(int fileId, [FromQuery] long exp = 0, [FromQuery] string? sig = null)
    {
        var f = await _db.HomeworkFiles.AsNoTracking().Include(x => x.Homework).FirstOrDefaultAsync(x => x.Id == fileId)
                ?? throw new KeyNotFoundException("File not found.");
        if (!_media.Verify(FileKind, fileId, exp, sig))
        {
            if (User.Identity?.IsAuthenticated != true) return Unauthorized();
            if (await OffAsync() is { } off) return off;
            var me = await SchoolViewer.LoadAsync(_db, User);
            if (me == null || !await MaySeeAsync(me, f.Homework)) return Forbid();
        }
        var full = _media.FullPath(f.StoragePath) ?? throw new KeyNotFoundException("The file is missing.");
        Response.Headers[HeaderNames.CacheControl] = "private, max-age=43200";
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        var cd = new ContentDispositionHeaderValue("inline");
        cd.SetHttpFileName(f.FileName);
        Response.Headers[HeaderNames.ContentDisposition] = cd.ToString();
        return PhysicalFile(full, f.ContentType);
    }

    // ── Parents ──

    /// <summary>
    /// GET /api/school/homework/child/{studentId} — homework of the child's class given up to today: due soon first
    /// (nearest due date), then earlier homework of the last 60 days, newest first. Parents of the child only.
    /// </summary>
    [HttpGet("child/{studentId:int}")]
    public async Task<IActionResult> ForChild(int studentId)
    {
        if (await OffAsync() is { } off) return off;
        var me = await SchoolViewer.LoadAsync(_db, User);
        if (me == null || !me.IsParent || !me.ChildIds.Contains(studentId)) return Forbid();
        var classId = await _db.Students.Where(s => s.Id == studentId).Select(s => s.ClassId).FirstOrDefaultAsync();
        var today = SchoolClock.Today;
        var from = today.AddDays(-ParentDays);
        var rows = classId == null ? new List<Homework>() : await _db.Homework.AsNoTracking()
            .Where(h => h.ClassId == classId && h.Date <= today && (h.Date >= from || h.DueDate >= today))
            .Include(h => h.Files).ToListAsync();
        var done = (await _db.HomeworkDone.AsNoTracking().Where(d => d.StudentId == studentId && d.Homework.ClassId == classId)
            .Select(d => d.HomeworkId).ToListAsync()).ToHashSet();
        object Item(Homework h) => new
        {
            h.Id, date = Ymd(h.Date), h.Subject, h.Text, dueDate = Ymd(h.DueDate), teacher = h.CreatedByName,
            done = done.Contains(h.Id), files = h.Files.OrderBy(f => f.Id).Select(FileDto).ToList()
        };
        return Ok(new
        {
            today = Ymd(today),
            dueSoon = rows.Where(h => h.DueDate >= today).OrderBy(h => h.DueDate).ThenBy(h => h.Id).Select(Item).ToList(),
            earlier = rows.Where(h => h.DueDate < today).OrderByDescending(h => h.Date).ThenBy(h => h.Id).Select(Item).ToList()
        });
    }

    /// <summary>PUT /api/school/homework/{id}/done — the parent's own tick for their child.</summary>
    [HttpPut("{id:int}/done")]
    public async Task<IActionResult> SetDone(int id, [FromBody] HomeworkDoneRequest req)
    {
        if (await OffAsync() is { } off) return off;
        var me = await SchoolViewer.LoadAsync(_db, User);
        if (me == null || !me.IsParent || !me.ChildIds.Contains(req.StudentId)) return Forbid();
        var classId = await _db.Students.Where(s => s.Id == req.StudentId).Select(s => s.ClassId).FirstOrDefaultAsync();
        var today = SchoolClock.Today;
        if (!await _db.Homework.AnyAsync(h => h.Id == id && h.ClassId == classId && h.Date <= today))
            return NotFound(new { message = "Homework not found." });
        var row = await _db.HomeworkDone.FirstOrDefaultAsync(d => d.HomeworkId == id && d.StudentId == req.StudentId);
        if (req.Done == (row != null)) return NoContent();
        if (req.Done) _db.HomeworkDone.Add(new HomeworkDone { HomeworkId = id, StudentId = req.StudentId, DoneAt = DateTime.UtcNow });
        else _db.HomeworkDone.Remove(row!);
        try { await _db.SaveChangesAsync(); }
        catch (DbUpdateException) { _db.ChangeTracker.Clear(); }   // both parents ticked at the same moment: it is ticked
        return NoContent();
    }

    // ── helpers ──

    private async Task<IActionResult?> OffAsync() =>
        (await _settings.GetAsync()).HomeworkEnabled ? null
            : BadRequest(new { message = "Homework is switched off for this school (Company Settings → School features)." });

    private async Task<(SchoolViewer? me, TeachingAccess? access, IActionResult? denied)> StaffAsync()
    {
        if (await OffAsync() is { } off) return (null, null, off);
        var me = await SchoolViewer.LoadAsync(_db, User);
        if (me == null || me.IsParent) return (me, null, Forbid());
        var access = await TeachingAccess.LoadAsync(_db, me);
        return (me, access, access.Any ? null : Forbid());
    }

    private async Task<(SchoolViewer? me, TeachingAccess? access, Homework? h, IActionResult? denied)> EditableAsync(int id)
    {
        var (me, access, denied) = await StaffAsync();
        if (denied != null) return (me, access, null, denied);
        var h = await _db.Homework.FirstOrDefaultAsync(x => x.Id == id) ?? throw new KeyNotFoundException("Homework not found.");
        return (me, access, h, access!.CanEdit(h) ? null : Forbid());
    }

    private async Task<bool> MaySeeAsync(SchoolViewer me, Homework h)
    {
        if (me.IsParent)
            return h.Date <= SchoolClock.Today && await _db.Students.AnyAsync(s => me.ChildIds.Contains(s.Id) && s.ClassId == h.ClassId);
        return (await TeachingAccess.LoadAsync(_db, me)).CanSee(h.ClassId);
    }

    /// <summary>
    /// Subjects to choose from, per class: the class's subjects (India); else the ones used in earlier homework
    /// and on the timetable. Only suggestions — another name can be typed.
    /// </summary>
    private async Task<ILookup<int, string>> SubjectsAsync(List<int> classIds)
    {
        var set = await _db.ClassSubjects.AsNoTracking().Where(x => classIds.Contains(x.ClassId))
            .OrderBy(x => x.Subject.SortOrder).ThenBy(x => x.Subject.Name)
            .Select(x => new { x.ClassId, x.Subject.Name }).ToListAsync();
        var without = classIds.Except(set.Select(x => x.ClassId)).ToList();
        var used = without.Count == 0 ? new() : await _db.Homework.AsNoTracking().Where(h => without.Contains(h.ClassId))
            .Select(h => new { h.ClassId, Name = h.Subject }).Distinct().ToListAsync();
        var today = SchoolClock.Today;
        var plan = without.Count == 0 ? new() : await _db.TimetableSlots.AsNoTracking()
            .Where(s => without.Contains(s.ClassId) && (s.RemovedOn == null || s.RemovedOn > today))
            .Select(s => new { s.ClassId, Name = s.Subject }).Distinct().ToListAsync();
        return set.Concat(used.Concat(plan).OrderBy(x => x.Name))
            .GroupBy(x => (x.ClassId, Name: x.Name.Trim().ToLowerInvariant())).Select(g => g.First())
            .ToLookup(x => x.ClassId, x => x.Name.Trim());
    }

    private async Task<bool> IsSchoolDayAsync(DateTime day) =>
        SchoolClock.IsSchoolWeekday(day) && !await _db.PublicHolidays.AnyAsync(h => h.Date.Date == day);

    private async Task<DateTime> NextSchoolDayAsync(DateTime day)
    {
        var last = day.AddDays(60);
        var holidays = (await _db.PublicHolidays.Where(h => h.Date > day && h.Date <= last).Select(h => h.Date).ToListAsync())
            .Select(d => d.Date).ToHashSet();
        for (var d = day.AddDays(1); d <= last; d = d.AddDays(1))
            if (SchoolClock.IsSchoolWeekday(d) && !holidays.Contains(d)) return d;
        return day.AddDays(1);
    }

    private static string? Check(HomeworkRequest req, DateTime day, DateTime due) =>
        string.IsNullOrWhiteSpace(req.Subject) ? "Enter the subject."
        : req.Subject.Trim().Length > 100 ? "Keep the subject under 100 characters."
        : string.IsNullOrWhiteSpace(req.Text) ? "Write the homework."
        : req.Text.Trim().Length > 2000 ? "Keep the homework under 2000 characters."
        : due < day ? "The due date can't be before the homework's date."
        : due > day.AddDays(90) ? "The due date can be at most 90 days later." : null;

    /// <summary>(content type, extension) from the first bytes; nulls when not a photo or PDF.</summary>
    internal static (string? type, string? ext) Detect(byte[] b) =>
        b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF ? ("image/jpeg", ".jpg")
        : b[0] == 0x89 && b[1] == 0x50 && b[2] == 0x4E && b[3] == 0x47 ? ("image/png", ".png")
        : b[0] == (byte)'%' && b[1] == (byte)'P' && b[2] == (byte)'D' && b[3] == (byte)'F' ? ("application/pdf", ".pdf")
        : (null, null);

    private string Folder(int id) => $"{_media.CompanyFolder}/homework/{id}";
    private static string Ymd(DateTime d) => d.ToString("yyyy-MM-dd");

    private object FileDto(HomeworkFile f) => new
    {
        f.Id, f.HomeworkId, f.FileName, f.ContentType, f.SizeBytes,
        url = $"school/homework/files/{f.Id}?{_media.Sign(FileKind, f.Id, LinkLifetime)}"
    };

    private object Dto(Homework h, bool canEdit) => new
    {
        h.Id, h.ClassId, date = Ymd(h.Date), h.Subject, h.Text, dueDate = Ymd(h.DueDate), h.CreatedByName, h.CreatedAt,
        told = h.NotifiedAt != null, canEdit, files = h.Files.OrderBy(f => f.Id).Select(FileDto).ToList()
    };

    private Task AuditAsync(string action, string entity, string id, string text) =>
        _audit.LogAsync(action, entity, id, text, User.Identity?.Name ?? "unknown",
            int.TryParse(User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value, out var uid) ? uid : null,
            null, null, HttpContext.Connection.RemoteIpAddress?.ToString());
}

public class HomeworkRequest
{
    /// <summary>Classes to give it to (new homework only).</summary>
    public List<int>? ClassIds { get; set; }
    public DateTime?  Date     { get; set; }
    public string?    Subject  { get; set; }
    public string?    Text     { get; set; }
    /// <summary>Empty = the next school day.</summary>
    public DateTime?  DueDate  { get; set; }
}

public class HomeworkDoneRequest
{
    public int  StudentId { get; set; }
    public bool Done      { get; set; }
}

public class HomeworkSettingsRequest
{
    public bool    Enabled  { get; set; }
    /// <summary>"HH:mm", school time.</summary>
    public string? NoticeAt { get; set; }
}
