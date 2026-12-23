import { ChangeDetectorRef, Component, Input, OnChanges, inject } from '@angular/core';
import { CommonModule, DatePipe } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { ClassItem, ExamItem, ExamsService, HallTicketStudent, HallTicketTerm } from '../../../../core/services/exams.service';
import { saveBlob } from '../../../../core/file-preview';
import { ToastService } from '../../../../core/services/toast.service';
import { MoneyPipe } from '../../../../shared/pipes/money.pipe';
import { ConfirmModalComponent } from '../../../../shared/components/confirm-modal/confirm-modal.component';
import { SchoolAvatarComponent } from '../../../../shared/components/school-avatar/school-avatar.component';

type FeeFilter = 'all' | 'paid' | 'due';

/**
 * Exams & Subjects → Hall tickets (India, admin): choose the exam and class, see the children with their
 * fees paid up to a chosen term (term-wise fees; starts on the term due by the exam) or for the whole year, tick who gets a ticket and generate them as one PDF (seen in the
 * preview first). A child who got a ticket leaves the list and gets a code printed on it; "Already given"
 * shows them again for a reprint (same code) or to take a ticket back.
 */
@Component({
  selector: 'app-hall-tickets',
  standalone: true,
  imports: [CommonModule, FormsModule, DatePipe, MoneyPipe, ConfirmModalComponent, SchoolAvatarComponent],
  styleUrls: ['../../school-shared.scss'],
  template: `
    @if (!exams.length) {
      <div class="table-card empty-state mt-3">
        <i class="bi bi-ticket-perforated"></i>
        <h5>No exams yet</h5>
        <p>Add this year's exams under <strong>Exams &amp; date sheets</strong> first.</p>
      </div>
    } @else {
      <div class="ht-filters">
        <div class="ht-field">
          <label for="ht-exam">Exam</label>
          <select id="ht-exam" class="form-select" [(ngModel)]="examId" (ngModelChange)="examChanged()">
            <option [ngValue]="null" disabled>Choose the exam</option>
            @for (e of exams; track e.id) { <option [ngValue]="e.id">{{ e.name }}</option> }
          </select>
        </div>
        <div class="ht-field">
          <label for="ht-class">Class</label>
          <select id="ht-class" class="form-select" [(ngModel)]="classId" (ngModelChange)="load()" [disabled]="!examId">
            <option [ngValue]="null" disabled>Choose the class</option>
            @for (c of examClasses; track c.id) { <option [ngValue]="c.id">{{ c.name }}</option> }
          </select>
        </div>
        @if (terms.length) {
          <div class="ht-field">
            <label for="ht-term">Fees paid up to</label>
            <select id="ht-term" class="form-select" [(ngModel)]="upTo" (ngModelChange)="setUpTo($event)">
              @for (t of terms; track t.termNo) { <option [ngValue]="t.termNo">{{ t.name }}{{ t.dueDate ? ' (due ' + (t.dueDate | date: 'dd-MM-yyyy') + ')' : '' }}</option> }
              <option [ngValue]="null">Whole year (all terms)</option>
            </select>
          </div>
        }
        <div class="ht-field">
          <span class="ht-label" id="ht-fees">Fees</span>
          <div class="seg" role="group" aria-labelledby="ht-fees">
            <button type="button" [class.on]="fee === 'all'" (click)="setFee('all')">All</button>
            <button type="button" [class.on]="fee === 'paid'" (click)="setFee('paid')"><i class="bi bi-check-circle"></i> {{ upTo == null ? 'Full payment' : 'Paid till ' + upToName }}</button>
            <button type="button" [class.on]="fee === 'due'" (click)="setFee('due')"><i class="bi bi-exclamation-circle"></i> Outstanding</button>
          </div>
        </div>
        <div class="ht-field">
          <span class="ht-label" id="ht-status">Hall ticket</span>
          <div class="seg" role="group" aria-labelledby="ht-status">
            <button type="button" [class.on]="!showIssued" (click)="setIssued(false)">To give <span class="n">{{ pendingCount }}</span></button>
            <button type="button" [class.on]="showIssued" (click)="setIssued(true)">Already given <span class="n">{{ issuedCount }}</span></button>
          </div>
        </div>
      </div>

      @if (!examId || !classId) {
        <div class="table-card empty-state">
          <i class="bi bi-ticket-perforated"></i>
          <h5>Choose the exam and the class</h5>
          <p>The class's children are listed with their fees — paid up to the term you choose, or for the whole year. Tick the children and press
            <strong>Generate hall tickets</strong>; you see the tickets before downloading them.</p>
        </div>
      } @else if (loading) {
        <div class="text-center py-5"><div class="spinner-border text-primary"></div></div>
      } @else {
        <div class="ht-bar">
          <label class="check">
            <input type="checkbox" class="form-check-input" [checked]="allTicked" [indeterminate]="someTicked"
                   (change)="tickAll($any($event.target).checked)" [disabled]="!shown.length" />
            {{ ticked.size ? ticked.size + ' ticked' : 'Tick all' }}
          </label>
          <span class="text-muted small">{{ shown.length }} {{ shown.length === 1 ? 'child' : 'children' }} shown
            @if (fee === 'paid') { · {{ upTo == null ? 'whole year paid' : 'paid till ' + upToName }} } @else if (fee === 'due') { · fees still due{{ upTo == null ? '' : ' till ' + upToName }} }</span>
          <button class="btn btn-primary ms-auto" (click)="generate()" [disabled]="!ticked.size || busy">
            @if (busy) { <span class="spinner-border spinner-border-sm"></span> } @else { <i class="bi bi-ticket-perforated"></i> }
            {{ showIssued ? 'Print again' : 'Generate hall tickets' }}{{ ticked.size ? ' (' + ticked.size + ')' : '' }}
          </button>
        </div>

        <div class="table-card">
          @if (!shown.length) {
            <div class="p-4 text-center text-muted">
              @if (showIssued) { No hall tickets given in this class yet{{ fee !== 'all' ? ' (with this fee filter)' : '' }}. }
              @else if (rows.length && !pendingCount) { Every child of this class has a hall ticket. See <strong>Already given</strong> to print one again. }
              @else { No child matches the fee filter. }
            </div>
          } @else {
            <div class="table-responsive">
              <table class="table align-middle mb-0">
                <thead>
                  <tr>
                    <th style="width:36px"></th><th>Roll</th><th>Student</th><th>Adm. no.</th>
                    <th class="text-end">Year's fees</th><th class="text-end">Still due (year)</th>
                    @if (upTo != null) { <th class="text-end">Due till {{ upToName }}</th> }
                    <th>Fees</th>
                    @if (showIssued) { <th>Ticket code</th><th>Given</th><th></th> }
                  </tr>
                </thead>
                <tbody>
                  @for (s of shown; track s.studentId) {
                    <tr (click)="toggle(s.studentId)" class="clickable" [class.table-active]="ticked.has(s.studentId)">
                      <td><input type="checkbox" class="form-check-input" [checked]="ticked.has(s.studentId)"
                                 (click)="$event.stopPropagation()" (change)="toggle(s.studentId)" [attr.aria-label]="'Tick ' + s.fullName" /></td>
                      <td>{{ s.rollNo ?? '—' }}</td>
                      <td>
                        <div class="who">
                          <app-school-avatar kind="students" [id]="s.studentId" [version]="s.photoUpdatedAt" [name]="s.fullName" [gender]="s.gender" [size]="36" />
                          <div><strong class="nowrap">{{ s.fullName }}</strong>@if (s.parentName) { <div class="small text-muted">{{ s.parentName }}</div> }</div>
                        </div>
                      </td>
                      <td>{{ s.admissionNo ?? '—' }}</td>
                      <td class="text-end">{{ s.feesTotal | money }}</td>
                      <td class="text-end" [class.text-danger]="s.feesDue > 0">{{ s.feesDue | money }}</td>
                      @if (upTo != null) { <td class="text-end fw-semibold" [class.text-danger]="dueOf(s) > 0">{{ dueOf(s) | money }}</td> }
                      <td>
                        @if (s.feesTotal === 0) { <span class="badge text-bg-light">No fees set</span> }
                        @else if (s.feesDue <= 0) { <span class="badge text-bg-success">Fully paid</span> }
                        @else if (upTo != null && dueOf(s) <= 0) { <span class="badge text-bg-success">Paid till {{ upToName }}</span> }
                        @else { <span class="badge text-bg-warning">Outstanding</span> }
                      </td>
                      @if (showIssued) {
                        <td><code class="ht-code">{{ s.ticketCode }}</code></td>
                        <td class="small">{{ s.issuedAt | date: 'dd-MM-yyyy' }}<div class="text-muted">{{ s.issuedBy }}</div></td>
                        <td class="actions-cell text-end"><button class="btn btn-sm btn-outline-danger" (click)="$event.stopPropagation(); takeBack = s" title="Take back (given by mistake)"
                                    [attr.aria-label]="'Take back the hall ticket of ' + s.fullName"><i class="bi bi-arrow-counterclockwise"></i> Take back</button></td>
                      }
                    </tr>
                  }
                </tbody>
              </table>
            </div>
          }
        </div>
      }
    }

    <app-confirm-modal [show]="!!takeBack" title="Take back hall ticket"
      [message]="'Take back ' + (takeBack?.fullName ?? '') + '\\'s hall ticket (code ' + (takeBack?.ticketCode ?? '') + ')? The child goes back to the list and gets a new code next time.'"
      confirmText="Take back" variant="danger" (confirmed)="doTakeBack()" (cancelled)="takeBack = null"></app-confirm-modal>
  `,
  styles: [`
    .ht-filters { display: flex; flex-wrap: wrap; align-items: flex-end; gap: 12px 16px; margin: 14px 0 12px; padding: 12px 14px;
      background: #fff; border: 1px solid #e5e9f2; border-radius: 12px; }
    .ht-field { display: flex; flex-direction: column; gap: 4px; }
    .ht-field label, .ht-label { font-size: 12px; font-weight: 700; color: #64748b; text-transform: uppercase; letter-spacing: .03em; margin: 0; }
    .ht-field .form-select { width: 200px; height: 38px; }
    .seg { display: inline-flex; height: 38px; border: 1px solid #d5dce8; border-radius: 10px; overflow: hidden; background: #fff; }
    .seg button { border: 0; background: transparent; padding: 0 14px; font-size: 13px; font-weight: 600; color: #374151; white-space: nowrap;
      display: inline-flex; align-items: center; gap: 6px; }
    .seg button + button { border-left: 1px solid #d5dce8; }
    .seg button:hover:not(.on) { background: #f8fafc; }
    .seg button.on { background: var(--area, #2563eb); color: #fff; }
    .seg .n { font-size: 11.5px; font-weight: 700; background: rgba(100, 116, 139, .15); border-radius: 10px; padding: 1px 7px; }
    .seg button.on .n { background: rgba(255, 255, 255, .25); }
    @media (max-width: 640px) { .ht-field, .ht-field .form-select { width: 100%; } .seg { width: 100%; } .seg button { flex: 1; justify-content: center; padding: 0 6px; } }
    .ht-bar { display: flex; align-items: center; gap: 12px; margin: 4px 0 10px; flex-wrap: wrap; }
    .check { display: inline-flex; align-items: center; gap: 6px; font-weight: 600; margin: 0; cursor: pointer; }
    .clickable { cursor: pointer; }
    .who { display: flex; align-items: center; gap: 10px; }
    .nowrap { white-space: nowrap; }
    .ht-code { font-size: 13px; letter-spacing: .08em; color: #1e3a8a; font-weight: 700; }
  `]
})
export class HallTicketsComponent implements OnChanges {
  @Input() exams: ExamItem[] = [];
  @Input() classes: ClassItem[] = [];
  private api = inject(ExamsService);
  private toast = inject(ToastService);
  private cdr = inject(ChangeDetectorRef);

