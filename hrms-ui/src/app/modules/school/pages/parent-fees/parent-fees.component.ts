import { Component, OnDestroy, OnInit, ChangeDetectorRef, inject } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { RouterModule } from '@angular/router';
import { Subscription, firstValueFrom } from 'rxjs';
import { SchoolService } from '../../../../core/services/school.service';
import { SchoolFeesService, InvoiceDetail, PaymentClaim, PAYMENT_METHODS, rm } from '../../../../core/services/school-fees.service';
import { schoolToday } from '../../../../core/services/school-day.service';
import { country } from '../../../../core/country';
import { CHEQUE_ERROR, validChequeNo } from '../../../../shared/india-ids';
import { ToastService } from '../../../../core/services/toast.service';
import { PriceTermsComponent } from '../../components/price-terms/price-terms.component';
import { OnlinePaymentsService, OnlinePaymentResult, OnlinePayOptions } from '../../../../core/services/online-payments.service';

import { DateInputComponent } from '../../../../shared/components/date-input/date-input.component';
type InvoiceFilter = 'all' | 'topay' | 'waiting' | 'rejected' | 'paid';

/** Parent portal → Fees: my children's invoices, what's still to pay, receipts. */
@Component({
  selector: 'app-parent-fees',
  standalone: true,
  imports: [DateInputComponent, CommonModule, FormsModule, RouterModule, PriceTermsComponent],
  templateUrl: './parent-fees.component.html',
  styleUrls: ['../../school-shared.scss', './parent-fees.component.scss']
})
export class ParentFeesComponent implements OnInit, OnDestroy {
  private school = inject(SchoolService);
  private fees = inject(SchoolFeesService);
  private toast = inject(ToastService);
  private cdr = inject(ChangeDetectorRef);
  private online = inject(OnlinePaymentsService);
  private subs = new Subscription();

  readonly rm = rm;
  /**
   * Ways a parent reports paying from home (cash is paid at the office, which records it). With
   * "Pay online" on, "Online" isn't one of them: online payments go through Razorpay and need no report.
   */
  get methods(): string[] {
    // India: UPI instead of Malaysia's DuitNow
    const all = country().code === 'IN' ? ['UPI', 'Bank transfer', 'Card', 'Cheque', 'Online'] : PAYMENT_METHODS;
    return all.filter(m => m !== 'Cash' && !(this.onlinePay && m === 'Online'));
  }
  readonly currency = country().currencySymbol;
  readonly today = schoolToday();

  // "I've paid"
  paying: InvoiceDetail | null = null;
  pay = { amount: 0, paidOn: schoolToday(), method: 'Bank transfer', reference: '', note: '' };
  slip: File | null = null;
  paySaving = false;
  payError = '';

  invoices: InvoiceDetail[] = [];
  outstanding = 0;
  /** Cheques the school holds until the bank clears them. */
  cheques: { chequeNo: string; amount: number; receivedOn: string }[] = [];
  instructions: string | null = null;
  loading = true;

  // Pay online (India, Razorpay): null = the school doesn't take online payments
  onlinePay: OnlinePayOptions | null = null;
  payOnline: {
    picked: Set<number>;
    amount: number;
    /** pick → paying (Razorpay window open / checking) → done */
    step: 'pick' | 'paying' | 'done';
    error: string;
    result: OnlinePaymentResult | null;
  } | null = null;
  open = new Set<number>();

  /** Invoices tab or the school's price list (Fees & terms). */
  tab: 'invoices' | 'terms' = 'invoices';
  /** Invoice filter chips. */
  filter: InvoiceFilter = 'all';
  readonly filters: { key: InvoiceFilter; label: string }[] = [
    { key: 'all', label: 'All' },
    { key: 'topay', label: 'To pay' },
    { key: 'waiting', label: 'Waiting for school' },
    { key: 'rejected', label: 'Not confirmed' },
    { key: 'paid', label: 'Paid' },
  ];

