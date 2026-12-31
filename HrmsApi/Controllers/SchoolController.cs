using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using HrmsApi.Data;
using HrmsApi.Models;
using HrmsApi.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace HrmsApi.Controllers;

/// <summary>
/// School features: the on/off switch, "who am I" for the web app, classes and children.
/// Parents: <see cref="ParentsController"/>. Announcements and messages have their own controllers.
/// </summary>
[ApiController]
[Route("api/school")]
[Authorize]
[BranchAdminAllowed]   // school groups: branch admins use this (data limited to their branch)
public class SchoolController : ControllerBase
{
    private readonly HrmsDbContext _db;
    private readonly ICompanySettingsService _settings;
    private readonly IAuditService _audit;
    /// <summary>Server secret for the Aadhaar numbers on the India admission form (SecretBox).</summary>
    private readonly string _secret;

    private readonly IMediaStore? _media;
    /// <summary>India: "admission confirmed" WhatsApp to the parents of a new child.</summary>
    private readonly WhatsAppNotices? _whatsApp;

    public SchoolController(HrmsDbContext db, ICompanySettingsService settings, IAuditService audit,
        IConfiguration? config = null, IMediaStore? media = null, WhatsAppNotices? whatsApp = null)
    {
        _db = db; _settings = settings; _audit = audit; _media = media; _whatsApp = whatsApp;
        _secret = config?["Jwt:Key"] ?? "";
    }

    // ── Switch and "me" ─────────────────────────────────────────────

    /// <summary>
    /// GET /api/school/me — whether school features are on, and the user's place in them
    /// (admin, class teacher of which classes, parent of which children). The web app builds its menu from this.
    /// </summary>
    [HttpGet("me")]
    public async Task<IActionResult> Me()
    {
        var company = await _settings.GetAsync();
        var enabled = company.SchoolFeaturesEnabled;
        var me = await SchoolViewer.LoadAsync(_db, User);
        if (me == null) return Unauthorized();

        object? children = null;
        if (enabled && me.IsParent)
            children = await StudentQuery().Where(s => me.ChildIds.Contains(s.Id))
                .OrderBy(s => s.FullName).Select(StudentSummary).ToListAsync();

        var classes = !enabled || !me.IsTeacher ? new List<object>() :
            (await _db.SchoolClasses.Where(c => me.TeacherClassIds.Contains(c.Id))
                .OrderBy(c => c.SortOrder).ThenBy(c => c.Name)
                .Select(c => new { c.Id, c.Name }).ToListAsync()).Cast<object>().ToList();

        // Homework is switched on per school; teachers who only take a subject may give it too
        var teaches = enabled && !me.IsParent && (await TeachingAccess.LoadAsync(_db, me)).Any;
        var homework = enabled && company.HomeworkEnabled && (me.IsParent || teaches);
        // Marks entry (India): the office, class teachers, and subject teachers for their own subjects
        var india = Countries.For(company.Country).Code == Countries.IndiaCode;
        var marks = teaches && india;
        // Admission enquiries (India): admins, and staff the school chose (e.g. the receptionist)
        var enquiries = enabled && india && await Enquiries.MayUseAsync(_db, me);
        // Expenses (India): admins, and staff the school chose
        var expenses = enabled && india && await Expenses.MayUseAsync(_db, me);
        // Library (India), when switched on: who runs it; everyone else sees their own (children's) books
        var hasLibrary = enabled && india && company.LibraryEnabled;
        var library = hasLibrary && await Library.MayRunAsync(_db, me);
        // School store (India), when switched on: who runs it; parents see what their child bought
        var hasStore = enabled && india && company.StoreEnabled;
        var store = hasStore && await Store.MayRunAsync(_db, me);
        // Visitors & Gate (India), when switched on: who works at the gate; other staff answer for their own visitors
        var hasGate = enabled && india && company.GateEnabled;
        var gate = hasGate && await Gate.MayRunAsync(_db, me);
        // School bus (India): a driver or attendant with today's trips to mark; a parent's children who take the bus
        var busTrips = enabled && india && company.BusAttendanceEnabled && me.EmployeeId is { } eid && await Transport.RoutesOf(_db, eid).AnyAsync();
        var busChildIds = enabled && india && me.IsParent
            ? await _db.StudentTransports.Where(t => me.ChildIds.Contains(t.StudentId)).Select(t => t.StudentId).ToListAsync() : new List<int>();

        return Ok(new
        {
            enabled,
            homework,
            marks,
            enquiries,
            expenses,
            library,
            libraryBooks = hasLibrary,
            store,
            storeBought = hasStore,
            gate,
            gateOn = hasGate,
            busTrips,
            busChildIds,
            userId    = me.UserId,
            name      = me.Name,
            isAdmin   = me.IsAdmin,
            isTeacher = enabled && me.IsTeacher,
            isParent  = me.IsParent,
            classes,
            children,
            // The School menu for this company's country (empty when it doesn't apply to this login)
            menu = !enabled ? Array.Empty<SchoolMenuItem>()
                 : me.IsAdmin   ? SchoolMenu.ForAdmin(company.Country, homework, library, store, hasGate)
                 : me.IsTeacher ? SchoolMenu.ForTeacher(company.Country, homework)
                 : teaches ? SchoolMenu.ForSubjectTeacher(homework, marks)
                 : (IReadOnlyList<SchoolMenuItem>)Array.Empty<SchoolMenuItem>(),
            // The school's contact details (Company Settings), for the parent app's "School" page
            school = new
            {
                name    = company.NameForDisplay,
                logoUrl = company.LogoData == null ? null : $"/api/company-settings/logo?v={company.UpdatedAt.Ticks}",
                phone   = company.Phone,
                address = company.Address,
                website = company.Website,
                // Current academic year's name (India "2026-27"), shown in the sidebar; null when none
                academicYear = enabled ? await _db.AcademicYears.AsNoTracking().Where(y => y.IsCurrent).Select(y => y.Name).FirstOrDefaultAsync() : null
            }
        });
    }

    /// <summary>
    /// GET /api/school/today — counters for the staff home screen: of the children this user looks
    /// after (admin: all active children; class teacher: their classes), how many are checked in
    /// and absent today, plus (admins) parents' "I've paid" claims waiting to be confirmed.
    /// </summary>
    [HttpGet("today")]
    [RequiresSchoolFeatures]
    public async Task<IActionResult> Today()
    {
        var me = await SchoolViewer.LoadAsync(_db, User);
        if (me == null || !me.IsStaff) return Forbid();

        var children = _db.Students.AsNoTracking().Where(s => s.IsActive);
        if (!me.IsAdmin)
            children = children.Where(s => s.ClassId != null && me.TeacherClassIds.Contains(s.ClassId.Value));
        var ids = children.Select(s => s.Id);

        var today = SchoolClock.Today;
        var att = _db.StudentAttendance.AsNoTracking().Where(a => a.Date == today && ids.Contains(a.StudentId));

        return Ok(new
        {
            children  = await children.CountAsync(),
            checkedIn = await att.CountAsync(a => a.Status == StudentAttendance.Present && a.CheckInAt != null),
            absent    = await att.CountAsync(a => a.Status == StudentAttendance.Absent),
            feeClaimsPending = me.IsAdmin
                ? await _db.FeePaymentClaims.CountAsync(c => c.Status == FeePaymentClaim.Pending)
                : (int?)null
        });
    }