  examId: number | null = null;
  classId: number | null = null;
  fee: FeeFilter = 'all';
  /** Term-wise fees: "paid" = every term up to this one (and the one-time fees) cleared; null = the whole year. */
  terms: HallTicketTerm[] = [];
  upTo: number | null = null;
  /** The admin picked the term themselves (kept while they change class); reset for another exam. */
  private upToChosen = false;
  showIssued = false;
  rows: HallTicketStudent[] = [];
  ticked = new Set<number>();
  loading = false;
  busy = false;
  takeBack: HallTicketStudent | null = null;

  ngOnChanges(): void {
    // The admin chooses the exam (no exam picked on first load); drop it if it's no longer in the list
    if (this.examId != null && !this.exams.some(e => e.id === this.examId)) { this.examId = null; this.classId = null; this.rows = []; }
  }

  get examClasses(): ClassItem[] {
    const e = this.exams.find(x => x.id === this.examId);
    return e ? this.classes.filter(c => e.classIds.includes(c.id)) : [];
  }

  get pendingCount(): number { return this.rows.filter(r => !r.ticketCode).length; }
  get issuedCount(): number { return this.rows.filter(r => r.ticketCode).length; }

  get shown(): HallTicketStudent[] {
    return this.rows.filter(r => (this.showIssued ? !!r.ticketCode : !r.ticketCode)
      && (this.fee === 'all' || (this.fee === 'paid' ? this.dueOf(r) <= 0 : this.dueOf(r) > 0)));
  }

