using System.ComponentModel.DataAnnotations;
using HrmsApi.Models;

namespace HrmsApi.Services;

/// <summary>
/// The India admission form's extra details, sent with the child (StudentRequest.Admission) so the
/// child and the details are saved together. Checks the values and copies them onto StudentAdmission.
/// </summary>
public class AdmissionDetailsRequest
{
    [StringLength(5)]   public string? BloodGroup { get; set; }
    [StringLength(30)]  public string? Religion { get; set; }
    [StringLength(10)]  public string? Category { get; set; }
    [StringLength(60)]  public string? SubCaste { get; set; }
    public bool IsEws { get; set; }
    [StringLength(30)]  public string? MotherTongue { get; set; }
    [StringLength(30)]  public string? Nationality { get; set; }
    [StringLength(60)]  public string? Cwsn { get; set; }
    [StringLength(150)] public string? IdentificationMark1 { get; set; }
    [StringLength(150)] public string? IdentificationMark2 { get; set; }

    /// <summary>Null = keep the stored number; "" = remove it; otherwise the new 12-digit number.</summary>
    [StringLength(20)]  public string? Aadhaar { get; set; }
    [StringLength(20)]  public string? Pen { get; set; }
    [StringLength(20)]  public string? ApaarId { get; set; }
    [StringLength(20)]  public string? ChildInfoId { get; set; }

    [StringLength(50)]  public string? AdmittedClass { get; set; }
    [StringLength(200)] public string? PreviousSchool { get; set; }
    [StringLength(50)]  public string? PreviousClass { get; set; }
    [StringLength(30)]  public string? PreviousTcNo { get; set; }
    public DateTime? PreviousTcDate { get; set; }

    [StringLength(250)] public string? AddressLine { get; set; }
    [StringLength(100)] public string? Village { get; set; }
    [StringLength(100)] public string? Mandal { get; set; }
    [StringLength(100)] public string? District { get; set; }
    [StringLength(60)]  public string? State { get; set; }
    [StringLength(10)]  public string? PinCode { get; set; }
}

public class AdmissionDetailsDto
{
    public string? BloodGroup { get; set; }
    public string? Religion { get; set; }
    public string? Category { get; set; }
    public string? SubCaste { get; set; }
    public bool IsEws { get; set; }
    public string? MotherTongue { get; set; }
    public string? Nationality { get; set; }
    public string? Cwsn { get; set; }
    public string? IdentificationMark1 { get; set; }
    public string? IdentificationMark2 { get; set; }
    /// <summary>"XXXX XXXX 1234" (the full number only through the audited "show" call).</summary>
    public string? AadhaarMasked { get; set; }
    public bool HasAadhaar { get; set; }
    public string? Pen { get; set; }
    public string? ApaarId { get; set; }
    public string? ChildInfoId { get; set; }
    public string? AdmittedClass { get; set; }
    public string? PreviousSchool { get; set; }
    public string? PreviousClass { get; set; }
    public string? PreviousTcNo { get; set; }
    public DateTime? PreviousTcDate { get; set; }
    public string? AddressLine { get; set; }
    public string? Village { get; set; }
    public string? Mandal { get; set; }
    public string? District { get; set; }
    public string? State { get; set; }
    public string? PinCode { get; set; }
    public DateTime? LeftOn { get; set; }
    public string? LeavingReason { get; set; }

    public static AdmissionDetailsDto From(StudentAdmission a) => new()
    {
        BloodGroup = a.BloodGroup, Religion = a.Religion, Category = a.Category, SubCaste = a.SubCaste, IsEws = a.IsEws,
        MotherTongue = a.MotherTongue, Nationality = a.Nationality, Cwsn = a.Cwsn,
        IdentificationMark1 = a.IdentificationMark1, IdentificationMark2 = a.IdentificationMark2,
        AadhaarMasked = IndiaSchool.MaskAadhaar(a.AadhaarLast4), HasAadhaar = a.AadhaarEncrypted != null,
        Pen = a.Pen, ApaarId = a.ApaarId, ChildInfoId = a.ChildInfoId,
        AdmittedClass = a.AdmittedClass, PreviousSchool = a.PreviousSchool, PreviousClass = a.PreviousClass,
        PreviousTcNo = a.PreviousTcNo, PreviousTcDate = a.PreviousTcDate,
        AddressLine = a.AddressLine, Village = a.Village, Mandal = a.Mandal, District = a.District,
        State = a.State, PinCode = a.PinCode, LeftOn = a.LeftOn, LeavingReason = a.LeavingReason
    };
}

