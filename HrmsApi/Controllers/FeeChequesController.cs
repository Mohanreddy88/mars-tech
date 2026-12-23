using HrmsApi.Data;
using HrmsApi.Hubs;
using HrmsApi.Models;
using HrmsApi.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace HrmsApi.Controllers;

/// <summary>
/// Cheques for fees (India, Fees → Cheques) — see <see cref="FeeCheques"/>. They are taken at Fee Collection or on an
/// invoice; here the office marks each one cleared (the receipt is made, the parents are told) or bounced.
/// </summary>
[ApiController]
[Route("api/school/fee-cheques")]
[Authorize(Roles = UserAccess.Admin)]
[RequiresSchoolFeatures]
[RequiresIndia]
[BranchAdminAllowed]   // school groups: branch admins use this (data limited to their branch)
public class FeeChequesController : ControllerBase
{
    private readonly HrmsDbContext _db;
    private readonly ICompanySettingsService _settings;
    private readonly IChatNotifier _live;
    private readonly IPushService _push;
    private readonly IAuditService _audit;
    private readonly WhatsAppNotices? _whatsApp;

    public FeeChequesController(HrmsDbContext db, ICompanySettingsService settings, IChatNotifier live, IPushService push, IAuditService audit,
        WhatsAppNotices? whatsApp = null)
    {
        _db = db; _settings = settings; _live = live; _push = push; _audit = audit; _whatsApp = whatsApp;
    }

    /// <summary>GET /api/school/fee-cheques?status=Pending — with how many wait for the bank and their total.</summary>
    [HttpGet]
    public async Task<IActionResult> List([FromQuery] string? status = FeeCheque.Pending)
    {
        var (today, _) = await TodayAsync();
        var waiting = _db.FeeCheques.Where(c => c.Status == FeeCheque.Pending);
        return Ok(new
        {
            today = today.ToString("yyyy-MM-dd"),
            pending = await waiting.CountAsync(),
            pendingAmount = await waiting.SumAsync(c => (decimal?)c.Amount) ?? 0,
            cheques = await FeeCheques.ListAsync(_db, status, today: today)
        });
    }

    /// <summary>GET /api/school/fee-cheques/{id}/slip?format=a4|a5|thermal — the acknowledgement slip.</summary>
    [HttpGet("{id:int}/slip")]
    public async Task<IActionResult> Slip(int id, [FromQuery] string? format = "a5")
    {
        var c = await ViewAsync(id);
        var header = await BranchNumbers.DocumentHeaderAsync(_db, await _settings.GetAsync(), c.StudentId);
        return File(ChequeSlipPdf.Generate(header, c, FeeReceiptPdf.Formats.Contains(format) ? format! : "a5"), "application/pdf", $"{c.SlipNo}.pdf");
    }

    /// <summary>POST /api/school/fee-cheques/{id}/clear { date } — the bank confirmed: the receipt is made and the parents are told.</summary>
    [HttpPost("{id:int}/clear")]
    public async Task<IActionResult> Clear(int id, [FromBody] ClearChequeRequest? req)
    {
        var (today, country) = await TodayAsync();
        var by = await NameAsync();
        var error = await FeeCheques.ClearAsync(_db, id, (req?.Date ?? today).Date, today, by, country);
        if (error != null) return BadRequest(new { message = error });
        var c = await ViewAsync(id);
        await Audit(id, $"Cheque {c.ChequeNo} ({country.Money(c.Amount)}, {c.StudentName}) cleared by the bank: receipt {c.ReceiptNo}");
        await TellAsync(id, "Payment received", $"The bank cleared your cheque {c.ChequeNo} for {country.Money(c.Amount)}. Receipt {c.ReceiptNo}. Thank you!");
        var familyNo = await _db.FeeReceipts.Where(r => r.Id == c.ReceiptId).Select(r => r.FamilyReceiptNo).FirstOrDefaultAsync();
        if (_whatsApp != null) await _whatsApp.QueueReceiptAsync(familyNo == null ? c.ReceiptId : null, familyNo, by);
        return Ok(new { cheque = c, familyReceiptNo = familyNo });
    }

    /// <summary>POST /api/school/fee-cheques/{id}/bounce { reason, tellParents } — the bank returned it. The fees were never marked paid.</summary>
    [HttpPost("{id:int}/bounce")]
    public async Task<IActionResult> Bounce(int id, [FromBody] CloseChequeRequest req)
    {
        var (today, country) = await TodayAsync();
        var error = await FeeCheques.CloseAsync(_db, id, FeeCheque.Bounced, req.Reason, today, await NameAsync());
        if (error != null) return BadRequest(new { message = error });
        var c = await ViewAsync(id);
        await Audit(id, $"Cheque {c.ChequeNo} ({country.Money(c.Amount)}, {c.StudentName}) bounced: {c.Reason}");
        if (req.TellParents)
            await TellAsync(id, "Cheque returned", $"The bank returned your cheque {c.ChequeNo} for {country.Money(c.Amount)}: {c.Reason}. The fees are still due. Please contact the school office.");
        return Ok(new { cheque = c });
    }

    /// <summary>POST /api/school/fee-cheques/{id}/remove { reason } — entered by mistake; parents aren't told.</summary>
    [HttpPost("{id:int}/remove")]
    public async Task<IActionResult> Remove(int id, [FromBody] CloseChequeRequest req)
    {
        var (today, country) = await TodayAsync();
        var error = await FeeCheques.CloseAsync(_db, id, FeeCheque.Removed, req.Reason, today, await NameAsync());
        if (error != null) return BadRequest(new { message = error });
        var c = await ViewAsync(id);
        await Audit(id, $"Removed cheque {c.ChequeNo} ({country.Money(c.Amount)}, {c.StudentName}), entered by mistake: {c.Reason}");
        return Ok(new { cheque = c });
    }

    // ── helpers ──

    private async Task<ChequeView> ViewAsync(int id) =>
        (await FeeCheques.ListAsync(_db, id: id)).FirstOrDefault() ?? throw new KeyNotFoundException("Cheque not found.");

    private async Task<(DateTime today, CountryProfile country)> TodayAsync()
    {
        var country = Countries.For((await _settings.GetAsync()).Country);
        return ((DateTime.UtcNow + country.UtcOffset).Date, country);
    }

    private async Task<string> NameAsync() => (await SchoolViewer.LoadAsync(_db, User))?.Name ?? User.Identity?.Name ?? "Office";

    /// <summary>App notice to the parents of every child the cheque is for (once each).</summary>
    private async Task TellAsync(int id, string title, string message)
    {
        var c = await _db.FeeCheques.AsNoTracking().FirstAsync(x => x.Id == id);
        var parents = new HashSet<int>();
        foreach (var child in FeeCheque.Split(c.StudentIds)) parents.UnionWith(await SchoolParticipants.ParentUserIdsAsync(_db, child));
        await SchoolAlerts.SendAsync(_db, _push, _live, parents, title, message, "school_fees", "/parent/fees", "fees", new { studentId = c.StudentId });
    }

    private Task Audit(int id, string description) =>
        _audit.LogAsync("Updated", "FeeCheque", id.ToString(), description, User.Identity?.Name ?? "unknown",
            int.TryParse(User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value, out var uid) ? uid : null,
            null, null, HttpContext.Connection.RemoteIpAddress?.ToString());
}

public class ClearChequeRequest
{
    /// <summary>The day the bank confirmed it (default today): the receipt's date.</summary>
    public DateTime? Date { get; set; }
}

public class CloseChequeRequest
{
    public string? Reason { get; set; }
    public bool TellParents { get; set; } = true;
}
