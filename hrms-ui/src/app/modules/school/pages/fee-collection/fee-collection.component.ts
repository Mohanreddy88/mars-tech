import { Component, Input, OnDestroy, OnInit, ChangeDetectorRef, inject } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { Subject, Subscription, debounceTime, distinctUntilChanged, switchMap, of, catchError } from 'rxjs';
import { ToastService } from '../../../../core/services/toast.service';
import { SchoolService } from '../../../../core/services/school.service';
import {
  CollectionDay, CollectionStudent, CollectionStudentRow, DueMonth, FamilyMember, FeeCollectionService, FeeReceiptView, ReceiptFormat
} from '../../../../core/services/fee-collection.service';
import { SchoolFeesService } from '../../../../core/services/school-fees.service';
import { ConfirmModalComponent } from '../../../../shared/components/confirm-modal/confirm-modal.component';
import { FeeCheque, FeeChequesService } from '../../../../core/services/fee-cheques.service';
import { MoneyPipe } from '../../../../shared/pipes/money.pipe';
import { money } from '../../../../core/country';
import { CHEQUE_DIGITS, CHEQUE_ERROR, digitsOnly, validChequeNo } from '../../../../shared/india-ids';
import { DigitsOnlyDirective } from '../../../../shared/directives/digits-only.directive';
import { SetFeesDialogComponent } from '../../components/set-fees-dialog/set-fees-dialog.component';
import { BalancesData, CallListOptions, FeePlan, FeeStructureService } from '../../../../core/services/fee-structure.service';
import { saveBlob } from '../../../../core/services/admission.service';
import { schoolToday } from '../../../../core/services/school-day.service';
import { SchoolClass } from '../../../../core/services/school.service';

import { DateInputComponent } from '../../../../shared/components/date-input/date-input.component';
import {
  WHATSAPP_STATUS_LABELS, WhatsAppForStudent, WhatsAppManual, WhatsAppMessageRow, WhatsAppService, queuedText, whatsAppChatUrl, whatsAppState, whatsAppTone
} from '../../../../core/services/whatsapp.service';
/**
 * What a counter payment is for (term-wise fees): 'All', 'Tuition', 'Transport', 'Other' (monthly
 * fees), or one admission fee on its own — 'item:Registration fee', 'item:Caution deposit'.
 */
export type PayFor = string;
const PAY_FOR_LABEL: Record<string, string> = {
  All: 'Everything', Tuition: 'Tuition fee', Transport: 'Transport fee', Other: 'Other fees'
};

interface PayRow { method: string; amount: number | null; reference: string; bank?: string; chequeDate?: string; }

/** Server times are UTC, with or without the "Z". */
const utcTime = (v: string): number => Date.parse(/Z|[+-]\d\d:\d\d$/.test(v) ? v : v + 'Z');

/**
 * School → Fee Collection (India schools): the fee counter. Find the student (name, admission
 * no., parent's name or phone), tick the months being paid — overdue, this month, or months ahead —
 * and record what the parent hands over, split across cash / UPI / card / cheque if needed. Paying
 * less leaves the latest month part-paid; paying more keeps the extra as advance, used first next
 * time. Then print the receipt: A4 (office + parent copy), A5 or an 80 mm thermal slip.
 */
import { SchoolAvatarComponent } from '../../../../shared/components/school-avatar/school-avatar.component';

@Component({
  selector: 'app-fee-collection',
  standalone: true,
  imports: [DateInputComponent, CommonModule, FormsModule, RouterLink, MoneyPipe, SchoolAvatarComponent, SetFeesDialogComponent, DigitsOnlyDirective, ConfirmModalComponent],
  templateUrl: './fee-collection.component.html',
  styleUrls: ['../../school-shared.scss', './fee-collection.component.scss']
})
export class FeeCollectionComponent implements OnInit, OnDestroy {
  /** Shown as a tab of the Fees page (no page title). */
  @Input() embedded = false;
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

  get allMonths(): DueMonth[] { return this.children.flatMap(c => c.months.filter(m => this.inPayFor(m))); }

