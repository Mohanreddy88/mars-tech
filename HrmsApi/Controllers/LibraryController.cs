using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using HrmsApi.Data;
using HrmsApi.Hubs;
using HrmsApi.Models;
using HrmsApi.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace HrmsApi.Controllers;

/// <summary>
/// School library (India, off until switched on). Admins and the librarians the school chose (<see cref="Library.LoadUserAsync"/>) run it;
/// bills for lost books are confirmed by admins. Readers' own pages (parents, staff, class teachers): the "Readers" part below.
/// Books, import and labels: LibraryController.Books.cs. Stock check and reports: LibraryController.Reports.cs.
/// </summary>
[ApiController]
[Route("api/school/library")]
[Authorize]
[RequiresSchoolFeatures]
[RequiresIndia]
[BranchAdminAllowed]   // school groups: every branch has its own books
public partial class LibraryController : ControllerBase
{
    private const decimal MaxAmount = 1_000_000;

    private readonly HrmsDbContext _db;
    private readonly ICompanySettingsService _settings;
    private readonly IAuditService _audit;
    private readonly IPushService _push;
    private readonly IChatNotifier _live;

    public LibraryController(HrmsDbContext db, ICompanySettingsService settings, IAuditService audit, IPushService push, IChatNotifier live)
    {
        _db = db; _settings = settings; _audit = audit; _push = push; _live = live;
    }

    // ── The page ──

    /// <summary>GET overview — counts, choices and rules of the library page.</summary>
    [HttpGet("overview")]
    public async Task<IActionResult> Overview()
    {
        var (me, no) = await RunnerAsync();
        if (me == null) return no!;
        var s = await _settings.GetAsync();
        var today = SchoolClock.Today;
        var open = _db.LibraryLoans.Where(l => l.ClosedOn == null);
        return Ok(new
        {
            today = Ymd(today), isAdmin = me.IsAdmin,
            titles = await _db.LibraryBooks.CountAsync(),
            copies = await _db.LibraryCopies.CountAsync(c => c.Status == LibraryCopy.In || c.Status == LibraryCopy.Out),
            givenOut = await open.CountAsync(),
            late = await open.CountAsync(l => l.DueOn < today),
            toBill = me.IsAdmin ? await _db.LibraryLoans.CountAsync(l => l.ChargeStatus == LibraryLoan.Waiting) : 0,
            rules = RulesDto(s),
            categories = (await Library.CategoriesAsync(_db)).Select(CategoryDto),
            classes = await _db.SchoolClasses.AsNoTracking().Where(c => c.IsActive).OrderBy(c => c.SortOrder).ThenBy(c => c.Name).Select(c => new { c.Id, c.Name, c.BranchId }).ToListAsync(),
            // Only when the branch has to be chosen for a new book
            branches = _db.BranchFilter != null ? new() : await _db.Branches.AsNoTracking().OrderBy(b => b.SortOrder).ThenBy(b => b.Name).Select(b => new BranchName(b.Id, b.Name)).ToListAsync()
        });
    }

    // ── Give out and take back ──

    /// <summary>GET people?q= — children and staff by name or number.</summary>
    [HttpGet("people")]
    public async Task<IActionResult> People([FromQuery] string? q = null)
    {
        var (me, no) = await RunnerAsync();
        if (me == null) return no!;
        var term = q?.Trim().ToLower() ?? "";
        if (term.Length < 2) return Ok(Array.Empty<object>());
        var children = await _db.Students.AsNoTracking().Where(s => s.IsActive && (s.FullName.ToLower().Contains(term) || (s.AdmissionNo != null && s.AdmissionNo.ToLower().Contains(term))))
            .OrderBy(s => s.FullName).Take(15).Select(s => new { kind = Child, s.Id, name = s.FullName, detail = (s.Class != null ? s.Class.Name : "No class") + (s.AdmissionNo != null ? " · " + s.AdmissionNo : "") }).ToListAsync();
        var staff = await Library.Staff(_db).AsNoTracking().Where(e => e.Name.ToLower().Contains(term) || e.EmployeeCode.ToLower().Contains(term))
            .OrderBy(e => e.Name).Take(10).Select(e => new { kind = StaffKind, e.Id, name = e.Name, detail = "Staff · " + e.EmployeeCode }).ToListAsync();
        return Ok(children.Concat(staff));
    }

    /// <summary>GET person?kind=child|staff&amp;id= — the books they have, and how many more they may take.</summary>
    [HttpGet("person")]
    public async Task<IActionResult> Person([FromQuery] string kind, [FromQuery] int id)
    {
        var (me, no) = await RunnerAsync();
        if (me == null) return no!;
        var dto = await PersonDtoAsync(kind, id);
        return dto == null ? NotFound(new { message = "Nobody found." }) : Ok(dto);
    }

