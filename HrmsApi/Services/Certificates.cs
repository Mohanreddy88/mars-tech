using System.Text.Json;
using System.Text.Json.Serialization;
using HrmsApi.Data;
using HrmsApi.Models;
using Microsoft.EntityFrameworkCore;

namespace HrmsApi.Services;

/// <summary>
/// The child's details printed on a certificate, kept with it as JSON when it is given: a duplicate
/// printed years later says the same as the original. No Aadhaar number in here.
/// </summary>
public sealed record CertificateDetails
{
    public string    FullName      { get; init; } = "";
    public string?   Gender        { get; init; }
    public string?   AdmissionNo   { get; init; }
    public DateTime? DateOfBirth   { get; init; }
    public DateTime? JoinedOn      { get; init; }
    public bool      IsActive      { get; init; }
    public string?   Father        { get; init; }
    public string?   Mother        { get; init; }
    public string?   ClassName     { get; init; }
    public string?   Medium        { get; init; }
    public string?   Nationality   { get; init; }
    public string?   Religion      { get; init; }
    public string?   Category      { get; init; }
    public string?   SubCaste      { get; init; }
    public string?   Mark1         { get; init; }
    public string?   Mark2         { get; init; }
    public string?   AdmittedClass { get; init; }
    public string?   Pen           { get; init; }
    public string?   ApaarId       { get; init; }
    public string?   ChildInfoId   { get; init; }
    public DateTime? LeftOn        { get; init; }
    public List<StudyYear> Years   { get; init; } = new();
    /// <summary>Conduct certificate: "Good", "Very good"…</summary>
    public string?   Conduct       { get; init; }
    /// <summary>Fee paid certificate: the fees of the period, as they were on the day of issue.</summary>
    public CertificateFees? Fees   { get; init; }
    /// <summary>The school's own certificate: the wording and what was filled in, as printed.</summary>
    public OwnCertificate? Own     { get; init; }
    /// <summary>What it says, as the office finalized it (null on the first ones: the usual text).</summary>
    public CertificateText? Print  { get; init; }
    /// <summary>Fee paid certificate: the fees the office left out (<see cref="FeePart.Key"/>).</summary>
    public List<string>? RemovedFees { get; init; }
    /// <summary>TC: its numbered lines, as the office finalized them.</summary>
    public List<TcLine>? TcLines   { get; init; }

    public static CertificateDetails Of(CertificateChild c, IEnumerable<StudyYear>? years = null)
    {
        var (s, a) = (c.Student, c.Admission);
        return new()
        {
            FullName = s.FullName, Gender = s.Gender, AdmissionNo = s.AdmissionNo, DateOfBirth = s.DateOfBirth, JoinedOn = s.JoinedOn, IsActive = s.IsActive,
            Father = c.Father, Mother = c.Mother, ClassName = c.Class?.Name, Medium = c.Class?.Medium,
            Nationality = a?.Nationality, Religion = a?.Religion, Category = a?.Category, SubCaste = a?.SubCaste,
            Mark1 = a?.IdentificationMark1, Mark2 = a?.IdentificationMark2, AdmittedClass = a?.AdmittedClass,
            Pen = a?.Pen, ApaarId = a?.ApaarId, ChildInfoId = a?.ChildInfoId, LeftOn = a?.LeftOn, Years = years?.ToList() ?? new()
        };
    }

    public CertificateChild ToChild()
    {
        var student = new Student { FullName = FullName, Gender = Gender, AdmissionNo = AdmissionNo, DateOfBirth = DateOfBirth, JoinedOn = JoinedOn, IsActive = IsActive };
        var admission = new StudentAdmission
        {
            Religion = Religion, Category = Category, SubCaste = SubCaste, IdentificationMark1 = Mark1, IdentificationMark2 = Mark2,
            AdmittedClass = AdmittedClass, Pen = Pen, ApaarId = ApaarId, ChildInfoId = ChildInfoId, LeftOn = LeftOn
        };
        if (Nationality != null) admission.Nationality = Nationality;
        return new CertificateChild(student, admission, ClassName == null ? null : new SchoolClass { Name = ClassName, Medium = Medium }, Father, Mother, null, null, null);
    }

    public string ToJson() => JsonSerializer.Serialize(this);
    public static CertificateDetails? Read(string? json) => string.IsNullOrEmpty(json) ? null : JsonSerializer.Deserialize<CertificateDetails>(json);
}

