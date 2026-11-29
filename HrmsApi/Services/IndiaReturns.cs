using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using ClosedXML.Excel;
using HrmsApi.Data;
using HrmsApi.Models;
using Microsoft.EntityFrameworkCore;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace HrmsApi.Services;

/// <summary>One employee's line in the PF ECR (amounts in whole rupees).</summary>
public sealed record PfReturnRow(int EmployeeId, string EmployeeCode, string Name, string? Uan, string Status,
    decimal GrossWages, decimal EpfWages, decimal EpsWages, decimal EdliWages,
    decimal EpfEmployee, decimal EpsEmployer, decimal EpfEmployerDiff, int NcpDays);

/// <summary>One employee's line in the ESI monthly contribution sheet.</summary>
public sealed record EsiReturnRow(int EmployeeId, string EmployeeCode, string Name, string? IpNumber, string Status,
    int DaysPaid, decimal Wages, decimal EmployeeShare, decimal EmployerShare, int ReasonCode, string? Reason);

/// <summary>One employee's professional tax for the month.</summary>
public sealed record PtReturnRow(int EmployeeId, string EmployeeCode, string Name, string Status, decimal Gross, decimal Pt);

/// <summary>Employees per professional tax slab.</summary>
public sealed record PtSlabSummary(string Range, decimal Rate, int Employees, decimal Gross, decimal Total);

public sealed record IndiaMonthReturns(int Month, int Year, string State,
    List<PfReturnRow> Pf, List<EsiReturnRow> Esi, List<PtReturnRow> Pt, List<PtSlabSummary> PtSlabs,
    int PayrollCount, int NotApprovedCount, List<string> Warnings);

