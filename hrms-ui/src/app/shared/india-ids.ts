/** Indian numbers typed in forms: Aadhaar, PAN, passport, PIN, cheque — the same rules as the API (IndiaSchool, EmployeeIdentity). */

const D = [
  [0, 1, 2, 3, 4, 5, 6, 7, 8, 9], [1, 2, 3, 4, 0, 6, 7, 8, 9, 5], [2, 3, 4, 0, 1, 7, 8, 9, 5, 6], [3, 4, 0, 1, 2, 8, 9, 5, 6, 7],
  [4, 0, 1, 2, 3, 9, 5, 6, 7, 8], [5, 9, 8, 7, 6, 0, 4, 3, 2, 1], [6, 5, 9, 8, 7, 1, 0, 4, 3, 2], [7, 6, 5, 9, 8, 2, 1, 0, 4, 3],
  [8, 7, 6, 5, 9, 3, 2, 1, 0, 4], [9, 8, 7, 6, 5, 4, 3, 2, 1, 0]
];
const P = [
  [0, 1, 2, 3, 4, 5, 6, 7, 8, 9], [1, 5, 7, 6, 2, 8, 3, 0, 9, 4], [5, 8, 0, 3, 7, 9, 6, 1, 4, 2], [8, 9, 1, 6, 0, 4, 3, 5, 2, 7],
  [9, 4, 5, 3, 1, 2, 6, 8, 7, 0], [4, 2, 8, 6, 5, 7, 3, 9, 0, 1], [2, 7, 9, 3, 8, 0, 6, 4, 1, 5], [7, 0, 4, 6, 9, 1, 3, 2, 5, 8]
];

/** Only the digits, at most `max` of them. */
export const digitsOnly = (v: string | null | undefined, max: number): string => (v ?? '').replace(/\D/g, '').substring(0, max);

/** "1234 5678 9012" */
export const formatAadhaar = (v: string | null | undefined): string => digitsOnly(v, 12).replace(/(\d{4})(?=\d)/g, '$1 ');

/** What is wrong with a typed Aadhaar number; null = fine (or empty). The last digit is a check digit, so typing slips are found. */
export function aadhaarProblem(v: string | null | undefined): string | null {
  const d = (v ?? '').replace(/\D/g, '');
  if (!d) return null;
  if (d[0] === '0' || d[0] === '1') return 'An Aadhaar number never starts with 0 or 1.';
  if (d.length !== 12) return `Aadhaar has 12 digits (${d.length} typed).`;
  const c = [...d].reverse().reduce((acc, ch, i) => D[acc][P[i % 8][+ch]], 0);
  return c === 0 ? null : 'This Aadhaar number isn\'t valid. Check the 12 digits on the card.';
}

/** A number that must have exactly `length` digits; null = fine (or empty). */
export function lengthProblem(v: string | null | undefined, length: number, name: string): string | null {
  const s = (v ?? '').trim();
  return !s || new RegExp(`^\\d{${length}}$`).test(s.replace(/\s/g, '')) ? null : `${name} has exactly ${length} digits.`;
}

/** PIN code: 6 digits, the first not 0. */
export function pinProblem(v: string | null | undefined): string | null {
  const s = (v ?? '').trim();
  return !s || /^[1-9]\d{5}$/.test(s) ? null : 'A PIN code has 6 digits and doesn\'t start with 0.';
}

/** The number on an Indian cheque: exactly 6 digits (needed when paying by cheque). */
export const CHEQUE_DIGITS = 6;
export const validChequeNo = (v: string | null | undefined): boolean => /^\d{6}$/.test((v ?? '').trim());
export const CHEQUE_ERROR = 'Enter the cheque number: the 6 digits printed at the bottom left of the cheque.';

export interface IdNumbers { aadhaar?: string | null; pen: string | null; apaarId: string | null; pinCode: string | null; }

/** The first box of the admission form with a wrong number (its id), so the form can go to it; null = all fine. */
export function admissionProblemField(a: IdNumbers): string | null {
  return aadhaarProblem(a.aadhaar) ? 'ad-aadhaar'
    : lengthProblem(a.pen, 11, 'PEN') ? 'ad-pen'
    : lengthProblem(a.apaarId, 12, 'APAAR ID') ? 'ad-apaar'
    : pinProblem(a.pinCode) ? 'ad-pin' : null;
}
