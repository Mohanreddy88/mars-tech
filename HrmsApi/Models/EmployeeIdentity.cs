using HrmsApi.Services;
using System.Text.RegularExpressions;

namespace HrmsApi.Models;

/// <summary>
/// Rules for an employee's identification and mobile number (same rules as the employee form):
///   NRIC     → exactly 12 digits (dashes/spaces are removed first), country is always Malaysia
///   Passport → 8–10 letters or digits (stored in capitals), issuing country required
///   PAN      → India: 5 letters, 4 digits, 1 letter (stored in capitals), country India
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
    public static (Result? value, string? field, string? error) Check(EmployeeRequest req)
    {
        var idType = string.Equals(req.IdType, IdTypes.Passport, StringComparison.OrdinalIgnoreCase) ? IdTypes.Passport
                   : string.Equals(req.IdType, IdTypes.Pan, StringComparison.OrdinalIgnoreCase) ? IdTypes.Pan
                   : IdTypes.Nric;

        var raw = (req.IcPassport ?? "").Trim();
        string idNumber, country;
        if (idType == IdTypes.Pan)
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

    /// <summary>Label for documents: "NRIC No.", "Passport No." or "PAN".</summary>
    public static string Label(string? idType) =>
        string.Equals(idType, IdTypes.Passport, StringComparison.OrdinalIgnoreCase) ? "Passport No."
        : string.Equals(idType, IdTypes.Pan, StringComparison.OrdinalIgnoreCase) ? "PAN" : "NRIC No.";
}