    /// <summary>PUT /api/school/settings — switch the school features on or off (Company Settings).</summary>
    [HttpPut("settings")]
    [HeadOfficeOnly]   // shared by every branch
    [Authorize(Roles = UserAccess.Admin)]
    public async Task<IActionResult> UpdateSettings([FromBody] SchoolSettingsRequest req)
    {
        var settings = await _settings.GetAsync();
        // "Company" / "School" companies have the switch fixed by their type (Super Admin portal)
        if (!CompanyTypes.AdminControlsSchoolSwitch(settings.CompanyType) && settings.SchoolFeaturesEnabled != req.Enabled)
            return BadRequest(new { message = settings.CompanyType == CompanyTypes.School
                ? "School features are always on for a school. Ask Mars HRMS support to change the company type."
                : "School features are off for this company type. Ask Mars HRMS support to change the company type." });
        if (settings.SchoolFeaturesEnabled != req.Enabled)
        {
            settings.SchoolFeaturesEnabled = req.Enabled;
            settings.UpdatedAt = DateTime.UtcNow;
            await _db.SaveChangesAsync();
            await Audit("Updated", "CompanySettings", "1", $"School features turned {(req.Enabled ? "on" : "off")}");
        }
        return Ok(new { enabled = settings.SchoolFeaturesEnabled });
    }

    /// <summary>GET /api/school/times — the school day's timings (staff: check-in/out defaults).</summary>
    [HttpGet("times")]
    public async Task<IActionResult> GetTimes()
    {
        // The editable Company Settings values, plus the session hours of the price list in force
        var s = await _settings.GetAsync();
        var t = await SchoolTimes.LoadAsync(_db, s);
        var own = SchoolTimes.From(s);
        return Ok(new
        {
            start = own.Start.ToString("HH:mm"), lateAfter = own.LateAfter.ToString("HH:mm"), absentAfter = own.AbsentAfter.ToString("HH:mm"),
            halfDayEnd = own.HalfDayEnd.ToString("HH:mm"), fullDayEnd = own.FullDayEnd.ToString("HH:mm"), daycareEnd = own.DaycareEnd.ToString("HH:mm"),
            autoCheckOutAt = own.AutoCheckOutAt.ToString("HH:mm"), auto = own.Auto,
            priceList = t.PriceList,
            sessions = t.Sessions.Select(x => new { sessionType = x.Key, start = x.Value.Start.ToString("HH:mm"), end = x.Value.End.ToString("HH:mm") })
        });
    }

    /// <summary>
    /// PUT /api/school/times — start, late after, absent after, each session's end, the evening
    /// automatic check-out, and whether the automatic steps run.
    /// </summary>
    [HttpPut("times")]
    [HeadOfficeOnly]   // shared by every branch
    [Authorize(Roles = UserAccess.Admin)]
    public async Task<IActionResult> UpdateTimes([FromBody] SchoolTimesRequest req)
    {
        var fields = new (string? value, string field, string label)[]
        {
            (req.Start, "start", "School starts"), (req.LateAfter, "lateAfter", "Late after"),
            (req.AbsentAfter, "absentAfter", "Absent if not in by"), (req.HalfDayEnd, "halfDayEnd", "Half day ends"),
            (req.FullDayEnd, "fullDayEnd", "Full day ends"), (req.DaycareEnd, "daycareEnd", "Daycare ends"),
            (req.AutoCheckOutAt, "autoCheckOutAt", "Automatic check-out")
        };
        foreach (var (value, field, label) in fields)
            if (!SchoolTimes.IsValid(value)) return BadRequest(new { message = $"{label}: enter a time like 08:30.", field });

        TimeOnly T(string? v) => SchoolTimes.Parse(v, default);
        if (T(req.LateAfter) < T(req.Start))
            return BadRequest(new { message = "\"Late after\" can't be before the school starts.", field = "lateAfter" });
        if (T(req.AbsentAfter) < T(req.LateAfter))
            return BadRequest(new { message = "\"Absent if not in by\" must be on or after \"Late after\".", field = "absentAfter" });
        var latestEnd = new[] { T(req.HalfDayEnd), T(req.FullDayEnd), T(req.DaycareEnd) }.Max();
        if (new[] { T(req.HalfDayEnd), T(req.FullDayEnd), T(req.DaycareEnd) }.Any(e => e <= T(req.Start)))
            return BadRequest(new { message = "Each session must end after the school starts.", field = "fullDayEnd" });
        if (T(req.AutoCheckOutAt) <= latestEnd)
            return BadRequest(new { message = "The automatic check-out must be after the last session ends.", field = "autoCheckOutAt" });

        var s = await _settings.GetAsync();
        s.SchoolStart = req.Start!.Trim(); s.SchoolLateAfter = req.LateAfter!.Trim(); s.SchoolAbsentAfter = req.AbsentAfter!.Trim();
        s.SchoolHalfDayEnd = req.HalfDayEnd!.Trim(); s.SchoolFullDayEnd = req.FullDayEnd!.Trim(); s.SchoolDaycareEnd = req.DaycareEnd!.Trim();
        s.SchoolAutoCheckOutAt = req.AutoCheckOutAt!.Trim(); s.SchoolAutoAttendance = req.Auto;
        s.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();
        await Audit("Updated", "CompanySettings", "1",
            $"School timings: {s.SchoolStart}, late after {s.SchoolLateAfter}, absent after {s.SchoolAbsentAfter}, " +
            $"ends {s.SchoolHalfDayEnd}/{s.SchoolFullDayEnd}/{s.SchoolDaycareEnd}, auto check-out {s.SchoolAutoCheckOutAt}, automatic steps {(req.Auto ? "on" : "off")}");
        return Ok(SchoolTimes.From(s).ToDto());
    }

    // ── Classes ─────────────────────────────────────────────────────