    /// <summary>GET scan?code=&amp;want= — what a scanned or typed code is: an ID card or a book. want=book|person says which one a plain number means first.</summary>
    [HttpGet("scan")]
    public async Task<IActionResult> Scan([FromQuery] string? code, [FromQuery] string want = "book")
    {
        var (me, no) = await RunnerAsync();
        if (me == null) return no!;
        async Task<object?> Person()
        {
            var (child, staff) = await Library.FindPersonAsync(_db, code);
            return child != null ? await PersonDtoAsync(Child, child.Id) : staff != null ? await PersonDtoAsync(StaffKind, staff.Id) : null;
        }
        async Task<object?> Book() => await Library.FindCopyAsync(_db, code) is { } copy ? await CopyDtoAsync(copy) : null;

        object? person = null, copyDto = null;
        if (want == "person") { person = await Person(); copyDto = person == null ? await Book() : null; }
        else { copyDto = await Book(); person = copyDto == null ? await Person() : null; }
        if (person == null && copyDto == null) return NotFound(new { message = want == "person" ? "Nobody has this number." : "No book has this number." });
        return Ok(new { person, copy = copyDto });
    }

    /// <summary>POST give — one book to one person. Over the limit or reserved for someone else: asks first ("confirm").</summary>
    [HttpPost("give")]
    public async Task<IActionResult> Give([FromBody] GiveBookRequest req)
    {
        var (me, no) = await RunnerAsync();
        if (me == null) return no!;
        var copy = await _db.LibraryCopies.Include(c => c.Book).FirstOrDefaultAsync(c => c.Id == req.CopyId);
        if (copy == null) return Bad("Choose the book.");
        var (problem, ask) = await GiveAsync(me, copy, req.Kind, req.PersonId, req.DueOn, req.Confirm);
        if (problem != null) return BadRequest(new { message = problem, confirm = ask });
        return Ok(await PersonDtoAsync(req.Kind, req.PersonId));
    }

    /// <summary>GET class/{id} — the children of a class with the books they have (library period, and the class teacher's page).</summary>
    [HttpGet("class/{classId:int}")]
    public async Task<IActionResult> ClassBooks(int classId)
    {
        if (await OffAsync() is { } off) return off;
        var me = await SchoolViewer.LoadAsync(_db, User);
        if (me == null || !(me.TeacherClassIds.Contains(classId) || await Library.LoadUserAsync(_db, User) != null)) return Forbid();
        var children = await _db.Students.AsNoTracking().Where(s => s.ClassId == classId && s.IsActive).OrderBy(s => s.FullName)
            .Select(s => new { s.Id, s.FullName, s.AdmissionNo }).ToListAsync();
        var ids = children.Select(c => (int?)c.Id).ToList();
        var loans = (await OpenLoans().Where(l => ids.Contains(l.StudentId)).ToListAsync()).ToLookup(l => l.StudentId);
        return Ok(children.Select(c => new { c.Id, c.FullName, c.AdmissionNo, loans = loans[c.Id].Select(LoanDto) }));
    }

    /// <summary>POST give-class — books for several children at once; the ones that can't be given come back with the reason.</summary>
    [HttpPost("give-class")]
    public async Task<IActionResult> GiveClass([FromBody] List<GiveClassRow> rows)
    {
        var (me, no) = await RunnerAsync();
        if (me == null) return no!;
        rows = rows.Where(r => !string.IsNullOrWhiteSpace(r.Code)).ToList();
        if (rows.Count is 0 or > 100) return Bad("Enter the book number next to each child who takes one.");
        var given = 0;
        var problems = new List<object>();
        foreach (var r in rows)
        {
            var copy = await Library.FindCopyAsync(_db, r.Code);
            var problem = copy == null ? $"No book has the number {r.Code!.Trim()}." : (await GiveAsync(me, copy, Child, r.StudentId, null, false)).problem;
            if (problem == null) given++;
            else problems.Add(new { r.StudentId, message = problem });
        }
        return Ok(new { given, problems });
    }

    /// <summary>POST loans/{id}/return — the book is back; says who is waiting for it.</summary>
    [HttpPost("loans/{id:int}/return")]
    public async Task<IActionResult> Return(int id)
    {
        var (me, no) = await RunnerAsync();
        if (me == null) return no!;
        var l = await LoanAsync(id);
        if (l.ClosedOn != null) return Bad("This book is back already.");
        Close(l, me, LibraryLoan.Returned, LibraryCopy.In);
        if (!await SaveAsync()) return Bad(TooLate);
        var next = (await Library.WaitingAsync(_db, l.Copy.BookId)).FirstOrDefault();
        return Ok(new { title = l.Copy.Book.Title, person = l.PersonName, daysLate = Math.Max(0, (SchoolClock.Today - l.DueOn).Days), keepFor = next?.PersonName });
    }