  count(f: InvoiceFilter): number { return this.invoices.filter(i => this.matches(i, f)).length; }

  private matches(i: InvoiceDetail, f: InvoiceFilter): boolean {
    switch (f) {
      case 'topay': return i.balance > 0 && !this.pendingClaim(i);
      case 'waiting': return !!this.pendingClaim(i);
      case 'rejected': return !!this.rejectedClaim(i);
      case 'paid': return i.balance <= 0;
      default: return true;
    }
  }

  private get shown(): InvoiceDetail[] { return this.invoices.filter(i => this.matches(i, this.filter)); }
  get unpaid(): InvoiceDetail[] { return this.shown.filter(i => i.balance > 0); }
  get paid(): InvoiceDetail[] { return this.shown.filter(i => i.balance <= 0); }

  ngOnInit(): void {
    this.subs.add(this.school.liveFees$.subscribe(() => this.load(true)));
    this.school.loadMe().subscribe();
    this.load();
  }

  ngOnDestroy(): void { this.subs.unsubscribe(); }

  load(quiet = false): void {
    if (!quiet) this.loading = true;
    this.fees.mine().subscribe({
      next: r => {
        this.invoices = r.invoices;
        this.outstanding = r.outstanding;
        this.instructions = r.paymentInstructions;
        this.onlinePay = r.onlinePay;
        this.cheques = r.cheques ?? [];
        this.loading = false;
        // Unpaid ones start opened
        if (!quiet) this.unpaid.forEach(i => this.open.add(i.id));
        this.cdr.markForCheck();
      },
      error: err => {
        this.loading = false;
        this.toast.error('Load Failed', err?.error?.message ?? 'Could not load your fees.');
        this.cdr.markForCheck();
      }
    });
  }

  /** A payment this parent reported that the office hasn't checked yet. */
  pendingClaim(i: InvoiceDetail): PaymentClaim | undefined { return i.claims?.find(c => c.status === 'Pending'); }

  /** The latest report, if the office couldn't confirm it (and nothing newer is waiting). */
  rejectedClaim(i: InvoiceDetail): PaymentClaim | undefined {
    // Paid since (online, or at the office): the old rejected report doesn't matter any more
    if (i.balance <= 0) return undefined;
    const latest = i.claims?.[0];
    return latest?.status === 'Rejected' ? latest : undefined;
  }

  openPay(i: InvoiceDetail): void {
    this.paying = i;
    this.pay = { amount: i.balance, paidOn: schoolToday(), method: 'Bank transfer', reference: '', note: '' };
    this.slip = null;
    this.payError = '';
  }

  pickSlip(input: HTMLInputElement): void {
    const f = input.files?.[0] ?? null;
    if (f && f.size > 5 * 1024 * 1024) { this.payError = 'The file must be 5 MB or smaller.'; input.value = ''; return; }
    this.slip = f;
    this.payError = '';
  }

  /** India: a cheque number has exactly 6 digits. */
  get cheque(): boolean { return country().code === 'IN' && this.pay.method === 'Cheque'; }

  submitPay(): void {
    const i = this.paying;
    if (!i) return;
    if (!(this.pay.amount > 0)) { this.payError = 'Enter the amount you paid.'; return; }
    if (this.pay.amount > i.balance) { this.payError = 'That is more than the balance (' + rm(i.balance) + ').'; return; }
    if (this.cheque && this.pay.reference.trim() && !validChequeNo(this.pay.reference)) { this.payError = CHEQUE_ERROR; return; }
    this.paySaving = true;
    this.payError = '';
    this.fees.createClaim(i.id, {
      amount: +this.pay.amount, paidOn: this.pay.paidOn, method: this.pay.method,
      reference: this.pay.reference.trim() || null, note: this.pay.note.trim() || null
    }, this.slip).subscribe({
      next: () => {
        this.paySaving = false;
        this.paying = null;
        this.toast.success('Sent to the school', 'The office will check it and send your receipt.');
        this.load(true);
      },
      error: err => { this.paySaving = false; this.payError = err?.error?.message ?? 'Could not send.'; this.cdr.markForCheck(); }
    });
  }