  // ── Term-wise fees: the student list, what a payment is for, the child's fees for the year ──
  private feeApi = inject(FeeStructureService);

  /** "Students" (everyone with their total / paid / balance) or the counter for one student. */
  view: 'list' | 'counter' = 'list';
  balances: BalancesData | null = null;
  balancesLoading = false;
  listQuery = '';
  listClassId: number | null = null;
  classes: SchoolClass[] = [];
  private list$ = new Subject<void>();

  payFor: PayFor = 'All';
  plans: FeePlan[] = [];
  /** The fees dialog: a plan to change, or "new" to set the fees. */

  /** "Tuition fee", "Transport fee", "Registration fee"… */
  payLabel(p: PayFor): string { return p.startsWith('item:') ? p.substring(5) : PAY_FOR_LABEL[p] ?? p; }

  /** Tuition and transport are collected by kind; each admission fee (registration, deposit…) on its own. */
  keyOf(m: DueMonth): PayFor {
    if (m.category === 'Admission' || m.category === 'Deposit' || m.category === 'Library' || m.category === 'Store') return 'item:' + (m.kind ?? m.label);
    return m.category ?? 'Other';
  }
  private inPayFor(m: DueMonth): boolean { return this.payFor === 'All' || this.keyOf(m) === this.payFor; }

  /** The kinds of fee this student (and the brothers and sisters at the counter) still owe. */
  get payForOptions(): PayFor[] {
    const months = this.children.flatMap(c => c.months);
    if (!months.some(m => m.category)) return [];
    const keys = months.map(m => this.keyOf(m));
    const order = (k: string) => k === 'Tuition' ? 0 : k === 'Transport' ? 1 : k.startsWith('item:') ? 2 : 3;
    const kinds = [...new Set(keys)].sort((a, b) => order(a) - order(b));
    return kinds.length > 1 ? ['All', ...kinds] : kinds;
  }

  // ── Nothing to collect now: all paid, not due yet, a cheque waiting ──
  private feesApi = inject(SchoolFeesService);
  /** The office chose to take money although nothing has to be collected now (advance, early, besides a cheque). */
  payOpen = false;
  showInvoices = false;
  confirmPay = false;

  /** The payment boxes: when a child at the counter owes something now, or the office asked for them. */
  get showPay(): boolean {
    return this.payOpen || this.children.some(c => !c.status || c.status.state === 'Due')
      || [...this.together.values()].some(c => c.status?.state === 'NotDueYet');
  }

  openPay(): void {
    this.confirmPay = false;
    this.payOpen = true;
    const months = this.allMonths;
    const now = months.filter(m => !m.isFuture);
    // Terms: all of them, the money clears the earliest first. Months: those due, else the next one
    this.selected = new Set((months.some(m => !!m.category) ? months : now.length ? now : months.slice(0, 1)).map(m => m.id));
    this.refreshAmounts();
  }

  invoicePdf(i: { id: number; invoiceNo: string }): void { this.school.openBlob(this.feesApi.invoicePdf(i.id), `${i.invoiceNo}.pdf`); }

  // ── Fee concession: on tuition, given once (then read-only: who gave it and when) ──
  concession: { mode: 'amount' | 'percent'; value: number | null; reason: string; busy: boolean; error: string } | null = null;

  // ── Pending fees: filter and the call list for ringing parents ──
  listPending: 'due' | 'balance' | null = null;
  callListOpen = false;
  exporting = false;
  /** The fees to choose from (loaded when the window opens). */
  callOptions: CallListOptions | null = null;
  /** Up to today, up to a chosen date, or the whole year. */
  callPeriod: 'today' | 'date' | 'year' = 'today';
  callDueBy = '';
  /** Per fee: ticked, and (tuition / transport) which terms. */
  callPick: Record<string, { on: boolean; terms: Set<number> }> = {};

