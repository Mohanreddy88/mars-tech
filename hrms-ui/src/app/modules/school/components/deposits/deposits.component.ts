import { ChangeDetectorRef, Component, OnInit, inject } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { SchoolFeesService, StudentDepositRow, rm } from '../../../../core/services/school-fees.service';
import { country } from '../../../../core/country';
import { schoolToday } from '../../../../core/services/school-day.service';
import { DateInputComponent } from '../../../../shared/components/date-input/date-input.component';
import { ToastService } from '../../../../core/services/toast.service';

/**
 * School → Fees → Deposits: refundable deposits the school holds (billed in each child's second
 * month). At the end of the year: refund (cash / transfer, with a note) or deduct from one of the
 * child's unpaid invoices. Same as the app.
 */
@Component({
  selector: 'app-deposits',
  standalone: true,
  imports: [CommonModule, FormsModule, DateInputComponent],
  templateUrl: './deposits.component.html',
  styleUrls: ['../../school-shared.scss']
})
export class DepositsComponent implements OnInit {
  private fees = inject(SchoolFeesService);
  private toast = inject(ToastService);
  private cdr = inject(ChangeDetectorRef);

  readonly rm = rm;
  /** India: the refund goes into the day book, so it says how and when it was paid. */
  readonly isIndia = country().code === 'IN';
  readonly methods = ['Cash', 'UPI', 'Bank transfer', 'Cheque', 'Card'];
  readonly today = schoolToday();
  method: string | null = null;
  refundedOn = this.today;

  all = false;
  rows: StudentDepositRow[] = [];
  loading = true;

  settling: StudentDepositRow | null = null;
  how: 'refund' | 'deduct' = 'refund';
  invoiceId: number | null = null;
  note = '';
  busy = false;

  get heldTotal(): number { return this.rows.filter(r => r.state === 'Held').reduce((s, r) => s + r.amount, 0); }
  get notPaidTotal(): number { return this.rows.filter(r => r.state === 'NotPaid').reduce((s, r) => s + r.amount, 0); }
  readonly stateLabel: Record<string, string> = { NotPaid: 'Not paid yet', Held: 'Held (paid)', Refunded: 'Refunded', Deducted: 'Deducted' };

  ngOnInit(): void { this.load(); }

  load(): void {
    this.loading = true;
    this.fees.getDeposits(this.all).subscribe({
      next: r => { this.rows = r; this.loading = false; this.cdr.markForCheck(); },
      error: err => { this.loading = false; this.toast.error('Deposits', err?.error?.message ?? 'Could not load.'); this.cdr.markForCheck(); }
    });
  }

  start(r: StudentDepositRow): void {
    this.settling = r;
    this.how = 'refund';
    this.invoiceId = r.openInvoices[0]?.id ?? null;
    this.note = '';
    this.method = null;
    this.refundedOn = this.today;
  }

  confirm(): void {
    const r = this.settling;
    if (!r) return;
    if (this.how === 'deduct' && !this.invoiceId) { this.toast.error('Deposit', 'Choose the invoice.'); return; }
    if (this.how === 'refund' && this.isIndia && (!this.method || !this.refundedOn)) { this.toast.error('Deposit', 'Choose how and when the money was returned.'); return; }
    const refund = this.how === 'refund' && this.isIndia;
    this.busy = true;
    this.fees.settleDeposit(r.id, this.how, this.how === 'deduct' ? this.invoiceId : null, this.note.trim() || null,
      refund ? this.method : null, refund ? this.refundedOn : null).subscribe({
      next: () => {
        this.busy = false;
        this.settling = null;
        this.toast.success('Deposit', this.how === 'refund' ? `${r.childName}'s deposit marked refunded.` : `Deducted from the invoice.`);
        this.load();
      },
      error: err => { this.busy = false; this.toast.error('Deposit', err?.error?.message ?? 'Could not save.'); this.cdr.markForCheck(); }
    });
  }

  monthName(y: number, m: number): string { return new Date(y, m - 1, 1).toLocaleDateString(undefined, { month: 'short', year: 'numeric' }); }
}
