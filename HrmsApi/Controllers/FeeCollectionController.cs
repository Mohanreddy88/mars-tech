using System.Globalization;
using HrmsApi.Data;
using HrmsApi.Models;
using HrmsApi.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace HrmsApi.Controllers;

/// <summary>
/// Fee Collection (India schools, School → Fee Collection): find a student (name, admission no.,
/// parent's name or phone), see every month still due, collect several months at once — split
/// across cash / UPI / card / cheque — keep extra money as advance, print the receipt (A4 two
/// copies, A5, 80 mm thermal), see today's collection, cancel a receipt made by mistake.
/// </summary>
[ApiController]
[Route("api/school/fee-collection")]
[Authorize(Roles = UserAccess.Admin)]
[RequiresSchoolFeatures]
[BranchAdminAllowed]   // school groups: branch admins use this (data limited to their branch)
public class FeeCollectionController : ControllerBase
{
    private static readonly CultureInfo En = CultureInfo.InvariantCulture;
    private readonly HrmsDbContext _db;
    private readonly ICompanySettingsService _settings;
    private readonly IAuditService _audit;
    private readonly WhatsAppNotices? _whatsApp;

    public FeeCollectionController(HrmsDbContext db, ICompanySettingsService settings, IAuditService audit, WhatsAppNotices? whatsApp = null)
    {
        _db = db; _settings = settings; _audit = audit; _whatsApp = whatsApp;
    }

    /// <summary>
    /// GET /api/school/fee-collection/search?q= — up to 30 active students matching the name,
    /// admission no., a parent's name or phone; without q, the students with the most due.
    /// </summary>
    [HttpGet("search")]
    public async Task<IActionResult> Search([FromQuery] string? q)
    {
        var (today, country) = await TodayAsync();
        var thisMonth = today.Year * 12 + today.Month;
        var term = (q ?? "").Trim().ToLower();
        var digits = new string(term.Where(char.IsDigit).ToArray());

        var students = _db.Students.AsNoTracking().Where(s => s.IsActive);
        if (term.Length > 0)
            students = students.Where(s =>
                s.FullName.ToLower().Contains(term)
                || (s.AdmissionNo != null && s.AdmissionNo.ToLower().Contains(term))
                || s.Parents.Any(p => p.Parent.FullName.ToLower().Contains(term)
                                      || (digits.Length >= 4 && p.Parent.Phone != null && p.Parent.Phone.Contains(digits))));

        var rows = await students.Select(s => new
        {
            s.Id, s.FullName, s.AdmissionNo, s.Gender, s.PhotoUpdatedAt,
            className = s.Class != null ? s.Class.Name : null,
            classOrder = s.Class != null ? s.Class.SortOrder : int.MaxValue,
            parent = s.Parents.OrderBy(p => p.Parent.Relationship == "Father" ? 0 : 1).Select(p => p.Parent.FullName).FirstOrDefault(),
            phone = s.Parents.OrderBy(p => p.Parent.Relationship == "Father" ? 0 : 1).Select(p => p.Parent.Phone).FirstOrDefault(),
            due = _db.FeeInvoices.Where(i => i.StudentId == s.Id && i.Status != FeeInvoice.Void
                                             && (i.Year * 12 + i.Month) <= thisMonth)
                .Sum(i => (decimal?)(i.Total - i.AmountPaid)) ?? 0,
            advance = _db.StudentCredits.Where(c => c.StudentId == s.Id).Sum(c => (decimal?)c.Amount) ?? 0
        }).ToListAsync();

        var shown = term.Length > 0
            ? rows.OrderBy(r => r.FullName).Take(30)
            : rows.Where(r => r.due > 0).OrderByDescending(r => r.due).ThenBy(r => r.FullName).Take(30);
        return Ok(shown.Select(r => new
        {
            r.Id, r.FullName, r.AdmissionNo, r.Gender, r.PhotoUpdatedAt, r.className, r.parent, r.phone,
            due = Math.Max(0, r.due), r.advance
        }));
    }

