using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using System.Text.Json;
using ClosedXML.Excel;
using HrmsApi.Data;
using HrmsApi.Models;
using HrmsApi.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.EntityFrameworkCore;

namespace HrmsApi.Controllers;

/// <summary>
/// Admission for Indian schools (School → Admission, School → Academic Year): the admission form's
/// choices and settings, the child's admission details, Aadhaar (shown only on request, logged),
/// documents, academic years, roll numbers, year-end promotion and the Admission Register.
/// The child itself is saved through SchoolController (StudentRequest.Admission).
/// </summary>
[ApiController]
[Route("api/school/admission")]
[Authorize(Roles = UserAccess.Admin)]
[RequiresSchoolFeatures]
[RequiresIndia]
[BranchAdminAllowed]   // school groups: branch admins use this (data limited to their branch)
public class AdmissionController : ControllerBase
{
    private const long MaxDocumentBytes = 5 * 1024 * 1024;

    private readonly HrmsDbContext _db;
    private readonly ICompanySettingsService _settings;
    private readonly IAuditService _audit;
    private readonly IMediaStore _media;
    private readonly string _secret;

    public AdmissionController(HrmsDbContext db, ICompanySettingsService settings, IAuditService audit,
        IMediaStore media, IConfiguration config)
    {
        _db = db; _settings = settings; _audit = audit; _media = media;
        _secret = config["Jwt:Key"] ?? "";
    }

    // ── Form choices and settings ───────────────────────────────────

    /// <summary>GET /api/school/admission/options — the lists for the admission form, and the admission-number settings.</summary>
    [HttpGet("options")]
    public async Task<IActionResult> Options()
    {
        var s = await _settings.GetAsync();
        var year = await _db.AcademicYears.AsNoTracking().Where(y => y.IsCurrent).Select(y => new { y.Id, y.Name }).FirstOrDefaultAsync();
        return Ok(new
        {
            categories = IndiaSchool.Categories, religions = IndiaSchool.Religions, bloodGroups = IndiaSchool.BloodGroups,
            mediums = IndiaSchool.Mediums, motherTongues = IndiaSchool.MotherTongues, cwsnTypes = IndiaSchool.CwsnTypes,
            states = new[] { IndiaSchool.Telangana }, districts = IndiaSchool.TelanganaDistricts,
            documentTypes = IndiaSchool.DocumentTypes, standards = StandardClasses.India, sections = StandardClasses.Sections,
            currentYear = year,
            settings = new { auto = s.AdmissionNoAuto, prefix = s.AdmissionNoPrefix, next = s.AdmissionNoNext, udiseCode = s.SchoolUdiseCode }
        });
    }

    /// <summary>
    /// GET /api/school/admission/next-number?classId= — the admission number the next child would get
    /// (the class decides the branch in a school group). Only a preview: the number is given when the child is saved.
    /// </summary>
    [HttpGet("next-number")]
    public async Task<IActionResult> NextNumber([FromQuery] int? classId)
    {
        var s = await _settings.GetAsync();
        if (!s.AdmissionNoAuto) return Ok(new { auto = false, number = (string?)null });
        var branchId = classId != null
            ? await _db.SchoolClasses.Where(c => c.Id == classId).Select(c => c.BranchId).FirstOrDefaultAsync()
            : _db.BranchFilter;
        return Ok(new { auto = true, number = await IndiaSchool.PeekAdmissionNoAsync(_db, s, branchId) });
    }

    /// <summary>PUT /api/school/admission/settings — automatic admission numbers: on/off, prefix, next number.</summary>
    [HttpPut("settings")]
    [HeadOfficeOnly]   // shared by every branch
    public async Task<IActionResult> UpdateSettings([FromBody] AdmissionSettingsRequest req)
    {
        var prefix = string.IsNullOrWhiteSpace(req.Prefix) ? null : req.Prefix.Trim();
        if (prefix is { Length: > 20 }) return BadRequest(new { message = "The prefix can have up to 20 characters.", field = "prefix" });
        if (req.Next is < 1 or > 99_999_999) return BadRequest(new { message = "The next number must be between 1 and 99,999,999.", field = "next" });
        var udise = string.IsNullOrWhiteSpace(req.UdiseCode) ? null : req.UdiseCode.Trim();
        if (udise != null && (udise.Length != 11 || !udise.All(char.IsDigit)))
            return BadRequest(new { message = "The school's UDISE code has 11 digits.", field = "udiseCode" });

        var s = await _settings.GetAsync();
        s.AdmissionNoAuto = req.Auto;
        s.AdmissionNoPrefix = prefix;
        s.AdmissionNoNext = req.Next;
        if (req.UdiseCode != null) s.SchoolUdiseCode = udise;
        s.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();
        await Audit("Updated", "CompanySettings", "1", $"Admission numbers: automatic {(req.Auto ? "on" : "off")}, next {prefix}{req.Next}");
        return Ok(new { auto = s.AdmissionNoAuto, prefix = s.AdmissionNoPrefix, next = s.AdmissionNoNext, udiseCode = s.SchoolUdiseCode });
    }

    // ── A child's admission details ─────────────────────────────────

    /// <summary>GET /api/school/admission/students/{id} — the admission form's details (Aadhaar masked).</summary>
    [HttpGet("students/{id:int}")]
    public async Task<IActionResult> GetDetails(int id)
    {
        if (!await _db.Students.AnyAsync(s => s.Id == id)) throw new KeyNotFoundException("Child not found.");
        var a = await _db.StudentAdmissions.AsNoTracking().FirstOrDefaultAsync(x => x.StudentId == id);
        return Ok(a == null ? new AdmissionDetailsDto() : AdmissionDetailsDto.From(a));
    }

    /// <summary>GET /api/school/admission/students/{id}/aadhaar — the full Aadhaar number (each view is logged).</summary>
    [HttpGet("students/{id:int}/aadhaar")]
    public async Task<IActionResult> ShowAadhaar(int id)
    {
        var a = await _db.StudentAdmissions.AsNoTracking()
            .Where(x => x.StudentId == id).Select(x => new { x.AadhaarEncrypted, x.Student.FullName }).FirstOrDefaultAsync();
        if (a?.AadhaarEncrypted == null) return NotFound(new { message = "No Aadhaar number is saved for this child." });
        var plain = SecretBox.TryDecrypt(a.AadhaarEncrypted, _secret, IndiaSchool.AadhaarPurpose);
        if (plain == null)
            return BadRequest(new { message = "The saved Aadhaar number can't be read (the server key changed). Enter it again." });
        await Audit("Viewed", "StudentAadhaar", id.ToString(), $"Viewed the Aadhaar number of {a.FullName}");
        return Ok(new { aadhaar = IndiaSchool.FormatAadhaar(plain) });
    }

    // ── Documents ───────────────────────────────────────────────────

    [HttpGet("students/{id:int}/documents")]
    public async Task<IActionResult> GetDocuments(int id)
    {
        if (!await _db.Students.AnyAsync(s => s.Id == id)) throw new KeyNotFoundException("Child not found.");
        return Ok(await _db.StudentDocuments.AsNoTracking().Where(d => d.StudentId == id)
            .OrderBy(d => d.DocType).ThenBy(d => d.UploadedAt)
            .Select(d => new { d.Id, d.DocType, d.FileName, d.ContentType, d.SizeBytes, d.UploadedBy, d.UploadedAt })
            .ToListAsync());
    }

    /// <summary>
    /// POST /api/school/admission/read-tc — multipart: file (photo or PDF of the previous school's TC, up to 5 MB).
    /// The AI reads it and returns the admission-form fields it found (nothing is saved; the office checks them).
    /// Needs AI switched on (Master → Chatbot → Connect AI, or the server's key); each read is logged with the chatbot's AI use.
    /// </summary>
    [HttpPost("read-tc")]
    [RequestSizeLimit(MaxDocumentBytes + 64 * 1024)]
    public async Task<IActionResult> ReadTc(IFormFile? file, [FromServices] IAssistantAi ai)
    {
        var settings = await _settings.GetAsync();
        var companyKey = SecretBox.TryDecrypt(settings.AssistantAiKeyEncrypted, _secret, AssistantController.KeyPurpose);
        if (!settings.AssistantAiEnabled || !ai.CanAnswer(companyKey))
            return BadRequest(new { message = "Reading a TC needs the AI to be switched on: Master → Chatbot → Connect AI. You can still type the details.", aiOff = true });
        if (file == null || file.Length == 0) return BadRequest(new { message = "Choose the TC's photo or PDF.", field = "file" });
        if (file.Length > MaxDocumentBytes) return BadRequest(new { message = "The file is larger than 5 MB. Take the photo at a lower resolution.", field = "file" });

        using var buffer = new MemoryStream();
        await file.CopyToAsync(buffer);
        var bytes = buffer.ToArray();
        var kind = DetectDocument(bytes);
        if (kind == null) return BadRequest(new { message = "Upload a PDF or a photo (JPG, PNG or WEBP).", field = "file" });

        var result = await ai.ExtractAsync(companyKey, bytes, kind.Value.type, TcReader.Instruction(), TcReader.Schema(), HttpContext.RequestAborted);
        TcReadResult? read = null;
        var error = result?.Error;
        if (result?.Json != null)
        {
            try { read = TcReader.Parse(result.Json, SchoolClock.Today); }
            catch (System.Text.Json.JsonException) { error = "The AI's answer could not be read."; }
        }
        _db.BotAiUsageLog.Add(new BotAiUsage
        {
            UserId = int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var uid) ? uid : 0,
            AskedAt = DateTime.UtcNow, Model = ai.Model, InputTokens = result?.InputTokens ?? 0, OutputTokens = result?.OutputTokens ?? 0,
            Succeeded = read != null, Error = error
        });
        await _db.SaveChangesAsync();

