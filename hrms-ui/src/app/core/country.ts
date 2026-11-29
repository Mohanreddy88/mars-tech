/**
 * The company's country (from GET /api/company-settings/public): currency, digit grouping,
 * local time, phone code. Malaysia until loaded, and for every company that hasn't chosen
 * another country, so existing companies look exactly as before ("RM 1,234.00").
 */
export interface CountryProfile {
  code: string;            // "MY", "IN"
  name: string;
  currencyCode: string;    // "MYR", "INR"
  currencySymbol: string;  // "RM", "₹"
  symbolSpace: boolean;    // "RM 1,234.00" vs "₹1,234.00"
  numberLocale: string;    // "en-US" (1,234,567.00), "en-IN" (12,34,567.00)
  timeZone: string;        // IANA, e.g. "Asia/Kuala_Lumpur"
  utcOffsetMinutes: number;
  phoneCode: string;       // without "+"
}

export const MALAYSIA: CountryProfile = {
  code: 'MY', name: 'Malaysia', currencyCode: 'MYR', currencySymbol: 'RM', symbolSpace: true,
  numberLocale: 'en-US', timeZone: 'Asia/Kuala_Lumpur', utcOffsetMinutes: 480, phoneCode: '60'
};

export type CompanyType = 'Both' | 'Company' | 'School';

let current: CountryProfile = MALAYSIA;

/** The company's country (Malaysia until the company's settings have loaded). */
export function country(): CountryProfile { return current; }

/** Called when the company's public settings load. */
export function setCountry(profile: CountryProfile | null | undefined): void {
  current = profile?.currencySymbol ? profile : MALAYSIA;
}

/** "RM" / "₹" plus the space the currency uses ("RM ", "₹"). */
export function currencyPrefix(): string {
  return current.currencySymbol + (current.symbolSpace ? ' ' : '');
}

/**
 * "RM 1,234.00" / "₹1,234.00" (Indian grouping: "₹12,34,567.00").
 * Empty or not a number → the symbol alone, as the old "RM {{ x | number }}" templates showed.
 */
export function money(value: number | string | null | undefined, decimals = 2): string {
  const n = typeof value === 'string' ? Number(value) : value;
  if (n == null || value === '' || Number.isNaN(n)) return currencyPrefix().trimEnd();
  return currencyPrefix() + n.toLocaleString(current.numberLocale, {
    minimumFractionDigits: decimals, maximumFractionDigits: decimals
  });
}

/** Names of the statutory deductions in payroll screens (India stores PF / ESI / Prof. Tax / TDS in the same fields). */
export interface StatLabels {
  epf: string; socso: string; eis: string; tax: string;
  epfEmployer: string; socsoEmployer: string; eisEmployer: string;
  /** e.g. "EPF / SOCSO / EIS / PCB" */
  all: string;
}

export function statLabels(): StatLabels {
  return current.code === 'IN'
    ? { epf: 'PF', socso: 'ESI', eis: 'Prof. Tax', tax: 'TDS', epfEmployer: 'Employer PF', socsoEmployer: 'Employer ESI', eisEmployer: '—', all: 'PF / ESI / Prof. Tax / TDS' }
    : { epf: 'EPF', socso: 'SOCSO', eis: 'EIS', tax: 'PCB', epfEmployer: 'Employer EPF', socsoEmployer: 'Employer SOCSO', eisEmployer: 'Employer EIS', all: 'EPF / SOCSO / EIS / PCB' };
}

// ── Staff work week (Company Settings → Work week; India default Mon–Sat, Malaysia Mon–Fri) ──

export type WorkWeek = 'MonFri' | 'MonSat';

let workWeek: WorkWeek = 'MonFri';

/** Called when the company's public settings load. */
export function setWorkWeek(value: WorkWeek | null | undefined): void {
  workWeek = value === 'MonSat' ? 'MonSat' : 'MonFri';
}

export function currentWorkWeek(): WorkWeek { return workWeek; }

/** Not a staff working day: Sunday, and Saturday unless the company works Monday–Saturday. */
export function isWeekendDay(date: Date): boolean {
  const d = date.getDay();
  return d === 0 || (d === 6 && workWeek !== 'MonSat');
}