  get upToName(): string { return this.terms.find(t => t.termNo === this.upTo)?.name ?? ''; }

  /** Still to pay for the chosen fees: terms up to the chosen one + one-time fees, or the whole year. */
  dueOf(r: HallTicketStudent): number {
    if (this.upTo == null) return r.feesDue;
    return r.oneTimeDue + r.termDues.filter(t => t.termNo <= this.upTo!).reduce((sum, t) => sum + t.due, 0);
  }

  setUpTo(v: number | null): void { this.upTo = v; this.upToChosen = true; this.ticked.clear(); }
  get allTicked(): boolean { const s = this.shown; return s.length > 0 && s.every(r => this.ticked.has(r.studentId)); }
  get someTicked(): boolean { return this.ticked.size > 0 && !this.allTicked; }

  examChanged(): void {
    this.upToChosen = false;
    if (this.classId && !this.examClasses.some(c => c.id === this.classId)) { this.classId = null; this.rows = []; }
    this.load();
  }

  setFee(f: FeeFilter): void { this.fee = f; this.ticked.clear(); }
  setIssued(v: boolean): void { this.showIssued = v; this.ticked.clear(); }

  toggle(id: number): void { this.ticked.has(id) ? this.ticked.delete(id) : this.ticked.add(id); }
  tickAll(on: boolean): void { this.ticked.clear(); if (on) this.shown.forEach(r => this.ticked.add(r.studentId)); }