    /// <summary>GET /api/school/classes — admins: all classes; class teachers: their own.</summary>
    [HttpGet("classes")]
    [RequiresSchoolFeatures]
    public async Task<IActionResult> GetClasses()
    {
        var me = await SchoolViewer.LoadAsync(_db, User);
        if (me == null || !me.IsStaff) return Forbid();

        // Classes added elsewhere get their place in the order (see ClassOrder)
        await ClassOrder.RenumberAsync(_db);
        var q = _db.SchoolClasses.AsQueryable();
        if (!me.IsAdmin) q = q.Where(c => me.TeacherClassIds.Contains(c.Id));
        return Ok(await q.OrderBy(c => c.SortOrder).ThenBy(c => c.Name)
            .Select(c => new
            {
                c.Id, c.Name, c.Description, c.SortOrder, c.IsActive, c.ClassTeacherId, c.Standard, c.Section, c.Medium,
                c.BranchId, branchName = c.Branch != null ? c.Branch.Name : null,
                classTeacherName = c.ClassTeacher != null ? c.ClassTeacher.Name : null,
                // Other teachers of the class (parents see only the lead, ClassTeacherName)
                teacherIds   = c.Teachers.Select(t => t.EmployeeId).ToList(),
                teacherNames = c.Teachers.Select(t => t.Employee.Name).ToList(),
                studentCount     = c.Students.Count(s => s.IsActive)
            }).ToListAsync());
    }

    [HttpPost("classes")]
    [Authorize(Roles = UserAccess.Admin)]
    [RequiresSchoolFeatures]
    public async Task<IActionResult> CreateClass([FromBody] SchoolClassRequest req)
    {
        var (branchId, branchError) = await TargetBranchAsync(req.BranchId, null);
        if (branchError != null) return BadRequest(branchError);
        var error = await ValidateClassAsync(req, null, branchId);
        if (error != null) return BadRequest(error);

        var c = new SchoolClass { BranchId = branchId };
        ApplyClass(c, req);
        _db.SchoolClasses.Add(c);
        await _db.SaveChangesAsync();
        await SetTeachersAsync(c, req.TeacherIds);
        await ClassOrder.RenumberAsync(_db);
        if (req.PlaceAfterId is { } after) await ClassOrder.PlaceAsync(_db, c.Id, after);
        await Audit("Created", "SchoolClass", c.Id.ToString(), $"Created class {c.Name}");
        return Ok(new { c.Id });
    }

    /// <summary>
    /// POST /api/school/classes/standard — add the usual Indian classes (Play … 12th) from one class
    /// to another, with sections ("1st-A", "1st-B"). Classes that already exist (same name) are left
    /// as they are, so it can be run again to add more.
    /// </summary>
    [HttpPost("classes/standard")]
    [Authorize(Roles = UserAccess.Admin)]
    [RequiresSchoolFeatures]
    public async Task<IActionResult> CreateStandardClasses([FromBody] StandardClassesRequest req)
    {
        var names = StandardClasses.Names(req.From ?? "", req.To ?? "", req.Sections ?? new());
        if (names.Count == 0) return BadRequest(new { message = "Choose the first and last class (the last can't come before the first)." });
        var (branchId, branchError) = await TargetBranchAsync(req.BranchId, null);
        if (branchError != null) return BadRequest(branchError);

        var medium = string.IsNullOrWhiteSpace(req.Medium) ? null : req.Medium.Trim();
        if (medium != null && !IndiaSchool.Mediums.Contains(medium)) return BadRequest(new { message = "Choose the medium from the list." });
        // Names already used in this branch (another branch may have the same classes)
        var existing = (await _db.SchoolClasses.IgnoreQueryFilters().Where(c => c.BranchId == branchId).Select(c => c.Name).ToListAsync())
            .Select(n => n.Trim().ToLowerInvariant()).ToHashSet();
        var added = new List<string>();
        foreach (var name in names.Where(n => !existing.Contains(n.ToLowerInvariant())))
        {
            // "1st-A" → standard "1st", section "A" (used for promotion to the next class)
            var dash = name.LastIndexOf('-');
            var hasSection = dash > 0 && StandardClasses.Sections.Contains(name[(dash + 1)..]);
            _db.SchoolClasses.Add(new SchoolClass
            {
                Name = name, Medium = medium, BranchId = branchId,
                Standard = hasSection ? name[..dash] : name,
                Section  = hasSection ? name[(dash + 1)..] : null
            });
            added.Add(name);
        }
        await _db.SaveChangesAsync();
        await ClassOrder.RenumberAsync(_db);
        if (added.Count > 0)
            await Audit("Created", "SchoolClass", "0", $"Set up {added.Count} standard class(es): {string.Join(", ", added.Take(20))}{(added.Count > 20 ? " …" : "")}");
        return Ok(new { added = added.Count, skipped = names.Count - added.Count });
    }

    [HttpPut("classes/{id:int}")]
    [Authorize(Roles = UserAccess.Admin)]
    [RequiresSchoolFeatures]
    public async Task<IActionResult> UpdateClass(int id, [FromBody] SchoolClassRequest req)
    {
        var c = await _db.SchoolClasses.FindAsync(id) ?? throw new KeyNotFoundException("Class not found.");
        var (branchId, branchError) = await TargetBranchAsync(req.BranchId, c.BranchId);
        if (branchError != null) return BadRequest(branchError);
        var error = await ValidateClassAsync(req, id, branchId);
        if (error != null) return BadRequest(error);

        ApplyClass(c, req);
        if (c.BranchId != branchId)
        {
            // The head office moved the class to another branch: its children go with it
            c.BranchId = branchId;
            foreach (var s in await _db.Students.IgnoreQueryFilters().Where(s => s.ClassId == id).ToListAsync()) s.BranchId = branchId;
        }
        await _db.SaveChangesAsync();
        await SetTeachersAsync(c, req.TeacherIds);
        await ClassOrder.RenumberAsync(_db);
        if (req.PlaceAfterId is { } after) await ClassOrder.PlaceAsync(_db, c.Id, after);
        await Audit("Updated", "SchoolClass", c.Id.ToString(), $"Updated class {c.Name}");
        return Ok(new { c.Id });
    }

    /// <summary>
    /// PUT /api/school/classes/order { ids } — the classes shown, in the order the school wants them
    /// everywhere; { automatic: true } goes back to the automatic order (Play, Nursery, LKG … 12th).
    /// </summary>
    [HttpPut("classes/order")]
    [Authorize(Roles = UserAccess.Admin)]
    [RequiresSchoolFeatures]
    public async Task<IActionResult> OrderClasses([FromBody] ClassOrderRequest req)
    {
        if (req.Automatic) await ClassOrder.ResetAsync(_db);
        else if (!await ClassOrder.ArrangeAsync(_db, req.Ids ?? new()))
            return BadRequest(new { message = "The classes changed meanwhile. Reload the page and try again." });
        await Audit("Updated", "SchoolClass", "0", req.Automatic ? "Classes back in automatic order" : "Changed the order of the classes");
        return NoContent();
    }

