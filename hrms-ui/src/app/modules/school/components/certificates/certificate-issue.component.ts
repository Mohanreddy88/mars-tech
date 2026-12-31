import { ChangeDetectorRef, Component, Input, OnChanges, OnDestroy, OnInit, SimpleChanges, inject } from '@angular/core';
import { DatePipe } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { certificateChoices, CONDUCT_CHOICES, CertificateStudent, CertificateType, CertificatesService, FoundStudent, IssuedNumbers, LEAVING_REASONS, PROMOTION_CHOICES } from '../../../../core/services/certificates.service';
import { schoolToday } from '../../../../core/services/school-day.service';
import { SchoolClass, SchoolService } from '../../../../core/services/school.service';
import { ToastService } from '../../../../core/services/toast.service';
import { saveBlob } from '../../../../core/file-preview';
import { DateInputComponent } from '../../../../shared/components/date-input/date-input.component';
import { MoneyPipe } from '../../../../shared/pipes/money.pipe';
import { TcDialogComponent } from '../tc-dialog/tc-dialog.component';

/** A student on the list; the empty boxes take what is entered once for all. */
interface Row extends CertificateStudent {
  on: boolean; purpose: string; leaving: string; promotion: string; conduct: string; reason: string; remarks: string; problem: string;
  /** Own certificates: what differs for this student, per box. */ fill: Record<string, string>;
}

/**
 * Certificates → Issue a certificate: choose the type, then one student (found by name, admission no. or
 * mobile) or many (a class, or the students ticked on the Students list). What is the same for all is
 * entered once; one PDF comes out with a page per student. One student's TC uses the usual TC form.
 */