  openCallList(): void {
    this.callListOpen = true;
    this.callOptions = null;
    this.feeApi.callListOptions().subscribe({
      next: o => {
        this.callOptions = o;
        this.callDueBy = this.callDueBy || o.today;
        this.callPick = {};
        for (const k of o.kinds) this.callPick[k.key] = { on: true, terms: new Set(k.terms.map(t => t.no)) };
        this.cdr.markForCheck();
      },
      error: () => { this.toast.error('Fees due list', 'Could not load the fees.'); this.callListOpen = false; this.cdr.markForCheck(); }
    });
  }

  toggleTerm(key: string, no: number): void {
    const p = this.callPick[key];
    p.terms.has(no) ? p.terms.delete(no) : p.terms.add(no);
    p.on = p.terms.size > 0;
  }

  /** Tick or untick a fee (with all its terms). */
  toggleKind(key: string, on: boolean): void {
    const k = this.callOptions?.kinds.find(x => x.key === key);
    this.callPick[key] = { on, terms: new Set(on ? (k?.terms ?? []).map(t => t.no) : []) };
  }

  selectAllKinds(on: boolean): void { for (const k of this.callOptions?.kinds ?? []) this.toggleKind(k.key, on); }

  /** What to send: [] = every fee; else whole kinds, or single terms ("Tuition:2"). */
  private callKinds(): string[] | null {
    const kinds = this.callOptions?.kinds ?? [];
    const picked: string[] = [];
    let all = true;
    for (const k of kinds) {
      const p = this.callPick[k.key];
      if (!p?.on) { all = false; continue; }
      if (k.terms.length === 0 || k.terms.every(t => p.terms.has(t.no))) picked.push(k.key);
      else { all = false; k.terms.filter(t => p.terms.has(t.no)).forEach(t => picked.push(`${k.key}:${t.no}`)); }
    }
    if (picked.length === 0) return null;
    return all ? [] : picked;
  }

  exportCallList(): void {
    const kinds = this.callKinds();
    if (kinds == null) { this.toast.error('Fees due list', 'Tick at least one fee.'); return; }
    if (this.callPeriod === 'date' && !this.callDueBy) { this.toast.error('Fees due list', 'Choose the date.'); return; }
    const dueBy = this.callPeriod === 'year' ? null : this.callPeriod === 'today' ? (this.callOptions?.today ?? schoolToday()) : this.callDueBy;
    this.exporting = true;
    this.feeApi.callList(kinds, dueBy, this.listClassId).subscribe({
      next: b => { this.exporting = false; this.callListOpen = false; saveBlob(b, `fees-due-list-${schoolToday()}.xlsx`); this.cdr.markForCheck(); },
      error: () => { this.exporting = false; this.toast.error('Fees due list', 'Could not make the fees due list.'); this.cdr.markForCheck(); }
    });
  }

  /** The "Set fee" window: the student's tuition concession. */
  setFeeOpen = false;
  openSetFee(): void { this.openConcession(); this.setFeeOpen = true; }

  /** Fees set for a student who had none. */
  feesSet(saved: boolean): void {
    this.setFeeOpen = false;
    if (saved && this.current) { this.open(this.current.student.id, this.payFor); this.loadBalances(); }
  }

  openConcession(): void { this.concession = { mode: 'amount', value: null, reason: '', busy: false, error: '' }; }

  get concessionAmount(): number {
    const c = this.concession, p = this.currentPlan;
    if (!c || !p) return 0;
    const v = Math.max(0, Number(c.value) || 0);
    return Math.min(p.tuitionFee, c.mode === 'percent' ? Math.round(p.tuitionFee * Math.min(v, 100) / 100) : v);
  }

  saveConcession(): void {
    const c = this.concession, p = this.currentPlan;
    if (!c || !p) return;
    c.error = '';
    if (this.concessionAmount <= 0) { c.error = 'Enter the concession amount.'; return; }
    c.busy = true;
    const amount = this.concessionAmount;
    this.feeApi.concession(p.id, amount, c.reason.trim() || null).subscribe({
      next: () => {
        this.concession = null;
        this.setFeeOpen = false;
        this.toast.success('Fee concession', `${money(amount)} off the tuition for ${this.current?.student.fullName}.`);
        if (this.current) this.open(this.current.student.id, this.payFor);
        this.loadBalances();
      },
      error: err => { c.busy = false; c.error = err?.error?.message ?? 'Could not save the concession.'; this.cdr.markForCheck(); }
    });
  }

