import { ChangeDetectorRef, Component, EventEmitter, Input, OnChanges, Output, SimpleChanges, inject } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { toSignal } from '@angular/core/rxjs-interop';
import { Observable } from 'rxjs';
import { saveBlob } from '../../../../core/file-preview';
import { BranchService } from '../../../../core/services/branch.service';
import { DayBook, DayLine, ExpensesService, NamedId, blobError } from '../../../../core/services/expenses.service';
import { ToastService } from '../../../../core/services/toast.service';
import { DateInputComponent } from '../../../../shared/components/date-input/date-input.component';
import { InputModalComponent } from '../../../../shared/components/input-modal/input-modal.component';
import { MoneyPipe } from '../../../../shared/pipes/money.pipe';

/** One day of a cash box: opening cash, money in and out, closing cash; and closing the day with the cash counted. */
@Component({
  selector: 'app-day-book',
  standalone: true,
  imports: [CommonModule, FormsModule, DateInputComponent, InputModalComponent, MoneyPipe],
  templateUrl: './day-book.component.html',
  styleUrls: ['../../school-shared.scss', './day-book.component.scss']
})
export class DayBookComponent implements OnChanges {
  /** The branch chosen on the page (null: the first one). */
  @Input() branchId: number | null = null;
  /** Changed by the page when an entry was added. */
  @Input() version = 0;
  @Output() branchPicked = new EventEmitter<number>();
  private api = inject(ExpensesService);
  private toast = inject(ToastService);
  private cdr = inject(ChangeDetectorRef);
  readonly branch = toSignal(inject(BranchService).info$);

  d: DayBook | null = null;
  date: string | null = null;
  loading = false;
  error = '';
  busy = false;

  startForm: { date: string; cash: number | null } | null = null;
  closeForm: { counted: number | null; reason: string } | null = null;
  reopening = false;
  formError = '';

  ngOnChanges(c: SimpleChanges): void { if (c['branchId'] && !c['branchId'].firstChange && this.branchId === this.d?.branchId) return; this.load(); }

  load(): void {
    this.loading = true;
    this.take(this.api.day(this.date, this.branchId));
  }
  private take(call: Observable<DayBook>, done?: () => void): void {
    call.subscribe({
      next: d => {
        const branch = this.d?.branchId;
        this.d = d; this.date = d.started ? d.date : null; this.loading = this.busy = false; this.error = this.formError = '';
        if (d.branchId != null && d.branchId !== branch && d.branches.length) this.branchPicked.emit(d.branchId);
        done?.(); this.cdr.markForCheck();
      },
      error: err => {
        const msg = err?.error?.message ?? 'Could not load the day book.';
        this.loading = this.busy = false;
        if (this.startForm || this.closeForm) this.formError = msg; else if (this.d) this.toast.error('Day book', msg); else this.error = msg;
        this.cdr.markForCheck();
      }
    });
  }

  move(days: number): void {
    const x = new Date(this.date + 'T00:00:00Z'); x.setUTCDate(x.getUTCDate() + days);
    this.date = x.toISOString().slice(0, 10); this.load();
  }
  kindText(l: DayLine): string { return { Fees: 'Fees', Online: 'Online fees', Income: 'Money in', Expense: 'Expense', Refund: 'Deposit', Transfer: 'Bank', Store: 'School store' }[l.kind]; }
  branchName(list: NamedId[], id: number | null): string { return list.find(b => b.id === id)?.name ?? ''; }

  // ── Start ──
  openStart(): void { this.formError = ''; this.startForm = { date: this.d!.started ? this.d!.startDate : this.d!.today, cash: this.d!.started ? this.d!.startCash : null }; }
  saveStart(): void {
    const f = this.startForm!;
    this.formError = !f.date ? 'Choose the first day.' : f.cash == null || Number(f.cash) < 0 ? 'Enter the cash in the box that morning (0 if it was empty).' : '';
    if (this.formError) return;
    this.busy = true; this.date = null;
    this.take(this.api.start(this.d!.branchId, f.date, Number(f.cash)), () => { this.startForm = null; this.toast.success('Day book', 'Saved.'); });
  }

  // ── Close and open again ──
  get difference(): number { return Math.round((Number(this.closeForm?.counted) - this.d!.cash) * 100) / 100; }
  openClose(): void { this.formError = ''; this.closeForm = { counted: null, reason: '' }; }
  saveClose(): void {
    const f = this.closeForm!, d = this.d!;
    this.formError = f.counted == null || Number(f.counted) < 0 ? 'Enter the cash you counted.' : this.difference !== 0 && !f.reason.trim() ? 'Write why the cash doesn\'t match.' : '';
    if (this.formError) return;
    this.busy = true;
    this.take(this.api.close(d.branchId, d.date, Number(f.counted), d.cash, f.reason.trim() || null), () => { this.closeForm = null; this.toast.success('Day book', 'The day is closed.'); });
  }
  reopen(reason: string): void {
    this.reopening = false; this.busy = true;
    this.take(this.api.reopen(this.d!.branchId, this.d!.date, reason), () => this.toast.success('Day book', 'The day is open again.'));
  }

  download(format: 'pdf' | 'xlsx'): void {
    this.busy = true;
    this.api.exportDay(this.d!.date, this.d!.branchId, format).subscribe({
      next: b => { this.busy = false; saveBlob(b, `Day-book-${this.d!.date}.${format}`); this.cdr.markForCheck(); },
      error: async err => { this.busy = false; this.toast.error('Day book', await blobError(err, 'Could not make the file.')); this.cdr.markForCheck(); }
    });
  }
}
