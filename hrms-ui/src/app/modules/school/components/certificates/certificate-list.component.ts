import { ChangeDetectorRef, Component, EventEmitter, OnDestroy, OnInit, Output, inject } from '@angular/core';
import { DatePipe } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { certificateChoices, certificateLabel, CertificateFilter, CertificateList, CertificateRow, CertificatesService, IssuedNumbers, ReviewJob } from '../../../../core/services/certificates.service';
import { ToastService } from '../../../../core/services/toast.service';
import { CertificateReviewComponent } from './certificate-review.component';
import { saveBlob } from '../../../../core/file-preview';

/** Certificates → Issued certificates: by academic year, with print, duplicate, cancel and the register (PDF / Excel). */
@Component({
  selector: 'app-certificate-list',
  standalone: true,
  imports: [CertificateReviewComponent, DatePipe, FormsModule, RouterLink],
  styleUrls: ['../../school-shared.scss'],
  styles: [`
    .downloads { margin-left: auto; display: flex; gap: 8px; }
    .filters-row .search { max-width: 280px; }
    .off td { color: #94a3b8; }
    .student { font-weight: 600; color: #0f172a; text-decoration: none; &:hover { text-decoration: underline; } }
    .number { white-space: nowrap; font-weight: 600; }
  `],
  template: `
    @if (error) { <div class="alert alert-danger">{{ error }}</div> }
    @if (d; as d) {
      <div class="stat-tiles">
        <div class="stat-tile tone-blue"><i class="bi bi-file-earmark-text"></i><div><div class="label">Transfer Certificates</div><div class="value">{{ d.tcCount }}</div></div></div>
        <div class="stat-tile tone-purple"><i class="bi bi-award"></i><div><div class="label">Bonafide certificates</div><div class="value">{{ d.bonafideCount }}</div></div></div>
        <div class="stat-tile tone-green"><i class="bi bi-files"></i><div><div class="label">Other certificates</div><div class="value">{{ d.otherCount }}</div></div></div>
        <div class="stat-tile tone-amber"><i class="bi bi-x-circle"></i><div><div class="label">Cancelled</div><div class="value">{{ d.cancelledCount }}</div></div></div>
      </div>
      <div class="filters-row">
        <select [(ngModel)]="f.yearId" (ngModelChange)="f.className = ''; load()" aria-label="Academic year">
          @for (y of d.years; track y.id) { <option [ngValue]="y.id">{{ y.name }}{{ y.isCurrent ? ' (this year)' : '' }}</option> }
          <option [ngValue]="null">All years</option>
        </select>
        <select [(ngModel)]="f.type" (ngModelChange)="load()" aria-label="Certificate type">
          <option value="">All certificates</option>@for (t of types; track t.type) { <option [value]="t.type">{{ t.label }}</option> }
        </select>
        <select [(ngModel)]="f.className" (ngModelChange)="load()" aria-label="Class">
          <option value="">All classes</option>
          @for (c of d.classes; track c) { <option [value]="c">{{ c }}</option> }
        </select>
        <select [(ngModel)]="f.status" (ngModelChange)="load()" aria-label="Status">
          <option value="">Valid and cancelled</option><option value="Valid">Valid</option><option value="Cancelled">Cancelled</option>
        </select>
        <input type="search" class="form-control search" [(ngModel)]="f.q" (ngModelChange)="searchSoon()" placeholder="Name, admission no. or number" aria-label="Search certificates" />
        <div class="downloads">
          <button type="button" class="btn btn-sm btn-outline-secondary" (click)="register('pdf')" [disabled]="busy || !d.rows.length"><i class="bi bi-file-earmark-pdf"></i> Register PDF</button>
          <button type="button" class="btn btn-sm btn-outline-secondary" (click)="register('xlsx')" [disabled]="busy || !d.rows.length"><i class="bi bi-file-earmark-excel"></i> Excel</button>
        </div>
      </div>
      <div class="table-card">
        @if (!d.rows.length) {
          <div class="empty-state"><i class="bi bi-award"></i>
            <h5>{{ filtered ? 'No certificate matches' : 'No certificates issued yet' }}</h5>
            @if (!filtered) { <button type="button" class="btn btn-primary btn-sm" (click)="issue.emit()">Issue a certificate</button> }
          </div>
        } @else {
          <table class="table align-middle mb-0">
            <thead><tr><th>Number</th><th>Certificate</th><th>Student</th><th>Class</th><th>Issued</th><th>Purpose / reason</th><th>Status</th><th></th></tr></thead>
            <tbody>
              @for (r of d.rows; track r.type + r.id) {
                <tr [class.off]="r.isCancelled">
                  <td class="number">{{ r.number }}</td>
                  <td>{{ label(r) }}</td>
                  <td><a class="student" [routerLink]="['/school/student', r.studentId]">{{ r.studentName }}</a><div class="cell-sub">{{ r.admissionNo ? 'Adm. no. ' + r.admissionNo : '' }}</div></td>
                  <td>{{ r.className || '—' }}</td>
                  <td class="text-nowrap">{{ r.issueDate | date: 'dd-MM-yyyy' }}<div class="cell-sub">by {{ r.issuedBy }}</div></td>
                  <td>{{ r.reason || '—' }}@if (r.leavingDate) { <div class="cell-sub">Left on {{ r.leavingDate | date: 'dd-MM-yyyy' }}</div> }</td>
                  <td>@if (r.isCancelled) { <span class="tag bad">Cancelled</span><div class="cell-sub">{{ r.cancelReason }}</div> } @else { <span class="tag ok">Valid</span> }</td>
                  <td class="actions-cell text-end">
                    <button type="button" class="btn btn-sm btn-outline-primary me-1" (click)="print(r, false)" title="View and print" [attr.aria-label]="'Print ' + r.number"><i class="bi bi-printer"></i></button>
                    @if (!r.isCancelled) {
                      <button type="button" class="btn btn-sm btn-outline-secondary me-1" (click)="print(r, true)">Duplicate</button>
                      <button type="button" class="btn btn-sm btn-outline-secondary me-1" (click)="correct(r)" title="Give a corrected one and cancel this one">Correct</button>
                      <button type="button" class="btn btn-sm btn-outline-danger" (click)="cancelling = r; reason = ''; cancelError = ''">Cancel</button>
                    }
                  </td>
                </tr>
              }
            </tbody>
          </table>
        }
      </div>
    } @else if (!error) { <div class="text-center py-5"><div class="spinner-border text-primary"></div></div> }

    @if (job) { <app-certificate-review [job]="job" (closed)="job = null" (done)="corrected($event)" /> }
    @if (cancelling; as c) {
      <div class="modal-overlay" (click)="cancelling = null">
        <div class="modal-box" (click)="$event.stopPropagation()" role="dialog" aria-label="Cancel certificate">
          <div class="modal-header-row"><h5>Cancel {{ c.number }}?</h5><button class="btn-close-modal" (click)="cancelling = null" aria-label="Close"><i class="bi bi-x-lg"></i></button></div>
          <div class="modal-form">
            <p>{{ c.studentName }}. The certificate stays on the list as cancelled and its number isn't used again.
              @if (c.type === 'TC') { The student stays marked as left: make them active again on Edit if they return. }</p>
            <div class="form-group"><label for="cc-reason">Why is it cancelled?</label><input id="cc-reason" type="text" [(ngModel)]="reason" maxlength="200" placeholder="e.g. wrong leaving date" /></div>
            @if (cancelError) { <div class="alert alert-danger py-2 mb-0">{{ cancelError }}</div> }
          </div>
          <div class="modal-footer-row">
            <button class="btn btn-secondary" (click)="cancelling = null">Keep it</button>
            <button class="btn btn-danger" (click)="cancel()" [disabled]="busy || !reason.trim()">Cancel the certificate</button>
          </div>
        </div>
      </div>
    }`
})
export class CertificateListComponent implements OnInit, OnDestroy {
  @Output() issue = new EventEmitter<void>();
  private api = inject(CertificatesService);
  private toast = inject(ToastService);
  private cdr = inject(ChangeDetectorRef);

