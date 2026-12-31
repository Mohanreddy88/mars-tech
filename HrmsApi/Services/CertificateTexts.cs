using System.ComponentModel.DataAnnotations;
using System.Text;
using System.Text.RegularExpressions;
using HrmsApi.Models;

namespace HrmsApi.Services;

/// <summary>
/// What a certificate (not a TC) says, as the office finalized it: words between *stars* print bold, each line is a paragraph.
/// The table under the text (years of study, fees) can be left out only for the bonafide; the receipt numbers for the fees.
/// </summary>
public sealed record CertificateText
{
    [StringLength(80)]   public string? Title        { get; init; }
    [StringLength(3000)] public string? Text         { get; init; }
    /// <summary>Under the table: the purpose.</summary>
    [StringLength(600)]  public string? After        { get; init; }
    public bool ShowTable    { get; init; } = true;
    public bool ShowReceipts { get; init; } = true;
}

/// <summary>One numbered line of a TC as printed.</summary>
public sealed record TcLine(string Label, string Value);

/// <summary>The texts certificates start with, before the office changes them.</summary>
public static partial class CertificateTexts
{
    [GeneratedRegex(@"\*([^*\n]+)\*")] private static partial Regex Bold();
    [GeneratedRegex(@"\[([^\[\]]{1,40})\]")] private static partial Regex Field();

    private const string DobWords = "Date of birth in words", Joined = "Joined on", Left = "Left on", ConductField = "Conduct";
    private const string Gap = "______";

    /// <summary>Fields the text for all can use, besides the boxes of an own certificate.</summary>
    public static IEnumerable<string> Fields(CertificateKind k) =>
        k.IsOwn ? CertificateWording.Known.Concat(CertificateWording.Blanks(k.Body))
                : CertificateWording.Known.Concat(new[] { DobWords, Joined, Left }).Concat(k.Type == IssuedCertificate.Conduct ? new[] { ConductField } : Array.Empty<string>());

    public static string Title(string type) => type switch
    {
        IssuedCertificate.Conduct => "CONDUCT CERTIFICATE", IssuedCertificate.FeePaid => "FEE PAID CERTIFICATE",
        IssuedCertificate.BirthDate => "DATE OF BIRTH CERTIFICATE", _ => "BONAFIDE & STUDY CERTIFICATE"
    };

    /// <summary>The wording of a certificate that comes with the app, with fields; parts without details on record can be left out.</summary>
    public static string Template(string type, bool active, string? feesOf, DateTime date, bool parent = true, bool dob = true, bool joined = true, bool left = true)
    {
        var student = type == IssuedCertificate.Bonafide ? "bonafide student" : "student";
        var text = new StringBuilder("This is to certify that [Student]").Append(parent ? ", [Son/daughter of], " : " ");
        text.Append(active ? $"is a {student} of this school, studying in [Class] during the academic year [Year]."
            : $"was a {student} of this school{(joined ? " from [Joined on]" : "")}{(left ? $" {(joined ? "to" : "until")} [Left on]" : "")}.");
        switch (type)
        {
            case IssuedCertificate.Conduct:
                if (active && joined) text.Append(" The student joined the school on [Joined on].");
                text.Append($"\n[His/her] conduct and character during this period {(active ? "have been" : "were")} [Conduct], to the best of our knowledge.");
                break;
            case IssuedCertificate.BirthDate:
                text.Append("\n[His/her] date of birth, as recorded in the school admission register, is:");
                break;
            case IssuedCertificate.FeePaid:
                text.Append($" The following fees were received by the school {(feesOf?.StartsWith("financial") == true ? "in" : "for")} the {feesOf}, as per our receipts up to {date:dd-MM-yyyy}.");
                break;
            default:
                if (dob) text.Append(" [His/her] date of birth as per the school admission register is [Date of birth] ([Date of birth in words]).");
                text.Append(" To the best of our knowledge, the student's conduct is good.");
                break;
        }
        return text.ToString();
    }