        if (read == null) return BadRequest(new { message = (error ?? "The TC could not be read.") + " You can type the details instead." });
        if (read.Found == 0) return BadRequest(new { message = "Nothing could be read from this file. Is it a clear photo of the TC? You can type the details instead." });
        return Ok(read);
    }

    /// <summary>POST /api/school/admission/students/{id}/documents — multipart: docType, file (PDF, JPG, PNG or WEBP, up to 5 MB).</summary>
    [HttpPost("students/{id:int}/documents")]
    [RequestSizeLimit(MaxDocumentBytes + 64 * 1024)]
    public async Task<IActionResult> UploadDocument(int id, [FromForm] string? docType, IFormFile? file)
    {
        var student = await _db.Students.AsNoTracking().Where(s => s.Id == id).Select(s => new { s.FullName }).FirstOrDefaultAsync()
            ?? throw new KeyNotFoundException("Child not found.");
        if (string.IsNullOrWhiteSpace(docType) || !IndiaSchool.DocumentTypes.Contains(docType.Trim()))
            return BadRequest(new { message = "Choose what the document is.", field = "docType" });
        if (file == null || file.Length == 0) return BadRequest(new { message = "Choose a file.", field = "file" });
        if (file.Length > MaxDocumentBytes) return BadRequest(new { message = "The file is larger than 5 MB. Scan it at a lower resolution.", field = "file" });

        using var buffer = new MemoryStream();
        await file.CopyToAsync(buffer);
        var bytes = buffer.ToArray();
        var kind = DetectDocument(bytes);
        if (kind == null) return BadRequest(new { message = "Upload a PDF or a photo (JPG, PNG or WEBP).", field = "file" });

        buffer.Position = 0;
        var (path, size) = await _media.SaveAsync($"{_media.CompanyFolder}/students/{id}/documents", kind.Value.ext, buffer, MaxDocumentBytes);
        var name = Path.GetFileName(file.FileName);
        var doc = new StudentDocument
        {
            StudentId = id, DocType = docType.Trim(), ContentType = kind.Value.type, StoragePath = path, SizeBytes = size,
            FileName = string.IsNullOrWhiteSpace(name) ? "document" + kind.Value.ext : name.Length > 255 ? name[^255..] : name,
            UploadedBy = User.Identity?.Name ?? "unknown"
        };
        _db.StudentDocuments.Add(doc);
        await _db.SaveChangesAsync();
        await Audit("Created", "StudentDocument", doc.Id.ToString(), $"Uploaded {doc.DocType} for {student.FullName}");
        return Ok(new { doc.Id, doc.DocType, doc.FileName, doc.ContentType, doc.SizeBytes, doc.UploadedBy, doc.UploadedAt });
    }

    [HttpGet("documents/{docId:int}")]
    public async Task<IActionResult> DownloadDocument(int docId)
    {
        var doc = await _db.StudentDocuments.AsNoTracking().FirstOrDefaultAsync(d => d.Id == docId)
            ?? throw new KeyNotFoundException("Document not found.");
        var full = _media.FullPath(doc.StoragePath);
        if (full == null) return NotFound(new { message = "The file is missing on the server." });
        return PhysicalFile(full, doc.ContentType, doc.FileName);
    }

    [HttpDelete("documents/{docId:int}")]
    public async Task<IActionResult> DeleteDocument(int docId)
    {
        var doc = await _db.StudentDocuments.Include(d => d.Student).FirstOrDefaultAsync(d => d.Id == docId)
            ?? throw new KeyNotFoundException("Document not found.");
        _db.StudentDocuments.Remove(doc);
        await _db.SaveChangesAsync();
        _media.Delete(doc.StoragePath);
        await Audit("Deleted", "StudentDocument", docId.ToString(), $"Deleted {doc.DocType} of {doc.Student.FullName}");
        return NoContent();
    }

    /// <summary>The real file type from its first bytes (never trust the name or the browser's type).</summary>
    public static (string type, string ext)? DetectDocument(byte[] b)
    {
        if (b.Length >= 4 && b[0] == '%' && b[1] == 'P' && b[2] == 'D' && b[3] == 'F') return ("application/pdf", ".pdf");
        if (b.Length >= 3 && b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF) return ("image/jpeg", ".jpg");
        if (b.Length >= 8 && b[0] == 0x89 && b[1] == 'P' && b[2] == 'N' && b[3] == 'G') return ("image/png", ".png");
        if (b.Length >= 12 && b[0] == 'R' && b[1] == 'I' && b[2] == 'F' && b[3] == 'F' && b[8] == 'W' && b[9] == 'E' && b[10] == 'B' && b[11] == 'P')
            return ("image/webp", ".webp");
        return null;
    }

    // ── Academic years ──────────────────────────────────────────────

    /// <summary>GET /api/school/admission/years — the years (newest first) with their children, and the suggested next year.</summary>
    [HttpGet("years")]
    public async Task<IActionResult> GetYears()
    {
        var country = Countries.For((await _settings.GetAsync()).Country);
        var years = await _db.AcademicYears.AsNoTracking().OrderByDescending(y => y.StartDate)
            .Select(y => new
            {
                y.Id, y.Name, y.StartDate, y.EndDate, y.IsCurrent,
                children = y.Enrolments.Count(),
                decided  = y.Enrolments.Count(e => e.Status != StudentEnrolment.Studying)
            }).ToListAsync();

        // Suggest the year after the newest one (or this year when there is none)
        var nextStart = years.Count > 0 ? years[0].StartDate.Year + 1 : IndiaSchool.StartYearOf(SchoolClock.Today, country.AcademicYearStartMonth);
        var (start, end) = IndiaSchool.YearDates(nextStart, country.AcademicYearStartMonth);
        var activeChildren = await _db.Students.CountAsync(s => s.IsActive);
        return Ok(new
        {
            years,
            activeChildren,
            suggested = new { name = IndiaSchool.YearName(nextStart), startDate = start, endDate = end }
        });
    }

    /// <summary>
    /// POST /api/school/admission/years — adds a year. The first year becomes the current one and
    /// every active child is put on it in their class now.
    /// </summary>
    [HttpPost("years")]
    [HeadOfficeOnly]   // shared by every branch
    public async Task<IActionResult> CreateYear([FromBody] AcademicYearRequest req)
    {
        var error = await ValidateYearAsync(req, null);
        if (error != null) return BadRequest(error);

        var first = !await _db.AcademicYears.AnyAsync();
        var year = new AcademicYear { Name = req.Name!.Trim(), StartDate = req.StartDate!.Value.Date, EndDate = req.EndDate!.Value.Date, IsCurrent = first };
        _db.AcademicYears.Add(year);
        await _db.SaveChangesAsync();
        if (first)
            await IndiaSchool.SyncCurrentEnrolmentsAsync(_db, await _db.Students.Where(s => s.IsActive).Select(s => s.Id).ToListAsync());
        await Audit("Created", "AcademicYear", year.Id.ToString(), $"Added academic year {year.Name}{(first ? " (current)" : "")}");
        return Ok(new { year.Id });
    }

    [HttpPut("years/{id:int}")]
    [HeadOfficeOnly]   // shared by every branch
    public async Task<IActionResult> UpdateYear(int id, [FromBody] AcademicYearRequest req)
    {
        var year = await _db.AcademicYears.FindAsync(id) ?? throw new KeyNotFoundException("Academic year not found.");
        var error = await ValidateYearAsync(req, id);
        if (error != null) return BadRequest(error);
        year.Name = req.Name!.Trim();
        year.StartDate = req.StartDate!.Value.Date;
        year.EndDate = req.EndDate!.Value.Date;
        await _db.SaveChangesAsync();
        await Audit("Updated", "AcademicYear", id.ToString(), $"Updated academic year {year.Name}");
        return Ok(new { year.Id });
    }

    /// <summary>DELETE /api/school/admission/years/{id} — only a year after the current one (e.g. added by mistake); its promotions go with it.</summary>
    [HttpDelete("years/{id:int}")]
    [HeadOfficeOnly]   // shared by every branch
    public async Task<IActionResult> DeleteYear(int id)
    {
        var year = await _db.AcademicYears.FindAsync(id) ?? throw new KeyNotFoundException("Academic year not found.");
        var current = await _db.AcademicYears.AsNoTracking().FirstOrDefaultAsync(y => y.IsCurrent);
        if (await _db.Exams.AnyAsync(e => e.AcademicYearId == id))
            return BadRequest(new { message = $"{year.Name} has exams. Delete its exams first." });
        if (year.IsCurrent || (current != null && year.StartDate < current.StartDate))
            return BadRequest(new { message = "Only a year after the current one can be deleted. Past years keep the children's history." });
        _db.AcademicYears.Remove(year);
        await _db.SaveChangesAsync();
        await Audit("Deleted", "AcademicYear", id.ToString(), $"Deleted academic year {year.Name}");
        return NoContent();
    }

    /// <summary>
    /// POST /api/school/admission/years/{id}/make-current — the school moves into this year: each
    /// child promoted (or kept back) into it moves to that class. Children with no decision stay in
    /// their class and are put on the new year as they are.
    /// </summary>
    [HttpPost("years/{id:int}/make-current")]
    [HeadOfficeOnly]   // shared by every branch
    public async Task<IActionResult> MakeCurrent(int id)
    {
        var year = await _db.AcademicYears.FindAsync(id) ?? throw new KeyNotFoundException("Academic year not found.");
        if (year.IsCurrent) return Ok(new { moved = 0, unchanged = 0 });

        foreach (var y in await _db.AcademicYears.Where(y => y.IsCurrent).ToListAsync()) y.IsCurrent = false;
        year.IsCurrent = true;

        var rows = await _db.StudentEnrolments.Where(e => e.AcademicYearId == id).ToListAsync();
        var ids = rows.Select(r => r.StudentId).ToList();
        var students = await _db.Students.Where(s => ids.Contains(s.Id)).ToListAsync();
        var moved = 0;
        foreach (var r in rows)
        {
            var s = students.First(x => x.Id == r.StudentId);
            if (s.ClassId != r.ClassId) { s.ClassId = r.ClassId; moved++; }
        }
        await _db.SaveChangesAsync();

        var others = await _db.Students.Where(s => s.IsActive && !ids.Contains(s.Id)).Select(s => s.Id).ToListAsync();
        await IndiaSchool.SyncCurrentEnrolmentsAsync(_db, others);
        await Audit("Updated", "AcademicYear", id.ToString(), $"{year.Name} is now the current academic year ({moved} child(ren) moved to their new class)");
        return Ok(new { moved, unchanged = others.Count });
    }

    private async Task<object?> ValidateYearAsync(AcademicYearRequest req, int? id)
    {
        var name = (req.Name ?? "").Trim();
        if (name.Length == 0) return new { message = "Enter the year's name, e.g. 2026-27.", field = "name" };
        if (req.StartDate == null || req.EndDate == null) return new { message = "Enter the first and last day of the year.", field = "startDate" };
        var start = req.StartDate.Value.Date; var end = req.EndDate.Value.Date;
        if (end <= start) return new { message = "The last day must be after the first day.", field = "endDate" };
        if (end > start.AddMonths(13)) return new { message = "An academic year can't be longer than 13 months.", field = "endDate" };
        if (await _db.AcademicYears.AnyAsync(y => y.Id != (id ?? 0) && y.Name.ToLower() == name.ToLower()))
            return new { message = $"There is already a year called {name}.", field = "name" };
        var overlap = await _db.AcademicYears.Where(y => y.Id != (id ?? 0) && y.StartDate <= end && y.EndDate >= start)
            .Select(y => y.Name).FirstOrDefaultAsync();
        if (overlap != null) return new { message = $"These dates overlap {overlap}.", field = "startDate" };
        return null;
    }

    // ── Roll numbers ────────────────────────────────────────────────

    /// <summary>
    /// POST /api/school/admission/classes/{classId}/roll-numbers — numbers the class's children 1, 2, 3 …
    /// in the current year: by name, by admission number, or girls (or boys) first.
    /// </summary>
    [HttpPost("classes/{classId:int}/roll-numbers")]
    public async Task<IActionResult> AssignRollNumbers(int classId, [FromBody] RollNumbersRequest req)
    {
        var cls = await _db.SchoolClasses.FindAsync(classId) ?? throw new KeyNotFoundException("Class not found.");
        var year = await _db.AcademicYears.AsNoTracking().FirstOrDefaultAsync(y => y.IsCurrent);
        if (year == null) return BadRequest(new { message = "Add the academic year first (School → Academic Year)." });

        var students = await _db.Students.AsNoTracking().Where(s => s.ClassId == classId && s.IsActive)
            .Select(s => new { s.Id, s.FullName, s.AdmissionNo, s.Gender }).ToListAsync();
        await IndiaSchool.SyncCurrentEnrolmentsAsync(_db, students.Select(s => s.Id).ToList());

        var ordered = (req.Order switch
        {
            "admissionNo" => students.OrderBy(s => s.AdmissionNo == null).ThenBy(s => s.AdmissionNo?.Length ?? 0)
                                     .ThenBy(s => s.AdmissionNo, StringComparer.OrdinalIgnoreCase),
            "girlsFirst"  => students.OrderBy(s => s.Gender == "Girl" ? 0 : 1),
            "boysFirst"   => students.OrderBy(s => s.Gender == "Boy" ? 0 : 1),
            _             => students.OrderBy(s => 0)
        }).ThenBy(s => s.FullName, StringComparer.OrdinalIgnoreCase).ToList();

        var rows = await _db.StudentEnrolments.Where(e => e.AcademicYearId == year.Id && e.ClassId == classId).ToListAsync();
        foreach (var r in rows) r.RollNo = null;
        for (var i = 0; i < ordered.Count; i++)
        {
            var row = rows.FirstOrDefault(r => r.StudentId == ordered[i].Id);
            if (row != null) row.RollNo = i + 1;
        }
        await _db.SaveChangesAsync();
        await Audit("Updated", "SchoolClass", classId.ToString(), $"Gave roll numbers 1–{ordered.Count} in {cls.Name} ({year.Name})");
        return Ok(new { count = ordered.Count });
    }

    // ── Year-end promotion ──────────────────────────────────────────

    /// <summary>
    /// GET /api/school/admission/promotion?classId= — a class's children with what happens to them
    /// next year (from the current year to the year after it) and the suggested next class.
    /// </summary>
    [HttpGet("promotion")]
    public async Task<IActionResult> GetPromotion([FromQuery] int classId)
    {
        var (current, next, problem) = await PromotionYearsAsync();
        if (problem != null) return BadRequest(problem);
        var classes = await _db.SchoolClasses.AsNoTracking().OrderBy(c => c.SortOrder).ThenBy(c => c.Name).ToListAsync();
        var from = classes.FirstOrDefault(c => c.Id == classId) ?? throw new KeyNotFoundException("Class not found.");

        var students = await _db.Students.AsNoTracking().Where(s => s.ClassId == classId && s.IsActive)
            .OrderBy(s => s.FullName).Select(s => new { s.Id, s.FullName, s.AdmissionNo, s.Gender }).ToListAsync();
        var ids = students.Select(s => s.Id).ToList();
        var rows = await _db.StudentEnrolments.AsNoTracking()
            .Where(e => ids.Contains(e.StudentId) && (e.AcademicYearId == current!.Id || e.AcademicYearId == next!.Id))
            .ToListAsync();

        return Ok(new
        {
            currentYear = new { current!.Id, current.Name },
            nextYear = new { next!.Id, next.Name },
            suggestedClassId = IndiaSchool.SuggestNextClass(from, classes)?.Id,
            classes = classes.Where(c => c.IsActive).Select(c => new { c.Id, c.Name }),
            students = students.Select(s =>
            {
                var now = rows.FirstOrDefault(r => r.StudentId == s.Id && r.AcademicYearId == current.Id);
                var then = rows.FirstOrDefault(r => r.StudentId == s.Id && r.AcademicYearId == next.Id);
                return new
                {
                    s.Id, s.FullName, s.AdmissionNo, s.Gender, rollNo = now?.RollNo,
                    status = now?.Status ?? StudentEnrolment.Studying,
                    nextClassId = then?.ClassId
                };
            })
        });
    }

    /// <summary>
    /// POST /api/school/admission/promotion — for each child of the class: Promote (to the chosen
    /// class), Detain (same class next year) or Leave (left the school: marked inactive). Children
    /// move to the new class when the next year is made current.
    /// </summary>
    [HttpPost("promotion")]
    public async Task<IActionResult> Promote([FromBody] PromotionRequest req)
    {
        var (current, next, problem) = await PromotionYearsAsync();
        if (problem != null) return BadRequest(problem);
        var from = await _db.SchoolClasses.AsNoTracking().FirstOrDefaultAsync(c => c.Id == req.ClassId)
            ?? throw new KeyNotFoundException("Class not found.");
        var rowsIn = req.Rows ?? new();
        if (rowsIn.Count == 0) return BadRequest(new { message = "Choose what happens to at least one child." });
        if (rowsIn.Any(r => r.Action is not ("Promote" or "Detain" or "Leave")))
            return BadRequest(new { message = "Each child must be promoted, kept back or marked as left." });
        if (rowsIn.Any(r => r.Action == "Promote"))
        {
            if (req.ToClassId == null) return BadRequest(new { message = "Choose the class they are promoted to.", field = "toClassId" });
            if (req.ToClassId == req.ClassId) return BadRequest(new { message = "Promoted children go to another class. Use \"Keep back\" to stay in the same class.", field = "toClassId" });
            if (!await _db.SchoolClasses.AnyAsync(c => c.Id == req.ToClassId && c.IsActive))
                return BadRequest(new { message = "Choose an active class to promote to.", field = "toClassId" });
        }

        var ids = rowsIn.Select(r => r.StudentId).Distinct().ToList();
        var students = await _db.Students.Where(s => ids.Contains(s.Id) && s.ClassId == req.ClassId && s.IsActive).ToListAsync();
        if (students.Count != ids.Count)
            return BadRequest(new { message = $"Some children are no longer in {from.Name}. Reload the page." });

        await IndiaSchool.SyncCurrentEnrolmentsAsync(_db, ids);
        var enrolments = await _db.StudentEnrolments
            .Where(e => ids.Contains(e.StudentId) && (e.AcademicYearId == current!.Id || e.AcademicYearId == next!.Id)).ToListAsync();
        var admissions = await _db.StudentAdmissions.Where(a => ids.Contains(a.StudentId)).ToListAsync();
        var today = SchoolClock.Today;

        int promoted = 0, detained = 0, left = 0;
        foreach (var r in rowsIn.DistinctBy(r => r.StudentId))
        {
            var now = enrolments.First(e => e.StudentId == r.StudentId && e.AcademicYearId == current!.Id);
            var then = enrolments.FirstOrDefault(e => e.StudentId == r.StudentId && e.AcademicYearId == next!.Id);
            if (r.Action == "Leave")
            {
                now.Status = StudentEnrolment.Left;
                if (then != null) _db.StudentEnrolments.Remove(then);
                students.First(s => s.Id == r.StudentId).IsActive = false;
                var a = admissions.FirstOrDefault(x => x.StudentId == r.StudentId);
                if (a == null) { a = new StudentAdmission { StudentId = r.StudentId }; _db.StudentAdmissions.Add(a); admissions.Add(a); }
                a.LeftOn = today < current!.EndDate ? today : current.EndDate;
                a.LeavingReason = string.IsNullOrWhiteSpace(r.LeavingReason) ? "Completed the year" : r.LeavingReason.Trim()[..Math.Min(200, r.LeavingReason.Trim().Length)];
                a.UpdatedAt = DateTime.UtcNow;
                left++;
                continue;
            }
            var toClass = r.Action == "Promote" ? req.ToClassId : req.ClassId;
            now.Status = r.Action == "Promote" ? StudentEnrolment.Promoted : StudentEnrolment.Detained;
            if (then == null)
                _db.StudentEnrolments.Add(new StudentEnrolment { StudentId = r.StudentId, AcademicYearId = next!.Id, ClassId = toClass });
            else { then.ClassId = toClass; then.Status = StudentEnrolment.Studying; then.RollNo = null; }
            if (r.Action == "Promote") promoted++; else detained++;
        }
        await _db.SaveChangesAsync();
        await Audit("Updated", "SchoolClass", from.Id.ToString(),
            $"Year-end promotion of {from.Name} ({current!.Name} → {next!.Name}): {promoted} promoted, {detained} kept back, {left} left");
        return Ok(new { promoted, detained, left });
    }

    /// <summary>
    /// GET /api/school/admission/promotion/overview — every active class with its children, how many already
    /// have a decision for next year and the class they would be promoted to (null = choose by hand).
    /// </summary>
    [HttpGet("promotion/overview")]
    public async Task<IActionResult> PromotionOverview()
    {
        var (current, next, problem) = await PromotionYearsAsync();
        if (problem != null) return BadRequest(problem);
        var classes = await _db.SchoolClasses.AsNoTracking().OrderBy(c => c.SortOrder).ThenBy(c => c.Name).ToListAsync();
        var counts = await _db.Students.AsNoTracking().Where(s => s.IsActive && s.ClassId != null)
            .GroupBy(s => s.ClassId!.Value)
            .Select(g => new
            {
                classId = g.Key,
                children = g.Count(),
                decided = g.Count(s => _db.StudentEnrolments.Any(e => e.StudentId == s.Id && e.AcademicYearId == next!.Id))
            }).ToListAsync();
        return Ok(new
        {
            currentYear = new { current!.Id, current.Name },
            nextYear = new { next!.Id, next.Name },
            classes = classes.Where(c => c.IsActive).Select(c =>
            {
                var n = counts.FirstOrDefault(x => x.classId == c.Id);
                var to = IndiaSchool.SuggestNextClass(c, classes);
                return new { c.Id, c.Name, children = n?.children ?? 0, decided = n?.decided ?? 0, toClassId = to?.Id, toClassName = to?.Name };
            })
        });
    }

    /// <summary>
    /// POST /api/school/admission/promotion/all — "Promote whole school": every child who has no decision for
    /// next year yet is promoted to the next class (UKG-A → 1st-A …). Children already decided (kept back,
    /// left, promoted elsewhere) are not touched; classes with no next class (e.g. the last one) are listed
    /// as skipped for the office to decide by hand.
    /// </summary>
    [HttpPost("promotion/all")]
    public async Task<IActionResult> PromoteAll()
    {
        var (current, next, problem) = await PromotionYearsAsync();
        if (problem != null) return BadRequest(problem);
        var classes = await _db.SchoolClasses.AsNoTracking().OrderBy(c => c.SortOrder).ThenBy(c => c.Name).ToListAsync();
        var students = await _db.Students.AsNoTracking().Where(s => s.IsActive && s.ClassId != null)
            .Where(s => !_db.StudentEnrolments.Any(e => e.StudentId == s.Id && e.AcademicYearId == next!.Id))
            .Select(s => new { s.Id, ClassId = s.ClassId!.Value }).ToListAsync();
        if (students.Count == 0) return Ok(new { promoted = 0, classes = 0, skipped = Array.Empty<string>() });

        var ids = students.Select(s => s.Id).ToList();
        await IndiaSchool.SyncCurrentEnrolmentsAsync(_db, ids);
        var now = await _db.StudentEnrolments.Where(e => ids.Contains(e.StudentId) && e.AcademicYearId == current!.Id)
            .ToDictionaryAsync(e => e.StudentId);
        int promoted = 0, classCount = 0;
        var skipped = new List<string>();
        foreach (var group in students.GroupBy(s => s.ClassId))
        {
            var from = classes.FirstOrDefault(c => c.Id == group.Key);
            if (from == null) continue;
            var to = IndiaSchool.SuggestNextClass(from, classes);
            if (to == null) { skipped.Add(from.Name); continue; }
            foreach (var s in group)
            {
                if (now.TryGetValue(s.Id, out var e)) e.Status = StudentEnrolment.Promoted;
                _db.StudentEnrolments.Add(new StudentEnrolment { StudentId = s.Id, AcademicYearId = next!.Id, ClassId = to.Id });
                promoted++;
            }
            classCount++;
        }
        await _db.SaveChangesAsync();
        await Audit("Updated", "AcademicYear", next!.Id.ToString(),
            $"Promoted the whole school ({current!.Name} → {next.Name}): {promoted} children in {classCount} classes" +
            (skipped.Count > 0 ? $"; skipped {string.Join(", ", skipped)}" : ""));
        return Ok(new { promoted, classes = classCount, skipped });
    }

    /// <summary>The current year and the one after it, or the reason promotion can't start yet.</summary>
    private async Task<(AcademicYear? current, AcademicYear? next, object? problem)> PromotionYearsAsync()
    {
        var current = await _db.AcademicYears.AsNoTracking().FirstOrDefaultAsync(y => y.IsCurrent);
        if (current == null) return (null, null, new { message = "Add the academic year first." });
        var next = await _db.AcademicYears.AsNoTracking().Where(y => y.StartDate > current.StartDate)
            .OrderBy(y => y.StartDate).FirstOrDefaultAsync();
        if (next == null) return (current, null, new { message = $"Add the next academic year (after {current.Name}) first." });
        return (current, next, null);
    }

    // ── Certificates: Transfer Certificate, Bonafide & Study ────────

    /// <summary>GET /api/school/admission/students/{id}/tc — the child's TCs, the suggested next TC number and fees still due.</summary>
    [HttpGet("students/{id:int}/tc")]
    public async Task<IActionResult> GetTc(int id)
    {
        var s = await _db.Students.AsNoTracking().Include(x => x.Class).FirstOrDefaultAsync(x => x.Id == id)
            ?? throw new KeyNotFoundException("Child not found.");
        return Ok(new
        {
            suggestedTcNo = await NextTcNoAsync(),
            classAtLeaving = IndiaSchool.StandardOf(s.Class),
            feesDue = await FeesDueAsync(id),
            // Library books not returned yet: a warning, the TC can still be given
            books = await _db.LibraryLoans.AsNoTracking().Where(l => l.StudentId == id && l.ClosedOn == null).OrderBy(l => l.DueOn)
                .Select(l => new { title = l.Copy.Book.Title, accessionNo = l.Copy.AccessionNo }).ToListAsync(),
            s.IsActive,
            certificates = await _db.TransferCertificates.AsNoTracking().Where(t => t.StudentId == id).OrderByDescending(t => t.Id)
                .Select(t => new { t.Id, t.TcNo, t.IssueDate, t.LeavingDate, t.Reason, t.IsCancelled, t.CancelReason }).ToListAsync()
        });
    }

    /// <summary>
    /// POST /api/school/admission/students/{id}/tc — issues a Transfer Certificate and (by default)
    /// marks the child as left on the leaving date. One valid TC per child: print a duplicate instead.
    /// </summary>
    [HttpPost("students/{id:int}/tc")]
    public async Task<IActionResult> IssueTc(int id, [FromBody] TcRequest req)
    {
        var s = await _db.Students.FirstOrDefaultAsync(x => x.Id == id) ?? throw new KeyNotFoundException("Child not found.");
        string? T(string? v) => string.IsNullOrWhiteSpace(v) ? null : v.Trim();
        var tcNo = T(req.TcNo);
        if (tcNo == null) return BadRequest(new { message = "Enter the TC number.", field = "tcNo" });
        if (await _db.TransferCertificates.AnyAsync(t => t.TcNo == tcNo)) return BadRequest(new { message = $"TC number {tcNo} is already used.", field = "tcNo" });
        if (await _db.TransferCertificates.AnyAsync(t => t.StudentId == id && !t.IsCancelled))
            return BadRequest(new { message = $"{s.FullName} already has a TC. Print a duplicate of it, or cancel it first." });
        if (req.IssueDate == null || req.LeavingDate == null) return BadRequest(new { message = "Enter the leaving date and the issue date.", field = "leavingDate" });
        if (req.LeavingDate.Value.Date > req.IssueDate.Value.Date) return BadRequest(new { message = "The leaving date can't be after the issue date.", field = "leavingDate" });
        if (req.IssueDate.Value.Date > SchoolClock.Today) return BadRequest(new { message = "The issue date can't be in the future.", field = "issueDate" });
        if (s.JoinedOn != null && req.LeavingDate.Value.Date < s.JoinedOn) return BadRequest(new { message = "The leaving date is before the date of admission.", field = "leavingDate" });
        if (T(req.ClassAtLeaving) == null) return BadRequest(new { message = "Enter the class the child was studying in.", field = "classAtLeaving" });
        if (T(req.Promotion) == null) return BadRequest(new { message = "Say whether the child qualified for promotion.", field = "promotion" });
        if (T(req.Reason) == null) return BadRequest(new { message = "Enter the reason for leaving.", field = "reason" });

        var tc = new TransferCertificate
        {
            TcNo = tcNo, StudentId = id, IssueDate = req.IssueDate.Value.Date, LeavingDate = req.LeavingDate.Value.Date,
            ClassAtLeaving = T(req.ClassAtLeaving)!, Promotion = T(req.Promotion)!, FeesPaid = req.FeesPaid,
            Concession = T(req.Concession), Conduct = T(req.Conduct) ?? "Good", Reason = T(req.Reason)!, Remarks = T(req.Remarks),
            CreatedBy = User.Identity?.Name ?? "unknown"
        };
        _db.TransferCertificates.Add(tc);

        if (req.MarkLeft)
        {
            s.IsActive = false;
            var a = await _db.StudentAdmissions.FindAsync(id);
            if (a == null) _db.StudentAdmissions.Add(a = new StudentAdmission { StudentId = id });
            a.LeftOn = tc.LeavingDate;
            a.LeavingReason = tc.Reason;
            a.UpdatedAt = DateTime.UtcNow;
            var current = await _db.StudentEnrolments.FirstOrDefaultAsync(e => e.StudentId == id && e.AcademicYear.IsCurrent);
            if (current != null) current.Status = StudentEnrolment.Left;
        }
        await _db.SaveChangesAsync();
        await Audit("Created", "TransferCertificate", tc.Id.ToString(), $"Issued TC {tc.TcNo} to {s.FullName}{(req.MarkLeft ? " (marked as left)" : "")}");
        return Ok(new { tc.Id, tc.TcNo });
    }

    /// <summary>GET /api/school/admission/tc/{tcId}/pdf?duplicate= — the TC as a PDF ("DUPLICATE" on reprints).</summary>
    [HttpGet("tc/{tcId:int}/pdf")]
    public async Task<IActionResult> TcPdf(int tcId, [FromQuery] bool duplicate = false)
    {
        var tc = await _db.TransferCertificates.AsNoTracking().FirstOrDefaultAsync(t => t.Id == tcId)
            ?? throw new KeyNotFoundException("TC not found.");
        var child = (await LoadChildrenAsync(_db.Students.Where(s => s.Id == tc.StudentId), photos: false)).Single();
        var pdf = CertificatesPdf.TransferCertificate(await _settings.GetAsync(), tc, child, duplicate);
        if (duplicate) await Audit("Printed", "TransferCertificate", tcId.ToString(), $"Printed a duplicate of TC {tc.TcNo}");
        return File(pdf, "application/pdf", $"TC-{Safe(tc.TcNo)}-{Safe(child.Student.FullName)}.pdf");
    }

    /// <summary>POST /api/school/admission/tc/{tcId}/cancel — cancels a TC issued by mistake (the number stays used).</summary>
    [HttpPost("tc/{tcId:int}/cancel")]
    public async Task<IActionResult> CancelTc(int tcId, [FromBody] CancelTcRequest req)
    {
        var tc = await _db.TransferCertificates.Include(t => t.Student).FirstOrDefaultAsync(t => t.Id == tcId)
            ?? throw new KeyNotFoundException("TC not found.");
        if (tc.IsCancelled) return Ok(new { tc.Id });
        if (string.IsNullOrWhiteSpace(req.Reason)) return BadRequest(new { message = "Enter why the TC is cancelled.", field = "reason" });
        tc.IsCancelled = true;
        tc.CancelReason = req.Reason.Trim()[..Math.Min(200, req.Reason.Trim().Length)];
        await _db.SaveChangesAsync();
        await Audit("Updated", "TransferCertificate", tcId.ToString(), $"Cancelled TC {tc.TcNo} of {tc.Student.FullName}: {tc.CancelReason}");
        return Ok(new { tc.Id });
    }

    /// <summary>GET /api/school/admission/students/{id}/bonafide?purpose= — Bonafide &amp; Study Certificate PDF.</summary>
    [HttpGet("students/{id:int}/bonafide")]
    public async Task<IActionResult> Bonafide(int id, [FromQuery] string? purpose)
    {
        var child = (await LoadChildrenAsync(_db.Students.Where(s => s.Id == id), photos: false)).SingleOrDefault()
            ?? throw new KeyNotFoundException("Child not found.");
        var years = await _db.StudentEnrolments.AsNoTracking().Where(e => e.StudentId == id && e.ClassId != null)
            .OrderBy(e => e.AcademicYear.StartDate)
            .Select(e => new StudyYear(e.AcademicYear.Name, e.Class != null ? e.Class.Name : "—")).ToListAsync();
        var current = await _db.AcademicYears.AsNoTracking().Where(y => y.IsCurrent).Select(y => y.Name).FirstOrDefaultAsync();
        var country = Countries.For((await _settings.GetAsync()).Country);
        var yearName = current ?? IndiaSchool.YearName(IndiaSchool.StartYearOf(SchoolClock.Today, country.AcademicYearStartMonth));
        var p = string.IsNullOrWhiteSpace(purpose) ? null : purpose.Trim()[..Math.Min(150, purpose.Trim().Length)];
        var pdf = CertificatesPdf.Bonafide(await _settings.GetAsync(), child, years, yearName, p, SchoolClock.Today);
        await Audit("Printed", "Student", id.ToString(), $"Printed a bonafide certificate for {child.Student.FullName}{(p != null ? $" ({p})" : "")}");
        return File(pdf, "application/pdf", $"Bonafide-{Safe(child.Student.FullName)}.pdf");
    }

    // ── ID cards ────────────────────────────────────────────────────

    /// <summary>GET /api/school/admission/id-cards?classId= — ID cards of a class's (or every) active child, 10 per A4 page.</summary>
    [HttpGet("id-cards")]
    public async Task<IActionResult> IdCards([FromQuery] int? classId)
    {
        var q = _db.Students.Where(s => s.IsActive);
        if (classId != null) q = q.Where(s => s.ClassId == classId);
        var children = await LoadChildrenAsync(q, photos: true);
        if (children.Count == 0) return BadRequest(new { message = "No active children to print." });
        var ordered = children.OrderBy(c => c.Class?.SortOrder ?? int.MaxValue).ThenBy(c => c.Class?.Name)
            .ThenBy(c => c.RollNo ?? int.MaxValue).ThenBy(c => c.Student.FullName).ToList();

        var company = await _settings.GetAsync();
        var current = await _db.AcademicYears.AsNoTracking().Where(y => y.IsCurrent).Select(y => y.Name).FirstOrDefaultAsync()
            ?? IndiaSchool.YearName(IndiaSchool.StartYearOf(SchoolClock.Today, Countries.For(company.Country).AcademicYearStartMonth));
        var pdf = CertificatesPdf.IdCards(company, ordered, current);
        var label = classId == null ? "All" : Safe(ordered[0].Class?.Name ?? "Class");
        return File(pdf, "application/pdf", $"ID-Cards-{label}.pdf");
    }

    // ── UDISE+ export ───────────────────────────────────────────────

    /// <summary>
    /// GET /api/school/admission/udise?fullAadhaar= — the active children's details in the order of the
    /// UDISE+ student profile, as Excel. Aadhaar is masked unless fullAadhaar=true (logged).
    /// </summary>
    [HttpGet("udise")]
    public async Task<IActionResult> Udise([FromQuery] bool fullAadhaar = false)
    {
        var company = await _settings.GetAsync();
        var children = (await LoadChildrenAsync(_db.Students.Where(s => s.IsActive), photos: false))
            .OrderBy(c => c.Class?.SortOrder ?? int.MaxValue).ThenBy(c => c.Class?.Name).ThenBy(c => c.RollNo ?? int.MaxValue).ThenBy(c => c.Student.FullName).ToList();
        var year = await _db.AcademicYears.AsNoTracking().Where(y => y.IsCurrent).Select(y => y.Name).FirstOrDefaultAsync();

        string[] headers =
        {
            "S.No", "Student Name", "Gender", "Date of Birth (DD/MM/YYYY)", "Mother's Name", "Father's Name", "Aadhaar Number",
            "Name as per Aadhaar", "Mobile Number", "Mother Tongue", "Social Category", "Minority Group", "EWS / Disadvantaged",
            "CWSN", "Type of Impairment", "Indian National", "Blood Group", "Address", "PIN Code",
            "Admission Number", "Admission Date (DD/MM/YYYY)", "Roll Number", "Medium of Instruction", "Class", "Section",
            "Academic Year", "PEN", "APAAR ID", "Previous School"
        };
        using var wb = new XLWorkbook();
        var ws = wb.AddWorksheet("UDISE+ Students");
        ws.Cell(1, 1).Value = $"{company.NameForDocuments} — UDISE+ student data{(company.SchoolUdiseCode != null ? $" (UDISE {company.SchoolUdiseCode})" : "")}";
        ws.Cell(1, 1).Style.Font.Bold = true;
        ws.Cell(2, 1).Value = fullAadhaar ? "Contains full Aadhaar numbers — keep this file safe and delete it after uploading." : "Aadhaar numbers are masked. Download with full Aadhaar for the UDISE+ upload.";
        ws.Cell(2, 1).Style.Font.FontColor = fullAadhaar ? XLColor.Red : XLColor.Gray;
        for (var c = 0; c < headers.Length; c++)
        {
            var cell = ws.Cell(4, c + 1);
            cell.Value = headers[c];
            cell.Style.Font.Bold = true;
            cell.Style.Fill.BackgroundColor = XLColor.FromHtml("#E8EEF7");
        }
        var row = 5;
        foreach (var (c, i) in children.Select((c, i) => (c, i)))
        {
            var s = c.Student; var a = c.Admission;
            var aadhaar = a?.AadhaarEncrypted == null ? null
                : fullAadhaar ? SecretBox.TryDecrypt(a.AadhaarEncrypted, _secret, IndiaSchool.AadhaarPurpose) ?? "(can't be read)"
                : IndiaSchool.MaskAadhaar(a.AadhaarLast4);
            var address = string.Join(", ", new[] { a?.AddressLine, a?.Village, a?.Mandal, a?.District, a?.State }.Where(v => !string.IsNullOrWhiteSpace(v)));
            object?[] values =
            {
                i + 1, s.FullName, s.Gender switch { "Boy" => "Male", "Girl" => "Female", _ => null }, s.DateOfBirth?.ToString("dd/MM/yyyy"),
                c.Mother, c.Father, aadhaar, a?.AadhaarEncrypted != null ? s.FullName : null, c.Phone?.Replace("+91", ""),
                a?.MotherTongue, IndiaSchool.UdiseCategory(a?.Category), IndiaSchool.UdiseMinority(a?.Religion),
                a == null ? null : a.IsEws ? "Yes" : "No", a == null ? null : a.Cwsn != null ? "Yes" : "No", a?.Cwsn,
                (a?.Nationality ?? "Indian").Equals("Indian", StringComparison.OrdinalIgnoreCase) ? "Yes" : "No",
                a?.BloodGroup, address.Length > 0 ? address : null, a?.PinCode,
                s.AdmissionNo, s.JoinedOn?.ToString("dd/MM/yyyy"), c.RollNo, c.Class?.Medium,
                IndiaSchool.StandardOf(c.Class), c.Class?.Section, year, a?.Pen, a?.ApaarId, a?.PreviousSchool
            };
            for (var col = 0; col < values.Length; col++)
            {
                if (values[col] == null) continue;
                var cell = ws.Cell(row, col + 1);
                if (values[col] is int n) cell.Value = n;
                else { cell.Value = values[col]!.ToString(); cell.Style.NumberFormat.Format = "@"; }
            }
            row++;
        }
        ws.SheetView.FreezeRows(4);
        ws.Columns().AdjustToContents(4, Math.Max(4, row), 8, 40);
        using var stream = new MemoryStream();
        wb.SaveAs(stream);
        await Audit("Exported", "Student", "0", $"Downloaded the UDISE+ export ({children.Count} children{(fullAadhaar ? ", with full Aadhaar numbers" : "")})");
        return File(stream.ToArray(), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            $"UDISE-Students-{SchoolClock.Today:yyyy-MM-dd}.xlsx");
    }

    // ── Shared loading for certificates, cards and exports ──────────

    private async Task<List<CertificateChild>> LoadChildrenAsync(IQueryable<Student> query, bool photos)
    {
        var students = await query.AsNoTracking().Include(s => s.Class).ToListAsync();
        var ids = students.Select(s => s.Id).ToList();
        var admissions = await _db.StudentAdmissions.AsNoTracking().Where(a => ids.Contains(a.StudentId)).ToDictionaryAsync(a => a.StudentId);
        var parents = (await _db.StudentParents.AsNoTracking().Where(sp => ids.Contains(sp.StudentId))
            .Select(sp => new { sp.StudentId, sp.Parent.FullName, sp.Parent.Relationship, sp.Parent.Phone }).ToListAsync())
            .ToLookup(p => p.StudentId);
        var rolls = await _db.StudentEnrolments.AsNoTracking().Where(e => e.AcademicYear.IsCurrent && ids.Contains(e.StudentId) && e.RollNo != null)
            .ToDictionaryAsync(e => e.StudentId, e => e.RollNo);
        var pics = photos
            ? await _db.ProfilePhotos.AsNoTracking().Where(p => p.StudentId != null && ids.Contains(p.StudentId.Value)).ToDictionaryAsync(p => p.StudentId!.Value, p => p.Data)
            : new Dictionary<int, byte[]>();

        return students.Select(s =>
        {
            var ps = parents[s.Id].ToList();
            var father = ps.FirstOrDefault(p => p.Relationship == "Father");
            var mother = ps.FirstOrDefault(p => p.Relationship == "Mother");
            var phone = father?.Phone ?? mother?.Phone ?? ps.FirstOrDefault(p => p.Phone != null)?.Phone;
            return new CertificateChild(s, admissions.GetValueOrDefault(s.Id), s.Class, father?.FullName, mother?.FullName,
                phone, rolls.TryGetValue(s.Id, out var r) ? r : null, pics.GetValueOrDefault(s.Id));
        }).ToList();
    }

    // ── Section changes ─────────────────────────────────────────────

    /// <summary>
    /// POST /api/school/admission/change-section { studentIds, classId } — moves several children to another
    /// section of the class they are in (all or none). The next class comes only with the year-end promotion.
    /// </summary>
    [HttpPost("change-section")]
    public async Task<IActionResult> ChangeSection([FromBody] ChangeSectionRequest req)
    {
        var ids = (req.StudentIds ?? new()).Distinct().ToList();
        if (ids.Count == 0) return BadRequest(new { message = "Choose the students to move." });
        if (ids.Count > 500) return BadRequest(new { message = "Move at most 500 students at once." });
        var to = await _db.SchoolClasses.FirstOrDefaultAsync(c => c.Id == req.ClassId && c.IsActive);
        if (to == null) return BadRequest(new { message = "Choose the new section.", field = "classId" });

        var students = await _db.Students.Include(s => s.Class).Where(s => ids.Contains(s.Id)).ToListAsync();
        if (students.Count != ids.Count) return BadRequest(new { message = "One of the students is no longer on the list. Reload the page." });
        if (students.FirstOrDefault(s => !s.IsActive) is { } left) return BadRequest(new { message = $"{left.FullName} has left the school." });
        if (students.FirstOrDefault(s => s.Class == null || !IndiaSchool.IsSameStandard(s.Class, to)) is { } other)
            return BadRequest(new { message = other.Class == null
                ? $"{other.FullName} has no class yet. Choose it on the student's Edit page."
                : $"{other.FullName} is in {other.Class.Name}, so can't move to {to.Name}. Only sections of the same class can be chosen; the next class comes with Promotion." });

        var moving = students.Where(s => s.ClassId != to.Id).ToList();
        if (moving.Count == 0) return BadRequest(new { message = $"The chosen students are already in {to.Name}." });
        var names = string.Join(", ", moving.Take(20).Select(s => $"{s.FullName} ({s.Class!.Name})")) + (moving.Count > 20 ? " …" : "");
        foreach (var s in moving) s.ClassId = to.Id;
        await _db.SaveChangesAsync();
        await IndiaSchool.SyncCurrentEnrolmentsAsync(_db, moving.Select(s => s.Id).ToList());
        await Audit("Updated", "SchoolClass", to.Id.ToString(), $"Moved {moving.Count} student(s) to {to.Name}: {names}");
        return Ok(new { moved = moving.Count });
    }

    /// <summary>GET /api/school/admission/incomplete — studying children with details still to fill in (e.g. after an import), and which.</summary>
    [HttpGet("incomplete")]
    public async Task<IActionResult> Incomplete()
    {
        var students = await _db.Students.AsNoTracking().Where(s => s.IsActive).Select(s => new
        {
            s.Id, s.DateOfBirth, s.Gender, s.ClassId,
            Father = s.Parents.Any(p => p.Parent.Relationship == "Father") || s.NoFatherOnRecord,
            Mother = s.Parents.Any(p => p.Parent.Relationship == "Mother") || s.NoMotherOnRecord,
            Mobile = s.Parents.Any(p => p.Parent.Phone != null)
        }).ToListAsync();
        var admissions = await _db.StudentAdmissions.AsNoTracking()
            .Select(a => new { a.StudentId, a.Category, a.AadhaarLast4 }).ToDictionaryAsync(a => a.StudentId);
        return Ok(students.Select(s =>
        {
            admissions.TryGetValue(s.Id, out var a);
            var missing = new List<string>();
            if (s.ClassId == null) missing.Add("Class");
            if (s.DateOfBirth == null) missing.Add("Date of birth");
            if (string.IsNullOrEmpty(s.Gender)) missing.Add("Gender");
            if (!s.Father) missing.Add("Father");
            if (!s.Mother) missing.Add("Mother");
            if (!s.Mobile) missing.Add("Mobile");
            if (string.IsNullOrEmpty(a?.Category)) missing.Add("Category");
            if (a?.AadhaarLast4 == null) missing.Add("Aadhaar");
            return new { s.Id, missing };
        }).Where(s => s.missing.Count > 0));
    }

    /// <summary>The next TC number: one more than the highest numeric one (TC numbers may also be typed by hand).</summary>
    private async Task<string> NextTcNoAsync()
    {
        var nos = await _db.TransferCertificates.AsNoTracking().Select(t => t.TcNo).ToListAsync();
        var max = nos.Select(n => int.TryParse(new string(n.Reverse().TakeWhile(char.IsDigit).Reverse().ToArray()), out var v) ? v : 0)
            .DefaultIfEmpty(0).Max();
        return (max + 1).ToString();
    }

    private async Task<decimal> FeesDueAsync(int studentId) =>
        await _db.FeeInvoices.AsNoTracking()
            .Where(i => i.StudentId == studentId && (i.Status == FeeInvoice.Unpaid || i.Status == FeeInvoice.Partial))
            .SumAsync(i => (decimal?)(i.Total - i.AmountPaid)) ?? 0;

    private static string Safe(string s) => new string(s.Select(ch => char.IsLetterOrDigit(ch) ? ch : '-').ToArray()).Trim('-');

    // ── Import from Excel ───────────────────────────────────────────

    /// <summary>GET /api/school/admission/import/template — the Excel template with the school's classes in a drop-down.</summary>
    [HttpGet("import/template")]
    public async Task<IActionResult> ImportTemplate()
    {
        var company = await _settings.GetAsync();
        var classes = await _db.SchoolClasses.AsNoTracking().Where(c => c.IsActive)
            .OrderBy(c => c.SortOrder).ThenBy(c => c.Name).Select(c => c.Name).ToListAsync();
        return File(AdmissionImport.Template(classes, company.NameForDisplay),
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "Admission-Import-Template.xlsx");
    }

    /// <summary>
    /// POST /api/school/admission/import/preview — multipart "file" (any school's list: .xlsx, .xls, .csv) and
    /// optional "choices" (JSON <see cref="ImportChoices"/>): how the columns and classes were matched, and every
    /// row checked. Nothing is saved.
    /// </summary>
    [HttpPost("import/preview")]
    [RequestSizeLimit(MaxDocumentBytes + 64 * 1024)]
    public async Task<IActionResult> ImportPreview(IFormFile? file, [FromForm] string? choices = null)
    {
        var f = await ReadImportAsync(file, choices);
        // Columns found but not enough of them matched: shown with the message, so the office can choose
        if (f.Error != null && f.Columns.Count == 0) return BadRequest(new { message = f.Error });
        var rows = f.Error != null ? new() : f.Rows;
        var good = rows.Where(r => r.Ok).ToList();
        return Ok(new
        {
            problem = f.Error, f.Sheets, f.Sheet, f.HeadingRow, f.Columns, f.Classes, fields = ImportColumns.Fields,
            // What the office fills in later (counted over the rows that will be added)
            toFill = new
            {
                dateOfBirth = good.Count(r => r.DateOfBirth == null), gender = good.Count(r => r.Gender == null),
                mobile = good.Count(r => r.Father?.Phone == null && r.Mother?.Phone == null),
                category = good.Count(r => r.Admission.Category == null), aadhaar = good.Count(r => string.IsNullOrWhiteSpace(r.Admission.Aadhaar))
            },
            total = rows.Count,
            ok = rows.Count(r => r.Ok),
            withErrors = rows.Count(r => !r.Ok),
            rows = rows.Select(r => new
            {
                r.RowNo, r.FullName, r.ClassName, r.Gender, r.DateOfBirth, r.AdmissionNo,
                father = r.Father == null ? null : new { r.Father.FullName, r.Father.Phone, linked = r.Father.ExistingId != null },
                mother = r.Mother == null ? null : new { r.Mother.FullName, r.Mother.Phone, linked = r.Mother.ExistingId != null },
                category = r.Admission.Category,
                hasAadhaar = !string.IsNullOrWhiteSpace(r.Admission.Aadhaar),
                r.Ok, r.Errors, r.Warnings, r.Notes
            })
        });
    }

    /// <summary>
    /// POST /api/school/admission/import — multipart "file": checks the file again and adds every row
    /// without problems (rows with problems are skipped and listed).
    /// </summary>
    [HttpPost("import")]
    [RequestSizeLimit(MaxDocumentBytes + 64 * 1024)]
    public async Task<IActionResult> Import(IFormFile? file, [FromForm] string? choices = null)
    {
        var f = await ReadImportAsync(file, choices);
        if (f.Error != null) return BadRequest(new { message = f.Error });
        var rows = f.Rows;
        if (!rows.Any(r => r.Ok)) return BadRequest(new { message = "No row can be added: correct the problems shown and try again." });

        var company = await _settings.GetAsync();
        var ids = await AdmissionImport.ImportAsync(_db, rows, company, _secret);
        var skipped = rows.Where(r => !r.Ok).Select(r => r.RowNo).ToList();
        await Audit("Created", "Student", "0",
            $"Imported {ids.Count} child(ren) from Excel ({file!.FileName}){(skipped.Count > 0 ? $"; skipped rows {string.Join(", ", skipped.Take(30))}" : "")}");
        return Ok(new { added = ids.Count, skipped = skipped.Count, skippedRows = skipped });
    }

    private async Task<ImportFile> ReadImportAsync(IFormFile? file, string? choices)
    {
        if (file == null || file.Length == 0) return new() { Error = "Choose the Excel file." };
        if (file.Length > MaxDocumentBytes) return new() { Error = "The file is larger than 5 MB. Split it into smaller files." };
        ImportChoices? chosen = null;
        if (!string.IsNullOrWhiteSpace(choices))
        {
            try { chosen = JsonSerializer.Deserialize<ImportChoices>(choices, new JsonSerializerOptions(JsonSerializerDefaults.Web)); }
            catch (JsonException) { return new() { Error = "Choose the file again." }; }
        }
        using var buffer = new MemoryStream();
        await file.CopyToAsync(buffer);
        buffer.Position = 0;
        return await AdmissionImport.ReadFileAsync(_db, buffer, chosen);
    }

    // ── Admission Register ──────────────────────────────────────────

    /// <summary>GET /api/school/admission/register — every child ever admitted, in admission order, as an Excel file.</summary>
    [HttpGet("register")]
    public async Task<IActionResult> Register()
    {
        var company = await _settings.GetAsync();
        var students = await _db.Students.AsNoTracking()
            .OrderBy(s => s.JoinedOn == null).ThenBy(s => s.JoinedOn).ThenBy(s => s.Id)
            .Select(s => new
            {
                s.Id, s.AdmissionNo, s.JoinedOn, s.FullName, s.Gender, s.DateOfBirth, s.IsActive,
                ClassName = s.Class != null ? s.Class.Name : null,
                Parents = s.Parents.Select(p => new { p.Parent.FullName, p.Parent.Relationship, p.Parent.Phone, p.Parent.Occupation }).ToList()
            }).ToListAsync();
        var admissions = await _db.StudentAdmissions.AsNoTracking().ToDictionaryAsync(a => a.StudentId);
        var rolls = await _db.StudentEnrolments.AsNoTracking().Where(e => e.AcademicYear.IsCurrent && e.RollNo != null)
            .ToDictionaryAsync(e => e.StudentId, e => e.RollNo);

        string[] headers =
        {
            "S.No", "Admission No", "Date of Admission", "Student Name", "Gender", "Date of Birth", "Father's Name", "Mother's Name",
            "Father's Occupation", "Mobile", "Class Admitted To", "Present Class", "Roll No", "Religion", "Category", "Sub-caste",
            "EWS", "Mother Tongue", "Nationality", "Blood Group", "Aadhaar", "PEN", "APAAR ID", "Identification Marks",
            "CWSN", "Previous School", "Previous Class", "TC No", "Address", "Village / Town", "Mandal", "District", "State", "PIN",
            "Status", "Date of Leaving", "Reason for Leaving"
        };

        using var wb = new XLWorkbook();
        var ws = wb.AddWorksheet("Admission Register");
        ws.Cell(1, 1).Value = $"{company.NameForDocuments} — Admission Register";
        ws.Cell(1, 1).Style.Font.Bold = true; ws.Cell(1, 1).Style.Font.FontSize = 14;
        ws.Cell(2, 1).Value = $"Printed on {SchoolClock.Today:dd-MM-yyyy}";
        for (var c = 0; c < headers.Length; c++)
        {
            var cell = ws.Cell(4, c + 1);
            cell.Value = headers[c];
            cell.Style.Font.Bold = true;
            cell.Style.Fill.BackgroundColor = XLColor.FromHtml("#E8EEF7");
        }

        var row = 5;
        var n = 1;
        foreach (var s in students)
        {
            admissions.TryGetValue(s.Id, out var a);
            var father = s.Parents.FirstOrDefault(p => p.Relationship == "Father");
            var mother = s.Parents.FirstOrDefault(p => p.Relationship == "Mother");
            var marks = string.Join("; ", new[] { a?.IdentificationMark1, a?.IdentificationMark2 }.Where(m => !string.IsNullOrWhiteSpace(m)));
            object?[] values =
            {
                n++, s.AdmissionNo, s.JoinedOn?.ToString("dd-MM-yyyy"), s.FullName, s.Gender, s.DateOfBirth?.ToString("dd-MM-yyyy"),
                father?.FullName, mother?.FullName, father?.Occupation, (father?.Phone ?? mother?.Phone),
                a?.AdmittedClass, s.ClassName, rolls.TryGetValue(s.Id, out var roll) ? roll : null,
                a?.Religion, a?.Category, a?.SubCaste, a == null ? null : a.IsEws ? "Yes" : "No", a?.MotherTongue, a?.Nationality,
                a?.BloodGroup, IndiaSchool.MaskAadhaar(a?.AadhaarLast4), a?.Pen, a?.ApaarId, marks, a?.Cwsn,
                a?.PreviousSchool, a?.PreviousClass, a?.PreviousTcNo, a?.AddressLine, a?.Village, a?.Mandal, a?.District, a?.State, a?.PinCode,
                s.IsActive ? "Studying" : "Left", a?.LeftOn?.ToString("dd-MM-yyyy"), a?.LeavingReason
            };
            for (var c = 0; c < values.Length; c++)
            {
                var cell = ws.Cell(row, c + 1);
                switch (values[c])
                {
                    case null: break;
                    case int i: cell.Value = i; break;
                    default:
                        // Text, so numbers like PEN and admission numbers keep their digits
                        cell.Value = values[c]!.ToString();
                        cell.Style.NumberFormat.Format = "@";
                        break;
                }
            }
            row++;
        }
        ws.SheetView.FreezeRows(4);
        ws.Range(4, 1, Math.Max(4, row - 1), headers.Length).SetAutoFilter();
        ws.Columns().AdjustToContents(4, row, 8, 45);

        using var stream = new MemoryStream();
        wb.SaveAs(stream);
        await Audit("Exported", "Student", "0", $"Downloaded the Admission Register ({students.Count} children)");
        return File(stream.ToArray(), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            $"Admission-Register-{SchoolClock.Today:yyyy-MM-dd}.xlsx");
    }

    private Task Audit(string action, string entity, string id, string description) =>
        _audit.LogAsync(action, entity, id, description, User.Identity?.Name ?? "unknown",
            int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var uid) ? uid : null,
            null, null, HttpContext.Connection.RemoteIpAddress?.ToString());
}

