using System.ComponentModel.DataAnnotations;
using HrmsApi.Data;
using HrmsApi.Hubs;
using HrmsApi.Models;
using HrmsApi.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;

namespace HrmsApi.Controllers;

/// <summary>
/// The school's public enquiry form (&lt;code&gt;.marshrms.com/enquiry, link or QR code; no login). Off until the
/// school switches it on. Spam: a hidden "website" box, limits per visitor, per mobile and per day. Answers never
/// say whether a mobile is already known to the school.
/// </summary>
[ApiController]
[Route("api/enquiry-form")]
[AllowAnonymous]
[RequiresSchoolFeatures]
[RequiresIndia]
public class EnquiryFormController : ControllerBase
{
    private const int MaxPerMobileADay = 5, MaxADay = 300;

    private readonly HrmsDbContext _db;
    private readonly ICompanySettingsService _settings;
    private readonly IPushService _push;
    private readonly IChatNotifier _live;

    public EnquiryFormController(HrmsDbContext db, ICompanySettingsService settings, IPushService push, IChatNotifier live)
    {
        _db = db; _settings = settings; _push = push; _live = live;
    }

    [HttpGet]
    public async Task<IActionResult> Form()
    {
        var s = await _settings.GetAsync();
        if (!s.EnquiryFormEnabled) return Off(s);
        _db.BranchFilter = null;   // an admin trying the form sees what parents see
        return Ok(new
        {
            schoolName = s.NameForDisplay, phone = s.Phone, address = s.Address,
            years = Enquiries.Years(SchoolClock.Today), usualYear = Enquiries.UsualYear(SchoolClock.Today),
            branches = await _db.Branches.AsNoTracking().Where(b => b.IsActive).OrderBy(b => b.SortOrder).ThenBy(b => b.Name).Select(b => new { b.Id, b.Name }).ToListAsync(),
            classes = (await Enquiries.StandardsAsync(_db)).Select(c => new { branchId = c.BranchId, name = c.Name }),
            sources = Enquiries.Sources, relations = Enquiry.Relations
        });
    }