    [HttpPost("loans/{id:int}/renew")]
    public async Task<IActionResult> Renew(int id)
    {
        var (me, no) = await RunnerAsync();
        if (me == null) return no!;
        var l = await LoanAsync(id);
        if (l.ClosedOn != null) return Bad("This book is back already.");
        var s = await _settings.GetAsync();
        if (l.Renewals >= s.LibraryRenewals) return Bad(s.LibraryRenewals == 0 ? "Books can't be renewed (see Settings)." : $"Renewed {Times(l.Renewals)} already, which is the most allowed.");
        if ((await Library.WaitingAsync(_db, l.Copy.BookId)).FirstOrDefault(r => !Same(r, l)) is { } waiting
            && !await _db.LibraryCopies.AnyAsync(c => c.BookId == l.Copy.BookId && c.Status == LibraryCopy.In))
            return Bad($"{waiting.PersonName} is waiting for this book, so it can't be renewed.");
        var due = await Library.SchoolDayFromAsync(_db, SchoolClock.Today.AddDays(DaysFor(s, l.StudentId != null || l.EmployeeId == null)));
        if (due <= l.DueOn) return Bad($"It is already due on {l.DueOn:d MMM yyyy}.");
        (l.DueOn, l.Renewals) = (due, l.Renewals + 1);
        await _db.SaveChangesAsync();
        return Ok(LoanDto(l));
    }

    /// <summary>POST loans/{id}/lost — lost, or came back damaged. For a child an amount can be asked; the office confirms it.</summary>
    [HttpPost("loans/{id:int}/lost")]
    public async Task<IActionResult> LostOrDamaged(int id, [FromBody] LostBookRequest req)
    {
        var (me, no) = await RunnerAsync();
        if (me == null) return no!;
        if (req.Outcome is not (LibraryLoan.Lost or LibraryLoan.Damaged)) return Bad("Choose lost or damaged.");
        if (req.Amount is < 0 or > MaxAmount) return Bad("Check the amount.");
        var l = await LoanAsync(id);
        if (l.ClosedOn != null) return Bad("This book is back already.");
        Close(l, me, req.Outcome, req.Outcome == LibraryLoan.Lost ? LibraryCopy.Lost : LibraryCopy.Damaged);
        l.Note = Clean(req.Note);
        if (l.StudentId != null && req.Amount > 0) (l.Charge, l.ChargeStatus) = (Math.Round(req.Amount.Value, 2), LibraryLoan.Waiting);
        if (!await SaveAsync()) return Bad(TooLate);
        await Audit("Updated", l.Id, $"{l.Copy.Book.Title} ({l.Copy.AccessionNo}) {req.Outcome.ToLower()} by {l.PersonName}{(l.Charge != null ? $", {Rs(l.Charge.Value)} for the office to confirm" : "")}");
        return Ok(LoanDto(l));
    }

    // ── Reservations ──

    [HttpGet("reservations")]
    public async Task<IActionResult> Reservations()
    {
        var (me, no) = await RunnerAsync();
        if (me == null) return no!;
        var rows = await _db.LibraryReservations.AsNoTracking().Where(r => r.Status == LibraryReservation.Waiting).OrderBy(r => r.Book.Title).ThenBy(r => r.Id)
            .Select(r => new
            {
                r.Id, r.BookId, title = r.Book.Title, person = r.PersonName, className = r.Student!.Class!.Name, on = r.CreatedAt,
                free = r.Book.Copies.Count(c => c.Status == LibraryCopy.In),
                nextDue = _db.LibraryLoans.Where(l => l.ClosedOn == null && l.Copy.BookId == r.BookId).Min(l => (DateTime?)l.DueOn)
            }).ToListAsync();
        return Ok(rows.Select(r => new { r.Id, r.BookId, r.title, r.person, r.className, r.on, r.free, nextDue = r.nextDue == null ? null : Ymd(r.nextDue.Value) }));
    }

    [HttpPost("reservations")]
    public async Task<IActionResult> Reserve([FromBody] ReserveBookRequest req)
    {
        var (me, no) = await RunnerAsync();
        if (me == null) return no!;
        var book = await _db.LibraryBooks.Include(b => b.Copies).FirstOrDefaultAsync(b => b.Id == req.BookId);
        if (book == null) return Bad("Choose the book.");
        var who = await WhoAsync(req.Kind, req.PersonId);
        if (who == null) return Bad("Choose who it is for.");
        if (await OtherBranchAsync(book.BranchId, who.Value.branchId, req.Kind) is { } other) return Bad(other);
        if (book.Copies.All(c => c.Status is not (LibraryCopy.In or LibraryCopy.Out))) return Bad("No copy of this book is left.");
        var (sid, eid) = Ids(req.Kind, req.PersonId);
        var waiting = await Library.WaitingAsync(_db, book.Id);
        if (waiting.Any(r => r.StudentId == sid && r.EmployeeId == eid)) return Bad($"{who.Value.name} is waiting for this book already.");
        if (book.Copies.Count(c => c.Status == LibraryCopy.In) > waiting.Count) return Bad("A copy is in the library now. Give it out instead.");
        if (await _db.LibraryLoans.AnyAsync(l => l.ClosedOn == null && l.Copy.BookId == book.Id && l.StudentId == sid && l.EmployeeId == eid)) return Bad($"{who.Value.name} has this book now.");
        _db.LibraryReservations.Add(new LibraryReservation { BookId = book.Id, StudentId = sid, EmployeeId = eid, PersonName = who.Value.name, ByName = me.Name });
        await _db.SaveChangesAsync();
        return Ok(new { place = waiting.Count + 1 });
    }