  load(): void {
    this.ticked.clear();
    if (!this.examId || !this.classId) { this.rows = []; return; }
    this.loading = true;
    this.api.hallTicketList(this.examId, this.classId).subscribe({
      next: d => {
        this.rows = d.students;
        this.terms = d.terms ?? [];
        if (this.upTo != null && !this.terms.some(t => t.termNo === this.upTo)) this.upToChosen = false;
        if (!this.upToChosen) {
          // Start on the last term due by the exam (else the first term); no terms = whole year
          const by = (d.exam.startDate ?? new Date().toISOString()).slice(0, 10);
          const due = this.terms.filter(t => t.dueDate && t.dueDate.slice(0, 10) <= by);
          this.upTo = this.terms.length ? (due.length ? due[due.length - 1] : this.terms[0]).termNo : null;
        }
        this.loading = false; this.cdr.markForCheck();
      },
      error: err => { this.loading = false; this.rows = []; this.toast.error('Hall tickets', err?.error?.message ?? 'Could not load the class.'); this.cdr.markForCheck(); }
    });
  }

  generate(): void {
    if (!this.examId || !this.classId || !this.ticked.size) return;
    const ids = this.shown.filter(r => this.ticked.has(r.studentId)).map(r => r.studentId);
    const exam = this.exams.find(e => e.id === this.examId)?.name ?? 'Exam';
    const cls = this.classes.find(c => c.id === this.classId)?.name ?? 'Class';
    const single = ids.length === 1 ? this.rows.find(r => r.studentId === ids[0])?.fullName : null;
    this.busy = true;
    this.api.issueHallTickets(this.examId, this.classId, ids).subscribe({
      next: b => {
        this.busy = false;
        saveBlob(b, `Hall-Tickets-${exam}-${single ?? cls}.pdf`.replace(/[^A-Za-z0-9.-]+/g, '-'));
        const fresh = this.rows.filter(r => ids.includes(r.studentId) && !r.ticketCode).length;
        if (fresh) this.toast.success('Hall tickets', `${fresh} hall ticket(s) given. They're now under "Already given".`);
        this.load();
      },
      error: async err => {
        this.busy = false;
        let message = 'Could not make the hall tickets.';
        try { message = JSON.parse(await (err?.error as Blob).text())?.message ?? message; } catch { /* not JSON */ }
        this.toast.error('Hall tickets', message);
        this.cdr.markForCheck();
      }
    });
  }

  doTakeBack(): void {
    const s = this.takeBack;
    this.takeBack = null;
    if (!s || !this.examId) return;
    this.api.cancelHallTicket(this.examId, s.studentId).subscribe({
      next: () => { this.toast.success('Hall tickets', `${s.fullName}'s ticket taken back.`); this.load(); },
      error: err => this.toast.error('Hall tickets', err?.error?.message ?? 'Could not take it back.')
    });
  }
}