    [HttpPost]
    [EnableRateLimiting("enquiry-form")]
    public async Task<IActionResult> Send([FromBody] EnquiryFormRequest req)
    {
        var s = await _settings.GetAsync();
        if (!s.EnquiryFormEnabled) return Off(s);
        // Bots fill every field; people never see this one. Pretend it worked.
        if (!string.IsNullOrWhiteSpace(req.Website)) return Ok(new { sent = true });
        _db.BranchFilter = null;

        static string? Text(string? t) => string.IsNullOrWhiteSpace(t) ? null : t.Trim();
        BadRequestObjectResult Bad(string message) => BadRequest(new { message });
        var parent = Text(req.ParentName);
        if (parent is not { Length: >= 2 }) return Bad("Enter your name.");
        var (mobile, mobileError) = Enquiries.Mobile(req.Mobile);
        if (mobileError != null) return Bad(mobileError);
        var branches = await _db.Branches.AsNoTracking().Where(b => b.IsActive).Select(b => b.Id).ToListAsync();
        int? branchId = branches.Count == 1 ? branches[0] : branches.Contains(req.BranchId ?? 0) ? req.BranchId : null;
        if (branches.Count > 0 && branchId == null) return Bad("Choose the branch.");
        if (!(await Enquiries.StandardsAsync(_db)).Any(c => c.Name == req.ClassWanted && c.BranchId == branchId)) return Bad("Choose the class.");
        var today = SchoolClock.Today;
        if (req.DateOfBirth is { } dob && (dob.Date > today || dob.Year < today.Year - 25)) return Bad("Check the date of birth.");
        var year = Enquiries.Years(today).FirstOrDefault(y => y == req.ForYear) ?? Enquiries.UsualYear(today);
        var child = Text(req.ChildName);
        var notes = Text(req.Notes);

        // Sent in school hours: call today; else the next school day
        var hour = (DateTime.UtcNow + SchoolClock.Offset).Hour;
        var call = await Enquiries.SchoolDayFromAsync(_db, hour < 15 ? today : today.AddDays(1));

        // The same request again (pressed twice, or a reminder): one more line on the open enquiry
        var open = (await _db.Enquiries.Where(e => e.Mobile == mobile && Enquiry.OpenStatuses.Contains(e.Status) && e.BranchId == branchId
                                                   && e.ClassWanted == req.ClassWanted && e.ForYear == year).ToListAsync())
            .FirstOrDefault(e => child == null || e.ChildName == null || string.Equals(e.ChildName, child, StringComparison.OrdinalIgnoreCase));
        var sentToday = _db.Enquiries.Where(e => e.Online && e.EnquiredOn == today);
        if (open != null)
        {
            if (await _db.EnquiryFollowUps.CountAsync(f => f.EnquiryId == open.Id && f.ByName == Enquiries.OnlineForm) < MaxPerMobileADay)
            {
                _db.EnquiryFollowUps.Add(new EnquiryFollowUp
                {
                    EnquiryId = open.Id, Status = open.Status, ByName = Enquiries.OnlineForm,
                    NextDate = open.NextDate = open.NextDate == null || open.NextDate > call ? call : open.NextDate,
                    Note = Cut("Sent the online form again" + (notes != null ? ": " + notes : "."), 500)
                });
                open.ChildName ??= child;
                open.DateOfBirth ??= req.DateOfBirth?.Date;
                await _db.SaveChangesAsync();
            }
            return Ok(new { sent = true });
        }
        if (await sentToday.CountAsync(e => e.Mobile == mobile) >= MaxPerMobileADay || await sentToday.CountAsync() >= MaxADay)
            return StatusCode(StatusCodes.Status429TooManyRequests, new { message = "We can't take more enquiries online today. Please call the school." });

        var enquiry = new Enquiry
        {
            BranchId = branchId, ParentName = parent, Relation = Enquiry.Relations.Contains(req.Relation) ? req.Relation! : Enquiry.Father,
            Mobile = mobile!, ClassWanted = req.ClassWanted!, ForYear = year, ChildName = child, DateOfBirth = req.DateOfBirth?.Date,
            PresentSchool = Text(req.PresentSchool), Source = Enquiries.Sources.FirstOrDefault(x => x == req.Source), Notes = notes,
            Online = true, EnquiredOn = today, NextDate = call, CreatedByName = Enquiries.OnlineForm
        };
        _db.Enquiries.Add(enquiry);
        await _db.SaveChangesAsync();

        var people = (await Enquiries.PeopleAsync(_db)).Where(p => p.Covers(branchId)).Select(p => p.UserId).ToList();
        await SchoolAlerts.SendAsync(_db, _push, _live, people, "New admission enquiry",
            $"{parent} asked about {Enquiries.ClassText(enquiry.ClassWanted)} on the online form.",
            "school_enquiry", $"/school/enquiries?id={enquiry.Id}", "enquiries", new { id = enquiry.Id });
        return Ok(new { sent = true });
    }

    private NotFoundObjectResult Off(CompanySettings s) =>
        NotFound(new { message = "This form is closed. Please call the school.", schoolName = s.NameForDisplay, phone = s.Phone });

    private static string Cut(string s, int max) => s.Length <= max ? s : s[..max];
}

public class EnquiryFormRequest
{
    [StringLength(150)]  public string? ParentName { get; set; }
    [StringLength(10)]   public string? Relation { get; set; }
    [StringLength(30)]   public string? Mobile { get; set; }
    [StringLength(50)]   public string? ClassWanted { get; set; }
    [StringLength(10)]   public string? ForYear { get; set; }
    public int? BranchId { get; set; }
    [StringLength(150)]  public string? ChildName { get; set; }
    public DateTime? DateOfBirth { get; set; }
    [StringLength(200)]  public string? PresentSchool { get; set; }
    [StringLength(40)]   public string? Source { get; set; }
    [StringLength(1000)] public string? Notes { get; set; }
    /// <summary>Honeypot: hidden on the form, must stay empty.</summary>
    public string? Website { get; set; }
}