    /// <summary>DELETE /api/school/classes/{id} — only an empty class (move or remove its children first).</summary>
    [HttpDelete("classes/{id:int}")]
    [Authorize(Roles = UserAccess.Admin)]
    [RequiresSchoolFeatures]
    public async Task<IActionResult> DeleteClass(int id)
    {
        var c = await _db.SchoolClasses.FindAsync(id) ?? throw new KeyNotFoundException("Class not found.");
        var children = await _db.Students.CountAsync(s => s.ClassId == id);
        if (children > 0)
            return BadRequest(new { message = $"{c.Name} still has {children} child{(children == 1 ? "" : "ren")}. Move them to another class first, or mark the class inactive." });

        // Past academic years keep their records, without the class
        foreach (var e in await _db.StudentEnrolments.Where(e => e.ClassId == id).ToListAsync()) e.ClassId = null;

        _db.SchoolClasses.Remove(c);
        await _db.SaveChangesAsync();
        await Audit("Deleted", "SchoolClass", id.ToString(), $"Deleted class {c.Name}");
        return NoContent();
    }

    /// <summary>
    /// The branch a class goes into: a branch-limited request's own branch; otherwise the one the head
    /// office chose (required once the company has branches).
    /// </summary>
    private async Task<(int? BranchId, object? Error)> TargetBranchAsync(int? requested, int? current)
    {
        if (_db.BranchFilter != null) return (_db.BranchFilter, null);
        var target = requested ?? current;
        if (target != null && !await _db.Branches.AnyAsync(b => b.Id == target))
            return (null, new { message = "Choose the branch from the list.", field = "branchId" });
        if (target == null && await _db.Branches.AnyAsync())
            return (null, new { message = "Choose the branch for this class (or pick the branch at the top first).", field = "branchId" });
        return (target, null);
    }

    private async Task<object?> ValidateClassAsync(SchoolClassRequest req, int? id, int? branchId)
    {
        // India: standard + section + medium; the name defaults to "6th-B"
        req.Standard = string.IsNullOrWhiteSpace(req.Standard) ? null : req.Standard.Trim();
        req.Section  = string.IsNullOrWhiteSpace(req.Section) ? null : req.Section.Trim().ToUpperInvariant();
        req.Medium   = string.IsNullOrWhiteSpace(req.Medium) ? null : req.Medium.Trim();
        if (req.Standard != null && !StandardClasses.India.Contains(req.Standard))
            return new { message = "Choose the class (standard) from the list.", field = "standard" };
        if (req.Section != null && req.Standard == null)
            return new { message = "Choose the class (standard) for this section.", field = "standard" };
        if (req.Medium != null && !IndiaSchool.Mediums.Contains(req.Medium))
            return new { message = "Choose the medium from the list.", field = "medium" };
        if (string.IsNullOrWhiteSpace(req.Name) && req.Standard != null)
            req.Name = IndiaSchool.ClassName(req.Standard, req.Section);

        var name = (req.Name ?? "").Trim();
        if (name.Length == 0) return new { message = "Enter the class name.", field = "name" };
        // Unique within the branch (two branches can both have "LKG-A")
        if (await _db.SchoolClasses.IgnoreQueryFilters().AnyAsync(c => c.Id != id && c.BranchId == branchId && c.Name.ToLower() == name.ToLower()))
            return new { message = $"There is already a class called {name}.", field = "name" };
        // Teachers work in one branch: only staff of the class's branch (or not tied to a branch)
        var staff = _db.Employees.Where(e => e.IsActive && (branchId == null || e.BranchId == null || e.BranchId == branchId));
        if (req.ClassTeacherId != null && !await staff.AnyAsync(e => e.Id == req.ClassTeacherId))
            return new { message = "Choose an active teacher of this branch as class teacher.", field = "classTeacherId" };
        var others = (req.TeacherIds ?? new()).Distinct().Where(t => t != req.ClassTeacherId).ToList();
        if (others.Count > 0 && await staff.CountAsync(e => others.Contains(e.Id)) != others.Count)
            return new { message = "One of the other teachers is not an active teacher of this branch.", field = "teacherIds" };
        if (others.Count > 0 && req.ClassTeacherId == null)
            return new { message = "Choose the lead teacher first (the one parents see).", field = "classTeacherId" };
        return null;
    }

    /// <summary>The class's other teachers become exactly these (the lead is never listed twice); null = unchanged.</summary>
    private async Task SetTeachersAsync(SchoolClass c, List<int>? teacherIds)
    {
        if (teacherIds == null) return;
        var wanted = teacherIds.Where(t => t != c.ClassTeacherId).ToHashSet();
        var links = await _db.SchoolClassTeachers.Where(t => t.ClassId == c.Id).ToListAsync();
        _db.SchoolClassTeachers.RemoveRange(links.Where(l => !wanted.Contains(l.EmployeeId)));
        foreach (var id in wanted.Where(w => links.All(l => l.EmployeeId != w)))
            _db.SchoolClassTeachers.Add(new SchoolClassTeacher { ClassId = c.Id, EmployeeId = id });
        await _db.SaveChangesAsync();
    }

    private static void ApplyClass(SchoolClass c, SchoolClassRequest req)
    {
        c.Name           = req.Name!.Trim();
        c.Description    = string.IsNullOrWhiteSpace(req.Description) ? null : req.Description.Trim();
        c.ClassTeacherId = req.ClassTeacherId;
        c.IsActive       = req.IsActive;
        // Old clients don't send these: only changed when the request has a standard, or the India
        // form emptied it (ClearStandard)
        if (req.Standard != null || req.ClearStandard)
        {
            c.Standard = req.Standard;
            c.Section  = req.Section;
            c.Medium   = req.Medium;
        }
    }

    // ── Children ────────────────────────────────────────────────────

    /// <summary>
    /// GET /api/school/students?classId=&amp;includeInactive= — admins: every child; class teachers:
    /// children of their classes (with parents' contact details).
    /// </summary>
    [HttpGet("students")]
    [RequiresSchoolFeatures]
    public async Task<IActionResult> GetStudents([FromQuery] int? classId, [FromQuery] bool includeInactive = false)
    {
        var me = await SchoolViewer.LoadAsync(_db, User);
        if (me == null || !me.IsStaff) return Forbid();

        var q = StudentQuery();
        if (!me.IsAdmin) q = q.Where(s => s.ClassId != null && me.TeacherClassIds.Contains(s.ClassId.Value));
        if (classId != null) q = q.Where(s => s.ClassId == classId);
        if (!includeInactive) q = q.Where(s => s.IsActive);

        var list = await q.OrderBy(s => s.Class != null ? s.Class.SortOrder : int.MaxValue)
            .ThenBy(s => s.Class != null ? s.Class.Name : "").ThenBy(s => s.FullName)
            .Select(StudentDetail).ToListAsync();
        if (me.IsAdmin) await FillSiblingsAsync(list);
        await FillRollNumbersAsync(list);
        // India: in roll-number order within each class
        if (list.Any(s => s.RollNo != null))
            list = list.GroupBy(s => s.ClassId, (_, g) => g.OrderBy(s => s.RollNo ?? int.MaxValue).ThenBy(s => s.FullName))
                .SelectMany(g => g).ToList();
        return Ok(list);
    }

