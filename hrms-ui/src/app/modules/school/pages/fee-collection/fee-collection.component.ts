import { Component, OnDestroy, OnInit, ChangeDetectorRef, inject } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { Subject, Subscription, debounceTime, distinctUntilChanged, switchMap, of, catchError } from 'rxjs';
import { ToastService } from '../../../../core/services/toast.service';
import { SchoolService } from '../../../../core/services/school.service';
import {
  CollectionDay, CollectionStudent, CollectionStudentRow, DueMonth, FamilyMember, FeeCollectionService, FeeReceiptView, ReceiptFormat
} from '../../../../core/services/fee-collection.service';
import { MoneyPipe } from '../../../../shared/pipes/money.pipe';
import { money } from '../../../../core/country';

interface PayRow { method: string; amount: number | null; reference: string; }

/**
 * School → Fee Collection (India schools): the fee counter. Find the student (name, admission
 * no., parent's name or phone), tick the months being paid — overdue, this month, or months ahead —
 * and record what the parent hands over, split across cash / UPI / card / cheque if needed. Paying
 * less leaves the latest month part-paid; paying more keeps the extra as advance, used first next
 * time. Then print the receipt: A4 (office + parent copy), A5 or an 80 mm thermal slip.
 */
@Component({
  selector: 'app-fee-collection',
  standalone: true,
  imports: [CommonModule, FormsModule, RouterLink, MoneyPipe],
  templateUrl: './fee-collection.component.html',
  styleUrls: ['../../school-shared.scss', './fee-collection.component.scss']
})
export class FeeCollectionComponent implements OnInit, OnDestroy {
  private api = inject(FeeCollectionService);
  private school = inject(SchoolService);
  private toast = inject(ToastService);
  private cdr = inject(ChangeDetectorRef);

  // search
  query = '';
  results: CollectionStudentRow[] = [];
  searching = false;
  private search$ = new Subject<string>();
  private sub?: Subscription;

  // the student at the counter
  current: CollectionStudent | null = null;
  loadingStudent = false;
  selected = new Set<number>();
  useAdvance = true;
  rows: PayRow[] = [];
  /** The office typed the amounts themselves: don't overwrite them when ticking months. */
  amountsEdited = false;
  paidOn = '';
  note = '';
  collecting = false;

  // family payment: brothers and sisters paid together with the student
  family: FamilyMember[] = [];
  together = new Map<number, CollectionStudent>();
  loadingSibling: number | null = null;
  /** Who keeps money left over as advance (family payment). */
  advanceKeeper: number | null = null;

  get familyMode(): boolean { return this.together.size > 0; }

  /** The children at the counter: the student, then the brothers and sisters paid with them. */
  get children(): CollectionStudent[] { return this.current ? [this.current, ...this.together.values()] : []; }

  get allMonths(): DueMonth[] { return this.children.flatMap(c => c.months); }

  get totalAdvance(): number { return this.children.reduce((s, c) => s + Math.max(0, c.advance), 0); }

  toggleSibling(m: FamilyMember): void {
    if (this.together.has(m.id)) {
      const months = this.together.get(m.id)!.months;
      months.forEach(x => this.selected.delete(x.id));
      this.together.delete(m.id);
      if (this.advanceKeeper === m.id) this.advanceKeeper = this.current?.student.id ?? null;
      this.refreshAmounts();
      return;
    }
    this.loadingSibling = m.id;
    this.api.student(m.id).subscribe({
      next: s => {
        this.loadingSibling = null;
        this.together.set(m.id, s);
        s.months.filter(x => !x.isFuture).forEach(x => this.selected.add(x.id));
        this.refreshAmounts();
        this.cdr.markForCheck();
      },
      error: err => {
        this.loadingSibling = null;
        this.toast.error('Fee Collection', err?.error?.message ?? 'Could not open the child.');
        this.cdr.markForCheck();
      }
    });
  }

  // after collecting / viewing a receipt
  receipt: FeeReceiptView | null = null;
  cancelling: { id: number; receiptNo: string; reason: string; busy: boolean } | null = null;
  day: CollectionDay | null = null;
  showDay = false;

