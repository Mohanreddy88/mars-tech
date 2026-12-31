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
/// School → Certificates (India): every certificate given (TC, bonafide, conduct, fee paid, date of birth)
/// by academic year, giving one to a student or to many at once, printing, cancelling and the register.
/// </summary>
[ApiController]
[Route("api/school/certificates")]
[Authorize(Roles = UserAccess.Admin)]
[RequiresSchoolFeatures]
[RequiresIndia]
[BranchAdminAllowed]   // school groups: branch admins use this (data limited to their branch)
public partial class CertificatesController : ControllerBase
{
    public const string Tc = "TC";
    private const int MaxAtOnce = 200;

    private readonly HrmsDbContext _db;
    private readonly ICompanySettingsService _settings;
    private readonly IAuditService _audit;

    public CertificatesController(HrmsDbContext db, ICompanySettingsService settings, IAuditService audit)
    {
        _db = db; _settings = settings; _audit = audit;
    }

    // ── The list and the register ───────────────────────────────────

    /// <summary>GET /api/school/certificates?yearId=&amp;type=&amp;className=&amp;status=&amp;q= — certificates given, newest first (no yearId = all years, -1 = the current one).</summary>
    [HttpGet]
    public async Task<IActionResult> List([FromQuery] CertificateFilter f)
    {
        if (f.YearId == -1) f.YearId = await _db.AcademicYears.AsNoTracking().Where(y => y.IsCurrent).Select(y => (int?)y.Id).FirstOrDefaultAsync();
        var all = await RowsAsync(f.YearId);
        return Ok(new
        {
            yearId = f.YearId,
            years = await _db.AcademicYears.AsNoTracking().OrderByDescending(y => y.StartDate).Select(y => new { y.Id, y.Name, y.IsCurrent }).ToListAsync(),
            classes = all.Select(r => r.ClassName).OfType<string>().Distinct().OrderBy(c => c, ClassOrder.ByName),
            tcCount = all.Count(r => r.Type == Tc && !r.IsCancelled),
            bonafideCount = all.Count(r => r.Type == IssuedCertificate.Bonafide && !r.IsCancelled),
            otherCount = all.Count(r => r.Type != Tc && r.Type != IssuedCertificate.Bonafide && !r.IsCancelled),
            cancelledCount = all.Count(r => r.IsCancelled),
            rows = Filter(all, f)
        });
    }

