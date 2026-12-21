import { ChangeDetectorRef, Component, OnInit, inject } from '@angular/core';
import { CommonModule, Location } from '@angular/common';
import { ActivatedRoute, Router } from '@angular/router';
import { BranchService } from '../../../../core/services/branch.service';
import { FormsModule } from '@angular/forms';
import {
  ONLINE_STATUS_LABELS, OnlinePaySettings, OnlinePaymentList, OnlinePaymentRow, OnlinePaymentStatus, OnlinePaymentsService
} from '../../../../core/services/online-payments.service';
import { FeeCollectionService } from '../../../../core/services/fee-collection.service';
import { SchoolService } from '../../../../core/services/school.service';
import { ToastService } from '../../../../core/services/toast.service';
import { rm } from '../../../../core/services/school-fees.service';

/**
 * School → Fees → Online payments (India), two screens:
 *   • payments (daily): every online payment — receipt, check one with Razorpay, refund — with a
 *     strip saying whether Razorpay is connected / test mode / on for parents;
 *   • ⚙ settings (head office, once): connect the school's own Razorpay account (its bank account is
 *     set in Razorpay), the webhook, and "Pay online" / part payments for parents.
 * Paid ones are ordinary receipts (Fee Collection). The address keeps the screen (?tab=online&view=settings).
 */
@Component({
  selector: 'app-online-payments',
  standalone: true,
  imports: [CommonModule, FormsModule],
  templateUrl: './online-payments.component.html',
  styleUrls: ['../../school-shared.scss', './online-payments.component.scss']
})
export class OnlinePaymentsComponent implements OnInit {
  private online = inject(OnlinePaymentsService);
  private collection = inject(FeeCollectionService);
  private school = inject(SchoolService);
  private toast = inject(ToastService);
  private cdr = inject(ChangeDetectorRef);
  private branches = inject(BranchService);
  private route = inject(ActivatedRoute);
  private router = inject(Router);
  private location = inject(Location);

  readonly rm = rm;
  readonly labels = ONLINE_STATUS_LABELS;
  readonly statuses: { key: OnlinePaymentStatus | ''; label: string }[] = [
    { key: '', label: 'All' }, { key: 'Paid', label: 'Paid' }, { key: 'Problem', label: 'Needs checking' },
    { key: 'Failed', label: 'Failed' }, { key: 'Created', label: 'Not paid yet' }, { key: 'Refunded', label: 'Refunded' }
  ];

  /** Which screen: the payments list (daily) or the Razorpay / parents settings (once). */
  view: 'payments' | 'settings' = 'payments';
  /** Branch admins see the payments, not the settings (head office only). */
  get canSetUp(): boolean { return !this.branches.isBranchAdmin; }

  settings: OnlinePaySettings | null = null;
  loadingSettings = true;

  // Connect / change keys
  editingKeys = false;
  keys = { keyId: '', keySecret: '', webhookSecret: '' };
  keysError = '';
  keysSaving = false;

  // On/off and part payments
  form = { enabled: false, allowPart: true, minAmount: 500 };
  formSaving = false;

  // Payments
  list: OnlinePaymentList | null = null;
  loadingList = true;
  status: OnlinePaymentStatus | '' = '';
  q = '';
  busyId: number | null = null;

  refunding: OnlinePaymentRow | null = null;
  refundReason = '';
  refundError = '';

  ngOnInit(): void {
    if (this.route.snapshot.queryParamMap.get('view') === 'settings' && this.canSetUp) this.view = 'settings';
    this.loadSettings();
    this.loadList();
  }

  show(view: 'payments' | 'settings'): void {
    this.view = view;
    if (view === 'settings' && this.settings) this.useSettings(this.settings);   // fresh form
    if (view === 'payments') this.loadList();
    this.location.replaceState(this.router.url.split('?')[0], view === 'settings' ? 'tab=online&view=settings' : 'tab=online');
    if (typeof window !== 'undefined') window.scrollTo({ top: 0 });
  }

  loadSettings(): void {
    this.loadingSettings = true;
    this.online.settings().subscribe({
      next: s => this.useSettings(s),
      error: err => { this.loadingSettings = false; this.toast.error('Online payments', err?.error?.message ?? 'Could not load.'); this.cdr.markForCheck(); }
    });
  }

  private useSettings(s: OnlinePaySettings): void {
    this.settings = s;
    this.form = { enabled: s.enabled, allowPart: s.allowPart, minAmount: s.minAmount };
    this.loadingSettings = false;
    this.editingKeys = !s.connected;
    this.keys = { keyId: s.keyId ?? '', keySecret: '', webhookSecret: '' };
    this.cdr.markForCheck();
  }

  get isTestKey(): boolean { return this.keys.keyId.trim().startsWith('rzp_test_'); }