  /** Term-wise: money handed over clears the earliest term first, so every term of the kind is ticked. */
  setPayFor(p: PayFor): void {
    this.payFor = p;
    this.selected = new Set(this.allMonths.map(m => m.id));
    this.amountsEdited = false;
    this.refreshAmounts();
  }

  get termWise(): boolean { return this.children.some(c => c.months.some(m => !!m.category)) || this.plans.length > 0; }

  /** Term-wise: what is due by today for the ticked terms (else the next term), as the amount to start with. */
  get suggested(): number {
    const ticked = this.allMonths.filter(m => this.selected.has(m.id));
    const dueNow = ticked.filter(m => !m.isFuture || m.isOverdue || (m.dueDate ?? '9999') <= (this.current?.today ?? '')).reduce((s, m) => s + m.balance, 0);
    const first = dueNow > 0 ? dueNow : (ticked[0]?.balance ?? 0);
    return Math.max(0, this.round(Math.min(first, this.selectedDue) - this.advanceUsed));
  }

  get currentPlan(): FeePlan | null { return this.plans[0] ?? null; }

  setView(v: 'list' | 'counter'): void {
    this.view = v;
    if (v === 'list') this.loadBalances();
  }

  onListFilter(): void { this.list$.next(); }

  loadBalances(): void {
    this.balancesLoading = true;
    this.feeApi.balances(this.listQuery, this.listClassId, this.listPending).subscribe({
      next: b => { this.balances = b; this.balancesLoading = false; this.cdr.markForCheck(); },
      error: err => {
        this.balancesLoading = false;
        this.toast.error('Fee Collection', err?.error?.message ?? 'Could not load the students.');
        this.cdr.markForCheck();
      }
    });
  }

  /** From the list: the student at the counter, paying the kind of fee clicked. */
  collectFor(id: number, payFor: PayFor = 'All'): void {
    this.view = 'counter';
    this.open(id, payFor);
  }

  private loadPlans(id: number): void {
    this.plans = [];
    this.feeApi.plans(id).subscribe({
      next: p => { if (this.current?.student.id === id) { this.plans = p; this.openConcession(); this.cdr.markForCheck(); } },
      error: () => {}
    });
  }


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
        if (s.status?.state !== 'ChequeWaiting') s.months.filter(x => this.inPayFor(x) && (!!x.category || !x.isFuture)).forEach(x => this.selected.add(x.id));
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

  // ── WhatsApp to parents (India): Send goes straight from the school's connected number; not connected = the parent's chat opens ──
  private wa = inject(WhatsAppService);
  readonly chatUrl = whatsAppChatUrl;
  readonly waStatus = WHATSAPP_STATUS_LABELS;
  readonly waState = whatsAppState;
  readonly waTone = whatsAppTone;
  /** Reminders can be sent (connected, "fees pending" template set). */
  waDueAuto = false;
  reminding = false;
  /** The receipt window's WhatsApp part. */
  waReceipt: { loading: boolean; auto: boolean; connected: boolean; tracked: boolean; withPdf: boolean; messages: WhatsAppMessageRow[]; manual: WhatsAppManual[]; sending: boolean } | null = null;
  /** The WhatsApp window for one student. */
  waDue: { id: number; name: string; scope: 'due' | 'balance'; loading: boolean; sending: boolean } & WhatsAppForStudent | null = null;

  private loadWhatsAppSettings(): void {
    this.wa.settings().subscribe({
      next: s => { this.waDueAuto = s.connected && !!s.dueTemplate; this.cdr.markForCheck(); },
      error: () => { this.waDueAuto = false; }   // not an Indian school
    });
  }

