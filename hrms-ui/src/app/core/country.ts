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