public static class AdmissionForm
{
    private static string? Clean(string? v) => string.IsNullOrWhiteSpace(v) ? null : v.Trim();

    /// <summary>The first problem as { message, field } (field names prefixed "admission."), or null.</summary>
    public static object? Validate(AdmissionDetailsRequest a)
    {
        static object Err(string message, string field) => new { message, field = "admission." + field };

        if (Clean(a.BloodGroup) is { } bg && !IndiaSchool.BloodGroups.Contains(bg)) return Err("Choose a blood group from the list.", "bloodGroup");
        if (Clean(a.Category) is { } cat && !IndiaSchool.Categories.Contains(cat)) return Err("Choose the category from the list (OC, BC-A … BC-E, SC, ST).", "category");
        if (Clean(a.Religion) is { } rel && !IndiaSchool.Religions.Contains(rel)) return Err("Choose the religion from the list.", "religion");
        if (Clean(a.Cwsn) is { } cw && !IndiaSchool.CwsnTypes.Contains(cw)) return Err("Choose the disability from the list.", "cwsn");

        if (!string.IsNullOrWhiteSpace(a.Aadhaar) && !IndiaSchool.IsValidAadhaar(a.Aadhaar))
            return Err("This Aadhaar number isn't valid. Check the 12 digits on the card.", "aadhaar");
        if (Clean(a.Pen) is { } pen && (!IndiaSchool.IsValidPen(IndiaSchool.Digits(pen)) || pen.Any(c => !char.IsDigit(c) && c != ' ')))
            return Err("PEN (UDISE+) has 11 digits.", "pen");
        if (Clean(a.ApaarId) is { } ap && (!IndiaSchool.IsValidApaar(IndiaSchool.Digits(ap)) || ap.Any(c => !char.IsDigit(c) && c != ' ')))
            return Err("APAAR ID has 12 digits.", "apaarId");
        if (Clean(a.PinCode) is { } pin && !IndiaSchool.IsValidPin(pin))
            return Err("PIN code has 6 digits, e.g. 500001.", "pinCode");
        if (a.PreviousTcDate != null && a.PreviousTcDate > DateTime.Today.AddDays(1))
            return Err("The TC date can't be in the future.", "previousTcDate");
        if (Clean(a.State) is null or IndiaSchool.Telangana && Clean(a.District) is { } d && !IndiaSchool.TelanganaDistricts.Contains(d))
            return Err("Choose the district from the list of Telangana districts.", "district");
        return null;
    }

    /// <summary>Copies the checked values onto the record (Aadhaar encrypted with the server secret).</summary>
    public static void Apply(StudentAdmission e, AdmissionDetailsRequest a, string serverSecret)
    {
        e.BloodGroup = Clean(a.BloodGroup);
        e.Religion = Clean(a.Religion);
        e.Category = Clean(a.Category);
        e.SubCaste = Clean(a.SubCaste);
        e.IsEws = a.IsEws;
        e.MotherTongue = Clean(a.MotherTongue);
        e.Nationality = Clean(a.Nationality);
        e.Cwsn = Clean(a.Cwsn);
        e.IdentificationMark1 = Clean(a.IdentificationMark1);
        e.IdentificationMark2 = Clean(a.IdentificationMark2);

        if (a.Aadhaar != null)
        {
            var digits = IndiaSchool.Digits(a.Aadhaar);
            if (digits.Length == 0) { e.AadhaarEncrypted = null; e.AadhaarLast4 = null; }
            else { e.AadhaarEncrypted = SecretBox.Encrypt(digits, serverSecret, IndiaSchool.AadhaarPurpose); e.AadhaarLast4 = digits[^4..]; }
        }
        e.Pen = Clean(a.Pen) == null ? null : IndiaSchool.Digits(a.Pen);
        e.ApaarId = Clean(a.ApaarId) == null ? null : IndiaSchool.Digits(a.ApaarId);
        e.ChildInfoId = Clean(a.ChildInfoId);

        e.AdmittedClass = Clean(a.AdmittedClass);
        e.PreviousSchool = Clean(a.PreviousSchool);
        e.PreviousClass = Clean(a.PreviousClass);
        e.PreviousTcNo = Clean(a.PreviousTcNo);
        e.PreviousTcDate = a.PreviousTcDate?.Date;

        e.AddressLine = Clean(a.AddressLine);
        e.Village = Clean(a.Village);
        e.Mandal = Clean(a.Mandal);
        e.District = Clean(a.District);
        e.State = Clean(a.State);
        e.PinCode = Clean(a.PinCode);
        e.UpdatedAt = DateTime.UtcNow;
    }
}