    /// <summary>Roll numbers from the current academic year (none while the school has no academic year).</summary>
    private async Task FillRollNumbersAsync(List<StudentDto> list)
    {
        if (list.Count == 0) return;
        var ids = list.Select(s => s.Id).ToList();
        var rolls = await _db.StudentEnrolments.AsNoTracking()
            .Where(e => e.AcademicYear.IsCurrent && e.RollNo != null && ids.Contains(e.StudentId))
            .Select(e => new { e.StudentId, e.RollNo }).ToListAsync();
        foreach (var r in rolls) list.First(s => s.Id == r.StudentId).RollNo = r.RollNo;
    }

    /// <summary>GET /api/school/students/{id} — one child (admin, their class teacher or their parent).</summary>
    [HttpGet("students/{id:int}")]
    [RequiresSchoolFeatures]
    public async Task<IActionResult> GetStudent(int id)
    {
        var me = await SchoolViewer.LoadAsync(_db, User);
        var s = await StudentQuery().Where(x => x.Id == id).Select(StudentDetail).FirstOrDefaultAsync();
        if (s == null) throw new KeyNotFoundException("Child not found.");
        if (me == null || !me.CanSeeStudent(s.Id, s.ClassId)) return Forbid();
        if (me.IsAdmin) await FillSiblingsAsync(new List<StudentDto> { s });
        await FillRollNumbersAsync(new List<StudentDto> { s });
        return Ok(s);
    }

    /// <summary>
    /// Siblings = other children who share a mother, father or guardian (admins only: a parent must
    /// not see the names of a half-sibling's other family). Worked out from the parent links.
    /// </summary>
    private async Task FillSiblingsAsync(List<StudentDto> list)
    {
        var parentIds = list.SelectMany(s => s.Parents).Select(p => p.Id).Distinct().ToList();
        if (parentIds.Count == 0) return;
        var links = await _db.StudentParents.AsNoTracking().Where(sp => parentIds.Contains(sp.ParentId))
            .Select(sp => new
            {
                sp.StudentId, sp.ParentId, sp.Parent.Relationship, sp.Student.FullName, sp.Student.IsActive,
                ClassName = sp.Student.Class != null ? sp.Student.Class.Name : null
            }).ToListAsync();

        foreach (var s in list)
        {
            var mine = s.Parents.Select(p => p.Id).ToHashSet();
            s.Siblings = links.Where(l => l.StudentId != s.Id && mine.Contains(l.ParentId))
                .GroupBy(l => l.StudentId)
                .Select(g =>
                {
                    var rels = g.Select(l => l.Relationship).ToHashSet();
                    var f = g.First();
                    return new SiblingDto
                    {
                        Id = f.StudentId, FullName = f.FullName, ClassName = f.ClassName, IsActive = f.IsActive,
                        Via = rels.Contains("Mother") && rels.Contains("Father") ? "Same parents"
                            : rels.Contains("Mother") ? "Same mother"
                            : rels.Contains("Father") ? "Same father" : "Same guardian"
                    };
                })
                .OrderBy(x => x.FullName).ToList();
        }
    }

    [HttpPost("students")]
    [Authorize(Roles = UserAccess.Admin)]
    [RequiresSchoolFeatures]
    public async Task<IActionResult> CreateStudent([FromBody] StudentRequest req)
    {
        var company = await _settings.GetAsync();
        var india = Countries.For(company.Country).Code == Countries.IndiaCode;
        if (!india) req.Admission = null;   // the admission form's details are for Indian schools
        var error = await ValidateStudentAsync(req, null);
        if (error != null) return BadRequest(error);
        // School groups: a child's branch comes from the class, or from the branch picked at the top
        if (req.ClassId == null && _db.BranchFilter == null && await _db.Branches.AnyAsync())
            return BadRequest(new { message = "Choose the child's class, or pick the branch at the top first.", field = "classId" });

        // India, automatic numbers (School → Admission → Settings): the server always gives the next number at save
        // time (a number typed by the browser is ignored, so two offices saving at once never clash). An admin
        // can correct it afterwards on the child's Edit page.
        if (india && company.AdmissionNoAuto)
        {
            // School groups: the child's branch (from the class, or the branch picked) numbers it
            var branchId = req.ClassId != null
                ? await _db.SchoolClasses.Where(c => c.Id == req.ClassId).Select(c => c.BranchId).FirstOrDefaultAsync()
                : _db.BranchFilter;
            req.AdmissionNo = await IndiaSchool.TakeAdmissionNoAsync(_db, company, branchId);
        }

        var s = new Student();
        ApplyStudent(s, req);
        _db.Students.Add(s);
        // Admitted from an enquiry (School → Enquiries → Admit): it closes together with the child's record
        if (india && req.EnquiryId != null
            && await _db.Enquiries.FirstOrDefaultAsync(e => e.Id == req.EnquiryId && e.Status != Enquiry.Admitted) is { } enquiry)
            EnquiriesController.Admitted(_db, enquiry, s, (await SchoolViewer.LoadAsync(_db, User))?.Name ?? User.Identity?.Name ?? "Office");
        await _db.SaveChangesAsync();
        if (req.Admission != null)
        {
            var a = new StudentAdmission { StudentId = s.Id };
            AdmissionForm.Apply(a, req.Admission, _secret);
            _db.StudentAdmissions.Add(a);
            await _db.SaveChangesAsync();
        }
        await SetParentsAsync(s.Id, req.ParentIds);
        await IndiaSchool.SyncCurrentEnrolmentsAsync(_db, new[] { s.Id });
        await Audit("Created", "Student", s.Id.ToString(), $"Added child {s.FullName}{(s.AdmissionNo != null ? $" (admission no. {s.AdmissionNo})" : "")}");

        // India: "admission confirmed" on WhatsApp (connected + template set; the office can untick it,
        // e.g. when typing in children who joined long ago). Never fails the admission.
        var whatsApp = WhatsAppQueued.None;
        if (india && req.NotifyParents != false && _whatsApp != null)
            whatsApp = await _whatsApp.QueueAdmissionAsync(s.Id, (await SchoolViewer.LoadAsync(_db, User))?.Name ?? User.Identity?.Name ?? "Office",
                byOffice: req.NotifyParents == true);
        return Ok(new { s.Id, s.AdmissionNo, whatsAppQueued = whatsApp.Queued, smsQueued = whatsApp.Sms });
    }

