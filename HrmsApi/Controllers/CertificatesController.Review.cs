using System.Globalization;
using HrmsApi.Models;
using HrmsApi.Services;
using Microsoft.AspNetCore.Mvc;

namespace HrmsApi.Controllers;

/// <summary>
/// "Check and edit": the same requests that give certificates, with Mode "draft" (what each one will say, to change) or
/// "preview" (the page as it will print, marked DRAFT). Nothing is saved and no number is used until Mode is empty.
/// </summary>
public partial class CertificatesController
{
    private const string Draft = "draft", Preview = "preview";

    private IActionResult DraftOf(CertificateKind kind, CertificateRequest req, List<IssuedCertificate> certs, List<CertificateDetails> details, List<CertificateFees?> all, Dictionary<int, List<string>> missing)
    {
        var date = certs[0].IssueDate;
        string? feesOf = details[0].Fees?.Period;
        return Ok(new
        {
            first = certs[0].Number,
            // The text for all, with fields; students who left have their own wording
            template = req.Common ?? (kind.IsOwn ? kind.Body : CertificateTexts.Template(kind.Type, true, feesOf, date)),
            templateLeft = kind.IsOwn ? null : req.CommonLeft ?? CertificateTexts.Template(kind.Type, false, feesOf, date),
            fields = CertificateTexts.Fields(kind),
            rows = certs.Select((c, i) =>
            {
                var (d, p) = (details[i], details[i].Print!);
                return new
                {
                    c.StudentId, name = d.FullName, className = d.ClassName, c.Number, active = d.IsActive,
                    text = p, hasTable = d.Years.Count > 0, missing = missing.GetValueOrDefault(c.StudentId) ?? new(),
                    fees = all[i]?.Parts.Select(f => new { f.Key, name = f.Part.Length == 0 ? f.Name : $"{f.Name}: {f.Part}", f.Amount }),
                    removed = d.RemovedFees ?? new()
                };
            })
        });
    }

    private IActionResult DraftOf(List<TransferCertificate> tcs, List<CertificateChild> children) => Ok(new
    {
        first = tcs[0].TcNo,
        rows = tcs.Select((t, i) => new
        {
            t.StudentId, name = children[i].Student.FullName, className = children[i].Class?.Name, number = t.TcNo, active = children[i].Student.IsActive,
            lines = CertificateDetails.Read(t.Details)!.TcLines!.Select((l, n) => new { l.Label, l.Value, date = n is CertificatesPdf.LineLeaving or CertificatesPdf.LineIssued })
        })
    });

    private async Task<IActionResult> PreviewOf(List<TransferCertificate> tcs) =>
        File(CertificatesPdf.TransferCertificates(await _settings.GetAsync(), tcs.Select(t => (t, CertificateDetails.Read(t.Details)!.ToChild(), CertificateDetails.Read(t.Details)!.TcLines)).ToList(), "DRAFT"), "application/pdf");

    /// <summary>The TC lines as the office changed them, back into the TC's own fields (dates, reason…); the message when one can't be used.</summary>
    private static string? ApplyLines(TcRequest req, List<string?> lines)
    {
        if (lines.Count != CertificatesPdf.TcLineCount) return "The form has changed. Close it and open it again.";
        if (lines.Any(l => l?.Length > 300)) return "Each line can be at most 300 letters.";
        string? problem = null;
        string? Text(int i, int max, string what)
        {
            var v = T(lines[i]);
            if (v?.Length > max) problem ??= $"{what} can be at most {max} letters.";
            return v;
        }
        DateTime? Date(int i) => DateTime.TryParseExact(T(lines[i]), "dd-MM-yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;
        req.LeavingDate = Date(CertificatesPdf.LineLeaving);
        req.IssueDate = Date(CertificatesPdf.LineIssued);
        req.ClassAtLeaving = Text(CertificatesPdf.LineClass, 100, "The class")?.Split(" (")[0];
        if (req.ClassAtLeaving?.Length > 50) problem ??= "The class can be at most 50 letters.";
        req.Promotion = Text(CertificatesPdf.LinePromotion, 100, "Promotion");
        req.FeesPaid = lines[CertificatesPdf.LineFees]?.TrimStart().StartsWith("Yes", StringComparison.OrdinalIgnoreCase) == true;
        req.Concession = Text(CertificatesPdf.LineConcession, 100, "Scholarship or concession");
        req.Reason = Text(CertificatesPdf.LineReason, 200, "The reason");
        req.Conduct = Text(CertificatesPdf.LineConduct, 60, "The conduct");
        req.Remarks = Text(CertificatesPdf.LineRemarks, 300, "The remarks");
        return problem;
    }
}