  saveKeys(): void {
    this.keysError = '';
    const k = { keyId: this.keys.keyId.trim(), keySecret: this.keys.keySecret.trim(), webhookSecret: this.keys.webhookSecret.trim() };
    if (!/^rzp_(test|live)_/.test(k.keyId)) { this.keysError = 'The Key ID starts with rzp_test_ or rzp_live_.'; return; }
    const sameKey = this.settings?.connected && k.keyId === this.settings.keyId;
    if (!k.keySecret && !sameKey) { this.keysError = 'Paste the Key Secret too.'; return; }
    this.keysSaving = true;
    this.online.connect(k).subscribe({
      next: s => {
        this.keysSaving = false;
        this.useSettings(s);
        this.toast.success('Razorpay connected', (s.mode === 'test' ? 'Test mode: payments are pretend, no real money.' : 'Live mode: real payments go to the school\'s bank account.')
          + (s.enabled ? ' Parents now see "Pay online".' : ''));
      },
      error: err => { this.keysSaving = false; this.keysError = err?.error?.message ?? 'Could not connect.'; this.cdr.markForCheck(); }
    });
  }

  disconnect(): void {
    if (!confirm('Disconnect Razorpay? Parents will no longer see "Pay online". Payments already made stay.')) return;
    this.online.disconnect().subscribe({
      next: s => { this.useSettings(s); this.toast.success('Disconnected', 'Online payment is off.'); },
      error: err => this.toast.error('Online payments', err?.error?.message ?? 'Could not disconnect.')
    });
  }

  saveForm(): void {
    if (!(this.form.minAmount >= 1)) { this.toast.error('Online payments', 'Enter the smallest part payment, e.g. 500.'); return; }
    this.formSaving = true;
    this.online.saveSettings({ enabled: this.form.enabled, allowPart: this.form.allowPart, minAmount: +this.form.minAmount }).subscribe({
      next: s => {
        this.formSaving = false;
        this.useSettings(s);
        this.toast.success('Saved', s.enabled ? 'Parents now see "Pay online".' : 'Online payment is off for parents.');
      },
      error: err => { this.formSaving = false; this.toast.error('Online payments', err?.error?.message ?? 'Could not save.'); this.cdr.markForCheck(); }
    });
  }

  copy(text: string): void {
    navigator.clipboard?.writeText(text).then(() => this.toast.success('Copied', text));
  }

  loadList(): void {
    this.loadingList = true;
    this.online.payments(this.status || undefined, this.q.trim() || undefined).subscribe({
      next: r => { this.list = r; this.loadingList = false; this.cdr.markForCheck(); },
      error: err => { this.loadingList = false; this.toast.error('Online payments', err?.error?.message ?? 'Could not load.'); this.cdr.markForCheck(); }
    });
  }

  setStatus(s: OnlinePaymentStatus | ''): void { this.status = s; this.loadList(); }

  check(p: OnlinePaymentRow): void {
    this.busyId = p.id;
    this.online.check(p.id).subscribe({
      next: r => {
        this.busyId = null;
        if (r.status === 'Paid') this.toast.success('Paid', `Recorded with receipt ${r.receiptNo}.`);
        else this.toast.info('Checked with Razorpay', `${this.labels[r.status]}${r.error ? ': ' + r.error : ''}`);
        this.loadList();
      },
      error: err => { this.busyId = null; this.toast.error('Check', err?.error?.message ?? 'Could not check.'); this.cdr.markForCheck(); }
    });
  }

  receipt(p: OnlinePaymentRow): void {
    if (p.familyReceiptNo) this.school.openBlob(this.collection.familyPdf(p.familyReceiptNo, 'a4'), `Receipt-${p.familyReceiptNo}.pdf`);
    else if (p.feeReceiptId) this.school.openBlob(this.collection.receiptPdf(p.feeReceiptId, 'a4'), `Receipt-${p.feeReceiptId}.pdf`);
  }

  startRefund(p: OnlinePaymentRow): void {
    this.refunding = p;
    this.refundReason = '';
    this.refundError = '';
  }

  refund(): void {
    const p = this.refunding;
    if (!p) return;
    if (!this.refundReason.trim()) { this.refundError = 'Write why the money is sent back.'; return; }
    this.busyId = p.id;
    this.online.refund(p.id, this.refundReason.trim()).subscribe({
      next: r => {
        this.busyId = null;
        this.refunding = null;
        if (r.warning) this.toast.error('Refunded — check the receipt', r.warning);
        else this.toast.success('Refunded', `${rm(p.amount)} goes back to ${p.createdByName} in 5–7 working days. The receipt is cancelled.`);
        this.loadList();
      },
      error: err => { this.busyId = null; this.refundError = err?.error?.message ?? 'Could not refund.'; this.cdr.markForCheck(); }
    });
  }

  tone(s: OnlinePaymentStatus): string {
    return s === 'Paid' ? 'ok' : s === 'Problem' || s === 'Failed' ? 'bad' : s === 'Refunded' ? 'info' : s === 'Created' ? 'warn' : 'muted';
  }
}
