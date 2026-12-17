import { Injectable } from '@angular/core';
import { MatDateFormats, NativeDateAdapter } from '@angular/material/core';

const MONTHS = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];
const pad = (n: number) => String(n).padStart(2, '0');

/**
 * Dates typed and shown as day-month-year (15-06-2015), the way schools and offices in India and
 * Malaysia write them. Also accepts 15/06/2015, 15.6.15, 15 Jun 2015 and 2015-06-15.
 * Weeks start on Monday.
 */
@Injectable()
export class DmyDateAdapter extends NativeDateAdapter {
  override getFirstDayOfWeek(): number { return 1; }

  override parse(value: unknown): Date | null {
    if (value instanceof Date) return value;
    if (typeof value !== 'string') return value == null ? null : super.parse(value, '');
    const s = value.trim();
    if (!s) return null;
    let m = /^(\d{4})-(\d{1,2})-(\d{1,2})/.exec(s);                       // 2015-06-15
    if (m) return this.make(+m[1], +m[2], +m[3]);
    m = /^(\d{1,2})[-/. ](\d{1,2})[-/. ](\d{2}|\d{4})$/.exec(s);          // 15-06-2015, 15/6/15
    if (m) return this.make(this.fullYear(+m[3], m[3].length), +m[2], +m[1]);
    m = /^(\d{1,2})[-/. ]?([a-z]{3,})[-/., ]*(\d{2}|\d{4})$/i.exec(s);   // 15 Jun 2015, 15-June-15
    if (m) {
      const mi = MONTHS.findIndex(x => m![2].toLowerCase().startsWith(x.toLowerCase()));
      if (mi >= 0) return this.make(this.fullYear(+m[3], m[3].length), mi + 1, +m[1]);
    }
    m = /^(\d{2})(\d{2})(\d{4})$/.exec(s);                                 // 15062015
    if (m) return this.make(+m[3], +m[2], +m[1]);
    return this.invalid();
  }

  override format(date: Date, displayFormat: object | string): string {
    if (displayFormat === 'dmy') return `${pad(date.getDate())}-${pad(date.getMonth() + 1)}-${date.getFullYear()}`;
    if (displayFormat === 'my') return `${MONTHS[date.getMonth()]} ${date.getFullYear()}`;
    return super.format(date, displayFormat as object);
  }

  /** A real calendar date or "invalid" (31-02-2015 is not quietly turned into 3 March). */
  private make(y: number, mo: number, d: number): Date {
    const date = new Date(y, mo - 1, d);
    return date.getFullYear() === y && date.getMonth() === mo - 1 && date.getDate() === d ? date : this.invalid();
  }

  /** Two-digit years: up to 10 years ahead count as 20xx, the rest as 19xx. */
  private fullYear(y: number, digits: number): number {
    if (digits === 4) return y;
    const cutoff = (new Date().getFullYear() + 10) % 100;
    return y <= cutoff ? 2000 + y : 1900 + y;
  }
}

export const DMY_FORMATS: MatDateFormats = {
  parse: { dateInput: 'dmy' },
  display: {
    dateInput: 'dmy',
    monthYearLabel: { year: 'numeric', month: 'short' },
    dateA11yLabel: { year: 'numeric', month: 'long', day: 'numeric' },
    monthYearA11yLabel: { year: 'numeric', month: 'long' }
  }
};

export const MONTH_FORMATS: MatDateFormats = {
  parse: { dateInput: 'dmy' },
  display: { ...DMY_FORMATS.display, dateInput: 'my' }
};

/** "yyyy-MM-dd" (what the forms and the API use) ↔ a local Date. */
export function toIsoDate(d: Date | null): string {
  return d ? `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}` : '';
}
export function fromIsoDate(v: string | Date | null | undefined): Date | null {
  if (v instanceof Date) return isNaN(v.getTime()) ? null : v;
  const m = /^(\d{4})-(\d{2})(?:-(\d{2}))?/.exec(v ?? '');
  return m ? new Date(+m[1], +m[2] - 1, m[3] ? +m[3] : 1) : null;
}
export function toIsoMonth(d: Date | null): string {
  return d ? `${d.getFullYear()}-${pad(d.getMonth() + 1)}` : '';
}
export const MONTH_NAMES = MONTHS;