/// <summary>
/// India monthly statutory returns from the saved payrolls (StatutoryCountry "IN"; rejected ones left out):
/// the PF ECR text file for the EPFO portal, the ESI monthly contribution sheet for the ESIC portal and a
/// professional tax summary. Nothing is recalculated: the figures are the ones on each payroll
/// (EpfAmount = PF, SocsoAmount = ESI, EisAmount = PT — see Payroll).
/// </summary>
public static class IndiaReturns
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>ESIC reason codes for an employee with no wages this month.</summary>
    public const int ReasonNone = 0, ReasonOnLeave = 1, ReasonOutOfCoverage = 4;

    private static decimal R(decimal v) => Math.Round(v, 0, MidpointRounding.AwayFromZero);

    public static async Task<IndiaMonthReturns> BuildAsync(HrmsDbContext db, int month, int year)
    {
        var payrolls = await db.Payrolls.AsNoTracking()
            .Include(p => p.Employee)
            .Where(p => p.Month == month && p.Year == year && p.Status != "Rejected"
                        && p.StatutoryCountry == Countries.IndiaCode)
            .OrderBy(p => p.Employee.EmployeeCode).ThenBy(p => p.Employee.Name)
            .ToListAsync();

        var rates = await IndiaPayroll.RatesForMonthAsync(db, month, year);
        var ceiling = rates.PfWageCeiling > 0 ? rates.PfWageCeiling : 15000;
        var daysInMonth = DateTime.DaysInMonth(year, month);

        var pf = new List<PfReturnRow>();
        var esi = new List<EsiReturnRow>();
        var pt = new List<PtReturnRow>();

        foreach (var p in payrolls)
        {
            var e = p.Employee;
            var gross = R(Math.Max(0, p.GrossIncome - (p.LopDeduction ?? 0)));
            var unpaid = p.UnpaidLeaveDays ?? 0;

            // PF: members only (PfWages is null for employees outside PF)
            if (p.PfWages is { } pfWages)
            {
                var eps = R(p.EpsEmployerAmount ?? 0);
                pf.Add(new PfReturnRow(e.Id, e.EmployeeCode, e.Name, e.Uan, p.Status,
                    gross, R(pfWages), R(p.EpsWages ?? 0), R(Math.Min(pfWages, ceiling)),
                    R(p.EpfAmount), eps, Math.Max(0, R(p.EpfEmployerAmount) - eps), unpaid));
            }

            // ESI: covered this month, or holds an IP number (reported with 0 days and a reason)
            if (p.EsiWages != null || !string.IsNullOrWhiteSpace(e.EsiNumber))
            {
                var paidDays = Math.Max(0, (p.IsProrated && p.ProratedDays is { } pd ? pd : daysInMonth) - unpaid);
                if (p.EsiWages is { } esiWages && esiWages > 0)
                    esi.Add(new EsiReturnRow(e.Id, e.EmployeeCode, e.Name, e.EsiNumber, p.Status,
                        paidDays, R(esiWages), p.SocsoAmount, p.SocsoEmployerAmount, ReasonNone, null));
                else
                {
                    var onLeave = gross <= 0;
                    esi.Add(new EsiReturnRow(e.Id, e.EmployeeCode, e.Name, e.EsiNumber, p.Status,
                        0, 0, 0, 0, onLeave ? ReasonOnLeave : ReasonOutOfCoverage,
                        onLeave ? "On leave (no wages)" : "Out of coverage (wages above the ESI limit)"));
                }
            }

            pt.Add(new PtReturnRow(e.Id, e.EmployeeCode, e.Name, p.Status, gross, p.EisAmount));
        }

        // PT slabs from the month's rate set; each employee in the slab their gross falls in
        var slabs = rates.GetPtSlabs().OrderBy(s => s.UpTo ?? decimal.MaxValue).ToList();
        var slabSummary = new List<PtSlabSummary>();
        decimal lower = 0;
        foreach (var s in slabs)
        {
            var upper = s.UpTo;
            var inSlab = pt.Where(r => r.Gross > lower && (upper == null || r.Gross <= upper)
                                       || (lower == 0 && r.Gross <= 0)).ToList();
            var range = upper == null ? $"Above Rs. {lower:#,##0}"
                      : lower == 0 ? $"Up to Rs. {upper:#,##0}"
                      : $"Rs. {lower + 1:#,##0} – {upper:#,##0}";
            slabSummary.Add(new PtSlabSummary(range, s.Amount, inSlab.Count, inSlab.Sum(r => r.Gross), inSlab.Sum(r => r.Pt)));
            lower = upper ?? lower;
        }

        var warnings = new List<string>();
        var notApproved = payrolls.Count(p => p.Status is not ("Approved" or "Processed"));
        if (notApproved > 0)
            warnings.Add($"{notApproved} payroll(s) for this month are not approved yet — figures may still change.");
        var noUan = pf.Where(r => Digits(r.Uan)?.Length != 12).Select(r => r.Name).ToList();
        if (noUan.Count > 0)
            warnings.Add($"No UAN for {string.Join(", ", noUan)} — left out of the ECR file. Add the UAN on the employee and download again.");
        var noIp = esi.Where(r => Digits(r.IpNumber)?.Length is not (10 or 17)).Select(r => r.Name).ToList();
        if (noIp.Count > 0)
            warnings.Add($"No ESI IP number for {string.Join(", ", noIp)} — register them on the ESIC portal and add the number on the employee.");
        if (payrolls.Count > 0 && pt.Sum(r => r.Pt) != slabSummary.Sum(s => s.Total))
            warnings.Add("Some professional tax amounts don't match the current slabs (rates changed after the payroll was generated?).");

        return new IndiaMonthReturns(month, year, rates.PtState, pf, esi, pt, slabSummary,
            payrolls.Count, notApproved, warnings);
    }

    private static string? Digits(string? v) =>
        string.IsNullOrWhiteSpace(v) ? null : new string(v.Where(char.IsDigit).ToArray());

    /// <summary>EPFO wants the name in capitals, letters, spaces and dots only.</summary>
    private static string EcrName(string name) =>
        Regex.Replace(Regex.Replace(name.ToUpperInvariant(), "[^A-Z .]", " "), @"\s+", " ").Trim();

    private static string I(decimal v) => R(v).ToString("0", Inv);

    // ── PF ECR (EPFO Unified Portal, ECR 2.0 text file) ───────────────

    /// <summary>
    /// One line per member with a UAN, fields separated by "#~#": UAN, name, gross wages, EPF wages,
    /// EPS wages, EDLI wages, EPF (employee) contribution, EPS contribution, EPF–EPS difference
    /// (employer), NCP days, refund of advances.
    /// </summary>
    public static byte[] PfEcrText(IndiaMonthReturns r)
    {
        var sb = new StringBuilder();
        foreach (var x in r.Pf.Where(x => Digits(x.Uan)?.Length == 12))
        {
            sb.Append(string.Join("#~#",
                Digits(x.Uan), EcrName(x.Name), I(x.GrossWages), I(x.EpfWages), I(x.EpsWages), I(x.EdliWages),
                I(x.EpfEmployee), I(x.EpsEmployer), I(x.EpfEmployerDiff), x.NcpDays.ToString(Inv), "0"));
            sb.Append("\r\n");
        }
        return new UTF8Encoding(false).GetBytes(sb.ToString());
    }

    // ── ESI (ESIC portal: monthly contribution upload) ────────────────

    /// <summary>
    /// The ESIC upload layout: IP number, IP name, days paid, total monthly wages, reason code for zero
    /// working days, last working day. Sheet 2 has the shares for the office's own records.
    /// </summary>
    public static byte[] EsiExcel(IndiaMonthReturns r, CompanySettings company)
    {
        using var wb = new XLWorkbook();
        var ws = wb.AddWorksheet("Sheet1");
        string[] head = { "IP Number (10 Digits)", "IP Name (Only alphabets and space)",
            "No of Days for which wages paid/payable during the month", "Total Monthly Wages",
            "Reason Code for Zero workings days(numeric only; provide 0 for all other reasons- Click on the link for reference)",
            "Last Working Day (Format DD/MM/YYYY or DD-MM-YYYY)" };
        for (var i = 0; i < head.Length; i++) ws.Cell(1, i + 1).Value = head[i];
        ws.Row(1).Style.Font.Bold = true;

        var row = 2;
        foreach (var x in r.Esi)
        {
            ws.Cell(row, 1).Value = Digits(x.IpNumber) ?? "";
            ws.Cell(row, 1).Style.NumberFormat.Format = "@";
            ws.Cell(row, 2).Value = Regex.Replace(Regex.Replace(x.Name, "[^A-Za-z ]", " "), @"\s+", " ").Trim();
            ws.Cell(row, 3).Value = x.DaysPaid;
            ws.Cell(row, 4).Value = R(x.Wages);
            ws.Cell(row, 5).Value = x.ReasonCode;
            ws.Cell(row, 6).Value = "";
            row++;
        }
        ws.Columns().AdjustToContents(8, 40);

        var s2 = wb.AddWorksheet("Contribution");
        s2.Cell(1, 1).Value = $"{company.NameForDocuments} — ESI contribution {MonthName(r)}";
        s2.Cell(1, 1).Style.Font.Bold = true;
        string[] h2 = { "Code", "Name", "IP number", "Days paid", "Wages", "Employee share", "Employer share", "Total", "Note", "Payroll status" };
        for (var i = 0; i < h2.Length; i++) s2.Cell(3, i + 1).Value = h2[i];
        s2.Row(3).Style.Font.Bold = true;
        row = 4;
        foreach (var x in r.Esi)
        {
            s2.Cell(row, 1).Value = x.EmployeeCode;
            s2.Cell(row, 2).Value = x.Name;
            s2.Cell(row, 3).Value = x.IpNumber ?? "";
            s2.Cell(row, 3).Style.NumberFormat.Format = "@";
            s2.Cell(row, 4).Value = x.DaysPaid;
            s2.Cell(row, 5).Value = x.Wages;
            s2.Cell(row, 6).Value = x.EmployeeShare;
            s2.Cell(row, 7).Value = x.EmployerShare;
            s2.Cell(row, 8).Value = x.EmployeeShare + x.EmployerShare;
            s2.Cell(row, 9).Value = x.Reason ?? "";
            s2.Cell(row, 10).Value = x.Status;
            row++;
        }
        s2.Cell(row, 2).Value = "Total";
        s2.Cell(row, 5).Value = r.Esi.Sum(x => x.Wages);
        s2.Cell(row, 6).Value = r.Esi.Sum(x => x.EmployeeShare);
        s2.Cell(row, 7).Value = r.Esi.Sum(x => x.EmployerShare);
        s2.Cell(row, 8).Value = r.Esi.Sum(x => x.EmployeeShare + x.EmployerShare);
        s2.Row(row).Style.Font.Bold = true;
        s2.Range(4, 5, row, 8).Style.NumberFormat.Format = "#,##0.00";
        s2.Columns().AdjustToContents(8, 40);

        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }

    // ── Professional tax ───────────────────────────────────────────────

    public static byte[] PtExcel(IndiaMonthReturns r, CompanySettings company)
    {
        using var wb = new XLWorkbook();
        var ws = wb.AddWorksheet("Summary");
        ws.Cell(1, 1).Value = $"{company.NameForDocuments} — Professional tax ({r.State}) {MonthName(r)}";
        ws.Cell(1, 1).Style.Font.Bold = true;
        string[] head = { "Monthly gross", "Tax per month", "Employees", "Gross wages", "Tax" };
        for (var i = 0; i < head.Length; i++) ws.Cell(3, i + 1).Value = head[i];
        ws.Row(3).Style.Font.Bold = true;
        var row = 4;
        foreach (var s in r.PtSlabs)
        {
            ws.Cell(row, 1).Value = s.Range;
            ws.Cell(row, 2).Value = s.Rate;
            ws.Cell(row, 3).Value = s.Employees;
            ws.Cell(row, 4).Value = s.Gross;
            ws.Cell(row, 5).Value = s.Total;
            row++;
        }
        ws.Cell(row, 1).Value = "Total";
        ws.Cell(row, 3).Value = r.PtSlabs.Sum(s => s.Employees);
        ws.Cell(row, 4).Value = r.PtSlabs.Sum(s => s.Gross);
        ws.Cell(row, 5).Value = r.Pt.Sum(x => x.Pt);
        ws.Row(row).Style.Font.Bold = true;
        ws.Range(4, 4, row, 5).Style.NumberFormat.Format = "#,##0.00";
        ws.Columns().AdjustToContents(8, 40);

        var s2 = wb.AddWorksheet("Employees");
        string[] h2 = { "Code", "Name", "Gross wages", "Professional tax", "Payroll status" };
        for (var i = 0; i < h2.Length; i++) s2.Cell(1, i + 1).Value = h2[i];
        s2.Row(1).Style.Font.Bold = true;
        row = 2;
        foreach (var x in r.Pt)
        {
            s2.Cell(row, 1).Value = x.EmployeeCode;
            s2.Cell(row, 2).Value = x.Name;
            s2.Cell(row, 3).Value = x.Gross;
            s2.Cell(row, 4).Value = x.Pt;
            s2.Cell(row, 5).Value = x.Status;
            row++;
        }
        s2.Range(2, 3, Math.Max(2, row - 1), 4).Style.NumberFormat.Format = "#,##0.00";
        s2.Columns().AdjustToContents(8, 40);

        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }

    public static byte[] PtPdf(IndiaMonthReturns r, CompanySettings company)
    {
        QuestPDF.Settings.License = LicenseType.Community;
        var india = Countries.India;
        string M(decimal v) => india.Money(v, forPdf: true);

        return Document.Create(doc => doc.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.Margin(32);
            page.DefaultTextStyle(x => x.FontSize(9.5f).FontFamily("Arial"));

            page.Header().Column(c =>
            {
                c.Item().Text(company.NameForDocuments).FontSize(14).Bold().FontColor(company.BrandColor);
                if (!string.IsNullOrWhiteSpace(company.Address)) c.Item().Text(company.Address).FontSize(8.5f);
                c.Item().PaddingTop(8).Text($"Professional Tax — {r.State} — {MonthName(r)}").FontSize(12).Bold();
                c.Item().PaddingBottom(8).LineHorizontal(0.7f);
            });

            page.Content().Column(c =>
            {
                c.Spacing(10);
                c.Item().Table(t =>
                {
                    t.ColumnsDefinition(cd => { cd.RelativeColumn(3); cd.RelativeColumn(2); cd.RelativeColumn(1.5f); cd.RelativeColumn(2.5f); cd.RelativeColumn(2); });
                    t.Header(h =>
                    {
                        foreach (var x in new[] { "Monthly gross", "Tax / month", "Employees", "Gross wages", "Tax" })
                            h.Cell().Background("#EEEEEE").Padding(4).Text(x).Bold();
                    });
                    foreach (var s in r.PtSlabs)
                    {
                        t.Cell().Padding(4).Text(s.Range);
                        t.Cell().Padding(4).AlignRight().Text(M(s.Rate));
                        t.Cell().Padding(4).AlignRight().Text(s.Employees.ToString(Inv));
                        t.Cell().Padding(4).AlignRight().Text(M(s.Gross));
                        t.Cell().Padding(4).AlignRight().Text(M(s.Total));
                    }
                    t.Cell().BorderTop(0.7f).Padding(4).Text("Total").Bold();
                    t.Cell().BorderTop(0.7f).Padding(4).Text("");
                    t.Cell().BorderTop(0.7f).Padding(4).AlignRight().Text(r.PtSlabs.Sum(s => s.Employees).ToString(Inv)).Bold();
                    t.Cell().BorderTop(0.7f).Padding(4).AlignRight().Text(M(r.PtSlabs.Sum(s => s.Gross))).Bold();
                    t.Cell().BorderTop(0.7f).Padding(4).AlignRight().Text(M(r.Pt.Sum(x => x.Pt))).Bold();
                });

                c.Item().PaddingTop(6).Text("Employees").Bold();
                c.Item().Table(t =>
                {
                    t.ColumnsDefinition(cd => { cd.RelativeColumn(1.5f); cd.RelativeColumn(4); cd.RelativeColumn(2.5f); cd.RelativeColumn(2); });
                    t.Header(h =>
                    {
                        foreach (var x in new[] { "Code", "Name", "Gross wages", "Prof. tax" })
                            h.Cell().Background("#EEEEEE").Padding(3).Text(x).Bold();
                    });
                    foreach (var x in r.Pt)
                    {
                        t.Cell().BorderBottom(0.3f).BorderColor("#DDDDDD").Padding(3).Text(x.EmployeeCode);
                        t.Cell().BorderBottom(0.3f).BorderColor("#DDDDDD").Padding(3).Text(x.Name);
                        t.Cell().BorderBottom(0.3f).BorderColor("#DDDDDD").Padding(3).AlignRight().Text(M(x.Gross));
                        t.Cell().BorderBottom(0.3f).BorderColor("#DDDDDD").Padding(3).AlignRight().Text(M(x.Pt));
                    }
                });
            });

            page.Footer().Row(row =>
            {
                row.RelativeItem().Text($"Printed {DateTime.UtcNow.Add(india.UtcOffset):dd MMM yyyy HH:mm}").FontSize(7.5f).FontColor("#777777");
                row.RelativeItem().AlignRight().Text(t =>
                {
                    t.DefaultTextStyle(x => x.FontSize(7.5f).FontColor("#777777"));
                    t.Span("Page "); t.CurrentPageNumber(); t.Span(" of "); t.TotalPages();
                });
            });
        })).GeneratePdf();
    }

    public static string MonthName(IndiaMonthReturns r) => new DateTime(r.Year, r.Month, 1).ToString("MMMM yyyy", Inv);
}