@Component({
  selector: 'app-certificate-issue',
  standalone: true,
  imports: [DateInputComponent, DatePipe, FormsModule, MoneyPipe, TcDialogComponent],
  styleUrls: ['../../school-shared.scss'],
  styles: [`
    .panel { background: #fff; border-radius: 16px; padding: 18px 20px; margin-bottom: 14px; box-shadow: 0 1px 2px rgba(15, 23, 42, .05), 0 2px 8px rgba(15, 23, 42, .04); }
    .step { font-size: 13px; font-weight: 700; color: #334155; margin-bottom: 8px; &:not(:first-child) { margin-top: 16px; } }
    .choices { display: flex; flex-wrap: wrap; gap: 10px; }
    .choice { display: flex; align-items: center; gap: 10px; padding: 9px 16px; border: 1px solid #e2e8f0; border-radius: 10px; background: #fff; font-size: 14px; font-weight: 600; color: #334155;
      i { font-size: 17px; color: var(--area); } &.on { border-color: var(--area); background: var(--area-tint); color: #0f172a; } }
    /* The first box: each heading beside its choices, to keep it low */
    .top { display: grid; grid-template-columns: auto 1fr; gap: 10px 18px; align-items: center; padding: 12px 18px;
      .step { margin: 0; white-space: nowrap; }
      .choices { gap: 8px; align-items: center; }
      .choice { gap: 7px; padding: 5px 12px; border-radius: 8px; font-size: 13px; i { font-size: 14px; } }
      .find { flex: 1 1 260px; margin-left: 8px; .form-control { font-size: 13px; padding: 5px 11px; } }
      .one, .filters-row { margin-left: 8px; }
      .filters-row { flex: 1 1 380px; align-items: center; select { flex: 0 1 200px; font-size: 13px; padding-top: 5px; padding-bottom: 5px; } .check { font-size: 13px; } }
      @media (max-width: 700px) { grid-template-columns: 1fr; gap: 6px; .find, .one, .filters-row { margin-left: 0; } } }
    .find { position: relative; max-width: 460px; }
    .found { position: absolute; z-index: 20; left: 0; right: 0; top: 100%; margin-top: 4px; background: #fff; border: 1px solid #e2e8f0; border-radius: 10px; box-shadow: 0 8px 24px rgba(15, 23, 42, .12); max-height: 340px; overflow-y: auto;
      button { display: block; width: 100%; text-align: left; border: 0; background: none; padding: 9px 14px; font-size: 14px; &:hover, &:focus { background: var(--area-tint); outline: none; } }
      .none { padding: 12px 14px; color: #64748b; font-size: 13.5px; } }
    .one { display: flex; align-items: center; gap: 12px; flex-wrap: wrap; }
    .fields { display: grid; grid-template-columns: repeat(auto-fit, minmax(190px, 1fr)); gap: 12px 14px; align-items: start;
      label { display: block; font-size: 13px; font-weight: 600; color: #374151; margin-bottom: 5px; }
      .wide { grid-column: span 2; } }
    .check { display: inline-flex; align-items: center; gap: 7px; font-size: 14px; margin: 0; }
    .pick { width: 38px; }
    td .form-control, td .form-select { font-size: 13px; padding: 5px 9px; min-width: 120px; }
    .warn { color: #b45309; font-size: 12.5px; }
    .problem { color: #b91c1c; font-size: 12.5px; font-weight: 600; }
    .bar { display: flex; align-items: center; justify-content: flex-end; gap: 12px; flex-wrap: wrap; margin-top: 14px; }
    @media (max-width: 600px) { .fields .wide { grid-column: auto; } }
  `],
  template: `
    <div class="panel top">
      <div class="step">Which certificate?</div>
      <div class="choices">
        @for (t of types; track t.type) {
          <button type="button" class="choice" [class.on]="type === t.type" [attr.aria-pressed]="type === t.type" (click)="setType(t.type)"><i class="bi" [class]="t.icon"></i> {{ t.label }}</button>
        }
      </div>
      <div class="step">For whom?</div>
      <div class="choices">
        <button type="button" class="choice" [class.on]="from === 'one'" [attr.aria-pressed]="from === 'one'" (click)="setFrom('one')"><i class="bi bi-person"></i> One student</button>
        <button type="button" class="choice" [class.on]="from === 'class'" [attr.aria-pressed]="from === 'class'" (click)="setFrom('class')"><i class="bi bi-people"></i> A whole class</button>
        @if (from === 'ids') { <button type="button" class="choice on" aria-pressed="true"><i class="bi bi-check2-square"></i> {{ ids.length }} chosen {{ ids.length === 1 ? 'student' : 'students' }}</button> }

        @if (from === 'one') {
          @if (one; as s) {
            <div class="one">
              <div><strong>{{ s.fullName }}</strong>@if (!s.isActive) { <span class="tag muted ms-2">Left</span> }
                <div class="cell-sub">{{ s.className || 'No class' }}{{ s.admissionNo ? ' · Adm. no. ' + s.admissionNo : '' }}</div></div>
              <button type="button" class="btn btn-sm btn-outline-secondary" (click)="one = null; q = ''; found = null; rows = []">Change</button>
              @if (type === 'TC') { <button type="button" class="btn btn-sm btn-primary" (click)="tcOpen = true">Open the TC form</button> }
            </div>
          } @else {
            <div class="find">
              <input type="search" class="form-control" [(ngModel)]="q" (ngModelChange)="findSoon()" placeholder="Type a name, admission no. or parent's mobile" aria-label="Find a student" autocomplete="off" />
              @if (found) {
                <div class="found">
                  @for (s of found; track s.id) {
                    <button type="button" (click)="choose(s)"><strong>{{ s.fullName }}</strong> @if (!s.isActive) { <span class="tag muted">Left</span> }
                      <div class="cell-sub">{{ s.className || 'No class' }}{{ s.admissionNo ? ' · Adm. no. ' + s.admissionNo : '' }}</div></button>
                  } @empty { <div class="none">No student found.</div> }
                </div>
              }
            </div>
          }
        }
        @if (from === 'class') {
          <div class="filters-row mb-0">
            <select [(ngModel)]="classId" (ngModelChange)="loadRows()" aria-label="Class">
              <option [ngValue]="null">Choose a class</option>
              @for (c of classes; track c.id) { <option [ngValue]="c.id">{{ c.name }}</option> }
            </select>
            <label class="check"><input type="checkbox" class="form-check-input mt-0" [(ngModel)]="left" (ngModelChange)="loadRows()" /> Show students who left</label>
          </div>
        }
      </div>
    </div>

    @if (loading) { <div class="text-center py-4"><div class="spinner-border text-primary"></div></div> }
    @else if (rows.length && !(from === 'one' && type === 'TC')) {
      <div class="panel">
        <div class="step">{{ from === 'one' ? 'Details' : 'The same for all' }}</div>
        @if (type !== 'TC') {
          <div class="fields">
            @if (type === 'Conduct') { <div><label for="ci-con">Conduct</label><input id="ci-con" type="text" class="form-control" [(ngModel)]="conduct" maxlength="60" list="ci-conducts" /></div> }
            @for (b of blanks; track b) { <div><label [for]="'ci-b' + $index">{{ b }}</label><input [id]="'ci-b' + $index" type="text" class="form-control" [(ngModel)]="fill[b]" maxlength="200" /></div> }
            @if (type === 'FeePaid') {
              <div><label for="ci-period">Fees of</label><select id="ci-period" class="form-select" [(ngModel)]="period" (ngModelChange)="loadRows()">
                <optgroup label="By date paid (income tax)">@for (p of periodsOf('FY'); track p.key) { <option [value]="p.key">{{ p.name }}</option> }</optgroup>
                <optgroup label="Fees of the school year">@for (p of periodsOf('AY'); track p.key) { <option [value]="p.key">{{ p.name }}</option> }</optgroup>
              </select></div>
            }
            @if (!own) { <div class="wide"><label for="ci-purpose">Purpose (optional)</label><input id="ci-purpose" type="text" class="form-control" [(ngModel)]="purpose" maxlength="150" [placeholder]="type === 'FeePaid' ? 'e.g. income tax, education allowance' : 'e.g. passport, scholarship, bus pass'" /></div> }
            @if (type !== 'FeePaid') { <div><label for="ci-date">Date of issue</label><app-date-input inputId="ci-date" [(ngModel)]="issueDate" /></div> }
          </div>
          @if (from !== 'one' && blanks.length) { <div class="cell-sub mt-2">Leave a box empty here if it is different for every student, and fill it in below.</div> }
          @if (type === 'FeePaid') { <div class="cell-sub mt-2">Taken from the receipts up to today. The refundable deposit, library and store bills are not included.
            @if (from === 'one' && rows[0]; as r) { <strong>{{ r.fullName }} paid {{ r.feesPaid | money }}{{ r.tuitionPaid ? ' (tuition ' + (r.tuitionPaid | money) + ')' : '' }}.</strong> }</div> }
          @if (from === 'one' && rows[0] && why(rows[0]); as w) { <div class="problem mt-2">{{ w }}</div> }
        } @else {
          <div class="fields">
            <div><label for="ci-first">First TC number</label><input id="ci-first" type="text" class="form-control" [(ngModel)]="firstNo" maxlength="30" /><div class="cell-sub">The others follow on from it.</div></div>
            <div><label for="ci-left">Date of leaving</label><app-date-input inputId="ci-left" [(ngModel)]="leavingDate" /></div>
            <div><label for="ci-issued">Date of issue</label><app-date-input inputId="ci-issued" [(ngModel)]="issueDate" /></div>
            <div><label for="ci-promo">Qualified for promotion?</label><select id="ci-promo" class="form-select" [(ngModel)]="promotion">@for (p of promotions; track p) { <option [value]="p">{{ p }}</option> }</select></div>
            <div><label for="ci-conduct">Conduct</label><input id="ci-conduct" type="text" class="form-control" [(ngModel)]="conduct" maxlength="60" list="ci-conducts" /></div>
            <div><label for="ci-reason">Reason for leaving</label><input id="ci-reason" type="text" class="form-control" [(ngModel)]="reason" maxlength="200" list="ci-reasons" /><datalist id="ci-reasons">@for (r of reasons; track r) { <option [value]="r"></option> }</datalist></div>
          </div>
          <label class="check mt-3"><input type="checkbox" class="form-check-input mt-0" [(ngModel)]="markLeft" /> Mark the students as left the school on the leaving date</label>
        }
        <datalist id="ci-conducts">@for (c of conducts; track c) { <option [value]="c"></option> }</datalist>
      </div>

      @if (from !== 'one') {
        <div class="table-card">
          <table class="table align-middle mb-0">
            <thead><tr>
              <th class="pick"><input type="checkbox" class="form-check-input" [checked]="allOn" (change)="toggleAll()" aria-label="Select all students" /></th>
              <th>Student</th><th>Class</th>
              @if (type !== 'TC') {
                @if (type === 'Conduct') { <th>Conduct, if different</th> }
                @if (type === 'FeePaid') { <th>Fees paid</th> }
                @for (b of blanks; track b) { <th>{{ b }}</th> }
                @if (!own) { <th>Purpose, if different</th> }
              }
              @else { <th>To check</th><th>Promotion</th><th>Conduct</th><th>Reason</th><th>Remarks</th> }
            </tr></thead>
            <tbody>
              @for (r of rows; track r.id) {
                <tr>
                  <td class="pick"><input type="checkbox" class="form-check-input" [(ngModel)]="r.on" [disabled]="blocked(r)" [attr.aria-label]="'Select ' + r.fullName" /></td>
                  <td><strong>{{ r.fullName }}</strong>
                    <div class="cell-sub">{{ r.admissionNo ? 'Adm. no. ' + r.admissionNo : 'No admission no.' }}{{ r.rollNo ? ' · Roll no. ' + r.rollNo : '' }}</div>
                    @if (!r.isActive) { <div class="cell-sub">Left{{ r.leftOn ? ' on ' + (r.leftOn | date: 'dd-MM-yyyy') : '' }}</div> }
                    @if (r.problem || (type !== 'FeePaid' && why(r))) { <div class="problem">{{ r.problem || why(r) }}</div> }</td>
                  <td>{{ r.className || '—' }}</td>
                  @if (type !== 'TC') {
                    @if (type === 'Conduct') { <td><input type="text" class="form-control" [(ngModel)]="r.conduct" maxlength="60" list="ci-conducts" [placeholder]="conduct" [attr.aria-label]="'Conduct of ' + r.fullName" /></td> }
                    @if (type === 'FeePaid') { <td>@if (r.feesPaid) { {{ r.feesPaid | money }}<div class="cell-sub">{{ r.tuitionPaid ? 'Tuition ' + (r.tuitionPaid | money) : '' }}</div> } @else { <span class="cell-sub">Nothing paid</span> }</td> }
                    @for (b of blanks; track b) { <td><input type="text" class="form-control" [(ngModel)]="r.fill[b]" maxlength="200" [placeholder]="fill[b] || ''" [attr.aria-label]="b + ' for ' + r.fullName" /></td> }
                    @if (!own) { <td><input type="text" class="form-control" [(ngModel)]="r.purpose" maxlength="150" [placeholder]="purpose || 'None'" [attr.aria-label]="'Purpose for ' + r.fullName" /></td> }
                  } @else if (r.tcNo) {
                    <td colspan="5"><span class="tag info">Has TC {{ r.tcNo }}</span></td>
                  } @else {
                    <td>
                      @if (r.feesDue > 0) { <div class="warn">{{ r.feesDue | money }} fees unpaid</div> }
                      @if (r.books.length) { <div class="warn">Library: {{ r.books.join(', ') }}</div> }
                      @if (!r.feesDue && !r.books.length) { <span class="cell-sub">Nothing due</span> }
                    </td>
                    <td><select class="form-select" [(ngModel)]="r.promotion" [attr.aria-label]="'Promotion of ' + r.fullName"><option value="">Same for all</option>@for (p of promotions; track p) { <option [value]="p">{{ p }}</option> }</select></td>
                    <td><input type="text" class="form-control" [(ngModel)]="r.conduct" maxlength="60" [placeholder]="conduct" [attr.aria-label]="'Conduct of ' + r.fullName" /></td>
                    <td><input type="text" class="form-control" [(ngModel)]="r.reason" maxlength="200" [placeholder]="reason || 'Same for all'" [attr.aria-label]="'Reason for ' + r.fullName" /></td>
                    <td><input type="text" class="form-control" [(ngModel)]="r.remarks" maxlength="300" [attr.aria-label]="'Remarks for ' + r.fullName" /></td>
                  }
                </tr>
              }
            </tbody>
          </table>
        </div>
      }
      @if (error) { <div class="alert alert-danger py-2 mt-3 mb-0">{{ error }}</div> }
      <div class="bar">
        @if (from !== 'one') { <span class="cell-sub">{{ picked.length }} of {{ rows.length }} selected</span> }
        <button type="button" class="btn btn-primary" (click)="type === 'TC' ? askTcs() : issue()" [disabled]="saving || !picked.length">
          @if (saving) { <span class="spinner-border spinner-border-sm me-1"></span> }
          {{ from === 'one' ? 'Issue and print' : 'Issue ' + picked.length + (type === 'TC' ? ' TC' : ' certificate') + (picked.length === 1 ? '' : 's') + ' and print' }}
        </button>
      </div>
    } @else if (error) { <div class="alert alert-danger">{{ error }}</div> }
    @else if (from !== 'one' && (from === 'ids' || classId) && !rows.length) { <div class="panel text-muted">No students here.</div> }

    @if (confirming) {
      <div class="modal-overlay" (click)="confirming = false">
        <div class="modal-box" (click)="$event.stopPropagation()" role="dialog" aria-label="Issue TCs">
          <div class="modal-header-row"><h5>Issue {{ picked.length }} {{ picked.length === 1 ? 'TC' : 'TCs' }}?</h5><button class="btn-close-modal" (click)="confirming = false" aria-label="Close"><i class="bi bi-x-lg"></i></button></div>
          <div class="modal-form">
            <p class="mb-2">Numbers start at <strong>{{ firstNo }}</strong>.
              @if (markLeft) { {{ picked.length === 1 ? '1 student is' : picked.length + ' students are' }} marked as left the school. }</p>
            @if (withFees) { <div class="alert alert-warning py-2 mb-0">{{ withFees }} of them {{ withFees === 1 ? 'has' : 'have' }} unpaid fees: their TC says "Fees paid: No".</div> }
          </div>
          <div class="modal-footer-row">
            <button class="btn btn-secondary" (click)="confirming = false">Go back</button>
            <button class="btn btn-primary" (click)="issueTcs()">Issue and print</button>
          </div>
        </div>
      </div>
    }
    @if (tcOpen && one) { <app-tc-dialog [studentId]="one.id" [studentName]="one.fullName" (closed)="tcClosed()" /> }`
})
export class CertificateIssueComponent implements OnInit, OnChanges, OnDestroy {
  @Input() type: CertificateType = 'Bonafide';
  /** Students ticked on the Students list. */
  @Input() ids: number[] = [];
  /** Opened from this student's page. */
  @Input() studentId: number | null = null;