/// <summary>An own certificate as given: a later change of the wording doesn't touch it.</summary>
public sealed record OwnCertificate(string Title, string Body, bool Landscape, string? SignLeft, Dictionary<string, string?> Values)
{
    /// <summary>Only the values the wording uses are kept.</summary>
    public static OwnCertificate Of(CertificateKind k, IReadOnlyDictionary<string, string?> values) =>
        new(k.Title ?? k.Name, k.Body ?? "", k.Landscape, k.SignLeft, values.Where(v => (k.Body ?? "").Contains($"[{v.Key}]", StringComparison.OrdinalIgnoreCase)).ToDictionary(v => v.Key, v => v.Value));

    /// <summary>JSON gives back a case-sensitive dictionary; [event] and [Event] are the same field.</summary>
    public List<(string Text, bool Bold)> Pieces() => CertificateWording.Pieces(Body, new Dictionary<string, string?>(Values, StringComparer.OrdinalIgnoreCase));
}

/// <summary>The fees a child paid in a period: per kind of fee, and the receipts they are on.</summary>
public sealed record CertificateFees(string Period, List<CertificateFeeLine> Lines, List<string> Receipts)
{
    public decimal Total => Lines.Sum(l => l.Amount);

    /// <summary>Per term or month, to choose what goes on the certificate; not kept with it.</summary>
    [JsonIgnore] public List<FeePart> Parts { get; init; } = new();

    /// <summary>Without the fees left out: a kind of fee that is only partly there names its terms, and only its receipts stay.</summary>
    public CertificateFees Without(IReadOnlyCollection<string> removed)
    {
        if (!Parts.Any(p => removed.Contains(p.Key))) return this;
        var kept = Parts.Where(p => !removed.Contains(p.Key)).ToList();
        var lines = kept.GroupBy(p => p.Name).Select(g => new CertificateFeeLine(
            g.Count() == Parts.Count(p => p.Name == g.Key) || g.Any(p => p.Part.Length == 0) ? g.Key : $"{g.Key}: {string.Join(", ", g.Select(p => p.Part))}", g.Sum(p => p.Amount))).ToList();
        return new(Period, lines, Receipts.Where(r => kept.Any(p => p.Receipts.Contains(r))).ToList()) { Parts = Parts };
    }
}
public sealed record CertificateFeeLine(string Name, decimal Amount);
/// <summary>"Tuition fee", "Term 1 (2026-27)" (empty for a one-time fee) and the receipts it is on.</summary>
public sealed record FeePart(string Name, string Part, decimal Amount, List<string> Receipts) { public string Key => $"{Name}|{Part}"; }

/// <summary>
/// The period of a fee paid certificate. "FY2026" = financial year (April to March, income tax): money by the day it was
/// paid. "AY3" = academic year: the fees OF that year, whenever they were paid (often before it starts).
/// </summary>
public sealed record FeePeriod(string Key, string Name, DateTime From, DateTime To, int? AcademicYearId);

/// <summary>What the certificates (School → Certificates), ID cards and the UDISE+ export share.</summary>
public static class Certificates
{
    /// <summary>The children with what is printed about them (parents, admission form, class, this year's roll number).</summary>
    public static async Task<List<CertificateChild>> LoadChildrenAsync(HrmsDbContext db, IQueryable<Student> query, bool photos)
    {
        var students = await query.AsNoTracking().Include(s => s.Class).ToListAsync();
        var ids = students.Select(s => s.Id).ToList();
        var admissions = await db.StudentAdmissions.AsNoTracking().Where(a => ids.Contains(a.StudentId)).ToDictionaryAsync(a => a.StudentId);
        var parents = (await db.StudentParents.AsNoTracking().Where(sp => ids.Contains(sp.StudentId))
            .Select(sp => new { sp.StudentId, sp.Parent.FullName, sp.Parent.Relationship, sp.Parent.Phone }).ToListAsync())
            .ToLookup(p => p.StudentId);
        var rolls = await db.StudentEnrolments.AsNoTracking().Where(e => e.AcademicYear.IsCurrent && ids.Contains(e.StudentId) && e.RollNo != null)
            .ToDictionaryAsync(e => e.StudentId, e => e.RollNo);
        var pics = photos
            ? await db.ProfilePhotos.AsNoTracking().Where(p => p.StudentId != null && ids.Contains(p.StudentId.Value)).ToDictionaryAsync(p => p.StudentId!.Value, p => p.Data)
            : new Dictionary<int, byte[]>();

        return students.Select(s =>
        {
            var ps = parents[s.Id].ToList();
            var father = ps.FirstOrDefault(p => p.Relationship == "Father");
            var mother = ps.FirstOrDefault(p => p.Relationship == "Mother");
            var phone = father?.Phone ?? mother?.Phone ?? ps.FirstOrDefault(p => p.Phone != null)?.Phone;
            return new CertificateChild(s, admissions.GetValueOrDefault(s.Id), s.Class, father?.FullName, mother?.FullName,
                phone, rolls.TryGetValue(s.Id, out var r) ? r : null, pics.GetValueOrDefault(s.Id));
        }).ToList();
    }