/// <summary>Endpoints only Indian schools have (CompanySettings.Country "IN"); 404 for every other company.</summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class RequiresIndiaAttribute : Attribute, IAsyncActionFilter
{
    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var settings = await context.HttpContext.RequestServices.GetRequiredService<ICompanySettingsService>().GetAsync();
        if (Countries.For(settings.Country).Code != Countries.IndiaCode)
        {
            context.Result = new NotFoundObjectResult(new { message = "This page is for schools in India." });
            return;
        }
        await next();
    }
}

public class AdmissionSettingsRequest
{
    public bool Auto { get; set; }
    [StringLength(20)] public string? Prefix { get; set; }
    public int Next { get; set; } = 1;
    /// <summary>The school's 11-digit UDISE+ code; null = unchanged, "" = remove.</summary>
    [StringLength(20)] public string? UdiseCode { get; set; }
}

public class AcademicYearRequest
{
    [StringLength(20)] public string? Name { get; set; }
    public DateTime? StartDate { get; set; }
    public DateTime? EndDate { get; set; }
}

public class ChangeSectionRequest
{
    public List<int>? StudentIds { get; set; }
    public int ClassId { get; set; }
}

public class RollNumbersRequest
{
    /// <summary>"name" (default), "admissionNo", "girlsFirst" or "boysFirst".</summary>
    public string? Order { get; set; }
}

