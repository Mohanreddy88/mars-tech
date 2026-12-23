using HrmsApi.Services;
using System.Text.RegularExpressions;

namespace HrmsApi.Models;

/// <summary>
/// Rules for an employee's identification and mobile number (same rules as the employee form):
///   NRIC     → exactly 12 digits (dashes/spaces are removed first), country is always Malaysia
///   Passport → 8–10 letters or digits (stored in capitals), issuing country required
///   PAN      → India: 5 letters, 4 digits, 1 letter (stored in capitals), country India
///   Aadhaar  → India: 12 digits with a valid check digit; the masked number already saved means "unchanged"
///   Mobile   → country code like "+60" and a valid number for it (Malaysia: 012-345 6789, 03-1234 5678 —
///              see PhoneNumbers); stored without the code and without the leading 0
/// </summary>
public static class EmployeeIdentity
{
    private static readonly Regex Nric       = new(@"^\d{12}$", RegexOptions.Compiled);
    private static readonly Regex Passport   = new(@"^[A-Z0-9]{8,10}$", RegexOptions.Compiled);
    private static readonly Regex Pan        = new(@"^[A-Z]{5}[0-9]{4}[A-Z]$", RegexOptions.Compiled);

    public record Result(string IdType, string IdNumber, string IdCountry, string PhoneCountryCode, string Phone, DateTime DateOfBirth);

    /// <summary>Minimum working age in Malaysia (young persons 15–17 may work with restrictions).</summary>
    public const int MinimumAge = 15;

    /// <summary>Normalised values, or the first problem as (field, message).</summary>
    public static (Result? value, string? field, string? error) Check(EmployeeRequest req, Employee? current = null)
    {
        var idType = string.Equals(req.IdType, IdTypes.Passport, StringComparison.OrdinalIgnoreCase) ? IdTypes.Passport
                   : string.Equals(req.IdType, IdTypes.Pan, StringComparison.OrdinalIgnoreCase) ? IdTypes.Pan
                   : string.Equals(req.IdType, IdTypes.Aadhaar, StringComparison.OrdinalIgnoreCase) ? IdTypes.Aadhaar
                   : IdTypes.Nric;

        var raw = (req.IcPassport ?? "").Trim();
        string idNumber, country;
        if (idType == IdTypes.Aadhaar)
        {
            country = "India";
            if (current?.IdType == IdTypes.Aadhaar && current.AadhaarEncrypted != null && raw == current.IcPassport)
                idNumber = raw;   // the masked number came back: not changed
            else
            {
                idNumber = IndiaSchool.Digits(raw);
                if (raw.Length == 0) return (null, "icPassport", "Aadhaar number is required.");
                if (idNumber.Length != 12) return (null, "icPassport", "Aadhaar has exactly 12 digits.");
                if (!IndiaSchool.IsValidAadhaar(raw))
                    return (null, "icPassport", "This Aadhaar number isn't valid. Check the 12 digits on the card.");
            }
        }
        else if (idType == IdTypes.Pan)
        {
            idNumber = raw.Replace(" ", "").ToUpperInvariant();
            if (idNumber.Length == 0) return (null, "icPassport", "PAN is required.");
            if (!Pan.IsMatch(idNumber)) return (null, "icPassport", "PAN has 10 characters: 5 letters, 4 digits, 1 letter (e.g. ABCDE1234F).");
            country = "India";
        }
        else if (idType == IdTypes.Nric)
        {
            idNumber = raw.Replace("-", "").Replace(" ", "");
            if (idNumber.Length == 0) return (null, "icPassport", "NRIC number is required.");
            if (!Nric.IsMatch(idNumber)) return (null, "icPassport", "NRIC must be exactly 12 digits (numbers only).");
            country = "Malaysia";
        }
        else
        {
            idNumber = raw.ToUpperInvariant();
            if (idNumber.Length == 0) return (null, "icPassport", "Passport number is required.");
            if (!Passport.IsMatch(idNumber)) return (null, "icPassport", "Passport number must be 8–10 letters or numbers.");
            country = (req.IdCountry ?? "").Trim();
            if (country.Length == 0) return (null, "idCountry", "Select the passport's country.");
            if (country.Length > 60) return (null, "idCountry", "Country name is too long.");
        }

        var (code, phone, phoneError) = PhoneNumbers.Split(req.PhoneCountryCode, req.Phone);
        if (phoneError != null)
            return (null, phoneError.StartsWith("Select") ? "phoneCountryCode" : "phone", phoneError);

        if (req.DateOfBirth == null) return (null, "dateOfBirth", "Date of birth is required.");
        var dob = DateTime.SpecifyKind(req.DateOfBirth.Value.Date, DateTimeKind.Utc);
        var today = DateTime.UtcNow.Date;
        if (dob > today) return (null, "dateOfBirth", "Date of birth can't be in the future.");
        if (dob > today.AddYears(-MinimumAge)) return (null, "dateOfBirth", $"Employee must be at least {MinimumAge} years old.");
        if (dob < today.AddYears(-100)) return (null, "dateOfBirth", "Check the date of birth (over 100 years ago).");

        return (new Result(idType, idNumber, country, code!, phone!, dob), null, null);
    }

    /// <summary>
    /// Puts the checked identification on the employee. A new Aadhaar number is encrypted with the server
    /// secret and only its last 4 digits stay readable; any other ID type removes a saved Aadhaar number.
    /// </summary>
    public static void Apply(Employee emp, Result id, string serverSecret)
    {
        if (id.IdType != IdTypes.Aadhaar)
        {
            emp.AadhaarEncrypted = null;
            emp.IcPassport = id.IdNumber;
        }
        else if (id.IdNumber.All(char.IsDigit))   // else: the masked number, unchanged
        {
            emp.AadhaarEncrypted = SecretBox.Encrypt(id.IdNumber, serverSecret, IndiaSchool.StaffAadhaarPurpose);
            emp.IcPassport = IndiaSchool.MaskAadhaar(id.IdNumber[^4..]);
        }
        emp.IdType    = id.IdType;
        emp.IdCountry = id.IdCountry;
    }

    /// <summary>Label for documents: "NRIC No.", "Passport No.", "PAN" or "Aadhaar No.".</summary>
    public static string Label(string? idType) =>
        string.Equals(idType, IdTypes.Passport, StringComparison.OrdinalIgnoreCase) ? "Passport No."
        : string.Equals(idType, IdTypes.Aadhaar, StringComparison.OrdinalIgnoreCase) ? "Aadhaar No."
        : string.Equals(idType, IdTypes.Pan, StringComparison.OrdinalIgnoreCase) ? "PAN" : "NRIC No.";
}
