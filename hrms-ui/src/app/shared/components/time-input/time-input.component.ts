import { ChangeDetectionStrategy, ChangeDetectorRef, Component, Input, forwardRef, inject } from '@angular/core';
import { ControlValueAccessor, NG_VALUE_ACCESSOR } from '@angular/forms';
import { ConnectedPosition, OverlayModule } from '@angular/cdk/overlay';

const pad = (n: number) => String(n).padStart(2, '0');

/** "HH:mm" → { h: 0–23, m: 0–59 }; also reads "9:30 pm", "930", "21.30", "9". */
export function parseTime(text: string | null | undefined): { h: number; m: number } | null {
  const s = (text ?? '').trim().toLowerCase().replace(/\s+/g, '');
  if (!s) return null;
  const m = /^(\d{1,2})(?:[:.]?(\d{2}))?(?::\d{2})?(am|pm|a|p)?$/.exec(s);
  if (!m) return null;
  let h = +m[1];
  const min = m[2] ? +m[2] : 0;
  const ap = m[3]?.[0];
  if (min > 59) return null;
  if (ap) { if (h < 1 || h > 12) return null; h = (h % 12) + (ap === 'p' ? 12 : 0); }
  else if (h > 23) return null;
  return { h, m: min };
}

/** 13:05 → "1:05 PM". */
export function showTime(t: { h: number; m: number } | null): string {
  if (!t) return '';
  const h12 = t.h % 12 === 0 ? 12 : t.h % 12;
  return `${h12}:${pad(t.m)} ${t.h < 12 ? 'AM' : 'PM'}`;
}

/**
 * Time box used on every page instead of the browser's own time input. Click it for a small panel:
 * hour (1–12), minutes (every 5) and AM / PM — or type "9:30 am" / "0930". The form gets "HH:mm"
 * (24-hour) like the browser's time input gave.
 *
 *   <app-time-input inputId="start" [(ngModel)]="times.start" />
 */
@Component({
  selector: 'app-time-input',
  standalone: true,
  imports: [OverlayModule],
  changeDetection: ChangeDetectionStrategy.OnPush,
  providers: [{ provide: NG_VALUE_ACCESSOR, useExisting: forwardRef(() => TimeInputComponent), multi: true }],
  template: `
    <div class="ti-box" cdkOverlayOrigin #origin="cdkOverlayOrigin">
      <input type="text" [id]="inputId || null" [class]="inputClass" [attr.aria-label]="ariaLabel || null"
             [value]="text" [disabled]="disabled" [placeholder]="placeholder || '--:-- AM'"
             (click)="toggle(true)" (keydown.alt.arrowdown)="toggle(true)" (keydown.escape)="toggle(false)"
             (change)="typed($any($event.target))" (blur)="onTouched()" autocomplete="off"
             aria-haspopup="dialog" [attr.aria-expanded]="isOpen" />
      <button type="button" class="ti-icon" (click)="toggle(!isOpen)" [disabled]="disabled" tabindex="-1" aria-hidden="true">
        <i class="bi bi-clock"></i>
      </button>
    </div>
    <ng-template cdkConnectedOverlay [cdkConnectedOverlayOrigin]="origin" [cdkConnectedOverlayOpen]="isOpen"
                 [cdkConnectedOverlayPositions]="positions" cdkConnectedOverlayHasBackdrop
                 cdkConnectedOverlayBackdropClass="cdk-overlay-transparent-backdrop"
                 (backdropClick)="toggle(false)" (detach)="toggle(false)" (overlayKeydown)="onKey($event)">
      <div class="ti-panel" role="dialog" aria-label="Pick a time">
        <div class="ti-label">Hour</div>
        <div class="ti-grid">
          @for (h of hours; track h) {
            <button type="button" [class.on]="h12 === h" (click)="pickHour(h)">{{ h }}</button>
          }
        </div>
        <div class="ti-label">Minutes</div>
        <div class="ti-grid">
          @for (m of minutes; track m) {
            <button type="button" [class.on]="value?.m === m" (click)="pickMinute(m)">:{{ pad(m) }}</button>
          }
        </div>
        <div class="ti-foot">
          <div class="ti-ampm" role="group" aria-label="AM or PM">
            <button type="button" [class.on]="!!value && value.h < 12" (click)="setPeriod('AM')">AM</button>
            <button type="button" [class.on]="!!value && value.h >= 12" (click)="setPeriod('PM')">PM</button>
          </div>
          <button type="button" class="ti-link" (click)="clear()">Clear</button>
          <button type="button" class="ti-done" (click)="toggle(false)">Done</button>
        </div>
      </div>
    </ng-template>
  `,
  styles: [`
    :host { display: block; min-width: 110px; }
    :host(.is-invalid) input, :host(.ng-invalid.ng-touched) input { border-color: #dc2626; }
    .ti-box { position: relative; }
    input {
      width: 100%; padding: 8px 32px 8px 12px; font-size: 13.5px; font-family: inherit; color: #0f172a;
      border: 1px solid #d5dce8; border-radius: 10px; background: #fff; cursor: pointer; min-height: 38px;
    }
    input:focus { outline: none; border-color: var(--area, #2563eb); box-shadow: 0 0 0 3px color-mix(in srgb, var(--area, #2563eb) 16%, transparent); }
    input:disabled { background: #f8fafc; color: #64748b; cursor: default; }
    .ti-icon {
      position: absolute; right: 4px; top: 50%; transform: translateY(-50%); border: 0; background: transparent;
      color: var(--area, #475569); padding: 4px 6px; line-height: 1; cursor: pointer;
    }
    .ti-icon:disabled { color: #94a3b8; cursor: default; }
    .ti-panel {
      width: 264px; background: #fff; border-radius: 14px; padding: 12px; font-family: Inter, system-ui, sans-serif;
      box-shadow: 0 12px 32px rgba(15, 23, 42, .18), 0 2px 6px rgba(15, 23, 42, .08); border: 1px solid #e2e8f0;
    }
    .ti-label { font-size: 11.5px; font-weight: 700; color: #64748b; text-transform: uppercase; letter-spacing: .04em; margin: 2px 2px 6px; }
    .ti-grid { display: grid; grid-template-columns: repeat(6, 1fr); gap: 4px; margin-bottom: 10px; }
    .ti-grid button, .ti-ampm button {
      height: 34px; border: 1px solid #e2e8f0; border-radius: 8px; background: #f8fafc; color: #0f172a;
      font-size: 13.5px; font-weight: 600; cursor: pointer;
    }
    .ti-grid button:hover, .ti-ampm button:hover { background: #eef2ff; border-color: #c7d2fe; }
    .ti-grid button.on, .ti-ampm button.on { background: #1e3a8a; border-color: #1e3a8a; color: #fff; }
    .ti-foot { display: flex; align-items: center; gap: 6px; }
    .ti-ampm { display: flex; gap: 4px; margin-right: auto; }
    .ti-ampm button { width: 48px; }
    .ti-link { border: 0; background: transparent; color: #475569; font-size: 13px; font-weight: 600; padding: 6px 8px; border-radius: 6px; cursor: pointer; }
    .ti-done { border: 0; background: #1e3a8a; color: #fff; font-size: 13px; font-weight: 600; padding: 7px 14px; border-radius: 8px; cursor: pointer; }
  `]
})
export class TimeInputComponent implements ControlValueAccessor {
  private cdr = inject(ChangeDetectorRef);