    [HttpDelete("reservations/{id:int}")]
    public async Task<IActionResult> CancelReservation(int id)
    {
        var (me, no) = await RunnerAsync();
        if (me == null) return no!;
        var r = await _db.LibraryReservations.FirstOrDefaultAsync(x => x.Id == id && x.Status == LibraryReservation.Waiting) ?? throw new KeyNotFoundException("Reservation not found.");
        r.Status = LibraryReservation.Cancelled;
        await _db.SaveChangesAsync();
        return NoContent();
    }

    // ── Lost and damaged books: the office bills them ──

    [HttpGet("charges")]
    [Authorize(Roles = UserAccess.Admin)]
    public async Task<IActionResult> Charges()
    {
        if (await OffAsync() is { } off) return off;
        var rows = await Loans().Where(l => l.ChargeStatus != null).OrderBy(l => l.ChargeStatus == LibraryLoan.Waiting ? 0 : 1).ThenByDescending(l => l.ClosedOn).Take(200).ToListAsync();
        var ids = rows.Where(l => l.InvoiceId != null).Select(l => l.InvoiceId!.Value).ToList();
        var invoices = await _db.FeeInvoices.AsNoTracking().Where(i => ids.Contains(i.Id)).Select(i => new { i.Id, i.InvoiceNo, i.Status }).ToDictionaryAsync(i => i.Id);
        return Ok(rows.Select(l =>
        {
            var i = l.InvoiceId == null ? null : invoices.GetValueOrDefault(l.InvoiceId.Value);
            return new
            {
                l.Id, title = l.Copy.Book.Title, l.Copy.AccessionNo, person = l.PersonName, className = l.Student?.Class?.Name, l.Outcome, closedOn = Ymd(l.ClosedOn!.Value), closedBy = l.ClosedByName,
                l.Note, amount = l.Charge, price = l.Copy.Book.Price, status = l.ChargeStatus, invoiceNo = i?.InvoiceNo, invoiceStatus = i?.Status
            };
        }));
    }

    /// <summary>POST charges/{loanId}/bill — makes an ordinary invoice for the child, and the parents are told.</summary>
    [HttpPost("charges/{id:int}/bill")]
    [Authorize(Roles = UserAccess.Admin)]
    public async Task<IActionResult> Bill(int id, [FromBody] BillBookRequest req)
    {
        if (await OffAsync() is { } off) return off;
        var l = await LoanAsync(id);
        if (l.ChargeStatus != LibraryLoan.Waiting) return Bad("This one is settled already.");
        if (l.StudentId is not { } child) return Bad("The child isn't on the list any more, so there is nobody to bill.");
        var amount = Math.Round(req.Amount, 2);
        if (amount is <= 0 or > MaxAmount) return Bad("Enter the amount.");
        var today = SchoolClock.Today;
        var me = (await SchoolViewer.LoadAsync(_db, User))?.Name ?? "Office";
        var code = BranchNumbers.Code(await BranchNumbers.OfStudentAsync(_db, child));
        var words = l.Outcome == LibraryLoan.Lost ? "Lost library book" : "Damaged library book";
        for (var attempt = 1; ; attempt++)
        {
            var now = DateTime.UtcNow;
            var number = await new BranchNumbers.Counter(_db.FeeInvoices.IgnoreQueryFilters().Select(i => i.InvoiceNo)).TakeAsync($"{code}INV-{today:yyyyMM}-");
            var inv = new FeeInvoice
            {
                InvoiceNo = number, StudentId = child, Year = today.Year, Month = today.Month, IssueDate = today, DueDate = today.AddDays(7), CreatedByName = me,
                Category = FeeCategory.Library, Title = words, SentAt = now, LastSentAt = now, SendCount = 1,
                Lines = { new FeeInvoiceLine { Description = Cut($"{words}: {l.Copy.Book.Title} (no. {l.Copy.AccessionNo})", 150), Amount = amount } }
            };
            inv.Recalculate();
            _db.FeeInvoices.Add(inv);
            (l.Charge, l.ChargeStatus) = (amount, LibraryLoan.Billed);
            await using var tx = _db.Database.IsRelational() && _db.Database.CurrentTransaction == null ? await _db.Database.BeginTransactionAsync() : null;
            try
            {
                await _db.SaveChangesAsync();
                l.InvoiceId = inv.Id;
                await _db.SaveChangesAsync();
                if (tx != null) await tx.CommitAsync();
            }
            catch (DbUpdateConcurrencyException) { return Bad("This one is settled already."); }
            catch (DbUpdateException) when (attempt < 4)   // someone else took the same invoice number at the same moment
            {
                foreach (var line in inv.Lines) _db.Entry(line).State = EntityState.Detached;
                _db.Entry(inv).State = EntityState.Detached;
                continue;
            }
            await SchoolAlerts.SendAsync(_db, _push, _live, await SchoolParticipants.ParentUserIdsAsync(_db, child), $"{words}: {l.PersonName}",
                $"{l.Copy.Book.Title}. Invoice {inv.InvoiceNo}: {Rs(amount)} due by {inv.DueDate:d MMM yyyy}.", "school_fees", "/parent/fees", "fees", new { studentId = child });
            await Audit("Created", l.Id, $"Billed {l.PersonName} {Rs(amount)} for {l.Copy.Book.Title} ({inv.InvoiceNo})");
            return Ok(new { inv.Id, inv.InvoiceNo });
        }
    }