    /// <summary>GET /api/school/certificates/register?format=pdf|xlsx&amp;… — the same list as a register to print or keep.</summary>
    [HttpGet("register")]
    public async Task<IActionResult> Register([FromQuery] CertificateFilter f, [FromQuery] string format = "pdf")
    {
        var rows = Filter(await RowsAsync(f.YearId), f).OrderBy(r => r.IssueDate).ThenBy(r => r.Type).ThenBy(r => r.Id).ToList();
        var year = f.YearId == null ? null : await _db.AcademicYears.AsNoTracking().Where(y => y.Id == f.YearId).Select(y => y.Name).FirstOrDefaultAsync();
        var names = (await CertificateWording.KindsAsync(_db)).ToDictionary(k => k.Type, k => k.Name);
        var heading = f.Type switch { Tc => "TC Register", null or "" => "Certificate Register", _ => $"{names.GetValueOrDefault(f.Type, f.Type)} Register" };
        var subtitle = string.Join(" · ", new[] { year == null ? "All years" : $"Academic year {year}", f.ClassName, f.Status, string.IsNullOrWhiteSpace(f.Q) ? null : $"Search: {f.Q.Trim()}" }.Where(x => !string.IsNullOrEmpty(x)));
        var table = new MoneyTable("", new[] { "No.", "Certificate no.", "Type", "Student", "Adm. no.", "Class", "Issued on", "Left on", "Purpose / reason", "Issued by", "Status" },
            new[] { 1.1f, 3f, 1.7f, 3.8f, 2.6f, 1.8f, 2f, 2f, 4f, 2.2f, 3f },
            rows.Select((r, i) => new object?[]
            {
                $"{i + 1}", r.Number, r.TypeName, r.StudentName, r.AdmissionNo, r.ClassName, $"{r.IssueDate:dd-MM-yyyy}", r.LeavingDate == null ? "" : $"{r.LeavingDate:dd-MM-yyyy}",
                r.Reason, r.IssuedBy, r.IsCancelled ? $"Cancelled: {r.CancelReason}" : "Valid"
            }).ToList(), Empty: "No certificates.");
        var name = $"{Safe(heading)}-{year ?? "All"}";
        // Excel doesn't take these in a sheet's name
        var sheet = string.Concat(heading.Select(ch => ":\\/?*[]'".Contains(ch) ? ' ' : ch));
        return format == "xlsx"
            ? File(MoneyPdf.Excel(sheet, subtitle, new[] { table }), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", $"{name}.xlsx")
            : File(MoneyPdf.Pdf(await _settings.GetAsync(), heading, subtitle, new[] { table }, landscape: true), "application/pdf", $"{name}.pdf");
    }

    /// <summary>GET /api/school/certificates/of/{studentId} — every certificate given to one student.</summary>
    [HttpGet("of/{studentId:int}")]
    public async Task<IActionResult> Of(int studentId) => Ok(await RowsAsync(null, studentId));

    /// <summary>GET /api/school/certificates/tc-given — students with a valid TC and its number (the "TC" label on the Students list).</summary>
    [HttpGet("tc-given")]
    public async Task<IActionResult> TcGiven() =>
        Ok(await _db.TransferCertificates.AsNoTracking().Where(t => !t.IsCancelled).Select(t => new { t.StudentId, t.TcNo }).ToListAsync());

    private async Task<List<CertificateRow>> RowsAsync(int? yearId, int? studentId = null)
    {
        var names = (await CertificateWording.KindsAsync(_db)).ToDictionary(k => k.Type, k => k.Name);
        var tcs = _db.TransferCertificates.AsNoTracking();
        var others = _db.IssuedCertificates.AsNoTracking();
        if (studentId != null) { tcs = tcs.Where(t => t.StudentId == studentId); others = others.Where(c => c.StudentId == studentId); }
        if (yearId != null)
        {
            var year = await _db.AcademicYears.AsNoTracking().FirstOrDefaultAsync(y => y.Id == yearId) ?? throw new KeyNotFoundException("Academic year not found.");
            // A TC belongs to the year it was issued in; days between two years (summer holidays) to the year before
            var from = year.StartDate;
            var next = await _db.AcademicYears.AsNoTracking().Where(y => y.StartDate > from).OrderBy(y => y.StartDate).Select(y => (DateTime?)y.StartDate).FirstOrDefaultAsync();
            tcs = tcs.Where(t => t.IssueDate >= from && (next == null || t.IssueDate < next));
            others = others.Where(c => c.YearName == year.Name);
        }
        var rows = await tcs.Select(t => new CertificateRow(Tc, t.Id, t.TcNo, t.StudentId, t.Student.FullName, t.Student.AdmissionNo, t.ClassAtLeaving,
            t.IssueDate, t.LeavingDate, t.Reason, t.CreatedBy, t.IsCancelled, t.CancelReason)).ToListAsync();
        rows.AddRange(await others.Select(c => new CertificateRow(c.Type, c.Id, c.Number, c.StudentId, c.Student.FullName, c.Student.AdmissionNo, c.ClassName,
            c.IssueDate, null, c.Purpose, c.CreatedBy, c.IsCancelled, c.CancelReason)).ToListAsync());
        return rows.Select(r => r with { TypeName = r.Type == Tc ? Tc : names.GetValueOrDefault(r.Type, r.Type) }).OrderByDescending(r => r.IssueDate).ThenBy(r => r.Type).ThenByDescending(r => r.Id).ToList();
    }

    private static List<CertificateRow> Filter(IEnumerable<CertificateRow> rows, CertificateFilter f)
    {
        var q = f.Q?.Trim();
        bool Has(string? v) => v?.Contains(q!, StringComparison.OrdinalIgnoreCase) == true;
        return rows.Where(r => (string.IsNullOrEmpty(f.Type) || r.Type == f.Type)
            && (string.IsNullOrEmpty(f.ClassName) || r.ClassName == f.ClassName)
            && (string.IsNullOrEmpty(f.Status) || r.IsCancelled == (f.Status == "Cancelled"))
            && (string.IsNullOrEmpty(q) || Has(r.StudentName) || Has(r.AdmissionNo) || Has(r.Number))).ToList();
    }

    // ── Choosing the students ───────────────────────────────────────

    /// <summary>GET /api/school/certificates/find?q= — students by name, admission no. or a parent's mobile, those who left too.</summary>
    [HttpGet("find")]
    public async Task<IActionResult> Find([FromQuery] string? q)
    {
        var text = (q ?? "").Trim().ToLower();
        if (text.Length < 2) return Ok(Array.Empty<object>());
        var digits = new string(text.Where(char.IsDigit).ToArray());
        var byPhone = digits.Length >= 4;
        return Ok(await _db.Students.AsNoTracking()
            .Where(s => s.FullName.ToLower().Contains(text) || (s.AdmissionNo != null && s.AdmissionNo.ToLower().Contains(text))
                || (byPhone && _db.StudentParents.Any(p => p.StudentId == s.Id && p.Parent.Phone != null && p.Parent.Phone.Contains(digits))))
            .OrderByDescending(s => s.IsActive).ThenBy(s => s.FullName).Take(12)
            .Select(s => new { s.Id, s.FullName, s.AdmissionNo, className = s.Class != null ? s.Class.Name : null, s.IsActive }).ToListAsync());
    }

    /// <summary>
    /// GET /api/school/certificates/students?classId=|ids=1,2&amp;left=&amp;period= — the students to give certificates to, with
    /// what the office must know first: unpaid fees, library books and a TC they already have; with a
    /// period (<see cref="FeePeriod"/>, fee paid certificates) also what each paid in it.
    /// </summary>
    [HttpGet("students")]
    public async Task<IActionResult> Students([FromQuery] int? classId, [FromQuery] string? ids, [FromQuery] bool left = false, [FromQuery] string? period = null)
    {
        var wanted = Ids(ids);
        if (classId == null && wanted.Count == 0) return BadRequest(new { message = "Choose a class or students." });
        var query = wanted.Count > 0 ? _db.Students.Where(s => wanted.Contains(s.Id)) : _db.Students.Where(s => s.ClassId == classId && (left || s.IsActive));
        var children = await Certificates.LoadChildrenAsync(_db, query, photos: false);
        var found = children.Select(c => c.Student.Id).ToList();
        var due = await Certificates.FeesDueAsync(_db, found);
        var tcs = (await _db.TransferCertificates.AsNoTracking().Where(t => found.Contains(t.StudentId) && !t.IsCancelled).Select(t => new { t.StudentId, t.TcNo }).ToListAsync())
            .ToLookup(t => t.StudentId, t => t.TcNo);
        var books = (await _db.LibraryLoans.AsNoTracking().Where(l => l.StudentId != null && found.Contains(l.StudentId.Value) && l.ClosedOn == null)
            .Select(l => new { l.StudentId, l.Copy.Book.Title }).ToListAsync()).ToLookup(l => l.StudentId!.Value, l => l.Title);
        var periods = await Certificates.FeePeriodsAsync(_db, SchoolClock.Today);
        var paid = periods.FirstOrDefault(p => p.Key == period) is { } chosen ? await Certificates.FeesPaidAsync(_db, found, chosen) : null;
        return Ok(new
        {
            periods = periods.Select(p => new { p.Key, p.Name }),
            nextTcNo = await Certificates.NextTcNoAsync(_db),
            year = (await YearAsync()).Name,
            rows = children.OrderBy(c => c.Class?.Name ?? "", ClassOrder.ByName).ThenBy(c => c.RollNo ?? int.MaxValue).ThenBy(c => c.Student.FullName).Select(c => new
            {
                c.Student.Id, c.Student.FullName, c.Student.AdmissionNo, c.Student.IsActive, c.RollNo, className = c.Class?.Name,
                leftOn = c.Student.IsActive ? null : c.Admission?.LeftOn, leavingReason = c.Student.IsActive ? null : c.Admission?.LeavingReason,
                feesDue = due.GetValueOrDefault(c.Student.Id), books = books[c.Student.Id], hasDob = c.Student.DateOfBirth != null,
                feesPaid = paid?.GetValueOrDefault(c.Student.Id)?.Total ?? 0, tuitionPaid = paid?.GetValueOrDefault(c.Student.Id)?.Lines.FirstOrDefault(l => l.Name == "Tuition fee")?.Amount ?? 0, tcNo = tcs[c.Student.Id].FirstOrDefault()
            })
        });
    }

    /// <summary>GET /api/school/certificates/students/{id}/tc — the child's TCs, the suggested next TC number and fees still due.</summary>
    [HttpGet("students/{id:int}/tc")]
    public async Task<IActionResult> GetTc(int id)
    {
        var s = await _db.Students.AsNoTracking().Include(x => x.Class).FirstOrDefaultAsync(x => x.Id == id)
            ?? throw new KeyNotFoundException("Child not found.");
        var admission = s.IsActive ? null : await _db.StudentAdmissions.AsNoTracking().FirstOrDefaultAsync(a => a.StudentId == id);
        return Ok(new
        {
            suggestedTcNo = await Certificates.NextTcNoAsync(_db),
            classAtLeaving = IndiaSchool.StandardOf(s.Class),
            feesDue = (await Certificates.FeesDueAsync(_db, new[] { id })).GetValueOrDefault(id),
            // Library books not returned yet: a warning, the TC can still be given
            books = await _db.LibraryLoans.AsNoTracking().Where(l => l.StudentId == id && l.ClosedOn == null).OrderBy(l => l.DueOn)
                .Select(l => new { title = l.Copy.Book.Title, accessionNo = l.Copy.AccessionNo }).ToListAsync(),
            s.IsActive,
            // Marked as left before (e.g. at promotion): the TC starts with that day and reason
            leftOn = admission?.LeftOn, leavingReason = admission?.LeavingReason,
            certificates = await _db.TransferCertificates.AsNoTracking().Where(t => t.StudentId == id).OrderByDescending(t => t.Id)
                .Select(t => new { t.Id, t.TcNo, t.IssueDate, t.LeavingDate, t.Reason, t.IsCancelled, t.CancelReason }).ToListAsync()
        });
    }

    // ── Giving certificates ─────────────────────────────────────────

    /// <summary>
    /// POST /api/school/certificates/students/{id}/tc — issues a Transfer Certificate and (by default)
    /// marks the child as left on the leaving date. One valid TC per child: print a duplicate instead.
    /// </summary>
    [HttpPost("students/{id:int}/tc")]
    public async Task<IActionResult> IssueTc(int id, [FromBody] TcRequest req)
    {
        var child = (await Certificates.LoadChildrenAsync(_db, _db.Students.Where(x => x.Id == id), photos: false)).SingleOrDefault()
            ?? throw new KeyNotFoundException("Child not found.");
        var tcNo = T(req.TcNo);
        if (tcNo == null) return BadRequest(new { message = "Enter the TC number.", field = "tcNo" });
        if (await TcNoUsedAsync(tcNo)) return BadRequest(new { message = $"TC number {tcNo} is already used.", field = "tcNo" });
        if (await _db.TransferCertificates.AnyAsync(t => t.StudentId == id && !t.IsCancelled))
            return BadRequest(new { message = $"{child.Student.FullName} already has a TC. Print a duplicate of it, or cancel it first." });
        if (Problem(req, child) is { } p) return BadRequest(new { message = p.Message, field = p.Field });

        var tc = NewTc(tcNo, child, req);
        if (await SaveTcsAsync(new() { tc }, req.MarkLeft) is { } error) return BadRequest(new { message = error, field = "tcNo" });
        await Audit("Created", "TransferCertificate", tc.Id.ToString(), $"Issued TC {tc.TcNo} to {child.Student.FullName}{(req.MarkLeft ? " (marked as left)" : "")}");
        return Ok(new { tc.Id, tc.TcNo });
    }

    /// <summary>
    /// POST /api/school/certificates/tc — TCs for many students at once (all or none), numbered from FirstNo.
    /// "Fees paid" on each TC comes from the child's own invoices.
    /// </summary>
    [HttpPost("tc")]
    public async Task<IActionResult> IssueTcs([FromBody] BulkTcRequest req)
    {
        var (children, error) = await ChosenAsync(req.Rows?.Select(r => r.StudentId));
        if (error != null) return BadRequest(new { message = error });
        if (T(req.FirstNo) is not { } first) return BadRequest(new { message = "Enter the first TC number.", field = "firstNo" });

        var ids = children.Select(c => c.Student.Id).ToList();
        var have = (await _db.TransferCertificates.AsNoTracking().Where(t => ids.Contains(t.StudentId) && !t.IsCancelled).Select(t => t.StudentId).ToListAsync()).ToHashSet();
        var due = await Certificates.FeesDueAsync(_db, ids);
        var used = (await _db.TransferCertificates.IgnoreQueryFilters().AsNoTracking().Select(t => t.TcNo).ToListAsync()).ToHashSet();
        var numbers = Certificates.TcNumbers(first, children.Count, used);
        if (numbers == null) return BadRequest(new { message = "The first TC number must end with a number, e.g. 101 or TC/101.", field = "firstNo" });
        if (numbers[^1].Length > 30) return BadRequest(new { message = "The TC number is too long.", field = "firstNo" });

        var problems = new List<object>();
        var tcs = new List<TransferCertificate>();
        for (var i = 0; i < children.Count; i++)
        {
            var c = children[i];
            var row = req.Rows!.First(r => r.StudentId == c.Student.Id);
            var one = new TcRequest
            {
                IssueDate = req.IssueDate, LeavingDate = row.LeavingDate ?? req.LeavingDate, ClassAtLeaving = IndiaSchool.StandardOf(c.Class),
                Promotion = T(row.Promotion) ?? req.Promotion, Conduct = T(row.Conduct) ?? req.Conduct, Reason = T(row.Reason) ?? req.Reason,
                Remarks = row.Remarks, FeesPaid = !due.ContainsKey(c.Student.Id)
            };
            var problem = have.Contains(c.Student.Id) ? "already has a TC" : c.Class == null ? "has no class: choose it on Edit first" : Problem(one, c)?.Message;
            if (problem != null) problems.Add(new { studentId = c.Student.Id, name = c.Student.FullName, message = problem });
            else tcs.Add(NewTc(numbers[i], c, one));
        }
        if (problems.Count > 0) return BadRequest(new { message = "No TC was issued. Correct these students, or untick them.", problems });

        if (await SaveTcsAsync(tcs, req.MarkLeft) is { } failed) return BadRequest(new { message = failed, field = "firstNo" });
        await Audit("Created", "TransferCertificate", tcs[0].Id.ToString(),
            $"Issued {tcs.Count} TCs ({tcs[0].TcNo} to {tcs[^1].TcNo}){(req.MarkLeft ? ", students marked as left" : "")}");
        return Ok(new { ids = tcs.Select(t => t.Id), first = tcs[0].TcNo, last = tcs[^1].TcNo });
    }

    /// <summary>
    /// POST /api/school/certificates/{type} — bonafide, conduct, fee paid, date of birth or the school's own certificates for one or many
    /// students (all or none), each with its own number.
    /// </summary>
    [HttpPost("{type}")]
    public async Task<IActionResult> Issue(string type, [FromBody] CertificateRequest req)
    {
        var kind = (await CertificateWording.KindsAsync(_db)).FirstOrDefault(k => k.Type.Equals(type, StringComparison.OrdinalIgnoreCase)) ?? throw new KeyNotFoundException("Certificate type not found.");
        type = kind.Type;
        if (!kind.IsActive) return BadRequest(new { message = $"\"{kind.Name}\" is switched off (Certificates → Types and numbers)." });
        var (children, error) = await ChosenAsync(req.Rows?.Select(r => r.StudentId));
        if (error != null) return BadRequest(new { message = error });
        var year = await YearAsync();
        // What was paid is as of today, so a fee certificate is never dated back
        var date = type == IssuedCertificate.FeePaid ? SchoolClock.Today : (req.IssueDate ?? SchoolClock.Today).Date;
        if (date > SchoolClock.Today) return BadRequest(new { message = "The issue date can't be in the future.", field = "issueDate" });
        if (date < year.Start) return BadRequest(new { message = $"The issue date must be in the academic year {year.Name}.", field = "issueDate" });

        var ids = children.Select(c => c.Student.Id).ToList();
        CertificateRequestRow Row(CertificateChild c) => req.Rows!.First(r => r.StudentId == c.Student.Id);
        string? ConductOf(CertificateChild c) => type == IssuedCertificate.Conduct ? T(Row(c).Conduct) ?? T(req.Conduct) : null;

        Dictionary<int, CertificateFees>? fees = null;
        if (type == IssuedCertificate.FeePaid)
        {
            if ((await Certificates.FeePeriodsAsync(_db, SchoolClock.Today)).FirstOrDefault(p => p.Key == req.Period) is not { } period)
                return BadRequest(new { message = "Choose the year of the fees.", field = "period" });
            fees = await Certificates.FeesPaidAsync(_db, ids, period);
        }
        // Own certificates: the child's own fields, then the boxes filled in for this child or for all
        var school = kind.IsOwn ? (await _settings.GetAsync()).NameForDocuments : "";
        var values = new Dictionary<int, Dictionary<string, string?>>();
        if (kind.IsOwn)
            foreach (var c in children)
            {
                var v = values[c.Student.Id] = CertificateWording.KnownValues(CertificateDetails.Of(c), year.Name, school, date);
                foreach (var b in CertificateWording.Blanks(kind.Body)) v[b] = Filled(Row(c).Values, b) ?? Filled(req.Values, b);
            }
        if (values.Values.SelectMany(v => v.Values).Any(v => v?.Length > 200)) return BadRequest(new { message = "What you fill in can be at most 200 letters." });

        var problems = children.Select(c => (Child: c.Student, Text:
                c.Student.IsActive && c.Class == null ? "has no class: choose it on Edit first"
                : type == IssuedCertificate.BirthDate && c.Student.DateOfBirth == null ? "has no date of birth: enter it on Edit first"
                : type == IssuedCertificate.Conduct && ConductOf(c) == null ? "enter the conduct"
                : fees != null && !fees.ContainsKey(c.Student.Id) ? "paid no fees in this year"
                : kind.IsOwn && CertificateWording.Missing(kind.Body!, values[c.Student.Id]) is { } gap
                    ? CertificateWording.Known.Contains(gap, StringComparer.OrdinalIgnoreCase) ? $"has nothing on record for \"{gap}\": enter it on Edit first" : $"fill in \"{gap}\"" : null))
            .Where(p => p.Text != null).ToList();
        if (problems.Count > 0)
            return BadRequest(new
            {
                message = children.Count == 1 ? $"{problems[0].Child.FullName}: {problems[0].Text}." : "No certificate was issued. Correct these students, or untick them.",
                problems = problems.Select(p => new { studentId = p.Child.Id, name = p.Child.FullName, message = p.Text })
            });

        var studied = type != IssuedCertificate.Bonafide ? null : (await _db.StudentEnrolments.AsNoTracking().Where(e => ids.Contains(e.StudentId) && e.ClassId != null).OrderBy(e => e.AcademicYear.StartDate)
            .Select(e => new { e.StudentId, Year = e.AcademicYear.Name, Class = e.Class != null ? e.Class.Name : "—" }).ToListAsync())
            .ToLookup(e => e.StudentId, e => new StudyYear(e.Year, e.Class));

        for (var attempt = 1; ; attempt++)
        {
            var seq = await CertificateWording.NextSeqAsync(_db, kind, year.Name) - 1;
            var list = children.Select(c => new IssuedCertificate
            {
                Type = type, YearName = year.Name, Seq = ++seq, Number = CertificateWording.Number(kind, year.Name, seq), StudentId = c.Student.Id,
                IssueDate = date, ClassName = c.Class?.Name, Purpose = T(Row(c).Purpose) ?? T(req.Purpose), CreatedBy = Me,
                Details = (CertificateDetails.Of(c, studied?[c.Student.Id]) with { Conduct = ConductOf(c), Fees = fees?[c.Student.Id], Own = kind.IsOwn ? OwnCertificate.Of(kind, values[c.Student.Id]) : null }).ToJson()
            }).ToList();
            _db.IssuedCertificates.AddRange(list);
            try { await _db.SaveChangesAsync(); }
            catch (DbUpdateException) when (attempt < 4) { _db.ChangeTracker.Clear(); continue; }   // someone took the number just now: the next one

            var what = kind.Name.ToLowerInvariant();
            await Audit("Created", "Certificate", list[0].Id.ToString(), list.Count == 1
                ? $"Issued {what} certificate {list[0].Number} to {children[0].Student.FullName}{(list[0].Purpose != null ? $" ({list[0].Purpose})" : "")}"
                : $"Issued {list.Count} {what} certificates ({list[0].Number} to {list[^1].Number})");
            return Ok(new { ids = list.Select(c => c.Id), first = list[0].Number, last = list[^1].Number });
        }
    }

    // ── Printing and cancelling ─────────────────────────────────────

    /// <summary>GET /api/school/certificates/pdf?type=&amp;ids=1,2&amp;duplicate= — certificates as one PDF, a page each ("DUPLICATE" on reprints).</summary>
    [HttpGet("pdf")]
    public async Task<IActionResult> Pdf([FromQuery] string type, [FromQuery] string? ids, [FromQuery] bool duplicate = false)
    {
        var wanted = Ids(ids);
        if (wanted.Count is 0 or > MaxAtOnce) return BadRequest(new { message = $"Print 1 to {MaxAtOnce} certificates at once." });
        var company = await _settings.GetAsync();
        byte[] pdf; List<(string No, string Name)> names;
        var kindName = type == Tc ? Tc : (await CertificateWording.KindsAsync(_db)).FirstOrDefault(k => k.Type == type)?.Name ?? type;
        if (type == Tc)
        {
            var tcs = await _db.TransferCertificates.AsNoTracking().Where(t => wanted.Contains(t.Id)).OrderBy(t => t.Id).ToListAsync();
            // TCs from before the details were kept are printed from the child
            var old = tcs.Where(t => t.Details == null).Select(t => t.StudentId).ToList();
            var live = (await Certificates.LoadChildrenAsync(_db, _db.Students.Where(s => old.Contains(s.Id)), photos: false)).ToDictionary(c => c.Student.Id);
            var list = tcs.Select(t => (t, CertificateDetails.Read(t.Details)?.ToChild() ?? live[t.StudentId])).ToList();
            if (list.Count == 0) throw new KeyNotFoundException("TC not found.");
            pdf = CertificatesPdf.TransferCertificates(company, list, duplicate);
            names = list.Select(x => (x.t.TcNo, x.Item2.Student.FullName)).ToList();
        }
        else
        {
            var list = (await _db.IssuedCertificates.AsNoTracking().Where(c => c.Type == type && wanted.Contains(c.Id)).OrderBy(c => c.Id).ToListAsync())
                .Select(c => (c, CertificateDetails.Read(c.Details)!)).ToList();
            if (list.Count == 0) throw new KeyNotFoundException("Certificate not found.");
            pdf = CertificatesPdf.Others(company, list, duplicate);
            names = list.Select(x => (x.c.Number, x.Item2.FullName)).ToList();
        }
        if (duplicate) await Audit("Printed", type == Tc ? "TransferCertificate" : "Certificate", wanted[0].ToString(), $"Printed a duplicate of {kindName} {string.Join(", ", names.Take(5).Select(n => n.No))}{(names.Count > 5 ? "…" : "")}");
        return File(pdf, "application/pdf", names.Count == 1 ? $"{Safe(kindName)}-{Safe(names[0].No)}-{Safe(names[0].Name)}.pdf" : $"{Safe(kindName)}-{Safe(names[0].No)}-to-{Safe(names[^1].No)}.pdf");
    }

    /// <summary>POST /api/school/certificates/{type}/{id}/cancel — cancels a certificate given by mistake (the number stays used).</summary>
    [HttpPost("{type}/{id:int}/cancel")]
    public async Task<IActionResult> Cancel(string type, int id, [FromBody] CancelCertificateRequest req)
    {
        var tc = type == Tc ? await _db.TransferCertificates.Include(t => t.Student).FirstOrDefaultAsync(t => t.Id == id) : null;
        var other = type == Tc ? null : await _db.IssuedCertificates.Include(c => c.Student).FirstOrDefaultAsync(c => c.Id == id && c.Type == type);
        if (tc == null && other == null) throw new KeyNotFoundException("Certificate not found.");
        if (tc?.IsCancelled ?? other!.IsCancelled) return Ok(new { id });
        if (T(req.Reason) is not { } reason) return BadRequest(new { message = "Enter why it is cancelled.", field = "reason" });
        if (tc != null) (tc.IsCancelled, tc.CancelReason) = (true, reason);
        else (other!.IsCancelled, other.CancelReason) = (true, reason);
        await _db.SaveChangesAsync();
        await Audit("Updated", tc != null ? "TransferCertificate" : "Certificate", id.ToString(),
            $"Cancelled {type} {tc?.TcNo ?? other!.Number} of {(tc?.Student ?? other!.Student).FullName}: {reason}");
        return Ok(new { id });
    }

    // ── Helpers ─────────────────────────────────────────────────────

    private string Me => User.Identity?.Name ?? "unknown";
    private static string? T(string? v) => string.IsNullOrWhiteSpace(v) ? null : v.Trim();
    private static string Safe(string s) => new string(s.Select(ch => char.IsLetterOrDigit(ch) ? ch : '-').ToArray()).Trim('-');
    private static string? Filled(Dictionary<string, string?>? values, string blank) =>
        T(values?.FirstOrDefault(v => v.Key.Equals(blank, StringComparison.OrdinalIgnoreCase)).Value);
    private static List<int> Ids(string? ids) =>
        (ids ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).Select(x => int.TryParse(x, out var id) ? id : 0).Where(x => x > 0).Distinct().ToList();

    private Task<bool> TcNoUsedAsync(string no) => _db.TransferCertificates.IgnoreQueryFilters().AnyAsync(t => t.TcNo == no);

    /// <summary>The year the school is in (by its dates when no year is set up yet).</summary>
    private async Task<(string Name, DateTime Start)> YearAsync()
    {
        var current = await _db.AcademicYears.AsNoTracking().Where(y => y.IsCurrent).Select(y => new { y.Name, y.StartDate }).FirstOrDefaultAsync();
        if (current != null) return (current.Name, current.StartDate.Date);
        var month = Countries.For((await _settings.GetAsync()).Country).AcademicYearStartMonth;
        var start = IndiaSchool.StartYearOf(SchoolClock.Today, month);
        return (IndiaSchool.YearName(start), IndiaSchool.YearDates(start, month).start);
    }

    /// <summary>The chosen students in the order they were sent (the order of the numbers).</summary>
    private async Task<(List<CertificateChild> Children, string? Error)> ChosenAsync(IEnumerable<int>? studentIds)
    {
        var ids = (studentIds ?? Array.Empty<int>()).Distinct().ToList();
        if (ids.Count == 0) return (new(), "Tick the students first.");
        if (ids.Count > MaxAtOnce) return (new(), $"At most {MaxAtOnce} students at once.");
        var children = await Certificates.LoadChildrenAsync(_db, _db.Students.Where(s => ids.Contains(s.Id)), photos: false);
        if (children.Count != ids.Count) return (new(), "One of the students is no longer on the list. Reload the page.");
        return (children.OrderBy(c => ids.IndexOf(c.Student.Id)).ToList(), null);
    }

    private static (string Message, string Field)? Problem(TcRequest req, CertificateChild c)
    {
        if (req.IssueDate == null || req.LeavingDate == null) return ("Enter the leaving date and the issue date.", "leavingDate");
        if (req.LeavingDate.Value.Date > req.IssueDate.Value.Date) return ("The leaving date can't be after the issue date.", "leavingDate");
        if (req.IssueDate.Value.Date > SchoolClock.Today) return ("The issue date can't be in the future.", "issueDate");
        if (c.Student.JoinedOn != null && req.LeavingDate.Value.Date < c.Student.JoinedOn) return ("The leaving date is before the date of admission.", "leavingDate");
        if (T(req.ClassAtLeaving) == null) return ("Enter the class the child was studying in.", "classAtLeaving");
        if (T(req.Promotion) == null) return ("Say whether the child qualified for promotion.", "promotion");
        if (T(req.Reason) == null) return ("Enter the reason for leaving.", "reason");
        return null;
    }

    private TransferCertificate NewTc(string no, CertificateChild c, TcRequest req) => new()
    {
        TcNo = no, StudentId = c.Student.Id, IssueDate = req.IssueDate!.Value.Date, LeavingDate = req.LeavingDate!.Value.Date,
        ClassAtLeaving = T(req.ClassAtLeaving)!, Promotion = T(req.Promotion)!, FeesPaid = req.FeesPaid,
        Concession = T(req.Concession), Conduct = T(req.Conduct) ?? "Good", Reason = T(req.Reason)!, Remarks = T(req.Remarks),
        Details = CertificateDetails.Of(c).ToJson(), CreatedBy = Me
    };

    /// <summary>Saves the TCs and marks the students as left in one go; the message when a number was taken in the meantime.</summary>
    private async Task<string?> SaveTcsAsync(List<TransferCertificate> tcs, bool markLeft)
    {
        _db.TransferCertificates.AddRange(tcs);
        if (markLeft)
        {
            var ids = tcs.Select(t => t.StudentId).ToList();
            var students = await _db.Students.Where(s => ids.Contains(s.Id)).ToDictionaryAsync(s => s.Id);
            var admissions = await _db.StudentAdmissions.Where(a => ids.Contains(a.StudentId)).ToDictionaryAsync(a => a.StudentId);
            foreach (var tc in tcs)
            {
                students[tc.StudentId].IsActive = false;
                if (!admissions.TryGetValue(tc.StudentId, out var a)) _db.StudentAdmissions.Add(a = new StudentAdmission { StudentId = tc.StudentId });
                (a.LeftOn, a.LeavingReason, a.UpdatedAt) = (tc.LeavingDate, tc.Reason, DateTime.UtcNow);
            }
            foreach (var e in await _db.StudentEnrolments.Where(e => ids.Contains(e.StudentId) && e.AcademicYear.IsCurrent).ToListAsync())
                e.Status = StudentEnrolment.Left;
        }
        try { await _db.SaveChangesAsync(); return null; }
        catch (DbUpdateException)
        {
            _db.ChangeTracker.Clear();
            var numbers = tcs.Select(t => t.TcNo).ToList();
            var taken = await _db.TransferCertificates.IgnoreQueryFilters().Where(t => numbers.Contains(t.TcNo)).Select(t => t.TcNo).FirstOrDefaultAsync();
            if (taken == null) throw;
            return $"TC number {taken} was used just now. The next free number is {await Certificates.NextTcNoAsync(_db)}.";
        }
    }

    private Task Audit(string action, string entity, string id, string description) =>
        _audit.LogAsync(action, entity, id, description, Me,
            int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var uid) ? uid : null,
            null, null, HttpContext.Connection.RemoteIpAddress?.ToString());
}