    /// <summary>
    /// GET /api/school/fee-collection/balances?q=&amp;classId= — term-wise fees: every active student (or
    /// those matching q) with the total, paid and balance of tuition, transport and other fees, what is
    /// due by today, and advance. Students with a balance first.
    /// </summary>
    [HttpGet("balances")]
    public async Task<IActionResult> Balances([FromQuery] string? q, [FromQuery] int? classId, [FromQuery] string? pending)
    {
        var (today, _) = await TodayAsync();
        var term = (q ?? "").Trim().ToLower();
        var digits = new string(term.Where(char.IsDigit).ToArray());
        var students = _db.Students.AsNoTracking().Where(s => s.IsActive);
        if (classId != null) students = students.Where(s => s.ClassId == classId);
        if (term.Length > 0)
            students = students.Where(s =>
                s.FullName.ToLower().Contains(term)
                || (s.AdmissionNo != null && s.AdmissionNo.ToLower().Contains(term))
                || s.Parents.Any(p => p.Parent.FullName.ToLower().Contains(term)
                                      || (digits.Length >= 4 && p.Parent.Phone != null && p.Parent.Phone.Contains(digits))));

        var list = await students.Select(s => new
        {
            s.Id, s.FullName, s.AdmissionNo, s.Gender, s.PhotoUpdatedAt,
            className = s.Class != null ? s.Class.Name : null,
            classOrder = s.Class != null ? s.Class.SortOrder : int.MaxValue,
            parent = s.Parents.OrderBy(p => p.Parent.Relationship == "Father" ? 0 : 1).Select(p => p.Parent.FullName).FirstOrDefault(),
            phone = s.Parents.OrderBy(p => p.Parent.Relationship == "Father" ? 0 : 1).Select(p => p.Parent.Phone).FirstOrDefault()
        }).ToListAsync();
        var ids = list.Select(s => s.Id).ToList();

        var sums = await _db.FeeInvoices.AsNoTracking().Where(i => ids.Contains(i.StudentId) && i.Status != FeeInvoice.Void)
            .GroupBy(i => new { i.StudentId, category = i.Category ?? "Other" })
            .Select(g => new
            {
                g.Key.StudentId, g.Key.category,
                total = g.Sum(i => i.Total), paid = g.Sum(i => i.AmountPaid),
                dueNow = g.Where(i => i.DueDate <= today).Sum(i => i.Total - i.AmountPaid)
            }).ToListAsync();
        var advance = await _db.StudentCredits.AsNoTracking().Where(c => ids.Contains(c.StudentId))
            .GroupBy(c => c.StudentId).Select(g => new { g.Key, amount = g.Sum(c => c.Amount) }).ToListAsync();

        var withCheque = (await _db.FeeCheques.AsNoTracking().Where(c => c.Status == FeeCheque.Pending).Select(c => c.StudentIds).ToListAsync())
            .SelectMany(FeeCheque.Split).ToHashSet();

        object Part(int sid, Func<string, bool> which)
        {
            var mine = sums.Where(x => x.StudentId == sid && which(x.category)).ToList();
            var total = mine.Sum(x => x.total);
            var paid = mine.Sum(x => x.paid);
            return new { total, paid, balance = Math.Max(0, total - paid) };
        }
        var rows = list.Select(s =>
        {
            var mine = sums.Where(x => x.StudentId == s.Id).ToList();
            var total = mine.Sum(x => x.total);
            var paid = mine.Sum(x => x.paid);
            return new
            {
                s.Id, s.FullName, s.AdmissionNo, s.Gender, s.PhotoUpdatedAt, s.className, s.classOrder, s.parent, s.phone,
                tuition = Part(s.Id, c => c == FeeCategory.Tuition),
                transport = Part(s.Id, c => c == FeeCategory.Transport),
                other = Part(s.Id, c => c != FeeCategory.Tuition && c != FeeCategory.Transport),
                total, paid, balance = Math.Max(0, total - paid),
                dueNow = Math.Max(0, mine.Sum(x => x.dueNow)),
                advance = advance.FirstOrDefault(a => a.Key == s.Id)?.amount ?? 0,
                chequeWaiting = withCheque.Contains(s.Id)
            };
        }).Where(r => pending == FeeCallList.DueNow ? r.dueNow > 0 : pending != FeeCallList.AnyBalance || r.balance > 0)
          .OrderByDescending(r => r.balance > 0).ThenBy(r => r.classOrder).ThenBy(r => r.FullName).ToList();

        return Ok(new
        {
            students = rows.Take(500),
            count = rows.Count,
            summary = new
            {
                total = rows.Sum(r => r.total), paid = rows.Sum(r => r.paid), balance = rows.Sum(r => r.balance),
                dueNow = rows.Sum(r => r.dueNow), withBalance = rows.Count(r => r.balance > 0)
            }
        });
    }

