using System.ComponentModel.DataAnnotations;
using HrmsApi.Models;
using HrmsApi.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace HrmsApi.Controllers;

/// <summary>Certificates → Types and numbers: the school's own certificates (wording with fields) and the number style of every kind. Changed by the head office.</summary>
public partial class CertificatesController
{
    /// <summary>GET /api/school/certificates/kinds — every kind besides the TC, with its next number and the boxes to fill in.</summary>
    [HttpGet("kinds")]
    public async Task<IActionResult> Kinds()
    {
        var year = (await YearAsync()).Name;
        var used = (await _db.IssuedCertificates.IgnoreQueryFilters().Select(c => c.Type).Distinct().ToListAsync()).ToHashSet();
        var list = new List<object>();
        foreach (var k in await CertificateWording.KindsAsync(_db))
        {
            var next = await CertificateWording.NextSeqAsync(_db, k, year);
            list.Add(new
            {
                k.Type, k.Name, k.IsOwn, k.IsActive, k.Title, k.Body, k.Landscape, k.SignLeft, blanks = CertificateWording.Blanks(k.Body),
                k.NumberPattern, k.Digits, nextNo = next, nextNumber = CertificateWording.Number(k, year, next), used = used.Contains(k.Type)
            });
        }
        return Ok(new { year, fields = CertificateWording.Known, kinds = list });
    }

    /// <summary>POST /api/school/certificates/kinds — adds a certificate of the school's own.</summary>
    [HttpPost("kinds")]
    [HeadOfficeOnly]   // shared by every branch
    public async Task<IActionResult> AddKind([FromBody] CertificateKindRequest req)
    {
        var no = (await _db.CertificateKinds.Select(k => k.Type).ToListAsync())
            .Select(t => t.StartsWith(CertificateKind.OwnPrefix) && int.TryParse(t[CertificateKind.OwnPrefix.Length..], out var n) ? n : 0).DefaultIfEmpty(0).Max() + 1;
        var kind = new CertificateKind { Type = $"{CertificateKind.OwnPrefix}{no}" };
        if (await FillAsync(kind, req) is { } p) return BadRequest(new { message = p.Message, field = p.Field });
        _db.CertificateKinds.Add(kind);
        await _db.SaveChangesAsync();
        await Audit("Created", "CertificateKind", kind.Type, $"Added the certificate \"{kind.Name}\"");
        return Ok(new { kind.Type });
    }

    /// <summary>PUT /api/school/certificates/kinds/{type} — wording (own certificates) and number style. Certificates already given stay as they are.</summary>
    [HttpPut("kinds/{type}")]
    [HeadOfficeOnly]
    public async Task<IActionResult> SaveKind(string type, [FromBody] CertificateKindRequest req)
    {
        var kind = await _db.CertificateKinds.FirstOrDefaultAsync(k => k.Type == type);
        if (kind == null)
        {
            kind = (await CertificateWording.KindsAsync(_db)).FirstOrDefault(k => k.Type == type) ?? throw new KeyNotFoundException("Certificate type not found.");
            _db.CertificateKinds.Add(kind);   // one that comes with the app, changed for the first time
        }
        if (await FillAsync(kind, req) is { } p) return BadRequest(new { message = p.Message, field = p.Field });
        await _db.SaveChangesAsync();
        await Audit("Updated", "CertificateKind", kind.Type, $"Changed the certificate \"{kind.Name}\" (numbers {kind.NumberPattern})");
        return Ok(new { kind.Type });
    }

    /// <summary>DELETE /api/school/certificates/kinds/{type} — an own certificate never given; a used one is switched off instead.</summary>
    [HttpDelete("kinds/{type}")]
    [HeadOfficeOnly]
    public async Task<IActionResult> DeleteKind(string type)
    {
        var kind = await _db.CertificateKinds.FirstOrDefaultAsync(k => k.Type == type);
        if (kind is not { IsOwn: true }) throw new KeyNotFoundException("Certificate type not found.");
        if (await _db.IssuedCertificates.IgnoreQueryFilters().AnyAsync(c => c.Type == type))
            return BadRequest(new { message = $"\"{kind.Name}\" was already given to students. Switch it off instead, so the register is kept." });
        _db.CertificateKinds.Remove(kind);
        await _db.SaveChangesAsync();
        await Audit("Deleted", "CertificateKind", type, $"Deleted the certificate \"{kind.Name}\"");
        return NoContent();
    }

