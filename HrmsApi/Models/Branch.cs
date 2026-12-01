namespace HrmsApi.Models;

/// <summary>
/// A branch of a school group (one company, one web address): its classes, children, staff and
/// fees belong to it. A company without branches works as before (the branch selector stays hidden).
///
/// Who sees what (see BranchScope):
///   • admins without a branch (the owner / head office) see every branch and pick one in the header
///     ("All branches" = no filter);
///   • branch admins (User.BranchId set) see only their branch and can't open the HR / payroll pages;
///   • teachers and parents are not affected — they see their own classes / children anywhere.
/// Payroll, leave and HR stay company-wide (one payroll for all branches).
/// </summary>
public class Branch
{
    public int      Id        { get; set; }
    public string   Name      { get; set; } = string.Empty;
    /// <summary>Short code ("HYD"), for lists and later receipt numbers.</summary>
    public string?  Code      { get; set; }
    public string?  Address   { get; set; }
    public string?  Phone     { get; set; }
    public bool     IsActive  { get; set; } = true;
    public int      SortOrder { get; set; }
    /// <summary>The next admission number of this branch (used when the branch has a short code: "HYD-…").</summary>
    public int      AdmissionNoNext { get; set; } = 1;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
