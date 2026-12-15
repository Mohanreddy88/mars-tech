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

    public FeeCollectionController(HrmsDbContext db, ICompanySettingsService settings, IAuditService audit)
    {
        _db = db; _settings = settings; _audit = audit;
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
            s.Id, s.FullName, s.AdmissionNo,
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
            r.Id, r.FullName, r.AdmissionNo, r.className, r.parent, r.phone,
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
            s.Id, s.FullName, s.AdmissionNo,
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
                s.Id, s.FullName, s.AdmissionNo, s.className, s.classOrder, s.parent, s.phone,
                tuition = Part(s.Id, c => c == FeeCategory.Tuition),
                transport = Part(s.Id, c => c == FeeCategory.Transport),
                other = Part(s.Id, c => c != FeeCategory.Tuition && c != FeeCategory.Transport),
                total, paid, balance = Math.Max(0, total - paid),
                dueNow = Math.Max(0, mine.Sum(x => x.dueNow)),
                advance = advance.FirstOrDefault(a => a.Key == s.Id)?.amount ?? 0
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
        await Audit("Exported", 0, $"Exported the fee call list: {description}; {rows.Count} students" + (classId != null ? $", class #{classId}" : ""));
        return File(file, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", $"fee-call-list-{today:yyyy-MM-dd}.xlsx");
    }

    private static int CategoryOrder(string c) => c switch
    {
        FeeCategory.Tuition => 0, FeeCategory.Transport => 1, FeeCategory.Admission => 2, FeeCategory.Deposit => 3, _ => 4
    };

    /// <summary>GET /api/school/fee-collection/students/{id} — the student, every month still due (also months ahead already generated), advance, recent receipts.</summary>
    [HttpGet("students/{id:int}")]
    public async Task<IActionResult> Student(int id)
    {
        var (today, _) = await TodayAsync();
        var s = await _db.Students.AsNoTracking().Where(x => x.Id == id)
            .Select(x => new
            {
                x.Id, x.FullName, x.AdmissionNo, x.IsActive,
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
            today = today.ToString("yyyy-MM-dd"),
            methods = FeeCollectionService.IndiaMethods
        });
    }

    /// <summary>POST /api/school/fee-collection/collect — record the money for the months ticked; returns the receipt.</summary>
    [HttpPost("collect")]
    public async Task<IActionResult> Collect([FromBody] CollectRequest req)
    {
        var (today, country) = await TodayAsync();
        var paidOn = (req.PaidOn ?? today).Date;
        if (paidOn > today) return BadRequest(new { message = "The date can't be in the future." });
        if (paidOn < today.AddYears(-1)) return BadRequest(new { message = "The date is more than a year ago." });

        var by = (await SchoolViewer.LoadAsync(_db, User))?.Name ?? User.Identity?.Name ?? "Office";
        var money = (req.Payments ?? new()).Select(p => new CollectedMoney(p.Method ?? "", p.Amount, p.Reference)).ToList();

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
            return Ok(await FamilyDtoAsync(familyNo!));
        }

        var (receipt, error) = await FeeCollectionService.CollectAsync(_db, req.StudentId, req.InvoiceIds ?? new(), money,
            req.UseAdvance, paidOn, by, req.Note, country);
        if (error != null) return BadRequest(new { message = error });

        await Audit("Created", receipt!.Id, $"Fee receipt {receipt.ReceiptNo}: {country.Money(receipt.AmountReceived)} " +
                                           $"({receipt.Methods}) for student #{receipt.StudentId}" +
                                           (receipt.AdvanceUsed > 0 ? $", advance used {country.Money(receipt.AdvanceUsed)}" : "") +
                                           (receipt.AdvanceAdded > 0 ? $", kept as advance {country.Money(receipt.AdvanceAdded)}" : ""));
        return Ok(await ReceiptDtoAsync(receipt.Id));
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

    private async Task<object> ReceiptDtoAsync(int id)
    {
        var d = await ReceiptDataAsync(id);
        var r = d.Receipt;
        return new
        {
            r.Id, r.ReceiptNo, r.FamilyReceiptNo, r.StudentId, paidOn = r.PaidOn.ToString("yyyy-MM-dd"), r.AmountReceived, r.AdvanceUsed,
            r.AdvanceAdded, r.Methods, r.Note, r.Status, r.CancelReason, r.CancelledAt, r.RecordedByName,
            d.StudentName, d.AdmissionNo, d.ClassName, d.ParentName, d.AdvanceBalance, d.PaidFor,
            months = d.Months
        };
    }

    private async Task<object> FamilyDtoAsync(string familyNo)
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
            months = d.Months, children,
            // Any one of the receipts: cancelling it cancels the whole family payment
            id = children[0].Id
        };
    }

    /// <summary>A family payment printed as one receipt: the children's months together, money added up.</summary>
    private async Task<ReceiptData> FamilyDataAsync(string familyNo)
    {
        var ids = await _db.FeeReceipts.AsNoTracking().Where(x => x.FamilyReceiptNo == familyNo).OrderBy(x => x.Id).Select(x => x.Id).ToListAsync();
        if (ids.Count == 0) throw new KeyNotFoundException("Family receipt not found.");
        var parts = new List<ReceiptData>();
        foreach (var id in ids) parts.Add(await ReceiptDataAsync(id));

        var first = parts[0].Receipt;
        var combined = new FeeReceipt
        {
            Id = first.Id, ReceiptNo = familyNo, FamilyReceiptNo = familyNo, PaidOn = first.PaidOn,
            AmountReceived = parts.Sum(p => p.Receipt.AmountReceived), AdvanceUsed = parts.Sum(p => p.Receipt.AdvanceUsed),
            AdvanceAdded = parts.Sum(p => p.Receipt.AdvanceAdded),
            Methods = string.Join("; ", parts.Select(p => $"{FirstName(p.StudentName)}: {p.Receipt.Methods}")),
            Note = first.Note, Status = first.Status, CancelReason = first.CancelReason, CancelledAt = first.CancelledAt,
            RecordedByName = first.RecordedByName
        };
        var months = parts.SelectMany(p => p.Months.Select(m => m with { Fees = $"{FirstName(p.StudentName)} — {m.Fees}" })).ToList();
        return new ReceiptData(combined,
            string.Join(", ", parts.Select(p => p.StudentName + (p.ClassName != null ? $" ({p.ClassName})" : ""))),
            string.Join(", ", parts.Select(p => p.AdmissionNo).Where(a => !string.IsNullOrWhiteSpace(a))),
            null, parts.Select(p => p.ParentName).FirstOrDefault(n => n != null), months,
            parts.Sum(p => p.AdvanceBalance), Family: true,
            PaidFor: string.Join(", ", parts.SelectMany(p => (p.PaidFor ?? "").Split(", ", StringSplitOptions.RemoveEmptyEntries)).Distinct()) is { Length: > 0 } f ? f : null);
    }

    private static string FirstName(string name) => name.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? name;

    private async Task<ReceiptData> ReceiptDataAsync(int id)
    {
        var r = await _db.FeeReceipts.AsNoTracking().Include(x => x.Payments).FirstOrDefaultAsync(x => x.Id == id)
                ?? throw new KeyNotFoundException("Receipt not found.");
        var student = await _db.Students.AsNoTracking().Where(s => s.Id == r.StudentId)
            .Select(s => new
            {
                s.FullName, s.AdmissionNo, className = s.Class != null ? s.Class.Name : null,
                parent = s.Parents.OrderBy(p => p.Parent.Relationship == "Father" ? 0 : 1).Select(p => p.Parent.FullName).FirstOrDefault()
            }).FirstAsync();

        // A cancelled receipt's payments were removed, so it lists no months (its totals and methods remain)
        var invoiceIds = r.Payments.Select(p => p.InvoiceId).Distinct().ToList();
        var invoices = await _db.FeeInvoices.AsNoTracking().Include(i => i.Lines).Include(i => i.Payments)
            .Where(i => invoiceIds.Contains(i.Id)).OrderBy(i => i.Year).ThenBy(i => i.Month).ToListAsync();
        var months = invoices.Select(i =>
        {
            var mine = r.Payments.Where(p => p.InvoiceId == i.Id).ToList();
            var lastId = mine.Max(p => p.Id);
            var paidUpToHere = i.Payments.Where(p => p.Id <= lastId).Sum(p => p.Amount);
            var label = i.PeriodName;
            // Term-wise fees: each line with its amount (tuition share, concession); monthly: the fee names
            var fees = i.Category != null && i.Lines.Count > 1
                ? string.Join("; ", i.Lines.OrderBy(l => l.SortOrder).Select(l => $"{l.Description} {SchoolClock.Country.Money(l.Amount, forPdf: true)}"))
                : string.Join(", ", i.Lines.OrderBy(l => l.SortOrder)
                .Select(l => l.Description.Replace($" — {label}", "")).Distinct());
            return new ReceiptMonth(i.Title ?? new DateTime(i.Year, i.Month, 1).ToString("MMM yyyy", En), fees,
                mine.Sum(p => p.Amount), Math.Max(0, i.Total - paidUpToHere));
        }).ToList();

        var advance = await FeeCollectionService.CreditBalanceAsync(_db, r.StudentId);
        // What the money was for: "Tuition fee", "Transport fee", "Registration fee", "Monthly fees"
        var paidFor = string.Join(", ", invoices.Select(FeeCategory.Label).Distinct());
        return new ReceiptData(r, student.FullName, student.AdmissionNo, student.className, student.parent, months, advance,
            PaidFor: paidFor.Length > 0 ? paidFor : null);
    }

    private Task Audit(string action, int id, string description) =>
        _audit.LogAsync(action, "FeeReceipt", id.ToString(), description, User.Identity?.Name ?? "unknown",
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
}

public class CancelReceiptRequest
{
    public string Reason { get; set; } = "";
}
