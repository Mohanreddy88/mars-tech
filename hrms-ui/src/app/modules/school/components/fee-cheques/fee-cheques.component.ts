import { ChangeDetectorRef, Component, EventEmitter, OnInit, Output, inject } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { money } from '../../../../core/country';
import { CHEQUE_STATUS_LABELS, ChequeList, ChequeStatus, FeeCheque, FeeChequesService } from '../../../../core/services/fee-cheques.service';
import { FeeCollectionService } from '../../../../core/services/fee-collection.service';
import { SchoolService } from '../../../../core/services/school.service';
import { ToastService } from '../../../../core/services/toast.service';
import { DateInputComponent } from '../../../../shared/components/date-input/date-input.component';
import { MoneyPipe } from '../../../../shared/pipes/money.pipe';

/**
 * Fees → Cheques (India): cheques given by parents. "Cleared" makes the receipt and tells the parents;
 * "Bounced" keeps the reason — the fees were never marked paid, so there is nothing to undo.
 */
@Component({
  selector: 'app-fee-cheques',
  standalone: true,
  imports: [CommonModule, FormsModule, DateInputComponent, MoneyPipe],
  templateUrl: './fee-cheques.component.html',
  styleUrls: ['../../school-shared.scss', './fee-cheques.component.scss']
})
export class FeeChequesComponent implements OnInit {
  private api = inject(FeeChequesService);
  private receipts = inject(FeeCollectionService);
  private school = inject(SchoolService);
  private toast = inject(ToastService);
  private cdr = inject(ChangeDetectorRef);

  /** How many wait for the bank (the badge on the tab). */
  @Output() pendingChange = new EventEmitter<number>();

  readonly labels = CHEQUE_STATUS_LABELS;
  readonly reasons = ['Insufficient funds', 'Signature does not match', 'Payment stopped by the parent', 'Account closed', 'Date or amount written wrongly'];
  status: ChequeStatus | '' = 'Pending';
  search = '';
  data: ChequeList | null = null;
  loading = true;
  /** The window open for one cheque. */
  act: { kind: 'clear' | 'bounce' | 'remove'; cheque: FeeCheque; date: string; reason: string; tell: boolean; busy: boolean; error: string } | null = null;

  ngOnInit(): void { this.load(); }

  load(): void {
    this.loading = true;
    this.api.list(this.status).subscribe({
      next: d => { this.data = d; this.loading = false; this.pendingChange.emit(d.pending); this.cdr.markForCheck(); },
      error: err => { this.loading = false; this.toast.error('Cheques', err?.error?.message ?? 'Could not load the cheques.'); this.cdr.markForCheck(); }
    });
  }

  get shown(): FeeCheque[] {
    const q = this.search.trim().toLowerCase();
    return (this.data?.cheques ?? []).filter(c => !q || [c.studentName, c.chequeNo, c.bankName, c.parentName, c.slipNo, c.receiptNo].some(v => v?.toLowerCase().includes(q)));
  }

  /** Dated later than today: the bank won't take it yet. */
  postDated(c: FeeCheque): boolean { return c.status === 'Pending' && c.chequeDate > (this.data?.today ?? ''); }

  open(kind: 'clear' | 'bounce' | 'remove', cheque: FeeCheque): void {
    this.act = { kind, cheque, date: this.data?.today ?? '', reason: '', tell: true, busy: false, error: '' };
  }

  save(): void {
    const a = this.act;
    if (!a) return;
    if (a.kind === 'clear' && !a.date) { a.error = 'Choose the date.'; return; }
    if (a.kind !== 'clear' && !a.reason.trim()) { a.error = a.kind === 'bounce' ? 'Say why the bank returned it.' : 'Say why it is removed.'; return; }
    a.busy = true; a.error = '';
    const id = a.cheque.id;
    const done = (title: string, text: string) => { this.act = null; this.toast.success(title, text); this.load(); };
    const error = (err: { error?: { message?: string } }) => { a.busy = false; a.error = err?.error?.message ?? 'Could not save.'; this.cdr.markForCheck(); };
    if (a.kind === 'clear')
      this.api.clear(id, a.date).subscribe({ next: r => done('Cheque cleared', `Receipt ${r.cheque.receiptNo} for ${money(r.cheque.amount)} was made and the parents were told.`), error });
    else if (a.kind === 'bounce')
      this.api.bounce(id, a.reason.trim(), a.tell).subscribe({ next: () => done('Cheque bounced', 'No receipt was made; the fees are still due.'), error });
    else this.api.remove(id, a.reason.trim()).subscribe({ next: () => done('Cheque removed', 'The fees are still due.'), error });
  }

  slip(c: FeeCheque): void { this.school.openBlob(this.api.slip(c.id, 'a5'), `${c.slipNo}.pdf`); }

  receipt(c: FeeCheque): void {
    if (!c.receiptId || !c.receiptNo) return;
    this.school.openBlob(c.receiptNo.includes('FAM-') ? this.receipts.familyPdf(c.receiptNo, 'a4') : this.receipts.receiptPdf(c.receiptId, 'a4'), `Receipt-${c.receiptNo}.pdf`);
  }
}