    /// <summary>POST charges/{loanId}/drop — nothing is charged (the child brought another copy, or the office lets it go).</summary>
    [HttpPost("charges/{id:int}/drop")]
    [Authorize(Roles = UserAccess.Admin)]
    public async Task<IActionResult> Drop(int id)
    {
        if (await OffAsync() is { } off) return off;
        var l = await LoanAsync(id);
        if (l.ChargeStatus != LibraryLoan.Waiting) return Bad("This one is settled already.");
        l.ChargeStatus = LibraryLoan.Dropped;
        if (!await SaveAsync()) return Bad("This one is settled already.");
        await Audit("Updated", l.Id, $"No charge to {l.PersonName} for {l.Copy.Book.Title} ({Rs(l.Charge ?? 0)})");
        return NoContent();
    }

    // ── Readers ──

    /// <summary>GET child/{id} — a parent's own child: the books at home and the last ones read.</summary>
    [HttpGet("child/{studentId:int}")]
    public async Task<IActionResult> ChildBooks(int studentId)
    {
        if (await OffAsync() is { } off) return off;
        var me = await SchoolViewer.LoadAsync(_db, User);
        if (me == null) return Unauthorized();
        if (!me.ChildIds.Contains(studentId) && !me.IsAdmin)
        {
            var classId = await _db.Students.Where(s => s.Id == studentId).Select(s => s.ClassId).FirstOrDefaultAsync();
            if (classId == null || !me.TeacherClassIds.Contains(classId.Value)) return Forbid();
        }
        return Ok(await ReaderAsync(l => l.StudentId == studentId));
    }

    /// <summary>GET mine — the signed-in staff member's own books.</summary>
    [HttpGet("mine")]
    public async Task<IActionResult> Mine()
    {
        if (await OffAsync() is { } off) return off;
        var me = await SchoolViewer.LoadAsync(_db, User);
        if (me == null || me.IsParent) return Forbid();
        _db.BranchFilter = null;   // a book from another branch is still theirs
        return Ok(me.EmployeeId is { } id ? await ReaderAsync(l => l.EmployeeId == id) : new { now = Array.Empty<object>(), before = Array.Empty<object>() });
    }

    private async Task<object> ReaderAsync(System.Linq.Expressions.Expression<Func<LibraryLoan, bool>> whose) => new
    {
        now = (await OpenLoans().Where(whose).ToListAsync()).Select(LoanDto),
        before = (await Loans().Where(whose).Where(l => l.Outcome == LibraryLoan.Returned).OrderByDescending(l => l.ClosedOn).ThenByDescending(l => l.Id).Take(20).ToListAsync())
            .Select(l => new { l.Id, title = l.Copy.Book.Title, author = l.Copy.Book.Author, givenOn = Ymd(l.GivenOn), returnedOn = Ymd(l.ClosedOn!.Value) })
    };

    // ── Settings (head office) ──

    /// <summary>GET switch — Company Settings → School features.</summary>
    [HttpGet("switch")]
    [Authorize(Roles = UserAccess.Admin)]
    public async Task<IActionResult> GetSwitch() => Ok(new { enabled = (await _settings.GetAsync()).LibraryEnabled });

    [HttpPut("switch")]
    [HeadOfficeOnly]   // shared by every branch
    [Authorize(Roles = UserAccess.Admin)]
    public async Task<IActionResult> SaveSwitch([FromBody] LibrarySwitchRequest req)
    {
        var s = await _settings.GetAsync();
        s.LibraryEnabled = req.Enabled;
        s.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();
        await Audit("Updated", 0, $"Library {(req.Enabled ? "on" : "off")}");
        return await GetSwitch();
    }

    [HttpGet("settings")]
    [HeadOfficeOnly]
    [Authorize(Roles = UserAccess.Admin)]
    public async Task<IActionResult> GetSettings()
    {
        var chosen = await _db.LibraryStaff.Select(x => x.UserId).ToListAsync();
        var logins = await StaffLogins().Select(u => new { u.Id, u.Username, u.Email }).ToListAsync();
        var names = (await _db.Employees.AsNoTracking().Where(e => e.IsActive).Select(e => new { e.Email, e.Name }).ToListAsync())
            .Where(e => !string.IsNullOrEmpty(e.Email)).GroupBy(e => e.Email.ToLower()).ToDictionary(g => g.Key, g => g.First().Name);
        return Ok(new
        {
            rules = RulesDto(await _settings.GetAsync()),
            staff = logins.Select(u => new { userId = u.Id, name = names.GetValueOrDefault((u.Email ?? "").ToLower()) ?? u.Username, chosen = chosen.Contains(u.Id) }).OrderBy(u => u.name),
            categories = (await Library.CategoriesAsync(_db)).Select(CategoryDto)
        });
    }

