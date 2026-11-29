using HrmsApi.Data;
using HrmsApi.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace HrmsApi.Controllers;

/// <summary>
/// India monthly statutory returns (Payroll → India Returns): PF ECR file, ESI contribution sheet and
/// professional tax summary, from the month's saved payrolls. India companies only.
/// </summary>
[ApiController]
[Route("api/india-returns")]
[Authorize(Roles = "Admin")]
[RequiresIndia]
public class IndiaReturnsController : ControllerBase
{
    private const string Xlsx = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    private readonly HrmsDbContext _db;
    private readonly ICompanySettingsService _settings;

    public IndiaReturnsController(HrmsDbContext db, ICompanySettingsService settings)
    {
        _db       = db;
        _settings = settings;
    }

    private static bool BadMonth(int year, int month) => month is < 1 or > 12 || year is < 2000 or > 2100;

    // GET api/india-returns/2026/11 — everything the page shows
    [HttpGet("{year:int}/{month:int}")]
    public async Task<IActionResult> Get(int year, int month)
    {
        if (BadMonth(year, month)) return BadRequest(new { message = "Choose a valid month." });
        var r = await IndiaReturns.BuildAsync(_db, month, year);
        return Ok(new
        {
            r.Month, r.Year, r.State, r.PayrollCount, r.NotApprovedCount, r.Warnings,
            pf = new
            {
                rows = r.Pf,
                totals = new
                {
                    grossWages      = r.Pf.Sum(x => x.GrossWages),
                    epfWages        = r.Pf.Sum(x => x.EpfWages),
                    epsWages        = r.Pf.Sum(x => x.EpsWages),
                    edliWages       = r.Pf.Sum(x => x.EdliWages),
                    epfEmployee     = r.Pf.Sum(x => x.EpfEmployee),
                    epsEmployer     = r.Pf.Sum(x => x.EpsEmployer),
                    epfEmployerDiff = r.Pf.Sum(x => x.EpfEmployerDiff)
                }
            },
            esi = new
            {
                rows = r.Esi,
                totals = new
                {
                    wages         = r.Esi.Sum(x => x.Wages),
                    employeeShare = r.Esi.Sum(x => x.EmployeeShare),
                    employerShare = r.Esi.Sum(x => x.EmployerShare)
                }
            },
            pt = new { rows = r.Pt, slabs = r.PtSlabs, total = r.Pt.Sum(x => x.Pt) }
        });
    }

    // GET api/india-returns/2026/11/pf-ecr — text file for the EPFO portal
    [HttpGet("{year:int}/{month:int}/pf-ecr")]
    public async Task<IActionResult> PfEcr(int year, int month)
    {
        if (BadMonth(year, month)) return BadRequest(new { message = "Choose a valid month." });
        var r = await IndiaReturns.BuildAsync(_db, month, year);
        return File(IndiaReturns.PfEcrText(r), "text/plain", $"PF_ECR_{year}_{month:00}.txt");
    }

    // GET api/india-returns/2026/11/esi — Excel in the ESIC upload layout
    [HttpGet("{year:int}/{month:int}/esi")]
    public async Task<IActionResult> Esi(int year, int month)
    {
        if (BadMonth(year, month)) return BadRequest(new { message = "Choose a valid month." });
        var r = await IndiaReturns.BuildAsync(_db, month, year);
        return File(IndiaReturns.EsiExcel(r, await _settings.GetAsync()), Xlsx, $"ESI_Contribution_{year}_{month:00}.xlsx");
    }

    // GET api/india-returns/2026/11/pt?format=pdf|xlsx — professional tax summary
    [HttpGet("{year:int}/{month:int}/pt")]
    public async Task<IActionResult> Pt(int year, int month, [FromQuery] string format = "pdf")
    {
        if (BadMonth(year, month)) return BadRequest(new { message = "Choose a valid month." });
        var r = await IndiaReturns.BuildAsync(_db, month, year);
        var company = await _settings.GetAsync();
        return format == "xlsx"
            ? File(IndiaReturns.PtExcel(r, company), Xlsx, $"Professional_Tax_{year}_{month:00}.xlsx")
            : File(IndiaReturns.PtPdf(r, company), "application/pdf", $"Professional_Tax_{year}_{month:00}.pdf");
    }
}