  // ── Pay online ──

  /** Fees that can be paid online (not waiting for the office to confirm an "I've paid"). */
  get payable(): InvoiceDetail[] {
    return this.invoices.filter(i => i.balance > 0 && !this.pendingClaim(i))
      .sort((a, b) => a.year - b.year || a.month - b.month || a.id - b.id);
  }

  get pickedDue(): number {
    const p = this.payOnline;
    return p ? this.payable.filter(i => p.picked.has(i.id)).reduce((s, i) => s + i.balance, 0) : 0;
  }

  /** The smallest amount allowed for what's ticked. */
  get minPay(): number {
    const o = this.onlinePay;
    if (!o) return 0;
    return o.allowPart ? Math.min(o.minAmount, this.pickedDue) : this.pickedDue;
  }

  /** Opens "Pay online" with one fee ticked, or every fee that's due. */
  openPayOnline(i?: InvoiceDetail): void {
    const picked = new Set(i ? [i.id] : this.payable.map(x => x.id));
    this.payOnline = { picked, amount: 0, step: 'pick', error: '', result: null };
    this.payOnline.amount = this.pickedDue;
  }

  togglePick(id: number): void {
    const p = this.payOnline;
    if (!p) return;
    p.picked.has(id) ? p.picked.delete(id) : p.picked.add(id);
    p.amount = this.pickedDue;
    p.error = '';
  }

  closePayOnline(): void {
    if (this.payOnline?.step === 'paying') return;
    const paid = this.payOnline?.step === 'done';
    this.payOnline = null;
    if (paid) this.load(true);
  }

  async startPayOnline(): Promise<void> {
    const p = this.payOnline;
    if (!p || p.step !== 'pick') return;
    const due = this.pickedDue;
    const amount = Math.round(+p.amount * 100) / 100;
    if (p.picked.size === 0) { p.error = 'Tick the fees to pay.'; return; }
    if (!(amount > 0)) { p.error = 'Enter the amount to pay.'; return; }
    if (amount > due) { p.error = 'That is more than what\'s due (' + rm(due) + ').'; return; }
    if (amount < this.minPay) { p.error = 'The smallest amount you can pay is ' + rm(this.minPay) + '.'; return; }

    p.step = 'paying';
    p.error = '';
    this.cdr.markForCheck();
    try {
      const order = await firstValueFrom(this.online.start([...p.picked], amount));
      const outcome = await this.online.openCheckout(order);
      if (outcome.kind === 'closed') {
        this.online.failed(order.id, 'Closed without paying.').subscribe({ error: () => {} });
        p.step = 'pick';
      } else if (outcome.kind === 'failed') {
        this.online.failed(order.id, outcome.reason).subscribe({ error: () => {} });
        p.step = 'pick';
        p.error = outcome.reason + ' No money was taken. You can try again.';
      } else {
        let result = await firstValueFrom(this.online.verify(order.id,
          { orderId: outcome.orderId, paymentId: outcome.paymentId, signature: outcome.signature }));
        // Being recorded (the bank was slow): ask again a few times
        for (let n = 0; n < 5 && result.status !== 'Paid'; n++) {
          await new Promise(r => setTimeout(r, 3000));
          result = await firstValueFrom(this.online.get(order.id));
        }
        p.result = result;
        p.step = 'done';
      }
    } catch (err: any) {
      p.step = 'pick';
      p.error = err?.error?.message ?? err?.message ?? 'Online payment could not start. Please try again.';
    }
    this.cdr.markForCheck();
  }

  toggle(id: number): void { this.open.has(id) ? this.open.delete(id) : this.open.add(id); }
  pdf(id: number): void { this.school.openBlob(this.fees.invoicePdf(id), `Invoice-${id}.pdf`); }
  receipt(id: number): void { this.school.openBlob(this.fees.receiptPdf(id), `Receipt-${id}.pdf`); }
}