    [HttpPut("settings")]
    [HeadOfficeOnly]
    [Authorize(Roles = UserAccess.Admin)]
    public async Task<IActionResult> SaveSettings([FromBody] LibrarySettingsRequest req)
    {
        if (req.StudentBooks is < 1 or > 50 || req.StaffBooks is < 1 or > 50) return Bad("Books at a time: enter 1 to 50.");
        if (req.StudentDays is < 1 or > 365 || req.StaffDays is < 1 or > 365) return Bad("Days to keep: enter 1 to 365.");
        if (req.Renewals is < 0 or > 20) return Bad("Renewals: enter 0 to 20.");
        var s = await _settings.GetAsync();
        (s.LibraryStudentBooks, s.LibraryStaffBooks, s.LibraryStudentDays, s.LibraryStaffDays, s.LibraryRenewals) = (req.StudentBooks, req.StaffBooks, req.StudentDays, req.StaffDays, req.Renewals);
        var wanted = (req.StaffUserIds ?? new()).Distinct().ToList();
        var valid = await StaffLogins().Where(u => wanted.Contains(u.Id)).Select(u => u.Id).ToListAsync();
        var now = await _db.LibraryStaff.ToListAsync();
        _db.LibraryStaff.RemoveRange(now.Where(x => !valid.Contains(x.UserId)));
        _db.LibraryStaff.AddRange(valid.Where(id => now.All(x => x.UserId != id)).Select(id => new LibraryStaff { UserId = id }));
        await _db.SaveChangesAsync();
        await Audit("Updated", 0, $"Library rules: children {s.LibraryStudentBooks} books for {s.LibraryStudentDays} days, staff {s.LibraryStaffBooks} for {s.LibraryStaffDays}; {valid.Count} librarian(s)");
        return await GetSettings();
    }