    [HttpPut("students/{id:int}")]
    [Authorize(Roles = UserAccess.Admin)]
    [RequiresSchoolFeatures]
    public async Task<IActionResult> UpdateStudent(int id, [FromBody] StudentRequest req)
    {
        var s = await _db.Students.FindAsync(id) ?? throw new KeyNotFoundException("Child not found.");
        var company = await _settings.GetAsync();
        if (Countries.For(company.Country).Code != Countries.IndiaCode) req.Admission = null;
        // Name and date of birth unchanged: the "already on the list" question was answered when the child was added
        if (string.Equals(s.FullName, req.FullName?.Trim(), StringComparison.OrdinalIgnoreCase) && s.DateOfBirth == req.DateOfBirth?.Date)
            req.AllowDuplicate = true;
        var error = await ValidateStudentAsync(req, id);
        if (error != null) return BadRequest(error);

        // India: during the year a child only changes section; the next class comes with the year-end promotion.
        // A child put in the wrong class by mistake is corrected with a reason, which is logged.
        string? classChange = null;
        if (Countries.For(company.Country).Code == Countries.IndiaCode && s.ClassId != null && s.ClassId != req.ClassId)
        {
            var from = await _db.SchoolClasses.AsNoTracking().FirstOrDefaultAsync(c => c.Id == s.ClassId);
            var to = await _db.SchoolClasses.AsNoTracking().FirstOrDefaultAsync(c => c.Id == req.ClassId);
            if (from != null && (to == null || !IndiaSchool.IsSameStandard(from, to)))
            {
                var reason = req.ClassChangeReason?.Trim();
                if (string.IsNullOrEmpty(reason))
                    return BadRequest(new
                    {
                        message = $"{s.FullName} is in {from.Name}: only its sections can be chosen during the year, and the next class comes with Promotion. " +
                                  "If the class was entered by mistake, use \"Correct class\" on the web (Edit student) and give the reason.",
                        field = "classId"
                    });
                classChange = $"; class corrected from {from.Name} to {to?.Name ?? "no class"}: {reason}";
            }
        }

        ApplyStudent(s, req);
        if (req.Admission != null)
        {
            var a = await _db.StudentAdmissions.FindAsync(id);
            if (a == null) _db.StudentAdmissions.Add(a = new StudentAdmission { StudentId = id });
            AdmissionForm.Apply(a, req.Admission, _secret);
        }
        await _db.SaveChangesAsync();
        await SetParentsAsync(s.Id, req.ParentIds);
        await IndiaSchool.SyncCurrentEnrolmentsAsync(_db, new[] { s.Id });
        await Audit("Updated", "Student", s.Id.ToString(), $"Updated child {s.FullName}{classChange}");
        return Ok(new { s.Id });
    }

    /// <summary>
    /// DELETE /api/school/students/{id} — removes the child, their parent links and message threads.
    /// To keep the history, mark the child inactive instead.
    /// </summary>
    [HttpDelete("students/{id:int}")]
    [Authorize(Roles = UserAccess.Admin)]
    [RequiresSchoolFeatures]
    public async Task<IActionResult> DeleteStudent(int id)
    {
        var s = await _db.Students.FindAsync(id) ?? throw new KeyNotFoundException("Child not found.");
        if (await _db.Conversations.AnyAsync(c => c.StudentId == id && c.Messages.Any()))
            return BadRequest(new { message = $"{s.FullName} has message history. Mark the child inactive instead, so the messages are kept." });
        if (await _db.FeeInvoices.AnyAsync(i => i.StudentId == id) || await _db.StudentFeePlans.AnyAsync(p => p.StudentId == id)
            || await _db.FeeCheques.AnyAsync(c => c.StudentId == id))
            return BadRequest(new { message = $"{s.FullName} has fee invoices. Mark the child inactive instead, so the fee records are kept." });
        if (await _db.TransferCertificates.AnyAsync(t => t.StudentId == id))
            return BadRequest(new { message = $"{s.FullName} has a Transfer Certificate. Children with a TC stay on the list (inactive), so the TC register is kept." });
        if (await _db.IssuedCertificates.AnyAsync(c => c.StudentId == id))
            return BadRequest(new { message = $"{s.FullName} has been given a certificate. Mark the child inactive instead, so the certificate register is kept." });

        if (await _db.LibraryLoans.AnyAsync(l => l.StudentId == id && l.ClosedOn == null))
            return BadRequest(new { message = $"{s.FullName} still has a library book. Take it back first." });
        if (await _db.StoreSaleLines.AnyAsync(l => l.Sale.StudentId == id && l.Waiting > 0 && l.Sale.Status == StoreSale.Active))
            return BadRequest(new { message = $"{s.FullName} paid for something in the school store that isn't given yet. Give it or take it back first." });

        var hasDocuments = await _db.StudentDocuments.AnyAsync(d => d.StudentId == id);
        _db.Students.Remove(s);
        await _db.SaveChangesAsync();
        // Uploaded admission documents (their records went with the child)
        if (hasDocuments && _media != null) _media.DeleteFolder($"{_media.CompanyFolder}/students/{id}");
        await Audit("Deleted", "Student", id.ToString(), $"Deleted child {s.FullName}");
        return NoContent();
    }

