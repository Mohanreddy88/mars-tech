import { ChangeDetectorRef, Component, Input, OnInit, inject } from '@angular/core';
import { DatePipe } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { GateOverview, GateService, GateVisit, VISIT_TONE, VISIT_WORDS } from '../../../../core/services/gate.service';
import { ToastService } from '../../../../core/services/toast.service';
import { DateInputComponent } from '../../../../shared/components/date-input/date-input.component';
import { GateFaceComponent } from './gate-face.component';

/** The visitor register. */
@Component({
  selector: 'app-gate-visits',
  standalone: true,
  imports: [DatePipe, FormsModule, DateInputComponent, GateFaceComponent],
  styleUrls: ['../../school-shared.scss'],
  styles: [`.list-search { position: relative; i { position: absolute; left: 12px; top: 50%; transform: translateY(-50%); color: #94a3b8; } input { width: 100%; padding: 8px 12px 8px 34px; border: 1.5px solid #d1d5db; border-radius: 8px; font-size: 14px; } }
    .dates { display: flex; align-items: center; gap: 8px; font-size: 14px; app-date-input { width: 160px; } } .who { display: flex; gap: 12px; align-items: center; } .foot { margin-top: 12px; font-size: 13.5px; color: #475569; }`],
  template: `
    <div class="filters-row">
      <div class="list-search"><i class="bi bi-search"></i><input type="search" [(ngModel)]="f.q" (ngModelChange)="soon()" placeholder="Name, mobile, person met, vehicle or pass" aria-label="Search visitors" /></div>
      <span class="dates"><app-date-input ariaLabel="From" [(ngModel)]="f.from" (ngModelChange)="load()" [max]="o.today" /> to <app-date-input ariaLabel="To" [(ngModel)]="f.to" (ngModelChange)="load()" [max]="o.today" /></span>
      <select [(ngModel)]="f.purpose" (ngModelChange)="load()" aria-label="Purpose"><option value="">Every purpose</option>@for (p of o.purposes; track p) { <option>{{ p }}</option> }</select>
      <label class="check"><input type="checkbox" [(ngModel)]="f.open" (ngModelChange)="load()" /> Never signed out</label>
    </div>
    @if (!d) { <div class="text-center py-5"><div class="spinner-border text-primary"></div></div> }
    @else if (!d.rows.length) { <div class="table-card empty-state"><i class="bi bi-person-badge"></i><h5>No visitors in these dates</h5></div> }
    @else {
      <div class="table-card"><table class="table align-middle mb-0"><thead><tr><th>Visitor</th><th>Date</th><th>Purpose</th><th>To meet</th><th>In</th><th>Out</th><th></th></tr></thead>
        <tbody>@for (v of d.rows; track v.id) { <tr><td><div class="who"><app-gate-face [visitId]="v.hasPhoto ? v.id : null" /><div><strong>{{ v.name }}</strong><div class="cell-sub">{{ v.phone }}{{ v.from ? ' · ' + v.from : '' }}{{ v.people > 1 ? ' · ' + v.people + ' people' : '' }}</div></div></div></td>
          <td class="text-nowrap">{{ v.date | date: 'dd-MM-yyyy' }}<div class="cell-sub">{{ v.passNo }}</div></td><td>{{ v.purpose }}@if (v.child) { <div class="cell-sub">{{ v.child }}</div> }</td><td>{{ v.host }}@if (v.noAnswer) { <div class="cell-sub">Let in without an answer</div> }</td>
          <td>{{ v.inAt ?? '' }}@if (v.inBy) { <div class="cell-sub">{{ v.inBy }}</div> }</td>
          <td>@if (v.neverLeft) { <span class="tag warn">Never signed out</span> } @else if (v.status === 'Left') { {{ v.outAt }}<div class="cell-sub">{{ v.outBy }}</div> } @else { <span class="tag {{ tone[v.status] }}">{{ words[v.status] }}</span> }</td>
          <td class="actions-cell">@if (v.inAt) { <button class="btn btn-sm btn-outline-secondary" (click)="api.print(v)" title="Print the pass" aria-label="Print the pass"><i class="bi bi-printer"></i></button> }</td></tr> }</tbody></table></div>
      <div class="foot">{{ d.count }} {{ d.count === 1 ? 'visit' : 'visits' }}{{ d.count > d.rows.length ? '. The newest ' + d.rows.length + ' are shown.' : '' }}</div>
    }`
})
export class GateVisitsComponent implements OnInit {
  @Input({ required: true }) o!: GateOverview;
  readonly api = inject(GateService);
  private toast = inject(ToastService);
  private cdr = inject(ChangeDetectorRef);
  readonly words = VISIT_WORDS;
  readonly tone = VISIT_TONE;
  f = { from: null as string | null, to: null as string | null, q: '', purpose: '', open: false };
  d: { count: number; rows: GateVisit[] } | null = null;
  private timer?: ReturnType<typeof setTimeout>;
  ngOnInit(): void { this.f.from = this.o.today.slice(0, 8) + '01'; this.f.to = this.o.today; this.load(); }
  soon(): void { clearTimeout(this.timer); this.timer = setTimeout(() => this.load(), 250); }
  load(): void {
    const asked = JSON.stringify(this.f);
    this.api.visits(this.f).subscribe({
      next: d => { if (asked === JSON.stringify(this.f)) { this.d = d; this.cdr.markForCheck(); } },
      error: err => { this.toast.error('Visitors', err?.error?.message ?? 'Could not load the visitors.'); this.cdr.markForCheck(); }
    });
  }
}