    /// <summary>POST categories — add (id null) or change one. One in use can be switched off, not removed.</summary>
    [HttpPost("categories")]
    [HeadOfficeOnly]
    [Authorize(Roles = UserAccess.Admin)]
    public async Task<IActionResult> SaveCategory([FromBody] LibraryCategoryRequest req)
    {
        var name = Clean(req.Name);
        if (name == null) return Bad("Enter the name.");
        var all = await Library.CategoriesAsync(_db);
        var c = req.Id == null ? new LibraryCategory { SortOrder = all.Select(x => x.SortOrder).DefaultIfEmpty(0).Max() + 1 }
            : await _db.LibraryCategories.FirstOrDefaultAsync(x => x.Id == req.Id) ?? throw new KeyNotFoundException("Category not found.");
        if (all.Any(x => x.Id != c.Id && string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase))) return Bad($"There is already a category called {name}.");
        (c.Name, c.IsActive) = (name, req.IsActive);
        if (c.Id == 0) _db.LibraryCategories.Add(c);
        await _db.SaveChangesAsync();
        return Ok(CategoryDto(c));
    }

    // ── Shared ──

    internal const string Child = "child", StaffKind = "staff";
    private const string TooLate = "Someone changed this book a moment ago. Open it again.";

    /// <summary>The library is switched off: the page says so.</summary>
    private async Task<IActionResult?> OffAsync() =>
        (await _settings.GetAsync()).LibraryEnabled ? null : BadRequest(new { message = "The library is switched off (Company Settings → School features)." });

    /// <summary>The librarian or admin, or the answer to send back.</summary>
    private async Task<(SchoolViewer? me, IActionResult? no)> RunnerAsync()
    {
        if (await OffAsync() is { } off) return (null, off);
        var me = await Library.LoadUserAsync(_db, User);
        return me == null ? (null, Forbid()) : (me, null);
    }

    /// <summary>Gives the copy out. <c>ask</c>: the librarian may go on after confirming.</summary>
    private async Task<(string? problem, bool ask)> GiveAsync(SchoolViewer me, LibraryCopy copy, string kind, int personId, DateTime? dueOn, bool confirmed)
    {
        if (copy.Status == LibraryCopy.Out)
        {
            var with = await _db.LibraryLoans.Where(l => l.CopyId == copy.Id && l.ClosedOn == null).Select(l => l.PersonName).FirstOrDefaultAsync();
            return ($"{copy.Book.Title} ({copy.AccessionNo}) is with {with}. Take it back first.", false);
        }
        if (copy.Status != LibraryCopy.In) return ($"{copy.Book.Title} ({copy.AccessionNo}) is marked {copy.Status.ToLower()}.", false);
        var who = await WhoAsync(kind, personId);
        if (who == null) return ("Choose who takes the book.", false);
        if (await OtherBranchAsync(copy.BranchId, who.Value.branchId, kind) is { } other) return (other, false);

        var s = await _settings.GetAsync();
        var child = kind == Child;
        var (sid, eid) = Ids(kind, personId);
        var has = await _db.LibraryLoans.IgnoreQueryFilters().CountAsync(l => l.ClosedOn == null && l.StudentId == sid && l.EmployeeId == eid);
        var most = child ? s.LibraryStudentBooks : s.LibraryStaffBooks;
        if (has >= most && !confirmed) return ($"{who.Value.name} has {has} {(has == 1 ? "book" : "books")} already, the most allowed.", true);

        var waiting = await Library.WaitingAsync(_db, copy.BookId);
        var own = waiting.FirstOrDefault(r => r.StudentId == sid && r.EmployeeId == eid);
        if (own == null && waiting.Count > 0 && !confirmed && await _db.LibraryCopies.CountAsync(c => c.BookId == copy.BookId && c.Status == LibraryCopy.In) <= waiting.Count)
            return ($"This book is reserved for {waiting[0].PersonName}.", true);

        var today = SchoolClock.Today;
        if (dueOn?.Date < today) return ("The return date can't be in the past.", false);
        if (dueOn?.Date > today.AddYears(1)) return ("Check the return date.", false);
        var loan = new LibraryLoan
        {
            CopyId = copy.Id, StudentId = sid, EmployeeId = eid, PersonName = who.Value.name, GivenOn = today, GivenByName = me.Name,
            DueOn = dueOn?.Date ?? await Library.SchoolDayFromAsync(_db, today.AddDays(DaysFor(s, child)))
        };
        _db.LibraryLoans.Add(loan);
        copy.Status = LibraryCopy.Out;
        if (own != null) own.Status = LibraryReservation.Done;
        if (await SaveAsync()) return (null, false);
        // Given to someone else a moment ago: nothing of this one stays in memory (a class gives many)
        _db.Entry(loan).State = EntityState.Detached;
        _db.Entry(copy).State = EntityState.Detached;
        if (own != null) _db.Entry(own).State = EntityState.Detached;
        return (TooLate, false);
    }

    private static void Close(LibraryLoan l, SchoolViewer me, string outcome, string copyStatus)
    {
        l.ClosedOn = SchoolClock.Today;
        l.Outcome = outcome;
        l.ClosedByName = me.Name;
        l.Copy.Status = copyStatus;
    }

    /// <summary>False when someone else changed the same book or amount first.</summary>
    private async Task<bool> SaveAsync()
    {
        try { await _db.SaveChangesAsync(); return true; }
        catch (DbUpdateConcurrencyException) { return false; }
        catch (DbUpdateException e) when (e.InnerException?.Message.Contains("LibraryLoans") == true) { return false; }   // the copy was given out twice at the same moment
    }

    private IQueryable<LibraryLoan> Loans() => _db.LibraryLoans.Include(l => l.Copy).ThenInclude(c => c.Book).Include(l => l.Student).ThenInclude(s => s!.Class);
    private IQueryable<LibraryLoan> OpenLoans() => Loans().AsNoTracking().Where(l => l.ClosedOn == null).OrderBy(l => l.DueOn).ThenBy(l => l.Id);
    private async Task<LibraryLoan> LoanAsync(int id) => await Loans().FirstOrDefaultAsync(l => l.Id == id) ?? throw new KeyNotFoundException("Not found.");

    private static (int? studentId, int? employeeId) Ids(string kind, int id) => kind == Child ? (id, null) : (null, id);
    private static bool Same(LibraryReservation r, LibraryLoan l) => r.StudentId == l.StudentId && r.EmployeeId == l.EmployeeId;
    private static int DaysFor(CompanySettings s, bool child) => child ? s.LibraryStudentDays : s.LibraryStaffDays;

    private async Task<(string name, int? branchId)?> WhoAsync(string kind, int id)
    {
        if (kind == Child)
            return await _db.Students.AsNoTracking().Where(s => s.Id == id && s.IsActive).Select(s => new { s.FullName, s.BranchId }).FirstOrDefaultAsync() is { } s ? (s.FullName, s.BranchId) : null;
        return kind == StaffKind && await Library.Staff(_db).AsNoTracking().Where(e => e.Id == id).Select(e => new { e.Name, e.BranchId }).FirstOrDefaultAsync() is { } e ? (e.Name, e.BranchId) : null;
    }

    /// <summary>A child gets books of their own branch only; staff may work in several.</summary>
    private async Task<string?> OtherBranchAsync(int? bookBranch, int? personBranch, string kind) =>
        kind != Child || bookBranch == personBranch ? null
            : $"This book belongs to {await _db.Branches.Where(b => b.Id == bookBranch).Select(b => b.Name).FirstOrDefaultAsync() ?? "another branch"}, not to the child's branch.";

    private async Task<object?> PersonDtoAsync(string kind, int id)
    {
        var s = await _settings.GetAsync();
        string? name = null, detail = null;
        if (kind == Child)
        {
            // A child who left can still bring books back
            var c = await _db.Students.AsNoTracking().Include(x => x.Class).FirstOrDefaultAsync(x => x.Id == id);
            if (c != null) (name, detail) = (c.FullName, string.Join(" · ", new[] { c.Class?.Name, c.AdmissionNo, c.IsActive ? null : "left the school" }.Where(v => !string.IsNullOrEmpty(v))));
        }
        else if (await Library.Staff(_db).AsNoTracking().FirstOrDefaultAsync(e => e.Id == id) is { } e) (name, detail) = (e.Name, $"Staff · {e.EmployeeCode}");
        if (name == null) return null;
        var (sid, eid) = Ids(kind, id);
        var loans = await OpenLoans().Where(l => l.StudentId == sid && l.EmployeeId == eid).ToListAsync();
        return new
        {
            kind, id, name, detail, most = kind == Child ? s.LibraryStudentBooks : s.LibraryStaffBooks,
            dueOn = Ymd(await Library.SchoolDayFromAsync(_db, SchoolClock.Today.AddDays(DaysFor(s, kind == Child)))),
            loans = loans.Select(LoanDto),
            reserved = await _db.LibraryReservations.Where(r => r.Status == LibraryReservation.Waiting && r.StudentId == sid && r.EmployeeId == eid).Select(r => r.Book.Title).ToListAsync()
        };
    }

    private async Task<object> CopyDtoAsync(LibraryCopy c)
    {
        var loan = c.Status == LibraryCopy.Out ? await OpenLoans().FirstOrDefaultAsync(l => l.CopyId == c.Id) : null;
        return new
        {
            c.Id, c.BookId, c.AccessionNo, title = c.Book.Title, author = c.Book.Author, shelf = c.Book.Shelf, price = c.Book.Price, c.Status, loan = loan == null ? null : LoanDto(loan),
            waiting = (await Library.WaitingAsync(_db, c.BookId)).Select(r => r.PersonName)
        };
    }

    private static object LoanDto(LibraryLoan l) => new
    {
        l.Id, l.CopyId, l.Copy.BookId, l.Copy.AccessionNo, title = l.Copy.Book.Title, author = l.Copy.Book.Author, price = l.Copy.Book.Price,
        person = l.PersonName, personKind = l.StudentId != null ? Child : l.EmployeeId != null ? StaffKind : null, personId = l.StudentId ?? l.EmployeeId, className = l.Student?.Class?.Name,
        givenOn = Ymd(l.GivenOn), dueOn = Ymd(l.DueOn), daysLate = l.ClosedOn == null ? Math.Max(0, (SchoolClock.Today - l.DueOn).Days) : 0, l.Renewals,
        closedOn = l.ClosedOn == null ? null : Ymd(l.ClosedOn.Value), l.Outcome
    };

    private static object RulesDto(CompanySettings s) => new
    {
        studentBooks = s.LibraryStudentBooks, staffBooks = s.LibraryStaffBooks, studentDays = s.LibraryStudentDays, staffDays = s.LibraryStaffDays, renewals = s.LibraryRenewals
    };
    private static object CategoryDto(LibraryCategory c) => new { c.Id, c.Name, c.IsActive };
    private sealed record BranchName(int Id, string Name);

    private IQueryable<User> StaffLogins() => _db.Users.Where(u => u.IsActive && u.Role != UserAccess.Admin && u.Role != SchoolViewer.ParentRole);
    private static string Times(int n) => n == 1 ? "once" : $"{n} times";
    private static string Rs(decimal v) => Countries.For(Countries.IndiaCode).Money(v);
    private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
    private static string Cut(string s, int max) => s.Length <= max ? s : s[..(max - 1)] + "…";
    private static string Ymd(DateTime d) => d.ToString("yyyy-MM-dd");
    private BadRequestObjectResult Bad(string message) => BadRequest(new { message });

    private Task Audit(string action, int id, string text) =>
        _audit.LogAsync(action, "Library", id.ToString(), text, User.Identity?.Name ?? "unknown",
            int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var uid) ? uid : null, null, null, HttpContext.Connection.RemoteIpAddress?.ToString());
}