    private async Task<object?> ValidateStudentAsync(StudentRequest req, int? id)
    {
        if (string.IsNullOrWhiteSpace(req.FullName)) return new { message = "Enter the child's name.", field = "fullName" };
        if (req.ClassId != null && !await _db.SchoolClasses.AnyAsync(c => c.Id == req.ClassId))
            return new { message = "Choose a class.", field = "classId" };
        if (!Student.SessionTypes.Contains(req.SessionType))
            return new { message = "Choose the session (half day, full day or daycare).", field = "sessionType" };
        if (req.DateOfBirth != null && req.DateOfBirth.Value.Date > SchoolClock.Today)
            return new { message = "Date of birth can't be in the future.", field = "dateOfBirth" };
        // India: a child is admitted from 3 years old (web / mobile show the same message under the box)
        if (req.DateOfBirth != null && SchoolClock.Country.Code == Countries.IndiaCode
            && req.DateOfBirth.Value.Date > SchoolClock.Today.AddYears(-IndiaSchool.MinAdmissionAge))
            return new { message = $"The child must be at least {IndiaSchool.MinAdmissionAge} years old (born on or before {SchoolClock.Today.AddYears(-IndiaSchool.MinAdmissionAge):dd-MM-yyyy}).", field = "dateOfBirth" };
        var adm = req.AdmissionNo?.Trim();
        if (!string.IsNullOrEmpty(adm) && await _db.Students.AnyAsync(s => s.Id != id && s.AdmissionNo == adm))
            return new { message = $"Admission no. {adm} is already used.", field = "admissionNo" };
        if (req.Admission != null)
        {
            var admissionError = AdmissionForm.Validate(req.Admission);
            if (admissionError != null) return admissionError;
            var pen = IndiaSchool.Digits(req.Admission.Pen);
            if (pen.Length > 0 && await _db.StudentAdmissions.AnyAsync(a => a.StudentId != (id ?? 0) && a.Pen == pen))
                return new { message = $"PEN {pen} is already on another child.", field = "admission.pen" };
            var apaar = IndiaSchool.Digits(req.Admission.ApaarId);
            if (apaar.Length > 0 && await _db.StudentAdmissions.AnyAsync(a => a.StudentId != (id ?? 0) && a.ApaarId == apaar))
                return new { message = $"APAAR ID {apaar} is already on another child.", field = "admission.apaarId" };
        }

        var (phone, phoneError) = PhoneNumbers.Normalize(req.EmergencyContactPhone);
        if (phoneError != null) return new { message = "Emergency contact phone: " + phoneError, field = "emergencyContactPhone" };
        req.EmergencyContactPhone = phone;

        var parentIds = req.ParentIds?.Distinct().ToList();
        var chosen = parentIds is { Count: > 0 }
            ? await _db.Parents.AsNoTracking().Where(p => parentIds.Contains(p.Id))
                .Select(p => new { p.FullName, p.Relationship }).ToListAsync()
            : new();

        // Apps that know the rule send NoMother/NoFatherOnRecord: then a mother and a father are
        // required unless the office ticked "no mother / father on record" (single parent).
        if (parentIds != null)
        {
            if (req.NoMotherOnRecord == false && !chosen.Any(p => p.Relationship == "Mother"))
                return new { message = "Choose the child's mother, or tick \"No mother on record\".", field = "motherId" };
            if (req.NoFatherOnRecord == false && !chosen.Any(p => p.Relationship == "Father"))
                return new { message = "Choose the child's father, or tick \"No father on record\".", field = "fatherId" };
        }

        if (parentIds is { Count: > 0 })
        {
            if (chosen.Count != parentIds.Count)
                return new { message = "One of the chosen parents no longer exists. Reload the page.", field = "parentIds" };
            // One mother and one father per child (any number of guardians)
            var twice = chosen.Where(p => p.Relationship != Parent.Guardian).GroupBy(p => p.Relationship)
                .FirstOrDefault(g => g.Count() > 1);
            if (twice != null)
                return new
                {
                    message = $"A child can have only one {twice.Key.ToLower()}: {string.Join(" and ", twice.Select(p => p.FullName))} are both {twice.Key.ToLower()}s. Untick one, or change one to Guardian under School → Parents.",
                    field = "parentIds"
                };
        }

        // Probably the same child entered twice: same name and date of birth (or no date to tell them apart)
        if (!req.AllowDuplicate)
        {
            var name = req.FullName!.Trim().ToLower();
            var dob = req.DateOfBirth?.Date;
            var same = await _db.Students.AsNoTracking()
                .Where(s => s.Id != (id ?? 0) && s.FullName.ToLower() == name
                            && (dob == null || s.DateOfBirth == null || s.DateOfBirth == dob))
                .Select(s => new { s.FullName, s.DateOfBirth, className = s.Class != null ? s.Class.Name : null })
                .FirstOrDefaultAsync();
            if (same != null)
                return new
                {
                    message = $"{same.FullName}" +
                              (same.DateOfBirth != null ? $" (born {same.DateOfBirth:d MMM yyyy})" : "") +
                              (same.className != null ? $" in {same.className}" : "") +
                              " is already on the list. Is this a different child?",
                    field = "fullName",
                    duplicate = true
                };
        }
        return null;
    }

    /// <summary>Links the child to exactly these parents; null leaves the links as they are.</summary>
    private async Task SetParentsAsync(int studentId, List<int>? parentIds)
    {
        if (parentIds == null) return;
        var wanted = parentIds.ToHashSet();
        var links = await _db.StudentParents.Where(sp => sp.StudentId == studentId).ToListAsync();
        _db.StudentParents.RemoveRange(links.Where(l => !wanted.Contains(l.ParentId)));
        foreach (var pid in wanted.Where(w => links.All(l => l.ParentId != w)))
            _db.StudentParents.Add(new StudentParent { StudentId = studentId, ParentId = pid });
        await _db.SaveChangesAsync();
        await SchoolParentFlags.SyncAsync(_db, new[] { studentId });
    }

    private static void ApplyStudent(Student s, StudentRequest req)
    {
        static string? Clean(string? v) => string.IsNullOrWhiteSpace(v) ? null : v.Trim();
        s.FullName              = req.FullName!.Trim();
        s.AdmissionNo           = Clean(req.AdmissionNo);
        s.DateOfBirth           = req.DateOfBirth?.Date;
        s.Gender                = Clean(req.Gender);
        s.ClassId               = req.ClassId;
        s.SessionType           = req.SessionType;
        s.JoinedOn              = req.JoinedOn?.Date;
        s.MedicalNotes          = Clean(req.MedicalNotes);
        s.EmergencyContactName  = Clean(req.EmergencyContactName);
        s.EmergencyContactPhone = Clean(req.EmergencyContactPhone);
        s.Notes                 = Clean(req.Notes);
        s.IsActive              = req.IsActive;
        // Single parent confirmed by the office (only from apps that send it)
        if (req.NoMotherOnRecord != null) s.NoMotherOnRecord = req.NoMotherOnRecord.Value;
        if (req.NoFatherOnRecord != null) s.NoFatherOnRecord = req.NoFatherOnRecord.Value;
    }

    private IQueryable<Student> StudentQuery() => _db.Students.AsNoTracking();

    private static readonly System.Linq.Expressions.Expression<Func<Student, StudentDto>> StudentDetail = s => new StudentDto
    {
        Id = s.Id, FullName = s.FullName, AdmissionNo = s.AdmissionNo, DateOfBirth = s.DateOfBirth, Gender = s.Gender,
        ClassId = s.ClassId, ClassName = s.Class != null ? s.Class.Name : null,
        ClassTeacherName = s.Class != null && s.Class.ClassTeacher != null ? s.Class.ClassTeacher.Name : null,
        SessionType = s.SessionType, JoinedOn = s.JoinedOn, MedicalNotes = s.MedicalNotes,
        EmergencyContactName = s.EmergencyContactName, EmergencyContactPhone = s.EmergencyContactPhone,
        Notes = s.Notes, IsActive = s.IsActive, NoMotherOnRecord = s.NoMotherOnRecord, NoFatherOnRecord = s.NoFatherOnRecord,
        PhotoUpdatedAt = s.PhotoUpdatedAt,
        Parents = s.Parents.Select(sp => new StudentParentDto
        {
            Id = sp.Parent.Id, FullName = sp.Parent.FullName, Relationship = sp.Parent.Relationship,
            Phone = sp.Parent.Phone, Email = sp.Parent.Email, HasLogin = sp.Parent.UserId != null,
            PhotoUpdatedAt = sp.Parent.PhotoUpdatedAt,
            IsActive = sp.Parent.IsActive
        }).ToList()
    };

    /// <summary>What a parent sees about their own child.</summary>
    private static readonly System.Linq.Expressions.Expression<Func<Student, object>> StudentSummary = s => new
    {
        s.Id, s.FullName, s.DateOfBirth, s.Gender, s.SessionType, s.ClassId, s.PhotoUpdatedAt,
        className        = s.Class != null ? s.Class.Name : null,
        classTeacherName = s.Class != null && s.Class.ClassTeacher != null ? s.Class.ClassTeacher.Name : null
    };