  private api = inject(CertificatesService);
  private school = inject(SchoolService);
  private toast = inject(ToastService);
  private cdr = inject(ChangeDetectorRef);

  /** Own certificates come from the server; ones switched off aren't offered. */
  types = certificateChoices();
  /** Own certificates: what is filled in for all, per box. */
  fill: Record<string, string> = {};
  readonly conducts = CONDUCT_CHOICES;
  readonly promotions = PROMOTION_CHOICES;
  readonly reasons = LEAVING_REASONS;

  from: 'one' | 'class' | 'ids' = 'one';
  q = '';
  found: FoundStudent[] | null = null;
  one: FoundStudent | null = null;
  tcOpen = false;
  classes: SchoolClass[] = [];
  classId: number | null = null;
  left = false;

  rows: Row[] = [];
  periods: { key: string; name: string }[] = [];
  /** Fee paid certificate: this financial year to start with. */
  period = '';
  loading = false;
  saving = false;
  confirming = false;
  error = '';

  purpose = '';
  issueDate = schoolToday();
  leavingDate = schoolToday();
  firstNo = '';
  promotion = 'Yes';
  conduct = 'Good';
  reason = '';
  markLeft = true;

  private timer?: ReturnType<typeof setTimeout>;
  private turn = 0;

  private get choice() { return this.types.find(t => t.type === this.type); }
  get own(): boolean { return !!this.choice?.own; }
  get blanks(): string[] { return this.choice?.blanks ?? []; }
  get picked(): Row[] { return this.rows.filter(r => r.on && !this.blocked(r)); }
  get withFees(): number { return this.picked.filter(r => r.feesDue > 0).length; }
  get allOn(): boolean { const free = this.rows.filter(r => !this.blocked(r)); return free.length > 0 && free.every(r => r.on); }

