import { ChangeDetectionStrategy, ChangeDetectorRef, Component, Input, OnDestroy, ViewChild, forwardRef, inject } from '@angular/core';
import { ControlValueAccessor, NG_VALUE_ACCESSOR } from '@angular/forms';
import { DateAdapter, MAT_DATE_FORMATS, MAT_DATE_LOCALE } from '@angular/material/core';
import { MatCalendar, MatDatepicker, MatDatepickerModule } from '@angular/material/datepicker';
import { Subject, takeUntil } from 'rxjs';
import { DMY_FORMATS, DmyDateAdapter, MONTH_FORMATS, MONTH_NAMES, fromIsoDate, toIsoDate, toIsoMonth } from './date-adapter';

/**
 * The calendar's top row: month and year drop-downs (jump straight to a birth year), arrows for the
 * previous / next month, and Today / Clear.
 */
@Component({
  selector: 'app-date-picker-header',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="dp-head">
      <button type="button" class="dp-arrow" (click)="move(-1)" aria-label="Previous month"><i class="bi bi-chevron-left"></i></button>
      <select class="dp-select" [value]="month" (change)="setMonth(+$any($event.target).value)" aria-label="Month">
        @for (m of months; track $index) { <option [value]="$index" [selected]="$index === month">{{ m }}</option> }
      </select>
      <select class="dp-select" [value]="year" (change)="setYear(+$any($event.target).value)" aria-label="Year">
        @for (y of years; track y) { <option [value]="y" [selected]="y === year">{{ y }}</option> }
      </select>
      <button type="button" class="dp-arrow" (click)="move(1)" aria-label="Next month"><i class="bi bi-chevron-right"></i></button>
    </div>
    <div class="dp-quick">
      <button type="button" (click)="owner.pickToday()" [disabled]="!owner.todayAllowed"><i class="bi bi-calendar-check"></i> Today</button>
      <button type="button" (click)="owner.clear()"><i class="bi bi-x-circle"></i> Clear</button>
    </div>
  `,
  styles: [`
    :host { display: block; padding: 10px 10px 2px; }
    .dp-head { display: flex; align-items: center; gap: 6px; }
    .dp-select {
      flex: 1 1 auto; min-width: 0; height: 36px; padding: 0 8px; font-size: 14px; font-weight: 600; color: #0f172a;
      border: 1px solid #d5dce8; border-radius: 8px; background: #fff; cursor: pointer;
    }
    .dp-select:focus { outline: none; border-color: #1e3a8a; box-shadow: 0 0 0 3px rgba(30, 58, 138, .15); }
    .dp-arrow {
      flex: 0 0 36px; height: 36px; border: 1px solid #e2e8f0; border-radius: 8px; background: #f8fafc; color: #1e293b; cursor: pointer;
    }
    .dp-arrow:hover { background: #eef2ff; }
    .dp-quick { display: flex; justify-content: space-between; margin-top: 8px; }
    .dp-quick button {
      border: 0; background: transparent; color: #1e3a8a; font-size: 13px; font-weight: 600; padding: 4px 6px; border-radius: 6px; cursor: pointer;
    }
    .dp-quick button:hover:not(:disabled) { background: #eef2ff; }
    .dp-quick button:disabled { color: #94a3b8; cursor: default; }
  `]
})
export class DatePickerHeaderComponent implements OnDestroy {
  private calendar = inject<MatCalendar<Date>>(MatCalendar);
  private adapter = inject<DateAdapter<Date>>(DateAdapter);
  private cdr = inject(ChangeDetectorRef);
  /** The date box that opened this calendar (Today / Clear go through it). */
  readonly owner = inject(DateInputComponent);
  private destroyed = new Subject<void>();
  readonly months = MONTH_NAMES;

  constructor() {
    this.calendar.stateChanges.pipe(takeUntil(this.destroyed)).subscribe(() => this.cdr.markForCheck());
  }
  ngOnDestroy(): void { this.destroyed.next(); this.destroyed.complete(); }

  get month(): number { return this.calendar.activeDate.getMonth(); }
  get year(): number { return this.calendar.activeDate.getFullYear(); }

  /** Years allowed by min / max, else 80 years back to 10 ahead (birth dates of staff included). */
  get years(): number[] {
    const now = new Date().getFullYear();
    const from = this.calendar.minDate?.getFullYear() ?? now - 80;
    const to = this.calendar.maxDate?.getFullYear() ?? now + 10;
    const list: number[] = [];
    for (let y = to; y >= from; y--) list.push(y);
    if (!list.includes(this.year)) list.push(this.year);
    return list;
  }

  setMonth(m: number): void { this.go(this.year, m); }
  setYear(y: number): void { this.go(y, this.month); }
  move(by: number): void { this.go(this.year, this.month + by); }

  private go(y: number, m: number): void {
    const day = Math.min(this.calendar.activeDate.getDate(), 28);
    this.calendar.activeDate = this.adapter.clampDate(new Date(y, m, day), this.calendar.minDate, this.calendar.maxDate);
    this.calendar.currentView = 'month';
    this.cdr.markForCheck();
  }
}

/**
 * Date box used on every page instead of the browser's own date input.
 * Click anywhere in the box (or the calendar icon) for a large calendar with month / year
 * drop-downs and Today / Clear; or type the date as 15-06-2015. The form gets "yyyy-MM-dd"
 * like the browser's date input gave, so models and the API don't change.
 *
 * mode="month" picks a month instead ("yyyy-MM", shown as "Jun 2015").
 *
 *   <app-date-input inputId="dob" [(ngModel)]="child.dateOfBirth" [max]="today" />
 */
@Component({
  selector: 'app-date-input',
  standalone: true,
  imports: [MatDatepickerModule],
  changeDetection: ChangeDetectionStrategy.OnPush,
  providers: [
    { provide: NG_VALUE_ACCESSOR, useExisting: forwardRef(() => DateInputComponent), multi: true },
    { provide: DateAdapter, useClass: DmyDateAdapter },
    { provide: MAT_DATE_LOCALE, useValue: 'en-GB' },
    { provide: MAT_DATE_FORMATS, useFactory: () => inject(DateInputComponent).formats }
  ],
  template: `
    <div class="di-box" [class.disabled]="disabled">
      <input type="text" [id]="inputId || null" [class]="inputClass" [attr.aria-label]="ariaLabel || null"
             [matDatepicker]="picker" [min]="minDate" [max]="maxDate" [value]="date" [disabled]="disabled"
             [placeholder]="placeholder || (mode === 'month' ? 'Mon yyyy' : 'dd-mm-yyyy')"
             (dateChange)="typed($event.value)" (click)="open()" (keydown.alt.arrowdown)="open()" (blur)="onTouched()"
             autocomplete="off" inputmode="numeric" />
      <button type="button" class="di-icon" (click)="open()" [disabled]="disabled" tabindex="-1" aria-hidden="true">
        <i class="bi bi-calendar3"></i>
      </button>
    </div>
    <mat-datepicker #picker [startAt]="startDate" [startView]="mode === 'month' ? 'year' : 'month'"
                    [calendarHeaderComponent]="mode === 'month' ? $any(null) : header"
                    (monthSelected)="monthPicked($event)" panelClass="app-date-panel" />
  `,
  styles: [`
    :host { display: block; min-width: 130px; }
    :host(.is-invalid) input, :host(.ng-invalid.ng-touched) input { border-color: #dc2626; }
    .di-box { position: relative; }
    input {
      width: 100%; padding: 8px 34px 8px 12px; font-size: 13.5px; font-family: inherit; color: #0f172a;
      border: 1px solid #d5dce8; border-radius: 10px; background: #fff; cursor: pointer; min-height: 38px;
    }
    input:focus { outline: none; border-color: var(--area, #2563eb); box-shadow: 0 0 0 3px color-mix(in srgb, var(--area, #2563eb) 16%, transparent); }
    input:disabled { background: #f8fafc; color: #64748b; cursor: default; }
    .di-icon {
      position: absolute; right: 4px; top: 50%; transform: translateY(-50%); border: 0; background: transparent;
      color: var(--area, #475569); padding: 4px 6px; line-height: 1; cursor: pointer; border-radius: 6px;
    }
    .di-icon:disabled { color: #94a3b8; cursor: default; }
  `]
})
export class DateInputComponent implements ControlValueAccessor {
  private cdr = inject(ChangeDetectorRef);
  readonly header = DatePickerHeaderComponent;

  /** id for the inner box, so a <label for> can point at it. */
  @Input() inputId = '';
  @Input() ariaLabel = '';
  @Input() placeholder = '';
  /** Extra classes for the inner box (e.g. form-control). */
  @Input() inputClass = '';
  /** "date" (default, "yyyy-MM-dd") or "month" ("yyyy-MM"). */
  @Input() mode: 'date' | 'month' = 'date';
  /** Earliest / latest allowed date ("yyyy-MM-dd"). */
  @Input() set min(v: string | Date | null | undefined) { this.minDate = fromIsoDate(v); }
  @Input() set max(v: string | Date | null | undefined) { this.maxDate = fromIsoDate(v); }
  /** Where the calendar opens when the box is empty (e.g. six years ago for a child's birth date). */
  @Input() set startAt(v: string | Date | null | undefined) { this.startAtDate = fromIsoDate(v); }

  @ViewChild('picker') picker?: MatDatepicker<Date>;

  date: Date | null = null;
  minDate: Date | null = null;
  maxDate: Date | null = null;
  private startAtDate: Date | null = null;
  disabled = false;

  private onChange: (v: string) => void = () => {};
  onTouched: () => void = () => {};

  get formats() { return this.mode === 'month' ? MONTH_FORMATS : DMY_FORMATS; }
  get startDate(): Date | null { return this.date ?? this.startAtDate; }

  get todayAllowed(): boolean {
    const t = new Date(); t.setHours(0, 0, 0, 0);
    return !(this.minDate && t < this.minDate) && !(this.maxDate && t > this.maxDate);
  }

  open(): void { if (!this.disabled) this.picker?.open(); }

  /** Typed in the box or picked on the calendar. */
  typed(d: Date | null): void {
    if (d && isNaN(d.getTime())) return;   // half-typed: wait (the box shows it as it is)
    this.set(d);
  }

  monthPicked(d: Date): void {
    if (this.mode !== 'month') return;
    this.set(new Date(d.getFullYear(), d.getMonth(), 1));
    this.picker?.close();
  }

  pickToday(): void {
    const t = new Date(); t.setHours(0, 0, 0, 0);
    this.set(this.mode === 'month' ? new Date(t.getFullYear(), t.getMonth(), 1) : t);
    this.picker?.close();
  }

  clear(): void { this.set(null); this.picker?.close(); }

  private set(d: Date | null): void {
    this.date = d;
    this.onChange(this.mode === 'month' ? toIsoMonth(d) : toIsoDate(d));
    this.onTouched();
    this.cdr.markForCheck();
  }

  writeValue(v: string | Date | null): void { this.date = fromIsoDate(v); this.cdr.markForCheck(); }
  registerOnChange(fn: (v: string) => void): void { this.onChange = fn; }
  registerOnTouched(fn: () => void): void { this.onTouched = fn; }
  setDisabledState(d: boolean): void { this.disabled = d; this.cdr.markForCheck(); }
}