  types = certificateChoices();
  readonly label = certificateLabel;

  f: CertificateFilter = { yearId: -1, type: '', className: '', status: '', q: '' };
  d: CertificateList | null = null;
  error = '';
  busy = false;
  job: ReviewJob | null = null;
  cancelling: CertificateRow | null = null;
  reason = '';
  cancelError = '';
  private timer?: ReturnType<typeof setTimeout>;
  private turn = 0;

  get filtered(): boolean { return !!(this.f.type || this.f.className || this.f.status || this.f.q.trim()); }

  ngOnInit(): void {
    this.load();
    this.api.kinds().subscribe({ next: d => { this.types = certificateChoices(d.kinds); this.cdr.markForCheck(); }, error: () => {} });
  }
  ngOnDestroy(): void { clearTimeout(this.timer); }

  searchSoon(): void { clearTimeout(this.timer); this.timer = setTimeout(() => this.load(), 300); }

  load(): void {
    const turn = ++this.turn;   // a slow older answer never replaces a newer one
    this.api.list(this.f).subscribe({
      next: d => { if (turn !== this.turn) return; this.d = d; this.f.yearId = d.yearId; this.error = ''; this.cdr.markForCheck(); },
      error: err => { if (turn !== this.turn) return; this.error = err?.error?.message ?? 'Could not load the certificates.'; this.cdr.markForCheck(); }
    });
  }