  ngOnInit(): void {
    this.api.kinds().subscribe({
      next: d => {
        this.types = certificateChoices(d.kinds.filter(k => k.isActive));
        if (!this.choice) this.type = 'Bonafide';   // an address with a type that is gone
        this.cdr.markForCheck();
      },
      error: () => {}
    });
    this.school.getClasses().subscribe({ next: c => { this.classes = c.filter(x => x.isActive); this.cdr.markForCheck(); }, error: () => {} });
  }
  ngOnDestroy(): void { clearTimeout(this.timer); }

  ngOnChanges(ch: SimpleChanges): void {
    if (ch['ids'] && this.ids.length) { this.from = 'ids'; this.loadRows(); }
    else if (ch['studentId'] && this.studentId) { this.from = 'one'; this.loadRows(); }
    else if (this.from === 'ids' && !this.ids.length) this.setFrom('one');   // the tab was pressed again: start afresh
  }

  /** Can't get this certificate (one valid TC per student; a date of birth or paid fees are needed). */
  blocked(r: Row): boolean { return this.type === 'TC' ? !!r.tcNo : !!this.why(r); }

  /** What is missing for the certificate, for the office to fill in first. */
  why(r: Row): string {
    if (this.type !== 'TC' && r.isActive && !r.className) return 'No class yet: choose it on Edit first.';
    if (this.type === 'BirthDate' && !r.hasDob) return 'No date of birth: enter it on Edit first.';
    return this.type === 'FeePaid' && !r.feesPaid ? 'No fees paid in this year.' : '';
  }