    /// <summary>The digits a TC number ends with: "SVS/TC/045" → 45; null when it doesn't end with a number.</summary>
    private static long? Ending(string no, out string prefix, out int width)
    {
        var digits = no.Length;
        while (digits > 0 && char.IsAsciiDigit(no[digits - 1])) digits--;
        prefix = no[..digits];
        width = no.Length - digits;
        return long.TryParse(no[digits..], out var v) ? v : null;
    }

    /// <summary>
    /// The next TC number: one more than the highest one, written like it ("045" → "046"). TC numbers are one
    /// series for the whole school, so other branches' numbers count too.
    /// </summary>
    public static async Task<string> NextTcNoAsync(HrmsDbContext db)
    {
        var nos = await db.TransferCertificates.IgnoreQueryFilters().AsNoTracking().OrderByDescending(t => t.Id).Select(t => t.TcNo).ToListAsync();
        var last = nos.Where(n => Ending(n, out _, out _) is < 1_000_000_000).MaxBy(n => Ending(n, out _, out _));
        return last == null ? "1" : TcNumbers(last, 2, new HashSet<string>())![1];
    }

    /// <summary><paramref name="count"/> numbers going up from <paramref name="first"/>, leaving out used ones; null when it doesn't end with a number.</summary>
    public static List<string>? TcNumbers(string first, int count, ISet<string> used)
    {
        if (Ending(first, out var prefix, out var width) is not { } n || n > long.MaxValue - 100_000) return null;
        var list = new List<string>();
        for (; list.Count < count; n++)
        {
            var no = prefix + n.ToString().PadLeft(width, '0');
            if (!used.Contains(no)) list.Add(no);
        }
        return list;
    }

    /// <summary>The periods to choose from: this and the last three financial years, then the academic years.</summary>
    public static async Task<List<FeePeriod>> FeePeriodsAsync(HrmsDbContext db, DateTime today)
    {
        var fy = today.Month >= 4 ? today.Year : today.Year - 1;
        var list = Enumerable.Range(0, 4).Select(i => fy - i)
            .Select(y => new FeePeriod($"FY{y}", $"financial year {IndiaSchool.YearName(y)}", new DateTime(y, 4, 1), new DateTime(y + 1, 3, 31), null)).ToList();
        list.AddRange((await db.AcademicYears.AsNoTracking().OrderByDescending(y => y.StartDate).ToListAsync())
            .Select(y => new FeePeriod($"AY{y.Id}", $"academic year {y.Name}", y.StartDate.Date, y.EndDate.Date, y.Id)));
        return list;
    }