    private Task Audit(string action, string entity, string id, string description) =>
        _audit.LogAsync(action, entity, id, description, User.Identity?.Name ?? "unknown",
            int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var uid) ? uid : null,
            null, null, HttpContext.Connection.RemoteIpAddress?.ToString());
}

public class SchoolTimesRequest
{
    public string? Start { get; set; }
    public string? LateAfter { get; set; }
    public string? AbsentAfter { get; set; }
    public string? HalfDayEnd { get; set; }
    public string? FullDayEnd { get; set; }
    public string? DaycareEnd { get; set; }
    public string? AutoCheckOutAt { get; set; }
    /// <summary>Run the automatic reminder / absent / check-out steps.</summary>
    public bool Auto { get; set; } = true;
}

public class SchoolSettingsRequest
{
    public bool Enabled { get; set; }
}

public class StandardClassesRequest
{
    /// <summary>First class, e.g. "Play" or "1st" (StandardClasses.India).</summary>
    public string? From { get; set; }
    /// <summary>Last class, e.g. "8th".</summary>
    public string? To { get; set; }
    /// <summary>Sections, e.g. ["A", "B"]; empty = one class per level without a section.</summary>
    public List<string>? Sections { get; set; }
    /// <summary>Medium of instruction for the new classes (IndiaSchool.Mediums), optional.</summary>
    public string? Medium { get; set; }
    /// <summary>School groups: the branch for the new classes (head office, "All branches" view).</summary>
    public int? BranchId { get; set; }
}

public class ClassOrderRequest
{
    /// <summary>Every class the admin sees, in the wanted order.</summary>
    public List<int>? Ids { get; set; }
    public bool Automatic { get; set; }
}

public class SchoolClassRequest
{
    [StringLength(50)]  public string? Name { get; set; }
    [StringLength(200)] public string? Description { get; set; }
    /// <summary>The lead teacher (the one parents see).</summary>
    public int? ClassTeacherId { get; set; }
    /// <summary>Other teachers of the class (they see its children and answer its parents too); null = unchanged.</summary>
    public List<int>? TeacherIds { get; set; }
    /// <summary>Ignored: the order is set with <see cref="PlaceAfterId"/> or PUT classes/order.</summary>
    public int  SortOrder { get; set; }
    /// <summary>Show the class right after this one (0 = first); null = its automatic place / unchanged.</summary>
    public int? PlaceAfterId { get; set; }
    public bool IsActive { get; set; } = true;
    /// <summary>India: standard ("6th"), section ("B") and medium; empty name = "6th-B".</summary>
    [StringLength(20)] public string? Standard { get; set; }
    [StringLength(10)] public string? Section { get; set; }
    [StringLength(20)] public string? Medium { get; set; }
    /// <summary>The India form emptied the standard: clear standard, section and medium.</summary>
    public bool ClearStandard { get; set; }
    /// <summary>School groups: the class's branch (head office only; a branch admin's classes stay in their branch).</summary>
    public int? BranchId { get; set; }
}

public class StudentRequest
{
    [StringLength(150)] public string? FullName { get; set; }
    [StringLength(30)]  public string? AdmissionNo { get; set; }
    public DateTime? DateOfBirth { get; set; }
    [StringLength(10)]  public string? Gender { get; set; }
    public int? ClassId { get; set; }
    public string SessionType { get; set; } = Student.FullDay;
    public DateTime? JoinedOn { get; set; }
    [StringLength(1000)] public string? MedicalNotes { get; set; }
    [StringLength(150)]  public string? EmergencyContactName { get; set; }
    [StringLength(30)]   public string? EmergencyContactPhone { get; set; }
    [StringLength(1000)] public string? Notes { get; set; }
    public bool IsActive { get; set; } = true;
    /// <summary>Parents to link (they can also be linked from School → Parents); null = leave unchanged.</summary>
    public List<int>? ParentIds { get; set; }
    /// <summary>
    /// Single parent: no mother / father to record. Apps that send these (true or false) must also send
    /// ParentIds, and then a mother and a father are required unless the matching flag is true.
    /// Null = old client: no check, flag unchanged.
    /// </summary>
    public bool? NoMotherOnRecord { get; set; }
    public bool? NoFatherOnRecord { get; set; }
    /// <summary>Save even though a child with the same name and date of birth exists (the office confirmed).</summary>
    public bool AllowDuplicate { get; set; }
    /// <summary>India admission form details (ignored for other countries); null = leave unchanged.</summary>
    public AdmissionDetailsRequest? Admission { get; set; }
    /// <summary>India, Edit: why the child goes to a different class (not just another section) during the year.</summary>
    [StringLength(200)] public string? ClassChangeReason { get; set; }
    /// <summary>New child (India): send the "admission confirmed" WhatsApp to the parents. Null = yes (older apps).</summary>
    public bool? NotifyParents { get; set; }
    /// <summary>New child (India): the enquiry this admission comes from; it becomes Admitted.</summary>
    public int? EnquiryId { get; set; }
}

public class StudentDto
{
    public int Id { get; set; }
    public string FullName { get; set; } = "";
    public string? AdmissionNo { get; set; }
    public DateTime? DateOfBirth { get; set; }
    public string? Gender { get; set; }
    public int? ClassId { get; set; }
    public string? ClassName { get; set; }
    public string? ClassTeacherName { get; set; }
    public string SessionType { get; set; } = "";
    public DateTime? JoinedOn { get; set; }
    public string? MedicalNotes { get; set; }
    public string? EmergencyContactName { get; set; }
    public string? EmergencyContactPhone { get; set; }
    public string? Notes { get; set; }
    public bool IsActive { get; set; }
    public bool NoMotherOnRecord { get; set; }
    public bool NoFatherOnRecord { get; set; }
    /// <summary>Profile photo version (null = none): GET /api/school/students/{id}/photo?v=…</summary>
    public DateTime? PhotoUpdatedAt { get; set; }
    /// <summary>Roll number in the current academic year (India; null without academic years).</summary>
    public int? RollNo { get; set; }
    public List<StudentParentDto> Parents { get; set; } = new();
    /// <summary>Children sharing a parent (admins only; empty for others).</summary>
    public List<SiblingDto> Siblings { get; set; } = new();
}

public class SiblingDto
{
    public int Id { get; set; }
    public string FullName { get; set; } = "";
    public string? ClassName { get; set; }
    public bool IsActive { get; set; }
    /// <summary>"Same parents", "Same mother", "Same father" or "Same guardian".</summary>
    public string Via { get; set; } = "";
}

public class StudentParentDto
{
    public int Id { get; set; }
    public string FullName { get; set; } = "";
    public string Relationship { get; set; } = "";
    public string? Phone { get; set; }
    public string? Email { get; set; }
    public bool HasLogin { get; set; }
    public bool IsActive { get; set; }
    public DateTime? PhotoUpdatedAt { get; set; }
}