  periodsOf(kind: 'FY' | 'AY') { return this.periods.filter(p => p.key.startsWith(kind)); }

  setType(t: CertificateType): void {
    if (t === this.type) return;
    this.type = t;
    this.error = '';
    this.conduct = 'Good';
    this.fill = {};
    this.purpose = '';   // "income tax" must not end up on the next kind of certificate
    if (this.rows.length) this.loadRows();   // what is needed (and paid) differs per certificate
  }

  setFrom(f: 'one' | 'class'): void {
    if (f === this.from) return;
    this.from = f;
    this.turn++;
    this.loading = false;
    this.rows = [];
    this.error = '';
    this.one = null;
    this.studentId = null;
    if (f === 'class' && this.classId) this.loadRows();
  }

  toggleAll(): void { const on = !this.allOn; for (const r of this.rows) if (!this.blocked(r)) r.on = on; }

  findSoon(): void {
    clearTimeout(this.timer);
    const q = this.q.trim();
    if (q.length < 2) { this.found = null; return; }
    this.timer = setTimeout(() => this.api.find(q).subscribe({
      next: f => { if (q === this.q.trim()) { this.found = f; this.cdr.markForCheck(); } },
      error: () => { this.toast.error('Students', 'Could not search.'); }
    }), 250);
  }