    /// <summary>
    /// School fees paid per child in the period, from the receipts (children who paid nothing aren't in it). Left out: the
    /// caution deposit (given back), library and store bills, advance not used yet, and Razorpay test payments.
    /// </summary>
    public static async Task<Dictionary<int, CertificateFees>> FeesPaidAsync(HrmsDbContext db, IReadOnlyCollection<int> studentIds, FeePeriod period)
    {
        var rows = await db.FeePayments.AsNoTracking().Where(p => studentIds.Contains(p.Invoice.StudentId) && p.Invoice.Status != FeeInvoice.Void
                && p.Invoice.Category != FeeCategory.Deposit && p.Invoice.Category != FeeCategory.Library && p.Invoice.Category != FeeCategory.Store)
            .Select(p => new { p.Invoice.StudentId, p.Invoice.Category, p.Invoice.Title, p.Invoice.Year, p.Invoice.Month, p.Invoice.StudentFeePlanId, p.Invoice.TermNo, p.Amount, p.PaidOn, p.ReceiptNo, p.FeeReceiptId }).ToListAsync();
        if (period.AcademicYearId is { } yearId)
        {
            // Term fees belong to the plan's year, monthly invoices to the year their month is in
            var plans = (await db.StudentFeePlans.AsNoTracking().Where(p => studentIds.Contains(p.StudentId) && p.AcademicYearId == yearId).Select(p => p.Id).ToListAsync()).ToHashSet();
            int first = period.From.Year * 12 + period.From.Month, last = period.To.Year * 12 + period.To.Month;
            rows = rows.Where(r => r.StudentFeePlanId is { } plan ? plans.Contains(plan) : r.Year * 12 + r.Month >= first && r.Year * 12 + r.Month <= last).ToList();
        }
        else rows = rows.Where(r => r.PaidOn.Date >= period.From && r.PaidOn.Date <= period.To).ToList();

        var receiptIds = rows.Where(r => r.FeeReceiptId != null).Select(r => r.FeeReceiptId!.Value).Distinct().ToList();
        var receipts = await db.FeeReceipts.AsNoTracking().Where(r => receiptIds.Contains(r.Id)).Select(r => new { r.Id, r.ReceiptNo, r.FamilyReceiptNo }).ToDictionaryAsync(r => r.Id);
        var families = receipts.Values.Select(r => r.FamilyReceiptNo).OfType<string>().Distinct().ToList();
        var test = await db.OnlinePayments.AsNoTracking().Where(o => o.TestMode
                && ((o.FeeReceiptId != null && receiptIds.Contains(o.FeeReceiptId.Value)) || (o.FamilyReceiptNo != null && families.Contains(o.FamilyReceiptNo))))
            .Select(o => new { o.FeeReceiptId, o.FamilyReceiptNo }).ToListAsync();
        bool IsTest(int? id) => id is { } i && receipts.TryGetValue(i, out var r) && test.Any(t => t.FeeReceiptId == i || (t.FamilyReceiptNo != null && t.FamilyReceiptNo == r.FamilyReceiptNo));

        string ReceiptOf(int? id, string no) => id is { } i && receipts.TryGetValue(i, out var rc) ? rc.ReceiptNo : no;
        // "Tuition fee — Term 1 (2026-27)" → "Term 1 (2026-27)"; monthly fees go by their month
        static string PartOf(int? term, string? title, bool monthly, int year, int month) =>
            term is { } t ? title?.Split(" — ", 2) is [_, var name] ? name : $"Term {t}"
            : monthly ? new DateTime(year, month, 1).ToString("MMM yyyy", System.Globalization.CultureInfo.InvariantCulture) : "";
        static int Order(string name) => name == "Tuition fee" ? 0 : name == "Transport fee" ? 1 : 2;

        return rows.Where(r => !IsTest(r.FeeReceiptId)).GroupBy(r => r.StudentId).Select(g => (Id: g.Key, Fees: new CertificateFees(period.Name,
            g.GroupBy(r => FeeCategory.Label(new FeeInvoice { Category = r.Category, Title = r.Title })).Select(k => new CertificateFeeLine(k.Key, k.Sum(r => r.Amount)))
                .OrderBy(l => Order(l.Name)).ThenBy(l => l.Name).ToList(),
            g.OrderBy(r => r.PaidOn).Select(r => ReceiptOf(r.FeeReceiptId, r.ReceiptNo)).Distinct().ToList())
            {
                Parts = g.OrderBy(r => r.Year * 12 + r.Month).ThenBy(r => r.TermNo)
                    .GroupBy(r => (Name: FeeCategory.Label(new FeeInvoice { Category = r.Category, Title = r.Title }), Part: PartOf(r.TermNo, r.Title, r.Category == null, r.Year, r.Month)))
                    .Select(k => new FeePart(k.Key.Name, k.Key.Part, k.Sum(r => r.Amount), k.Select(r => ReceiptOf(r.FeeReceiptId, r.ReceiptNo)).Distinct().ToList()))
                    .Where(p => p.Amount > 0).OrderBy(p => Order(p.Name)).ThenBy(p => p.Name).ToList()
            }))
            .Where(x => x.Fees.Total > 0).ToDictionary(x => x.Id, x => x.Fees);
    }

    /// <summary>Fees still unpaid per child (children who owe nothing aren't in it).</summary>
    public static async Task<Dictionary<int, decimal>> FeesDueAsync(HrmsDbContext db, IReadOnlyCollection<int> studentIds) =>
        await db.FeeInvoices.AsNoTracking()
            .Where(i => studentIds.Contains(i.StudentId) && (i.Status == FeeInvoice.Unpaid || i.Status == FeeInvoice.Partial))
            .GroupBy(i => i.StudentId).Select(g => new { g.Key, Due = g.Sum(i => i.Total - i.AmountPaid) })
            .Where(x => x.Due > 0).ToDictionaryAsync(x => x.Key, x => x.Due);
}