    /// <summary>GET /api/school/fee-collection/call-list/options — the fees billed (tuition, transport, each admission fee…) with their terms, to choose from.</summary>
    [HttpGet("call-list/options")]
    public async Task<IActionResult> CallListOptions()
    {
        var (today, _) = await TodayAsync();
        return Ok(new { today = today.ToString("yyyy-MM-dd"), kinds = await FeeCallList.KindsAsync(_db) });
    }

    /// <summary>
    /// GET /api/school/fee-collection/call-list?kinds=Tuition:2&amp;kinds=item:Caution deposit&amp;dueBy=2026-08-30&amp;classId=
    /// — Excel: the students with the chosen fees pending (a kind, or one term of it; none = every fee), due by
    /// the date (none = the whole year), with both parents' phone numbers; brothers and sisters next to each other.
    /// </summary>
    [HttpGet("call-list")]
    public async Task<IActionResult> CallList([FromQuery] List<string>? kinds, [FromQuery] DateTime? dueBy, [FromQuery] int? classId)
    {
        var (today, _) = await TodayAsync();
        var filter = new FeeCallFilter((kinds ?? new()).Where(k => !string.IsNullOrWhiteSpace(k)).Select(k => k.Trim()).Distinct().ToList(), dueBy?.Date);
        var rows = await FeeCallList.RowsAsync(_db, today, classId, filter);
        var description = FeeCallList.Describe(filter, await FeeCallList.KindsAsync(_db));
        var file = FeeCallList.Excel(await _settings.GetAsync(), rows, description);
        await Audit("Exported", 0, $"Exported the fees due list: {description}; {rows.Count} students" + (classId != null ? $", class #{classId}" : ""));
        return File(file, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", $"fees-due-list-{today:yyyy-MM-dd}.xlsx");
    }

    private static int CategoryOrder(string c) => c switch
    {
        FeeCategory.Tuition => 0, FeeCategory.Transport => 1, FeeCategory.Admission => 2, FeeCategory.Deposit => 3, FeeCategory.Library => 4, FeeCategory.Store => 5, _ => 6
    };

    /// <summary>GET /api/school/fee-collection/students/{id} — the student, every month still due (also months ahead already generated), advance, recent receipts.</summary>
    [HttpGet("students/{id:int}")]
    public async Task<IActionResult> Student(int id)
    {
        var (today, country) = await TodayAsync();
        var s = await _db.Students.AsNoTracking().Where(x => x.Id == id)
            .Select(x => new
            {
                x.Id, x.FullName, x.AdmissionNo, x.IsActive, x.Gender, x.PhotoUpdatedAt, x.ClassId,
                className = x.Class != null ? x.Class.Name : null,
                parents = x.Parents.OrderBy(p => p.Parent.Relationship == "Father" ? 0 : 1)
                    .Select(p => new { p.Parent.FullName, p.Parent.Relationship, p.Parent.Phone }).ToList()
            }).FirstOrDefaultAsync() ?? throw new KeyNotFoundException("Student not found.");

        var invoices = await _db.FeeInvoices.AsNoTracking().Include(i => i.Lines)
            .Where(i => i.StudentId == id && i.Status != FeeInvoice.Void && i.Total > i.AmountPaid)
            .OrderBy(i => i.Year).ThenBy(i => i.Month).ThenBy(i => i.Id).ToListAsync();
        var thisMonth = today.Year * 12 + today.Month;

        var credits = await _db.StudentCredits.AsNoTracking().Where(c => c.StudentId == id)
            .OrderByDescending(c => c.CreatedAt).ThenByDescending(c => c.Id).ToListAsync();
        var receipts = await _db.FeeReceipts.AsNoTracking().Where(r => r.StudentId == id)
            .OrderByDescending(r => r.PaidOn).ThenByDescending(r => r.Id).Take(10)
            .Select(r => new { r.Id, r.ReceiptNo, r.FamilyReceiptNo, r.PaidOn, r.AmountReceived, r.AdvanceUsed, r.AdvanceAdded, r.Methods, r.Status })
            .ToListAsync();

        // Term-wise fees: billed / paid / balance per kind of fee (every invoice, paid ones too)
        // (each admission fee — registration, caution deposit… — on its own)
        var all = await _db.FeeInvoices.AsNoTracking().Where(i => i.StudentId == id && i.Status != FeeInvoice.Void)
            .Select(i => new FeeInvoice { Category = i.Category, Title = i.Title, Total = i.Total, AmountPaid = i.AmountPaid }).ToListAsync();
        var totals = all.GroupBy(i => (category: i.Category ?? "Other", kind: FeeCategory.Label(i)))
            .OrderBy(g => CategoryOrder(g.Key.category)).ThenBy(g => g.Key.kind)
            .Select(g => new
            {
                g.Key.category, g.Key.kind, total = g.Sum(i => i.Total), paid = g.Sum(i => i.AmountPaid),
                balance = Math.Max(0, g.Sum(i => i.Total) - g.Sum(i => i.AmountPaid))
            }).ToList();

        return Ok(new
        {
            student = s,
            totals,
            months = invoices.Select(i => new
            {
                i.Id, i.InvoiceNo, i.Year, i.Month, i.Title, i.Category, i.TermNo, dueDate = i.DueDate.ToString("yyyy-MM-dd"),
                kind = FeeCategory.Label(i),
                label = i.Title ?? new DateTime(i.Year, i.Month, 1).ToString("MMM yyyy", En),
                lines = i.Lines.OrderBy(l => l.SortOrder).Select(l => new { l.Description, l.Amount }),
                i.Total, i.AmountPaid, balance = i.Total - i.AmountPaid,
                isFuture = i.Year * 12 + i.Month > thisMonth,
                isOverdue = i.DueDate < today
            }),
            advance = credits.Sum(c => c.Amount),
            advanceHistory = credits.Take(10).Select(c => new { c.CreatedAt, c.Amount, c.Description }),
            receipts,
            // Cheques waiting for the bank: their fees are still due
            cheques = await FeeCheques.ListAsync(_db, FeeCheque.Pending, id, today: today),
            // What the counter shows first: collect, all collected, nothing due yet, a cheque waiting (null = as before)
            status = country.Code == Countries.IndiaCode ? await CounterStatus.OfAsync(_db, id, today) : null,
            today = today.ToString("yyyy-MM-dd"),
            methods = FeeCollectionService.IndiaMethods
        });
    }

    /// <summary>POST /api/school/fee-collection/collect — record the money for the months ticked; returns the receipt.</summary>
    [HttpPost("collect")]
    public async Task<IActionResult> Collect([FromBody] CollectRequest req)
    {
        try { return await CollectAsync(req); }
        // A double click, or two counters saving at the same moment: this one wasn't saved
        catch (DbUpdateException)
        {
            return BadRequest(new { message = "Another payment was saved at the same moment, so this one was not. Reload the page and check the student before trying again." });
        }
    }

    private async Task<IActionResult> CollectAsync(CollectRequest req)
    {
        var (today, country) = await TodayAsync();
        var paidOn = (req.PaidOn ?? today).Date;
        if (paidOn > today) return BadRequest(new { message = "The date can't be in the future." });
        if (paidOn < today.AddYears(-1)) return BadRequest(new { message = "The date is more than a year ago." });

        var by = (await SchoolViewer.LoadAsync(_db, User))?.Name ?? User.Identity?.Name ?? "Office";
        // India: a cheque isn't money yet. It waits for the bank (Fees → Cheques) and the parent gets a slip; only what
        // was paid in other ways makes a receipt now. Both are saved together.
        var isCheque = (CollectPaymentRequest p) => country.Code == Countries.IndiaCode && p.Method == "Cheque" && p.Amount != 0;
        var money = (req.Payments ?? new()).Where(p => !isCheque(p)).Select(p => new CollectedMoney(p.Method ?? "", p.Amount, p.Reference)).ToList();
        var cheques = new List<FeeCheque>();
        if ((req.Payments ?? new()).Where(isCheque).ToList() is { Count: > 0 } given)
        {
            var children = new List<int> { req.StudentId };
            if (req.StudentIds != null) children.AddRange(req.StudentIds);
            var otherMoney = money.Any(m => m.Amount != 0);
            (cheques, var chequeError) = await FeeCheques.AddAsync(_db, children, req.InvoiceIds ?? new(),
                given.Select(p => new ChequeGiven(p.Reference, p.BankName, p.ChequeDate, p.Amount)).ToList(),
                req.UseAdvance && !otherMoney, req.AdvanceStudentId, paidOn, req.Note, by);
            if (chequeError != null) return BadRequest(new { message = chequeError });
            if (!otherMoney)
            {
                await _db.SaveChangesAsync();
                await AuditChequesAsync(cheques, country);
                return Ok(await ChequeOnlyDtoAsync(cheques, paidOn));
            }
        }

        // Family payment: brothers and sisters paid together, one family receipt
        if (req.StudentIds is { Count: > 1 })
        {
            var ids = new List<int> { req.StudentId };
            ids.AddRange(req.StudentIds.Where(i => i != req.StudentId));
            var (receipts, familyNo, familyError) = await FeeCollectionService.CollectFamilyAsync(_db, ids, req.InvoiceIds ?? new(), money,
                req.UseAdvance, req.AdvanceStudentId, paidOn, by, req.Note, country);
            if (familyError != null) return BadRequest(new { message = familyError });
            await Audit("Created", receipts[0].Id, $"Family fee receipt {familyNo}: {country.Money(receipts.Sum(r => r.AmountReceived))} " +
                                                  $"for {receipts.Count} children (receipts {string.Join(", ", receipts.Select(r => r.ReceiptNo))})");
            // India: WhatsApp to the parents (when the school connected it); the app's own notices are unchanged
            if (_whatsApp != null) await _whatsApp.QueueReceiptAsync(null, familyNo, by);
            await AuditChequesAsync(cheques, country);
            return Ok(await FamilyDtoAsync(familyNo!, cheques));
        }

        var (receipt, error) = await FeeCollectionService.CollectAsync(_db, req.StudentId, req.InvoiceIds ?? new(), money,
            req.UseAdvance, paidOn, by, req.Note, country);
        if (error != null) return BadRequest(new { message = error });

        await Audit("Created", receipt!.Id, $"Fee receipt {receipt.ReceiptNo}: {country.Money(receipt.AmountReceived)} " +
                                           $"({receipt.Methods}) for student #{receipt.StudentId}" +
                                           (receipt.AdvanceUsed > 0 ? $", advance used {country.Money(receipt.AdvanceUsed)}" : "") +
                                           (receipt.AdvanceAdded > 0 ? $", kept as advance {country.Money(receipt.AdvanceAdded)}" : ""));
        if (_whatsApp != null) await _whatsApp.QueueReceiptAsync(receipt.Id, null, by);
        await AuditChequesAsync(cheques, country);
        return Ok(await ReceiptDtoAsync(receipt.Id, cheques));
    }

    [HttpGet("receipts/{id:int}")]
    public async Task<IActionResult> Receipt(int id) => Ok(await ReceiptDtoAsync(id));

    /// <summary>
    /// GET /api/school/fee-collection/students/{id}/family — the child and their active brothers and
    /// sisters (children sharing a mother, father or guardian), each with fees due and advance.
    /// </summary>
    [HttpGet("students/{id:int}/family")]
    public async Task<IActionResult> Family(int id)
    {
        var (today, _) = await TodayAsync();
        var thisMonth = today.Year * 12 + today.Month;
        if (!await _db.Students.AnyAsync(s => s.Id == id)) throw new KeyNotFoundException("Student not found.");
        var parentIds = await _db.StudentParents.Where(sp => sp.StudentId == id).Select(sp => sp.ParentId).ToListAsync();
        var rows = await _db.Students.AsNoTracking()
            .Where(s => s.Id == id || (s.IsActive && s.Parents.Any(p => parentIds.Contains(p.ParentId))))
            .Select(s => new
            {
                s.Id, s.FullName, s.AdmissionNo,
                className = s.Class != null ? s.Class.Name : null,
                dueNow = _db.FeeInvoices.Where(i => i.StudentId == s.Id && i.Status != FeeInvoice.Void && (i.Year * 12 + i.Month) <= thisMonth)
                    .Sum(i => (decimal?)(i.Total - i.AmountPaid)) ?? 0,
                advance = _db.StudentCredits.Where(c => c.StudentId == s.Id).Sum(c => (decimal?)c.Amount) ?? 0
            }).ToListAsync();
        return Ok(rows.OrderBy(r => r.Id == id ? 0 : 1).ThenBy(r => r.FullName)
            .Select(r => new { r.Id, r.FullName, r.AdmissionNo, r.className, due = Math.Max(0, r.dueNow), r.advance }));
    }

    /// <summary>GET /api/school/fee-collection/family/{familyNo} — a family payment: every child's receipt and the totals.</summary>
    [HttpGet("family/{familyNo}")]
    public async Task<IActionResult> FamilyReceipt(string familyNo) => Ok(await FamilyDtoAsync(familyNo));

    /// <summary>GET /api/school/fee-collection/family/{familyNo}/pdf?format=a4|a5|thermal — one receipt for the whole family.</summary>
    [HttpGet("family/{familyNo}/pdf")]
    public async Task<IActionResult> FamilyPdf(string familyNo, [FromQuery] string? format = "a4", [FromQuery] bool duplicate = false)
    {
        var f = FeeReceiptPdf.Formats.Contains(format) ? format! : "a4";
        var data = await FamilyDataAsync(familyNo);
        if (duplicate) await Audit("Printed", data.Receipt.Id, $"Printed a duplicate of family receipt {familyNo}");
        var header = await BranchNumbers.DocumentHeaderAsync(_db, await _settings.GetAsync(), data.Receipt.StudentId);   // school groups: the branch
        return File(FeeReceiptPdf.Generate(header, data, f, duplicate), "application/pdf", $"{familyNo}{(duplicate ? "-duplicate" : "")}.pdf");
    }

    /// <summary>GET /api/school/fee-collection/receipts/{id}/pdf?format=a4|a5|thermal&amp;duplicate= — duplicate marks a reprint "DUPLICATE".</summary>
    [HttpGet("receipts/{id:int}/pdf")]
    public async Task<IActionResult> ReceiptPdf(int id, [FromQuery] string? format = "a4", [FromQuery] bool duplicate = false)
    {
        var f = FeeReceiptPdf.Formats.Contains(format) ? format! : "a4";
        var company = await _settings.GetAsync();
        var data = await ReceiptDataAsync(id);
        if (duplicate) await Audit("Printed", id, $"Printed a duplicate of receipt {data.Receipt.ReceiptNo}");
        company = await BranchNumbers.DocumentHeaderAsync(_db, company, data.Receipt.StudentId);   // school groups: the branch
        return File(FeeReceiptPdf.Generate(company, data, f, duplicate), "application/pdf", $"{data.Receipt.ReceiptNo}{(duplicate ? "-duplicate" : "")}.pdf");
    }

    /// <summary>POST /api/school/fee-collection/receipts/{id}/cancel — undo a receipt made by mistake.</summary>
    [HttpPost("receipts/{id:int}/cancel")]
    public async Task<IActionResult> Cancel(int id, [FromBody] CancelReceiptRequest req)
    {
        if (string.IsNullOrWhiteSpace(req.Reason)) return BadRequest(new { message = "Say why the receipt is cancelled." });
        if (req.Reason.Trim().Length > 300) return BadRequest(new { message = "The reason can be at most 300 characters." });
        var by = (await SchoolViewer.LoadAsync(_db, User))?.Name ?? User.Identity?.Name ?? "Office";
        var error = await FeeCollectionService.CancelAsync(_db, id, req.Reason, by);
        if (error != null) return BadRequest(new { message = error });
        var r = await _db.FeeReceipts.AsNoTracking().FirstAsync(x => x.Id == id);
        await Audit("Updated", id, $"Cancelled fee receipt {r.FamilyReceiptNo ?? r.ReceiptNo}{(r.FamilyReceiptNo != null ? " (whole family payment)" : "")}: {req.Reason.Trim()}");
        if (r.FamilyReceiptNo != null) return Ok(await FamilyDtoAsync(r.FamilyReceiptNo));
        return Ok(await ReceiptDtoAsync(id));
    }

    /// <summary>GET /api/school/fee-collection/day?date=yyyy-MM-dd — the receipts of a day (default today) and their total.</summary>
    [HttpGet("day")]
    public async Task<IActionResult> Day([FromQuery] DateTime? date)
    {
        var (today, _) = await TodayAsync();
        var day = (date ?? today).Date;
        var list = await _db.FeeReceipts.AsNoTracking().Where(r => r.PaidOn == day)
            .OrderByDescending(r => r.Id)
            .Select(r => new
            {
                r.Id, r.ReceiptNo, r.FamilyReceiptNo, r.StudentId, studentName = r.Student.FullName,
                className = r.Student.Class != null ? r.Student.Class.Name : null,
                r.AmountReceived, r.AdvanceUsed, r.AdvanceAdded, r.Methods, r.Status, r.RecordedByName, r.CreatedAt
            }).ToListAsync();
        var live = list.Where(r => r.Status == FeeReceipt.Active).ToList();
        return Ok(new
        {
            date = day.ToString("yyyy-MM-dd"),
            count = live.Count,
            total = live.Sum(r => r.AmountReceived),
            receipts = list
        });
    }

    // ── helpers ──

    private async Task<(DateTime today, CountryProfile country)> TodayAsync()
    {
        var country = Countries.For((await _settings.GetAsync()).Country);
        return ((DateTime.UtcNow + country.UtcOffset).Date, country);
    }

    private async Task AuditChequesAsync(List<FeeCheque> cheques, CountryProfile country)
    {
        foreach (var c in cheques)
            await Audit("Created", c.Id, $"Cheque {c.ChequeNo} received: {country.Money(c.Amount)} for student #{c.StudentId}, waiting for the bank (slip {c.SlipNo})", "FeeCheque");
    }

    private async Task<List<ChequeView>> ViewsAsync(List<FeeCheque>? cheques)
    {
        var list = new List<ChequeView>();
        foreach (var c in cheques ?? new()) list.AddRange(await FeeCheques.ListAsync(_db, id: c.Id));
        return list;
    }

    /// <summary>Only cheques were handed over: no receipt yet (id 0), in the receipt's shape so every client can read it.</summary>
    private async Task<object> ChequeOnlyDtoAsync(List<FeeCheque> cheques, DateTime on)
    {
        var views = await ViewsAsync(cheques);
        var v = views[0];
        return new
        {
            id = 0, receiptNo = v.SlipNo, studentId = v.StudentId, paidOn = on.ToString("yyyy-MM-dd"), amountReceived = 0m, advanceUsed = 0m, advanceAdded = 0m,
            methods = "Cheque, waiting for the bank", note = v.Note, status = FeeReceipt.Active, recordedByName = v.CreatedByName,
            v.StudentName, v.ClassName, v.ParentName, advanceBalance = 0m, v.PaidFor, months = Array.Empty<object>(), cheques = views
        };
    }

    private async Task<object> ReceiptDtoAsync(int id, List<FeeCheque>? cheques = null)
    {
        var d = await ReceiptDataAsync(id);
        var r = d.Receipt;
        return new
        {
            r.Id, r.ReceiptNo, r.FamilyReceiptNo, r.StudentId, paidOn = r.PaidOn.ToString("yyyy-MM-dd"), r.AmountReceived, r.AdvanceUsed,
            r.AdvanceAdded, r.Methods, r.Note, r.Status, r.CancelReason, r.CancelledAt, r.RecordedByName,
            d.StudentName, d.AdmissionNo, d.ClassName, d.ParentName, d.AdvanceBalance, d.PaidFor,
            months = d.Months, cheques = await ViewsAsync(cheques)
        };
    }

    private async Task<object> FamilyDtoAsync(string familyNo, List<FeeCheque>? cheques = null)
    {
        var d = await FamilyDataAsync(familyNo);
        var r = d.Receipt;
        var children = await _db.FeeReceipts.AsNoTracking().Where(x => x.FamilyReceiptNo == familyNo).OrderBy(x => x.Id)
            .Select(x => new { x.Id, x.ReceiptNo, x.StudentId, studentName = x.Student.FullName, x.AmountReceived, x.AdvanceUsed, x.AdvanceAdded, x.Status })
            .ToListAsync();
        return new
        {
            familyReceiptNo = familyNo, receiptNo = familyNo, paidOn = r.PaidOn.ToString("yyyy-MM-dd"), r.AmountReceived, r.AdvanceUsed,
            r.AdvanceAdded, r.Methods, r.Note, r.Status, r.CancelReason, r.CancelledAt, r.RecordedByName,
            d.StudentName, d.AdmissionNo, d.ClassName, d.ParentName, d.AdvanceBalance, d.PaidFor,
            months = d.Months, children, cheques = await ViewsAsync(cheques),
            // Any one of the receipts: cancelling it cancels the whole family payment
            id = children[0].Id
        };
    }

    private Task<ReceiptData> FamilyDataAsync(string familyNo) => FeeReceiptDocs.FamilyAsync(_db, familyNo);

    private Task<ReceiptData> ReceiptDataAsync(int id) => FeeReceiptDocs.ReceiptAsync(_db, id);

    private Task Audit(string action, int id, string description, string entity = "FeeReceipt") =>
        _audit.LogAsync(action, entity, id.ToString(), description, User.Identity?.Name ?? "unknown",
            int.TryParse(User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value, out var uid) ? uid : null,
            null, null, HttpContext.Connection.RemoteIpAddress?.ToString());
}

public class CollectRequest
{
    public int StudentId { get; set; }
    /// <summary>The months (invoices) being paid; empty = everything received is kept as advance.</summary>
    public List<int>? InvoiceIds { get; set; }
    public List<CollectPaymentRequest>? Payments { get; set; }
    /// <summary>Use the student's advance credit first (default yes).</summary>
    public bool UseAdvance { get; set; } = true;
    public DateTime? PaidOn { get; set; }
    public string? Note { get; set; }
    /// <summary>Family payment: the brothers and sisters paid together with StudentId (StudentId comes first).</summary>
    public List<int>? StudentIds { get; set; }
    /// <summary>Family payment: the child whose advance keeps any money left over (default StudentId).</summary>
    public int? AdvanceStudentId { get; set; }
}

public class CollectPaymentRequest
{
    public string? Method { get; set; }
    public decimal Amount { get; set; }
    public string? Reference { get; set; }
    /// <summary>Cheque (India; Reference = its number): the bank and the date written on it.</summary>
    public string? BankName { get; set; }
    public DateTime? ChequeDate { get; set; }
}

public class CancelReceiptRequest
{
    public string Reason { get; set; } = "";
}
