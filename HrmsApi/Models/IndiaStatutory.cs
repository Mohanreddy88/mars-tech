using System.Text.Json;

namespace HrmsApi.Models;

/// <summary>
/// Indian statutory rates (PF, ESI, Professional Tax, TDS) from <see cref="EffectiveFrom"/> until the
/// next set starts — the India counterpart of <see cref="StatutoryRateSet"/>, kept per company and
/// edited under Master → Statutory Rates, so a rate or slab change needs no code change.
/// Percentages are stored as percent values (12 = 12%). Amounts are rupees.
/// </summary>
public class IndiaStatutoryRateSet
{
    public int      Id            { get; set; }
    public string   Name          { get; set; } = string.Empty;
    public DateTime EffectiveFrom { get; set; }
    public string?  Notes         { get; set; }

    // ── Provident Fund (EPF & MP Act) ───────────────────────
    /// <summary>Employee share, % of PF wages (Basic + DA).</summary>
    public decimal PfEmployeeRate { get; set; } = 12;
    /// <summary>Employer share, % of PF wages; split into EPS (<see cref="EpsRate"/>) and the rest to EPF.</summary>
    public decimal PfEmployerRate { get; set; } = 12;
    /// <summary>Pension (EPS) part of the employer share, % of PF wages up to the ceiling.</summary>
    public decimal EpsRate        { get; set; } = 8.33m;
    /// <summary>PF wage ceiling (₹15,000): contributions are on wages up to this.</summary>
    public decimal PfWageCeiling  { get; set; } = 15000;
    /// <summary>Contribute on the actual PF wages above the ceiling (EPS stays on the ceiling).</summary>
    public bool    PfOnActualWages { get; set; }
    /// <summary>No pension (EPS) from this age; the employer's whole share goes to EPF.</summary>
    public int     EpsAgeLimit    { get; set; } = 58;

    // ── Employees' State Insurance ──────────────────────────
    public decimal EsiEmployeeRate { get; set; } = 0.75m;
    public decimal EsiEmployerRate { get; set; } = 3.25m;
    /// <summary>ESI applies when the month's gross wages are at most this (₹21,000).</summary>
    public decimal EsiWageLimit    { get; set; } = 21000;

    // ── Professional Tax (state) ────────────────────────────
    public string  PtState     { get; set; } = "Telangana";
    /// <summary>JSON array of <see cref="PtSlab"/> on monthly gross; ascending, last slab open-ended.</summary>
    public string  PtSlabsJson { get; set; } = "[]";

    // ── TDS on salary (new tax regime) ──────────────────────
    public decimal TdsStandardDeduction { get; set; } = 75000;
    /// <summary>JSON array of <see cref="TaxBand"/> on annual taxable income; ascending, last open-ended.</summary>
    public string  TdsBandsJson         { get; set; } = "[]";
    /// <summary>Section 87A: no tax when taxable income is at most this (with marginal relief above it).</summary>
    public decimal TdsRebateLimit       { get; set; } = 1200000;
    /// <summary>Largest 87A rebate.</summary>
    public decimal TdsRebateMax         { get; set; } = 60000;
    /// <summary>Health and education cess, % of tax.</summary>
    public decimal TdsCessRate          { get; set; } = 4;

    public DateTime  CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? UpdatedAt { get; set; }

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public List<PtSlab> GetPtSlabs() => JsonSerializer.Deserialize<List<PtSlab>>(PtSlabsJson, Json) ?? new();
    public void SetPtSlabs(IEnumerable<PtSlab> slabs) => PtSlabsJson = JsonSerializer.Serialize(slabs, Json);
    public List<TaxBand> GetTdsBands() => JsonSerializer.Deserialize<List<TaxBand>>(TdsBandsJson, Json) ?? new();
    public void SetTdsBands(IEnumerable<TaxBand> bands) => TdsBandsJson = JsonSerializer.Serialize(bands, Json);
}

/// <summary>Professional tax (₹ per month) for monthly gross up to <see cref="UpTo"/> (null = and above).</summary>
public class PtSlab
{
    public decimal? UpTo   { get; set; }
    public decimal  Amount { get; set; }
}

/// <summary>Create / update payload for an India rate set.</summary>
public class IndiaStatutoryRateSetRequest
{
    public string   Name          { get; set; } = string.Empty;
    public DateTime EffectiveFrom { get; set; }
    public string?  Notes         { get; set; }
    public decimal  PfEmployeeRate  { get; set; }
    public decimal  PfEmployerRate  { get; set; }
    public decimal  EpsRate         { get; set; }
    public decimal  PfWageCeiling   { get; set; }
    public bool     PfOnActualWages { get; set; }
    public int      EpsAgeLimit     { get; set; }
    public decimal  EsiEmployeeRate { get; set; }
    public decimal  EsiEmployerRate { get; set; }
    public decimal  EsiWageLimit    { get; set; }
    public string   PtState         { get; set; } = "Telangana";
    public List<PtSlab> PtSlabs     { get; set; } = new();
    public decimal  TdsStandardDeduction { get; set; }
    public List<TaxBand> TdsBands   { get; set; } = new();
    public decimal  TdsRebateLimit  { get; set; }
    public decimal  TdsRebateMax    { get; set; }
    public decimal  TdsCessRate     { get; set; }
}

/// <summary>
/// The starting India rates, saved the first time an Indian company's payroll needs them. They are
/// the published figures for FY 2025-26 (new tax regime, Telangana PT) — HR must review them under
/// Master → Statutory Rates, and add a new set when the government changes a rate or slab.
/// </summary>
public static class IndiaStatutoryDefaults
{
    public static IndiaStatutoryRateSet Create()
    {
        var s = new IndiaStatutoryRateSet
        {
            Name = "India FY 2025-26 (starting rates — please review)",
            EffectiveFrom = new DateTime(2025, 4, 1),
            Notes = "PF 12%/12% (EPS 8.33%) on Basic+DA up to ₹15,000 · ESI 0.75%/3.25% up to ₹21,000 gross · " +
                    "Telangana PT · TDS new regime: ₹75,000 standard deduction, 87A rebate up to ₹12 lakh, 4% cess."
        };
        s.SetPtSlabs(new[] { new PtSlab { UpTo = 15000, Amount = 0 }, new PtSlab { UpTo = 20000, Amount = 150 }, new PtSlab { UpTo = null, Amount = 200 } });
        s.SetTdsBands(new[]
        {
            new TaxBand { UpTo = 400000, Rate = 0 }, new TaxBand { UpTo = 800000, Rate = 5 }, new TaxBand { UpTo = 1200000, Rate = 10 },
            new TaxBand { UpTo = 1600000, Rate = 15 }, new TaxBand { UpTo = 2000000, Rate = 20 }, new TaxBand { UpTo = 2400000, Rate = 25 },
            new TaxBand { UpTo = null, Rate = 30 }
        });
        return s;
    }
}