    /// <summary>What the fields say for this child.</summary>
    public static Dictionary<string, string?> Values(CertificateDetails d, string year, string school, DateTime date)
    {
        var v = CertificateWording.KnownValues(d, year, school, date);
        if (d.Own != null) foreach (var (name, value) in d.Own.Values) v.TryAdd(name, value);
        else
        {
            v[DobWords] = d.DateOfBirth is { } b ? IndiaSchool.DateInWords(b) : null;
            v[Joined] = d.JoinedOn?.ToString("dd-MM-yyyy");
            v[Left] = d.LeftOn?.ToString("dd-MM-yyyy");
            if (d.Conduct != null) v[ConductField] = d.Conduct.ToUpperInvariant();
        }
        return v;
    }

    /// <summary>The text a certificate starts with (also for the ones given before texts could be changed).</summary>
    public static CertificateText Default(IssuedCertificate cert, CertificateDetails d, string school)
    {
        var after = string.IsNullOrWhiteSpace(cert.Purpose) ? null : $"This certificate is issued on request for the purpose of *{cert.Purpose.Trim().Replace("*", "")}*.";
        if (d.Own != null) return new() { Title = d.Own.Title, Text = Join(d.Own.Pieces()), After = after };
        var template = Template(cert.Type, d.IsActive, d.Fees?.Period, cert.IssueDate, (d.Father ?? d.Mother) != null, d.DateOfBirth != null, d.JoinedOn != null, d.LeftOn != null);
        return new() { Title = Title(cert.Type), Text = Fill(template, Values(d, cert.YearName, school, cert.IssueDate)).Text, After = after };
    }

    /// <summary>
    /// The text with the child's own details in it (bold), and the fields with nothing on record: ", [Father]," is left out,
    /// anything else becomes a line to write on.
    /// </summary>
    public static (string Text, List<string> Missing) Fill(string template, IReadOnlyDictionary<string, string?> values)
    {
        var missing = new List<string>();
        var v = new Dictionary<string, string?>(values, StringComparer.OrdinalIgnoreCase);
        foreach (var name in Field().Matches(template).Select(m => m.Groups[1].Value.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList())
        {
            if (!string.IsNullOrWhiteSpace(v.GetValueOrDefault(name))) continue;
            missing.Add(name);
            template = Regex.Replace(template, $@",\s*\*?\[\s*{Regex.Escape(name)}\s*\]\*?(?=\s*[,.])", "", RegexOptions.IgnoreCase);
            v[name] = Gap;
        }
        return (Join(CertificateWording.Pieces(template, v)), missing);
    }

    /// <summary>Fields of a text for all that don't exist, e.g. a spelling mistake.</summary>
    public static List<string> Unknown(string template, IEnumerable<string> fields) =>
        Field().Matches(template).Select(m => m.Groups[1].Value.Trim()).Where(n => !fields.Contains(n, StringComparer.OrdinalIgnoreCase)).Distinct().ToList();

    /// <summary>Pieces as text with *stars* around the bold ones; what is already between stars gets no second pair.</summary>
    private static string Join(IEnumerable<(string Text, bool Bold)> pieces)
    {
        var s = new StringBuilder();
        var stars = 0;
        foreach (var (text, bold) in pieces)
        {
            if (!bold || stars % 2 == 1) { s.Append(text); stars += text.Count(c => c == '*'); continue; }
            var plain = text.Replace("*", "");
            if (stars > 0 && s[^1] == '*') { s.Length--; s.Append(plain).Append('*'); }   // right after another bold piece: one pair for both
            else { s.Append('*').Append(plain).Append('*'); stars += 2; }
        }
        return s.ToString();
    }

    /// <summary>The text in pieces to print; a single star is just a star.</summary>
    public static IEnumerable<(string Text, bool Bold)> Pieces(string text)
    {
        var at = 0;
        foreach (Match m in Bold().Matches(text))
        {
            if (m.Index > at) yield return (text[at..m.Index], false);
            yield return (m.Groups[1].Value, true);
            at = m.Index + m.Length;
        }
        if (at < text.Length) yield return (text[at..], false);
    }
}