  /** Loads what was sent for the receipt shown, and again every 3 seconds (`tries` times) until each message arrived or failed. */
  loadReceiptWhatsApp(tries = 6): void {
    const r = this.receipt;
    if (!r || r.status === 'Cancelled') { this.waReceipt = null; return; }
    if (!this.waReceipt) this.waReceipt = { loading: true, auto: false, connected: false, tracked: false, withPdf: false, messages: [], manual: [], sending: false };
    this.wa.receipt(r.id, r.familyReceiptNo ?? null).subscribe({
      next: w => {
        if (this.receipt?.id !== r.id || !this.waReceipt) return;
        this.waReceipt = { ...this.waReceipt, loading: false, ...w };
        clearTimeout(this.waTimer);
        const minuteAgo = Date.now() - 60_000;
        const moving = w.messages.some(m => m.status === 'Queued' || m.status === 'Sending'
          || (w.tracked && m.status === 'Sent' && !m.deliveredAt && !!m.sentAt && utcTime(m.sentAt) > minuteAgo));
        if (tries > 0 && moving) this.waTimer = setTimeout(() => { if (this.receipt?.id === r.id) this.loadReceiptWhatsApp(tries - 1); }, 3000);
        this.cdr.markForCheck();
      },
      error: () => { this.waReceipt = null; this.cdr.markForCheck(); }
    });
  }

  private waTimer: ReturnType<typeof setTimeout> | undefined;

  sendReceiptWhatsApp(): void {
    const r = this.receipt, w = this.waReceipt;
    if (!r || !w) return;
    w.sending = true;
    this.wa.sendReceipt(r.id, r.familyReceiptNo ?? null).subscribe({
      next: q => { w.sending = false; (q.queued > 0 || q.sms ? this.toast.success : this.toast.info).call(this.toast, 'WhatsApp', queuedText(q)); this.loadReceiptWhatsApp(); this.cdr.markForCheck(); },
      error: err => { w.sending = false; this.toast.error('WhatsApp', err?.error?.message ?? 'Could not send.'); this.cdr.markForCheck(); }
    });
  }

  /** From the student list: the reminder, or the latest receipt when nothing is pending. */
  openWhatsAppDue(s: { id: number; fullName: string; dueNow: number; balance: number }): void {
    const scope: 'due' | 'balance' = s.dueNow > 0 && this.listPending !== 'balance' ? 'due' : 'balance';
    this.waDue = { id: s.id, name: s.fullName, scope, loading: true, sending: false, kind: 'Due', receiptId: null, familyNo: null, auto: false, connected: false, withPdf: false, manual: [] };
    this.wa.due(s.id, scope).subscribe({
      next: r => { if (this.waDue?.id === s.id) { this.waDue = { ...this.waDue, loading: false, ...r }; this.cdr.markForCheck(); } },
      error: err => { this.waDue = null; this.toast.error('WhatsApp', err?.error?.message ?? 'Could not prepare the message.'); this.cdr.markForCheck(); }
    });
  }

  sendWhatsAppDue(): void {
    const w = this.waDue;
    if (!w) return;
    w.sending = true;
    const send = w.kind === 'Receipt' ? this.wa.sendReceipt(w.receiptId, w.familyNo) : this.wa.remind({ studentIds: [w.id], scope: w.scope });
    send.subscribe({
      next: q => { this.waDue = null; (q.queued > 0 ? this.toast.success : this.toast.info).call(this.toast, 'WhatsApp', queuedText(q)); this.cdr.markForCheck(); },
      error: err => { w.sending = false; this.toast.error('WhatsApp', err?.error?.message ?? 'Could not send.'); this.cdr.markForCheck(); }
    });
  }