  choose(s: FoundStudent): void {
    this.one = s;
    this.found = null;
    this.studentId = s.id;
    this.loadRows();
    if (this.type === 'TC') this.tcOpen = true;
  }

  loadRows(): void {
    const ids = this.from === 'ids' ? this.ids : this.from === 'one' && this.studentId ? [this.studentId] : [];
    const turn = ++this.turn;
    // One student: the form stays while the amounts of another year are loaded
    if (this.from !== 'one') this.rows = [];
    this.error = '';
    if (this.type === 'FeePaid' && !this.period) { const [y, m] = schoolToday().split('-').map(Number); this.period = `FY${m >= 4 ? y : y - 1}`; }
    if (!ids.length && !this.classId) return;
    this.loading = !this.rows.length;
    this.api.students(ids.length ? { ids } : { classId: this.classId!, left: this.left }, this.type === 'FeePaid' ? this.period : null).subscribe({
      next: d => {
        if (turn !== this.turn) return;
        this.loading = false;
        this.firstNo = d.nextTcNo;
        this.periods = d.periods;
        this.rows = d.rows.map(s => {
          // Already marked as left: that day and reason go on the TC
          const r: Row = { ...s, on: false, purpose: '', leaving: s.leftOn?.slice(0, 10) ?? '', promotion: '', conduct: '', reason: s.leavingReason ?? '', remarks: '', problem: '', fill: {} };
          r.on = this.startsOn(r);
          return r;
        });
        if (this.from === 'one') this.one = d.rows[0] ?? null;
        this.cdr.markForCheck();
      },
      error: err => { if (turn !== this.turn) return; this.loading = false; this.error = err?.error?.message ?? 'Could not load the students.'; this.cdr.markForCheck(); }
    });
  }