  print(r: CertificateRow, duplicate: boolean): void {
    this.api.pdf(r.type, [r.id], duplicate).subscribe({
      next: b => saveBlob(b, `${this.label(r)}-${r.number.replace(/[^\w]+/g, '-')}-${r.studentName}${duplicate ? '-duplicate' : ''}.pdf`),
      error: () => this.toast.error('Certificate', 'Could not make the PDF.')
    });
  }

  /** The same text again, to change; the old one is cancelled when the new one is finalized. */
  correct(r: CertificateRow): void {
    const tc = r.type === 'TC';
    this.job = {
      type: r.type, label: this.label(r), correcting: `${this.label(r)} ${r.number}`, url: tc ? `students/${r.studentId}/tc` : r.type,
      body: { correctsId: r.id, ...(tc ? {} : { rows: [{ studentId: r.studentId }] }) }, note: `${r.number} is cancelled when you finalize.`
    };
  }

  corrected(n: IssuedNumbers): void {
    const { type, label } = this.job!;
    this.job = null;
    this.toast.success('Certificate', `${n.first} issued, the old one is cancelled.`);
    this.api.pdf(type, n.ids).subscribe({ next: b => saveBlob(b, `${label}-${n.first.replace(/[^\w]+/g, '-')}.pdf`), error: () => this.toast.error('Certificate', 'Issued, but the PDF could not be made. Print it from the list.') });
    this.load();
  }

  register(format: 'pdf' | 'xlsx'): void {
    this.busy = true;
    const year = this.d?.years.find(y => y.id === this.f.yearId)?.name ?? 'All';
    this.api.register(this.f, format).subscribe({
      next: b => { this.busy = false; saveBlob(b, `${this.types.find(t => t.type === this.f.type)?.label ?? 'Certificate'}-Register-${year}.${format}`); this.cdr.markForCheck(); },
      error: () => { this.busy = false; this.toast.error('Register', 'Could not make the register.'); this.cdr.markForCheck(); }
    });
  }

  cancel(): void {
    const c = this.cancelling;
    if (!c || !this.reason.trim()) return;
    this.busy = true;
    this.api.cancel(c.type, c.id, this.reason.trim()).subscribe({
      next: () => { this.busy = false; this.cancelling = null; this.toast.success('Certificate', `${c.number} cancelled.`); this.load(); },
      error: err => { this.busy = false; this.cancelError = err?.error?.message ?? 'Could not cancel it.'; this.cdr.markForCheck(); }
    });
  }
}