  /** "WhatsApp reminders": every student shown with fees pending (the class picked, or the whole school). */
  remindAll(): void {
    const scope: 'due' | 'balance' = this.listPending === 'balance' ? 'balance' : 'due';
    const cls = this.classes.find(c => c.id === this.listClassId)?.name;
    const what = scope === 'due' ? 'fees due by today' : 'any balance this year';
    if (!confirm(`Send a WhatsApp reminder to the parents of every student ${cls ? 'in ' + cls + ' ' : ''}with ${what}?\n\nParents reminded in the last 12 hours are skipped.`)) return;
    this.reminding = true;
    this.wa.remind({ classId: this.listClassId, scope }).subscribe({
      next: q => {
        this.reminding = false;
        (q.queued > 0 ? this.toast.success : this.toast.info).call(this.toast, 'WhatsApp reminders',
          (q.students > 0 ? `${q.students} ${q.students === 1 ? 'student' : 'students'} · ` : '') + queuedText(q));
        this.cdr.markForCheck();
      },
      error: err => { this.reminding = false; this.toast.error('WhatsApp', err?.error?.message ?? 'Could not send the reminders.'); this.cdr.markForCheck(); }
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
    this.listSub = this.list$.pipe(debounceTime(300)).subscribe(() => this.loadBalances());
    this.loadBalances();
    this.school.getClasses().subscribe({ next: c => { this.classes = c.filter(x => x.isActive); this.cdr.markForCheck(); }, error: () => {} });
    this.loadWhatsAppSettings();
  }

  private listSub?: Subscription;

  ngOnDestroy(): void { this.sub?.unsubscribe(); this.listSub?.unsubscribe(); }

  onQuery(): void { this.search$.next(this.query.trim()); }

  /** Reload the list (its "due" figures change after a collection). */
  private refreshResults(): void {
    this.api.search(this.query.trim()).subscribe({ next: r => { this.results = r; this.cdr.markForCheck(); }, error: () => {} });
  }

  loadDay(): void {
    this.api.day().subscribe({ next: d => { this.day = d; this.cdr.markForCheck(); }, error: () => {} });
  }

  // ── student ──

  open(id: number, payFor?: PayFor): void {
    this.loadingStudent = true;
    this.view = 'counter';
    this.api.student(id).subscribe({
      next: s => {
        this.current = s;
        this.payOpen = this.showInvoices = this.confirmPay = false;
        this.loadPlans(id);   // after the student, so the answer is kept for them
        this.loadingStudent = false;
        this.paidOn = s.today;
        this.note = '';
        this.useAdvance = true;
        this.amountsEdited = false;
        this.rows = [{ method: 'Cash', amount: null, reference: '' }];
        this.together = new Map();
        this.family = [];
        this.advanceKeeper = s.student.id;
        const termWise = s.months.some(m => !!m.category);
        if (termWise) {
          // Term-wise: start with tuition (or what was clicked); every term of it is ticked, the money clears the earliest first
          const options = this.payForOptions;
          this.payFor = payFor && options.includes(payFor) ? payFor : options.includes('Tuition') ? 'Tuition' : (options[0] ?? 'All');
          this.selected = new Set(this.allMonths.map(m => m.id));
        } else {
          // Tick everything due up to this month; months ahead stay unticked (advance payment)
          this.payFor = 'All';
          this.selected = new Set(s.months.filter(m => !m.isFuture).map(m => m.id));
        }
        // A cheque pays these once it clears: never ticked by themselves (e.g. when a brother or sister is added)
        if (s.status?.state === 'ChequeWaiting') this.selected = new Set();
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

  close(): void { this.current = null; this.receipt = null; this.plans = []; }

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
    // Term-wise: start with what is due now (the parent may hand over any amount)
    const start = this.allMonths.some(m => !!m.category) ? this.suggested : this.toPay;
    this.rows = [{ ...this.rows[0], amount: start || null }];
  }

  onAmountChange(): void { this.amountsEdited = true; }

  /** Split: add another way of paying with whatever is still to pay (default UPI). */
  addRow(): void {
    this.amountsEdited = true;
    const used = new Set(this.rows.map(r => r.method));
    const method = (this.current?.methods ?? []).find(m => !used.has(m) && m !== 'Cash') ?? 'UPI';
    this.rows.push({ method, amount: this.remaining > 0 ? this.remaining : null, reference: '' });
  }

  // ── Cheques: they wait for the bank, so no receipt is made for them now ──
  private chequesApi = inject(FeeChequesService);
  slip(c: FeeCheque, format: ReceiptFormat): void { this.school.openBlob(this.chequesApi.slip(c.id, format), `${c.slipNo}.pdf`); }

  get chequeAmount(): number { return this.round(this.rows.reduce((s, r) => s + (r.method === 'Cheque' ? Number(r.amount) || 0 : 0), 0)); }

  get collectLabel(): string {
    if (this.collecting) return 'Saving…';
    const other = this.round(this.received - this.chequeAmount);
    if (this.chequeAmount <= 0) return 'Collect ' + money(this.received);
    return other > 0 ? `Collect ${money(other)} and save the cheque` : `Save the cheque (${money(this.chequeAmount)})`;
  }

  methodChanged(r: PayRow): void {
    r.reference = '';
    r.bank = '';
    r.chequeDate = r.method === 'Cheque' ? this.paidOn : '';
  }

  /** Cheque number: digits only, exactly 6. */
  readonly validCheque = validChequeNo;
  chequeDigits(v: string): string { return digitsOnly(v, CHEQUE_DIGITS); }

  removeRow(i: number): void { this.rows.splice(i, 1); this.amountsEdited = true; }

  collect(): void {
    const s = this.current;
    if (!s) return;
    if (this.received <= 0 && this.advanceUsed <= 0) { this.toast.error('Fee Collection', 'Enter the amount received.'); return; }
    if (this.selected.size === 0 && this.received <= 0) { this.toast.error('Fee Collection', 'Tick the months being paid.'); return; }
    if (this.rows.some(r => r.method === 'Cheque' && Number(r.amount) > 0 && !validChequeNo(r.reference))) { this.toast.error('Cheque', CHEQUE_ERROR); return; }
    if (this.rows.some(r => r.method === 'Cheque' && Number(r.amount) > 0 && !r.bank?.trim())) { this.toast.error('Cheque', "Enter the bank's name from the cheque."); return; }
    this.collecting = true;
    this.api.collect({
      studentId: s.student.id,
      invoiceIds: [...this.selected],
      payments: this.rows.filter(r => Number(r.amount) > 0)
        .map(r => ({ method: r.method, amount: Number(r.amount), reference: r.method === 'Cash' ? null : (r.reference.trim() || null),
          ...(r.method === 'Cheque' ? { bankName: r.bank?.trim() || null, chequeDate: r.chequeDate || null } : {}) })),
      useAdvance: this.useAdvance,
      paidOn: this.paidOn || null,
      note: this.note.trim() || null,
      ...(this.familyMode ? { studentIds: this.children.map(c => c.student.id), advanceStudentId: this.advanceKeeper } : {})
    }).subscribe({
      next: r => {
        this.collecting = false;
        this.receipt = { ...r, studentId: s.student.id };
        this.duplicateCopy = false;
        this.waReceipt = null;
        if (r.id > 0) {
          this.loadReceiptWhatsApp();
          this.toast.success('Collected', `${r.familyReceiptNo ?? r.receiptNo}: ${money(r.amountReceived)} from ${r.studentName}.`);
        } else this.toast.success('Cheque saved', 'It waits for the bank under Fees → Cheques.');
        this.loadDay();
        this.refreshResults();
        this.loadBalances();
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
    if (id) this.open(id, this.payFor);
  }

  // ── receipts ──

  /**
   * Print a receipt (a family payment prints as one family receipt); duplicate marks a reprint
   * "DUPLICATE" — the copy given right after collecting is the original.
   */
  print(id: number, format: ReceiptFormat, familyNo?: string | null, duplicate = false): void {
    this.school.openBlob(familyNo ? this.api.familyPdf(familyNo, format, duplicate) : this.api.receiptPdf(id, format, duplicate),
      `Receipt-${familyNo ?? id}${duplicate ? '-duplicate' : ''}.pdf`);
  }

  /** The receipt dialog prints duplicates, except right after collecting. */
  duplicateCopy = false;

  viewReceipt(id: number, familyNo?: string | null): void {
    (familyNo ? this.api.familyReceipt(familyNo) : this.api.receipt(id)).subscribe({
      next: r => { this.receipt = r; this.duplicateCopy = true; this.showDay = false; this.waReceipt = null; this.loadReceiptWhatsApp(); this.cdr.markForCheck(); },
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