    /// <summary>POST /api/school/certificates/kinds/preview — how an own certificate will look, with a made-up student. Nothing is saved.</summary>
    [HttpPost("kinds/preview")]
    public async Task<IActionResult> PreviewKind([FromBody] CertificateKindRequest req)
    {
        var kind = new CertificateKind { Type = CertificateKind.OwnPrefix };
        if (WordingProblem(kind, req) is { } p) return BadRequest(new { message = p.Message, field = p.Field });
        var company = await _settings.GetAsync();
        var year = (await YearAsync()).Name;
        var pattern = T(req.NumberPattern);
        kind.NumberPattern = pattern != null && CertificateWording.PatternProblem(pattern) == null ? pattern : "CERT/[YEAR]/[NO]";
        kind.Digits = Math.Clamp(req.Digits, 1, 5);
        var sample = new CertificateDetails
        {
            FullName = "Lasya Reddy", Gender = "Girl", AdmissionNo = "1001", IsActive = true, Father = "Ravi Reddy", Mother = "Sunitha Reddy", ClassName = "6th-B", DateOfBirth = new DateTime(2014, 6, 15)
        };
        var values = CertificateWording.KnownValues(sample, year, company.NameForDocuments, SchoolClock.Today);
        foreach (var b in CertificateWording.Blanks(kind.Body)) values[b] = $"({b})";
        var cert = new IssuedCertificate { Type = kind.Type, YearName = year, Number = CertificateWording.Number(kind, year, 1), IssueDate = SchoolClock.Today };
        return File(CertificatesPdf.Others(company, new[] { (cert, sample with { Own = OwnCertificate.Of(kind, values) }) }, duplicate: false), "application/pdf", "Certificate-preview.pdf");
    }

    /// <summary>The wording from the request, checked; null when it is fine.</summary>
    private static (string Message, string Field)? WordingProblem(CertificateKind kind, CertificateKindRequest req)
    {
        if (T(req.Title) is not { } title) return ("Enter the heading printed on the certificate.", "title");
        if (T(req.Body) is not { } body) return ("Enter the wording of the certificate.", "body");
        if (!body.Contains("[Student]", StringComparison.OrdinalIgnoreCase)) return ("The wording needs [Student]: the student's name.", "body");
        if (CertificateWording.Blanks(body) is { Count: > CertificateWording.MaxBlanks } many) return ($"At most {CertificateWording.MaxBlanks} boxes to fill in; this wording has {many.Count}.", "body");
        (kind.Title, kind.Body, kind.Landscape, kind.SignLeft) = (title, body.Replace("\r\n", "\n"), req.Landscape, T(req.SignLeft));
        return null;
    }

    private async Task<(string Message, string Field)?> FillAsync(CertificateKind kind, CertificateKindRequest req)
    {
        var all = await CertificateWording.KindsAsync(_db);
        if (kind.IsOwn)
        {
            if (T(req.Name) is not { } name) return ("Enter the name of the certificate.", "name");
            if (name.Equals(Tc, StringComparison.OrdinalIgnoreCase) || name.Equals("Transfer Certificate", StringComparison.OrdinalIgnoreCase)
                || all.Any(k => k.Type != kind.Type && k.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
                return ($"There is already a certificate called \"{name}\".", "name");
            if (WordingProblem(kind, req) is { } wording) return wording;
            (kind.Name, kind.IsActive) = (name, req.IsActive);
        }
        if (T(req.NumberPattern) is not { } pattern) return ("Enter the number style.", "numberPattern");
        if (CertificateWording.PatternProblem(pattern) is { } problem) return (problem, "numberPattern");
        // Two kinds with the same style would give the same number twice ([YY] and [YEAR] count as the same)
        static string Same(string p) => p.Replace("[YY]", "[YEAR]").ToUpperInvariant();
        if (all.FirstOrDefault(k => k.Type != kind.Type && Same(k.NumberPattern) == Same(pattern)) is { } other)
            return ($"\"{other.Name}\" already uses this number style. Change a letter, so no number is given twice.", "numberPattern");
        if (req.Digits is < 1 or > 5) return ("Choose 1 to 5 digits.", "digits");
        (kind.NumberPattern, kind.Digits) = (pattern, req.Digits);

        var year = (await YearAsync()).Name;
        if (req.NextNo is { } wanted)
        {
            var last = await _db.IssuedCertificates.IgnoreQueryFilters().Where(c => c.Type == kind.Type && c.YearName == year).MaxAsync(c => (int?)c.Seq) ?? 0;
            if (wanted <= last) return ($"Numbers up to {last} are already used this year. The next one can be {last + 1} or higher.", "nextNo");
            if (wanted > 99999) return ("The next number is too high.", "nextNo");
            (kind.StartYear, kind.StartNo) = wanted == last + 1 ? (null, null) : (year, (int?)wanted);
        }
        // A style another kind had before: its numbers are on certificates already
        var first = CertificateWording.Number(kind, year, await CertificateWording.NextSeqAsync(_db, kind, year));
        if (await _db.IssuedCertificates.IgnoreQueryFilters().AnyAsync(c => c.Number == first && c.Type != kind.Type))
            return ($"Number {first} is already on another certificate. Change a letter in the number style.", "numberPattern");
        return null;
    }
}

public class CertificateKindRequest
{
    [StringLength(60)]  public string? Name { get; set; }
    [StringLength(80)]  public string? Title { get; set; }
    [StringLength(800)] public string? Body { get; set; }
    public bool Landscape { get; set; }
    /// <summary>A second signature on the left, e.g. "Sports teacher".</summary>
    [StringLength(40)]  public string? SignLeft { get; set; }
    public bool IsActive { get; set; } = true;
    [StringLength(30)]  public string? NumberPattern { get; set; }
    public int Digits { get; set; } = 3;
    /// <summary>This year's next number, when some were given on paper before.</summary>
    public int? NextNo { get; set; }
}
