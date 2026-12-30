import { ChangeDetectorRef, Component, EventEmitter, Input, OnInit, Output, inject } from '@angular/core';
import { DatePipe } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { Observable } from 'rxjs';
import { GateBranch, GateHost, GatePass, GateService, PASS_TONE, PASS_WORDS } from '../../../../core/services/gate.service';
import { SchoolService } from '../../../../core/services/school.service';
import { ToastService } from '../../../../core/services/toast.service';
import { DateInputComponent } from '../../../../shared/components/date-input/date-input.component';
import { GatePassFormComponent } from './gate-pass-form.component';

/** Gate passes by date: the office and the gate see all, a class teacher the children of their classes. */
@Component({
  selector: 'app-gate-passes',
  standalone: true,
  imports: [DatePipe, FormsModule, DateInputComponent, GatePassFormComponent],
  styleUrls: ['../../school-shared.scss'],
  styles: [`.dates { display: flex; align-items: center; gap: 8px; font-size: 14px; app-date-input { width: 160px; } } .right { display: inline-flex; gap: 8px; margin-left: auto; flex-wrap: wrap; } .actions-cell { white-space: nowrap; .btn + .btn { margin-left: 6px; } }`],
  template: `
    <div class="filters-row"><span class="dates"><app-date-input ariaLabel="From" [(ngModel)]="f.from" (ngModelChange)="load()" [max]="today" /> to <app-date-input ariaLabel="To" [(ngModel)]="f.to" (ngModelChange)="load()" [max]="today" /></span>
      @if (runs) { <select [(ngModel)]="f.kind" (ngModelChange)="load()" aria-label="Show"><option value="">Children and staff</option><option value="Child">Children</option><option value="Staff">Staff</option></select> }
      <span class="right">@if (runs) { <button class="btn btn-sm btn-outline-primary" (click)="form = 'Staff'">Staff member goes out</button> }@if (mayMake) { <button class="btn btn-sm btn-primary" (click)="form = 'Child'"><i class="bi bi-plus-lg"></i> Child leaves early</button> }</span></div>
    @if (!rows) { <div class="text-center py-5"><div class="spinner-border text-primary"></div></div> }
    @else if (!rows.length) { <div class="table-card empty-state"><i class="bi bi-door-open"></i><h5>No gate passes in these dates</h5>@if (mayMake) { <p>Make a pass when a child leaves early. The gate sees it at once, and the parents are told when the child leaves.</p> }</div> }
    @else {
      <div class="table-card"><table class="table align-middle mb-0"><thead><tr><th>Name</th><th>Date</th><th>Reason</th><th>With / allowed by</th><th>Out</th><th>Status</th><th></th></tr></thead>
        <tbody>@for (p of rows; track p.id) { <tr><td><strong>{{ p.person }}</strong><div class="cell-sub">{{ p.kind === 'Staff' ? 'Staff' : p.className }}</div></td><td class="text-nowrap">{{ p.date | date: 'dd-MM-yyyy' }}<div class="cell-sub">{{ p.passNo }}</div></td><td>{{ p.reason }}</td>
          <td>@if (p.collector) { {{ p.collector }} <span class="cell-sub">({{ p.collectorAs }})</span><div class="cell-sub">{{ p.collectorPhone }}</div> }@if (p.allowedBy) { <div class="cell-sub">{{ p.status === 'Refused' ? 'Refused by ' : 'Allowed by ' }}{{ p.allowedBy }}{{ p.decisionNote ? ': ' + p.decisionNote : '' }}</div> }</td>
          <td class="text-nowrap">{{ p.outAt ?? '' }}@if (p.backAt) { <div class="cell-sub">Back {{ p.backAt }}</div> } @else if (p.outAt && p.willReturn) { <div class="cell-sub">Not back yet</div> }</td><td><span class="tag {{ tone[p.status] }}">{{ words[p.status] }}</span></td>
          <td class="actions-cell">@if (p.date === today) {
              @if (p.status === 'Pending' && isAdmin) { <button class="btn btn-sm btn-primary" (click)="run(api.decide(p.id, true, null), p.collector + ' may collect ' + p.person + '.')" [disabled]="busy">Allow</button> <button class="btn btn-sm btn-outline-danger" (click)="refuse = p; why = ''" [disabled]="busy">Refuse</button> }
              @if ((p.status === 'Pending' || p.status === 'Approved') && (isAdmin || p.byId === myId)) { <button class="btn btn-sm btn-outline-secondary" (click)="cancel(p)" [disabled]="busy" title="Cancel the pass" aria-label="Cancel the pass"><i class="bi bi-x-lg"></i></button> } }
            @if (p.status === 'Approved' || p.outAt) { <button class="btn btn-sm btn-outline-secondary" (click)="api.print(p)" title="Print the pass" aria-label="Print the pass"><i class="bi bi-printer"></i></button> }</td></tr> }</tbody></table></div>
    }
    @if (form) { <app-gate-pass-form [kind]="form" [isAdmin]="isAdmin" [hosts]="hosts" [branches]="branches" (closed)="form = null" (saved)="form = null; load(); changed.emit()" /> }
    @if (refuse) { <div class="modal-overlay"><div class="modal-box" role="dialog" aria-label="Refuse the pass"><div class="modal-header-row"><h5>{{ refuse.collector }} may not collect {{ refuse.person }}</h5><button class="btn-close-modal" (click)="refuse = null" aria-label="Close"><i class="bi bi-x-lg"></i></button></div>
      <div class="modal-form"><div class="form-group"><label for="r-why">Reason *</label><input id="r-why" type="text" maxlength="200" [(ngModel)]="why" autocomplete="off" /></div></div>
      <div class="modal-footer-row"><button class="btn btn-secondary" (click)="refuse = null">Cancel</button><button class="btn btn-danger" [disabled]="busy || !why.trim()" (click)="run(api.decide(refuse.id, false, why), 'The pass is refused.'); refuse = null">Refuse</button></div></div></div> }`
})
export class GatePassesComponent implements OnInit {
  @Input({ required: true }) today!: string;
  /** The office or the gate (all passes, staff too). */
  @Input() runs = false;
  @Input() isAdmin = false;
  @Input() mayMake = false;
  @Input() hosts: GateHost[] = [];
  @Input() branches: GateBranch[] = [];
  @Output() changed = new EventEmitter<void>();
  readonly api = inject(GateService);
  private toast = inject(ToastService);
  private cdr = inject(ChangeDetectorRef);
  private school = inject(SchoolService);
  readonly words = PASS_WORDS;
  readonly tone = PASS_TONE;
  f = { from: null as string | null, to: null as string | null, kind: '' };
  rows: GatePass[] | null = null;
  form: 'Child' | 'Staff' | null = null;
  refuse: GatePass | null = null;
  why = '';
  myId = 0;
  busy = false;
  ngOnInit(): void { this.f.from = this.f.to = this.today; this.school.loadMe().subscribe(me => { this.myId = me?.userId ?? 0; this.cdr.markForCheck(); }); this.load(); }
  load(): void {
    const asked = JSON.stringify(this.f);
    this.api.passes(this.f).subscribe({
      next: r => { if (asked === JSON.stringify(this.f)) { this.rows = r; this.cdr.markForCheck(); } },
      error: err => { this.rows ??= []; this.toast.error('Gate passes', err?.error?.message ?? 'Could not load the passes.'); this.cdr.markForCheck(); }
    });
  }
  cancel(p: GatePass): void { if (confirm(`Cancel the gate pass of ${p.person}?`)) this.run(this.api.cancelPass(p.id), 'The pass is cancelled.'); }
  run(work: Observable<unknown>, done: string): void {
    this.busy = true;
    const end = () => { this.busy = false; this.load(); this.changed.emit(); this.cdr.markForCheck(); };
    work.subscribe({ next: () => { this.toast.success('Gate pass', done); end(); }, error: err => { this.toast.error('Gate pass', err?.error?.message ?? 'Please try again.'); end(); } });
  }
}