public class GiveBookRequest
{
    public int CopyId { get; set; }
    /// <summary>child or staff.</summary>
    public string Kind { get; set; } = LibraryController.Child;
    public int PersonId { get; set; }
    public DateTime? DueOn { get; set; }
    public bool Confirm { get; set; }
}
public class GiveClassRow { public int StudentId { get; set; } [StringLength(60)] public string? Code { get; set; } }
public class LostBookRequest { public string Outcome { get; set; } = LibraryLoan.Lost; public decimal? Amount { get; set; } [StringLength(300)] public string? Note { get; set; } }
public class ReserveBookRequest { public int BookId { get; set; } public string Kind { get; set; } = LibraryController.Child; public int PersonId { get; set; } }
public class BillBookRequest { public decimal Amount { get; set; } }
public class LibrarySwitchRequest { public bool Enabled { get; set; } }
public class LibrarySettingsRequest
{
    public int StudentBooks { get; set; }
    public int StaffBooks { get; set; }
    public int StudentDays { get; set; }
    public int StaffDays { get; set; }
    public int Renewals { get; set; }
    public List<int>? StaffUserIds { get; set; }
}
public class LibraryCategoryRequest { public int? Id { get; set; } [StringLength(60)] public string? Name { get; set; } public bool IsActive { get; set; } = true; }