  ngOnInit(): void {
    this.sub = this.search$.pipe(
      debounceTime(250),
      distinctUntilChanged(),
      switchMap(q => { this.searching = true; return this.api.search(q).pipe(catchError(() => of([] as CollectionStudentRow[]))); })
    ).subscribe(r => { this.results = r; this.searching = false; this.cdr.markForCheck(); });
    this.search$.next('');
    this.loadDay();
  }

  ngOnDestroy(): void { this.sub?.unsubscribe(); }

  onQuery(): void { this.search$.next(this.query.trim()); }

  /** Reload the list (its "due" figures change after a collection). */
  private refreshResults(): void {
    this.api.search(this.query.trim()).subscribe({ next: r => { this.results = r; this.cdr.markForCheck(); }, error: () => {} });
  }

  loadDay(): void {
    this.api.day().subscribe({ next: d => { this.day = d; this.cdr.markForCheck(); }, error: () => {} });
  }

  // ── student ──

  open(id: number): void {
    this.loadingStudent = true;
    this.api.student(id).subscribe({
      next: s => {
        this.current = s;
        this.loadingStudent = false;
        this.paidOn = s.today;
        this.note = '';
        this.useAdvance = true;
        this.amountsEdited = false;
        // Tick everything due up to this month; months ahead stay unticked (advance payment)
        this.selected = new Set(s.months.filter(m => !m.isFuture).map(m => m.id));
        this.rows = [{ method: 'Cash', amount: null, reference: '' }];
        this.together = new Map();
        this.family = [];
        this.advanceKeeper = s.student.id;
        this.refreshAmounts();
        this.cdr.markForCheck();
        // Brothers and sisters, for paying together
        this.api.family(id).subscribe({
          next: f => { if (this.current?.student.id === id) { this.family = f.filter(x => x.id !== id); this.cdr.markForCheck(); } },
          error: () => {}
        });
      },
      error: err => {
        this.loadingStudent = false;
        this.toast.error('Fee Collection', err?.error?.message ?? 'Could not open the student.');
        this.cdr.markForCheck();
      }
    });
  }

  close(): void { this.current = null; this.receipt = null; }

  feesText(m: DueMonth): string {
    return m.lines.map(l => l.description.replace(/ — .*$/, '')).join(', ');
  }

  toggle(m: DueMonth): void {
    this.selected.has(m.id) ? this.selected.delete(m.id) : this.selected.add(m.id);
    this.refreshAmounts();
  }

  selectMonths(which: 'due' | 'all' | 'none'): void {
    const months = this.allMonths;
    this.selected = new Set(which === 'none' ? [] : months.filter(m => which === 'all' || !m.isFuture).map(m => m.id));
    this.refreshAmounts();
  }

  private dueOf(months: DueMonth[]): number {
    return months.filter(m => this.selected.has(m.id)).reduce((s, m) => s + m.balance, 0);
  }

  /** Sum of the ticked months still due (all the children at the counter). */
  get selectedDue(): number { return this.dueOf(this.allMonths); }

  /** Each child's own advance pays only that child's months. */
  get advanceUsed(): number {
    if (!this.useAdvance) return 0;
    return this.round(this.children.reduce((s, c) => s + Math.min(Math.max(0, c.advance), this.dueOf(c.months)), 0));
  }

  /** What the parent has to hand over for the ticked months. */
  get toPay(): number { return Math.max(0, this.round(this.selectedDue - this.advanceUsed)); }

  get received(): number { return this.round(this.rows.reduce((s, r) => s + (Number(r.amount) || 0), 0)); }

  /** > 0: still short (the latest month stays part-paid); < 0: extra, kept as advance. */
  get remaining(): number { return this.round(this.toPay - this.received); }

  /** Keep the first amount equal to what's due until the office types amounts themselves. */
  refreshAmounts(): void {
    if (this.amountsEdited || this.rows.length === 0) return;
    this.rows = [{ ...this.rows[0], amount: this.toPay || null }];
  }

  onAmountChange(): void { this.amountsEdited = true; }