public class PromotionRequest
{
    public int ClassId { get; set; }
    /// <summary>Where promoted children go next year.</summary>
    public int? ToClassId { get; set; }
    public List<PromotionRow>? Rows { get; set; }
}

public class PromotionRow
{
    public int StudentId { get; set; }
    /// <summary>"Promote", "Detain" or "Leave".</summary>
    public string Action { get; set; } = "Promote";
    [StringLength(200)] public string? LeavingReason { get; set; }
}

public class TcRequest
{
    [StringLength(30)]  public string? TcNo { get; set; }
    public DateTime? IssueDate { get; set; }
    public DateTime? LeavingDate { get; set; }
    [StringLength(50)]  public string? ClassAtLeaving { get; set; }
    [StringLength(100)] public string? Promotion { get; set; }
    public bool FeesPaid { get; set; } = true;
    [StringLength(100)] public string? Concession { get; set; }
    [StringLength(60)]  public string? Conduct { get; set; }
    [StringLength(200)] public string? Reason { get; set; }
    [StringLength(300)] public string? Remarks { get; set; }
    /// <summary>Mark the child inactive (left on the leaving date).</summary>
    public bool MarkLeft { get; set; } = true;
}

public class CancelTcRequest
{
    [StringLength(200)] public string? Reason { get; set; }
}