  @Input() inputId = '';
  @Input() ariaLabel = '';
  @Input() placeholder = '';
  @Input() inputClass = '';

  readonly hours = [7, 8, 9, 10, 11, 12, 1, 2, 3, 4, 5, 6];
  readonly minutes = [0, 5, 10, 15, 20, 25, 30, 35, 40, 45, 50, 55];
  readonly pad = pad;
  readonly positions: ConnectedPosition[] = [
    { originX: 'start', originY: 'bottom', overlayX: 'start', overlayY: 'top', offsetY: 4 },
    { originX: 'start', originY: 'top', overlayX: 'start', overlayY: 'bottom', offsetY: -4 }
  ];

  value: { h: number; m: number } | null = null;
  isOpen = false;
  disabled = false;
  private onChange: (v: string) => void = () => {};
  onTouched: () => void = () => {};

  get text(): string { return showTime(this.value); }
  get h12(): number | null { return this.value ? (this.value.h % 12 === 0 ? 12 : this.value.h % 12) : null; }

  toggle(open: boolean): void {
    if (this.disabled && open) return;
    if (this.isOpen === open) return;
    this.isOpen = open;
    if (!open) this.onTouched();
    this.cdr.markForCheck();
  }

  onKey(e: KeyboardEvent): void { if (e.key === 'Escape') { e.preventDefault(); this.toggle(false); } }

  /** An hour: keeps AM / PM if a time is already there, else school-day guess (7–11 AM, 12–6 PM). */
  pickHour(h12: number): void {
    const pm = this.value ? this.value.h >= 12 : h12 === 12 || h12 < 7;
    this.set({ h: (h12 % 12) + (pm ? 12 : 0), m: this.value?.m ?? 0 });
  }

  /** Minutes finish the choice when an hour is already set. */
  pickMinute(m: number): void {
    const hadHour = this.value != null;
    this.set({ h: this.value?.h ?? 9, m });
    if (hadHour) this.toggle(false);
  }

  setPeriod(p: 'AM' | 'PM'): void {
    const v = this.value ?? { h: 9, m: 0 };
    const h = v.h % 12 + (p === 'PM' ? 12 : 0);
    this.set({ h, m: v.m });
  }

  clear(): void { this.set(null); this.toggle(false); }

  typed(box: HTMLInputElement): void {
    const t = parseTime(box.value);
    if (t || !box.value.trim()) this.set(t);
    box.value = this.text;   // tidy what was typed ("930" → "9:30 AM"); not a time → back to the last good one
  }

  private set(t: { h: number; m: number } | null): void {
    this.value = t;
    this.onChange(t ? `${pad(t.h)}:${pad(t.m)}` : '');
    this.cdr.markForCheck();
  }

  writeValue(v: string | null): void { this.value = parseTime(v); this.cdr.markForCheck(); }
  registerOnChange(fn: (v: string) => void): void { this.onChange = fn; }
  registerOnTouched(fn: () => void): void { this.onTouched = fn; }
  setDisabledState(d: boolean): void { this.disabled = d; if (d) this.isOpen = false; this.cdr.markForCheck(); }
}