  /** Split: add another way of paying with whatever is still to pay (default UPI). */
  addRow(): void {
    this.amountsEdited = true;
    const used = new Set(this.rows.map(r => r.method));
    const method = (this.current?.methods ?? []).find(m => !used.has(m) && m !== 'Cash') ?? 'UPI';
    this.rows.push({ method, amount: this.remaining > 0 ? this.remaining : null, reference: '' });
  }

  removeRow(i: number): void { this.rows.splice(i, 1); this.amountsEdited = true; }

  collect(): void {
    const s = this.current;
    if (!s) return;
    if (this.received <= 0 && this.advanceUsed <= 0) { this.toast.error('Fee Collection', 'Enter the amount received.'); return; }
    if (this.selected.size === 0 && this.received <= 0) { this.toast.error('Fee Collection', 'Tick the months being paid.'); return; }
    this.collecting = true;
    this.api.collect({
      studentId: s.student.id,
      invoiceIds: [...this.selected],
      payments: this.rows.filter(r => Number(r.amount) > 0)
        .map(r => ({ method: r.method, amount: Number(r.amount), reference: r.method === 'Cash' ? null : (r.reference.trim() || null) })),
      useAdvance: this.useAdvance,
      paidOn: this.paidOn || null,
      note: this.note.trim() || null,
      ...(this.familyMode ? { studentIds: this.children.map(c => c.student.id), advanceStudentId: this.advanceKeeper } : {})
    }).subscribe({
      next: r => {
        this.collecting = false;
        this.receipt = { ...r, studentId: s.student.id };
        this.duplicateCopy = false;
        this.toast.success('Collected', `${r.familyReceiptNo ?? r.receiptNo}: ${money(r.amountReceived)} from ${r.studentName}.`);
        this.loadDay();
        this.refreshResults();
        this.cdr.markForCheck();
      },
      error: err => {
        this.collecting = false;
        this.toast.error('Fee Collection', err?.error?.message ?? 'Could not record the payment.');
        this.cdr.markForCheck();
      }
    });
  }

  /** After the receipt: back to the same student (fresh figures) for anything else. */
  afterReceipt(): void {
    const id = this.receipt?.studentId;
    this.receipt = null;
    if (id) this.open(id);
  }

  // ── receipts ──

  /**
   * Print a receipt (a family payment prints as one family receipt); duplicate marks a reprint
   * "DUPLICATE" — the copy given right after collecting is the original.
   */
  print(id: number, format: ReceiptFormat, familyNo?: string | null, duplicate = false): void {
    this.school.openBlob(familyNo ? this.api.familyPdf(familyNo, format, duplicate) : this.api.receiptPdf(id, format, duplicate));
  }

  /** The receipt dialog prints duplicates, except right after collecting. */
  duplicateCopy = false;

  viewReceipt(id: number, familyNo?: string | null): void {
    (familyNo ? this.api.familyReceipt(familyNo) : this.api.receipt(id)).subscribe({
      next: r => { this.receipt = r; this.duplicateCopy = true; this.showDay = false; this.cdr.markForCheck(); },
      error: err => this.toast.error('Receipt', err?.error?.message ?? 'Could not open the receipt.')
    });
  }

  askCancel(r: { id: number; receiptNo: string }): void { this.cancelling = { id: r.id, receiptNo: r.receiptNo, reason: '', busy: false }; }

  confirmCancel(): void {
    const c = this.cancelling;
    if (!c) return;
    if (!c.reason.trim()) { this.toast.error('Cancel receipt', 'Say why it is cancelled.'); return; }
    c.busy = true;
    this.api.cancel(c.id, c.reason.trim()).subscribe({
      next: r => {
        this.cancelling = null;
        this.toast.success('Cancelled', `${r.receiptNo} was cancelled and its months are due again.`);
        if (this.receipt?.id === r.id) this.receipt = r;
        this.loadDay();
        if (this.current) this.open(this.current.student.id);
        this.cdr.markForCheck();
      },
      error: err => { c.busy = false; this.toast.error('Cancel receipt', err?.error?.message ?? 'Could not cancel it.'); this.cdr.markForCheck(); }
    });
  }

  private round(v: number): number { return Math.round(v * 100) / 100; }
}
