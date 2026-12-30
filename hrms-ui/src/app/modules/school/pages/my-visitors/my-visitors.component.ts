import { ChangeDetectorRef, Component, OnDestroy, OnInit, inject } from '@angular/core';
import { DatePipe } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute } from '@angular/router';
import { Observable, Subscription } from 'rxjs';
import { GateMine, GateService, GateVisit, VISIT_TONE, VISIT_WORDS } from '../../../../core/services/gate.service';
import { SchoolService } from '../../../../core/services/school.service';
import { ToastService } from '../../../../core/services/toast.service';
import { GateFaceComponent } from '../../components/gate/gate-face.component';
import { GatePassesComponent } from '../../components/gate/gate-passes.component';
import { GateVisitorFormComponent } from '../../components/gate/gate-visitor-form.component';

/** Every staff member: answer for their own visitors and announce them; class teachers also make gate passes for their children. */
@Component({
  selector: 'app-my-visitors',
  standalone: true,
  imports: [DatePipe, FormsModule, GateFaceComponent, GatePassesComponent, GateVisitorFormComponent],
  styleUrls: ['../../school-shared.scss'],
  styles: [`h4 { font-size: 16px; font-weight: 700; margin: 24px 0 10px; } .reg-tabs { display: flex; flex-wrap: wrap; button { border: 0; background: none; cursor: pointer; } }
    .one { display: flex; gap: 14px; background: #fff; border-radius: 14px; padding: 14px 18px; margin-bottom: 10px; box-shadow: 0 1px 2px rgba(15, 23, 42, .05), 0 2px 8px rgba(15, 23, 42, .04); font-size: 14.5px; .main { flex: 1; min-width: 0; } strong { font-size: 16px; } .tag { margin-left: 6px; } .btns { display: flex; gap: 8px; flex-wrap: wrap; margin-top: 10px; input { flex: 1 1 200px; padding: 6px 12px; border: 1.5px solid #d1d5db; border-radius: 8px; font-size: 14px; } } }`],
  template: `
    <div class="school-page">
      <div class="page-header"><div><h3>My visitors</h3><p>Answer when somebody comes to meet you, and tell the gate who you expect.</p></div>@if (d?.linked) { <div class="header-actions"><button class="btn btn-primary" (click)="form = true"><i class="bi bi-plus-lg"></i> Expected visitor</button></div> }</div>
      @if (error) { <div class="alert alert-danger">{{ error }}</div> }
      @else if (!d) { <div class="text-center py-5"><div class="spinner-border text-primary"></div></div> }
      @else {
        @if (d.passes) { <div class="reg-tabs" role="tablist"><button type="button" role="tab" [class.active]="tab === 'visitors'" (click)="tab = 'visitors'">Visitors</button><button type="button" role="tab" [class.active]="tab === 'passes'" (click)="tab = 'passes'">Gate passes</button></div> }
        @if (tab === 'passes' && d.passes) { <app-gate-passes [today]="d.today" [isAdmin]="admin" [mayMake]="true" /> }
        @else {
          @if (!d.linked) { <div class="alert alert-info">Your login isn't linked to a staff record, so nobody can be sent to you. Ask the office.</div> }
          @for (v of d.now; track v.id) { <div class="one"><app-gate-face [visitId]="v.hasPhoto ? v.id : null" /><div class="main"><strong>{{ v.name }}</strong> <span class="tag {{ tone[v.status] }}">{{ words[v.status] }}</span><div>{{ v.purpose }}{{ v.child ? ', about ' + v.child : '' }}{{ v.from ? ', from ' + v.from : '' }}{{ v.people > 1 ? ', ' + v.people + ' people' : '' }}</div><div class="cell-sub">{{ v.phone }} · {{ v.inAt ? 'in at ' + v.inAt : 'at the gate since ' + v.arrivedAt }}{{ v.note ? ' · ' + v.note : '' }}</div>
            @if (v.status !== 'Inside') { <div class="btns"><input type="text" maxlength="200" [(ngModel)]="notes[v.id]" placeholder="Message to the gate (optional)" aria-label="Message to the gate" /><button class="btn btn-sm btn-success" (click)="answer(v, 'in')" [disabled]="busy">Send in</button><button class="btn btn-sm btn-outline-secondary" (click)="answer(v, 'wait')" [disabled]="busy">Please wait</button><button class="btn btn-sm btn-outline-danger" (click)="answer(v, 'no')" [disabled]="busy">Can't meet</button></div> }</div></div> }
          @empty { @if (d.linked) { <div class="table-card empty-state"><i class="bi bi-person-badge"></i><h5>Nobody is waiting for you</h5></div> } }
          @if (d.expected.length) { <h4>Expected</h4><div class="table-card"><table class="table align-middle mb-0"><tbody>@for (v of d.expected; track v.id) { <tr><td><strong>{{ v.name }}</strong><div class="cell-sub">{{ v.phone }}</div></td><td>{{ v.date | date: 'dd-MM-yyyy' }}{{ v.expectedAt ? ' at ' + v.expectedAt : '' }}</td><td>{{ v.purpose }}</td><td class="actions-cell"><button class="btn btn-sm btn-outline-secondary" (click)="run(api.cancelExpected(v.id), v.name + ' is taken off the list.')" [disabled]="busy">Not coming</button></td></tr> }</tbody></table></div> }
          @if (d.before.length) { <h4>Last 30 days</h4><div class="table-card"><table class="table align-middle mb-0"><tbody>@for (v of d.before; track v.id) { <tr><td><strong>{{ v.name }}</strong><div class="cell-sub">{{ v.phone }}</div></td><td>{{ v.date | date: 'dd-MM-yyyy' }}</td><td>{{ v.purpose }}</td><td>{{ v.inAt }}{{ v.outAt ? ' to ' + v.outAt : '' }}</td></tr> }</tbody></table></div> }
        }
      }
    </div>
    @if (form && d) { <app-gate-visitor-form [later]="true" [today]="d.today" [purposes]="d.purposes" [branches]="d.branches" (closed)="form = false" (saved)="form = false; load()" /> }`
})
export class MyVisitorsComponent implements OnInit, OnDestroy {
  readonly api = inject(GateService);
  private school = inject(SchoolService);
  private toast = inject(ToastService);
  private route = inject(ActivatedRoute);
  private cdr = inject(ChangeDetectorRef);
  readonly words = VISIT_WORDS;
  readonly tone = VISIT_TONE;
  d: GateMine | null = null;
  tab: 'visitors' | 'passes' = 'visitors';
  admin = false;
  form = false;
  notes: Record<number, string> = {};
  busy = false;
  error = '';
  private subs = new Subscription();
  private timer?: ReturnType<typeof setInterval>;
  ngOnInit(): void {
    this.subs.add(this.route.queryParamMap.subscribe(q => { this.tab = q.get('tab') === 'passes' ? 'passes' : 'visitors'; this.load(); }));
    this.subs.add(this.school.loadMe().subscribe(me => { this.admin = !!me?.isAdmin; this.cdr.markForCheck(); }));
    this.subs.add(this.school.liveGate$.subscribe(() => this.load()));
    this.timer = setInterval(() => { if (!document.hidden) this.load(); }, 30_000);
  }
  ngOnDestroy(): void { this.subs.unsubscribe(); clearInterval(this.timer); }
  load(): void { this.api.mine().subscribe({ next: d => { this.d = d; this.error = ''; this.cdr.markForCheck(); }, error: err => { if (!this.d) this.error = err?.error?.message ?? 'Could not load your visitors.'; this.cdr.markForCheck(); } }); }
  answer(v: GateVisit, a: 'in' | 'wait' | 'no'): void { this.run(this.api.answer(v.id, a, this.notes[v.id] || null), 'The gate is told.'); }
  run(work: Observable<unknown>, done: string): void {
    this.busy = true;
    const end = () => { this.busy = false; this.load(); this.cdr.markForCheck(); };
    work.subscribe({ next: () => { this.toast.success('My visitors', done); end(); }, error: err => { this.toast.error('My visitors', err?.error?.message ?? 'Please try again.'); end(); } });
  }
}