/// <summary>A line of the certificate list. Reason = why the child left (TC) or the purpose.</summary>
public sealed record CertificateRow(string Type, int Id, string Number, int StudentId, string StudentName, string? AdmissionNo, string? ClassName,
    DateTime IssueDate, DateTime? LeavingDate, string? Reason, string IssuedBy, bool IsCancelled, string? CancelReason)
{
    /// <summary>The kind as people read it: "TC", "Bonafide", "Sports".</summary>
    public string TypeName { get; init; } = Type;
}

public class CertificateFilter
{
    public int? YearId { get; set; }
    /// <summary>"TC" or a CertificateKind.Type; empty = all.</summary>
    public string? Type { get; set; }
    public string? ClassName { get; set; }
    /// <summary>"Valid" or "Cancelled"; empty = all.</summary>
    public string? Status { get; set; }
    public string? Q { get; set; }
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

/// <summary>TCs for many students: what is the same for all, and per student only what differs.</summary>
public class BulkTcRequest
{
    [StringLength(30)]  public string? FirstNo { get; set; }
    public DateTime? IssueDate { get; set; }
    public DateTime? LeavingDate { get; set; }
    [StringLength(100)] public string? Promotion { get; set; }
    [StringLength(60)]  public string? Conduct { get; set; }
    [StringLength(200)] public string? Reason { get; set; }
    public bool MarkLeft { get; set; } = true;
    public List<BulkTcRow>? Rows { get; set; }
}

public class BulkTcRow
{
    public int StudentId { get; set; }
    public DateTime? LeavingDate { get; set; }
    [StringLength(100)] public string? Promotion { get; set; }
    [StringLength(60)]  public string? Conduct { get; set; }
    [StringLength(200)] public string? Reason { get; set; }
    [StringLength(300)] public string? Remarks { get; set; }
}

public class CertificateRequest
{
    public DateTime? IssueDate { get; set; }
    /// <summary>Fee paid certificate: "FY2026" or "AY3" (see FeePeriod).</summary>
    [StringLength(20)] public string? Period { get; set; }
    [StringLength(150)] public string? Purpose { get; set; }
    /// <summary>Conduct certificate.</summary>
    [StringLength(60)] public string? Conduct { get; set; }
    /// <summary>Own certificates: what is filled in for all, e.g. { "Event": "Kho-Kho" }.</summary>
    public Dictionary<string, string?>? Values { get; set; }
    public List<CertificateRequestRow>? Rows { get; set; }
}

public class CertificateRequestRow
{
    public int StudentId { get; set; }
    public Dictionary<string, string?>? Values { get; set; }
    [StringLength(150)] public string? Purpose { get; set; }
    /// <summary>Conduct certificate.</summary>
    [StringLength(60)] public string? Conduct { get; set; }
}

public class CancelCertificateRequest
{
    [StringLength(200)] public string? Reason { get; set; }
}