  /** TCs: students with unpaid fees or library books are ticked by hand. */
  private startsOn(r: Row): boolean { return this.type !== 'TC' ? !this.why(r) : !r.tcNo && !r.feesDue && !r.books.length; }

  issue(): void {
    if (!this.issueDate) { this.error = 'Enter the date of issue.'; return; }
    const conduct = this.type === 'Conduct';
    if (conduct && !this.conduct.trim() && this.picked.some(r => !r.conduct.trim())) { this.error = 'Enter the conduct.'; return; }
    const empty = this.blanks.find(b => !this.fill[b]?.trim() && this.picked.some(r => !r.fill[b]?.trim()));
    if (empty) { this.error = `Fill in "${empty}"${this.from === 'one' ? '' : ' for all, or for every ticked student'}.`; return; }
    this.run(this.type, this.api.issue(this.type, {
      issueDate: this.issueDate, purpose: this.purpose.trim() || null, conduct: conduct ? this.conduct.trim() || null : null, period: this.type === 'FeePaid' ? this.period : null, values: this.fill,
      rows: this.picked.map(r => ({ studentId: r.id, purpose: r.purpose.trim() || null, conduct: conduct ? r.conduct.trim() || null : null, values: r.fill }))
    }));
  }

  askTcs(): void {
    this.error = !this.firstNo.trim() ? 'Enter the first TC number.'
      : !this.leavingDate || !this.issueDate ? 'Enter the leaving date and the issue date.'
      : !this.reason.trim() && this.picked.some(r => !r.reason.trim()) ? 'Enter the reason for leaving.' : '';
    this.confirming = !this.error;
  }

  issueTcs(): void {
    this.confirming = false;
    this.run('TC', this.api.issueTcs({
      firstNo: this.firstNo.trim(), issueDate: this.issueDate, leavingDate: this.leavingDate, promotion: this.promotion, conduct: this.conduct.trim(),
      reason: this.reason.trim(), markLeft: this.markLeft,
      rows: this.picked.map(r => ({
        studentId: r.id, leavingDate: r.leaving || null, promotion: r.promotion || null, conduct: r.conduct.trim() || null,
        reason: r.reason.trim() || null, remarks: r.remarks.trim() || null
      }))
    }));
  }

  private run(type: CertificateType, call: ReturnType<CertificatesService['issueTcs']>): void {
    this.saving = true;
    this.error = '';
    for (const r of this.rows) r.problem = '';
    call.subscribe({
      next: (n: IssuedNumbers) => {
        this.saving = false;
        this.toast.success('Certificates', n.ids.length === 1 ? `${n.first} issued.` : `${n.ids.length} issued: ${n.first} to ${n.last}.`);
        this.api.pdf(type, n.ids).subscribe({
          next: b => saveBlob(b, `${this.types.find(t => t.type === type)?.label ?? type}-${n.first.replace(/[^\w]+/g, '-')}${n.ids.length > 1 ? '-to-' + n.last.replace(/[^\w]+/g, '-') : ''}.pdf`),
          error: () => this.toast.error('Certificates', 'Issued, but the PDF could not be made. Print them from Issued certificates.')
        });
        if (this.from === 'one') { this.one = null; this.studentId = null; this.q = ''; this.rows = []; this.purpose = ''; }
        else if (type === 'TC') this.loadRows();
        else for (const r of this.rows) r.on = false;   // pressed again by mistake: nothing is issued twice
        this.cdr.markForCheck();
      },
      error: err => {
        this.saving = false;
        this.error = err?.error?.message ?? 'Could not issue the certificates.';
        for (const p of (err?.error?.problems ?? []) as { studentId: number; message: string }[]) {
          const row = this.rows.find(r => r.id === p.studentId);
          if (row) row.problem = p.message;
        }
        this.cdr.markForCheck();
      }
    });
  }

  tcClosed(): void { this.tcOpen = false; this.loadRows(); }
}
