import { ChangeDetectorRef, Component, EventEmitter, Input, Output, ViewChild, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { GateOverview, GatePass, GateService, GateVisit, PASS_TONE, PASS_WORDS, VISIT_TONE, VISIT_WORDS } from '../../../../core/services/gate.service';
import { ToastService } from '../../../../core/services/toast.service';
import { ScanBoxComponent } from '../library/scan-box.component';
import { GateFaceComponent } from './gate-face.component';
import { GateOutDialogComponent } from './gate-out-dialog.component';
import { GatePassFormComponent } from './gate-pass-form.component';
import { GateVisitorFormComponent } from './gate-visitor-form.component';

/** The gate's working page: who has come, who is inside, who is expected, and children and staff going out. */
@Component({
  selector: 'app-gate-now',
  standalone: true,
  imports: [ScanBoxComponent, GateFaceComponent, GateOutDialogComponent, GatePassFormComponent, GateVisitorFormComponent],
  styleUrls: ['../../school-shared.scss'],
  styles: [`.bar { display: flex; gap: 10px; flex-wrap: wrap; align-items: center; margin-bottom: 16px; app-scan-box { flex: 1 1 280px; } }
    .cols { display: grid; grid-template-columns: repeat(auto-fit, minmax(340px, 1fr)); gap: 14px; align-items: start; } .col { background: #fff; border-radius: 14px; padding: 14px 16px; box-shadow: 0 1px 2px rgba(15, 23, 42, .05), 0 2px 8px rgba(15, 23, 42, .04); h4 { font-size: 15px; font-weight: 700; margin: 0 0 6px; } h4 + p { color: #64748b; font-size: 13.5px; margin: 4px 0 2px; } }
    .row1 { display: flex; gap: 12px; padding: 12px 0; border-top: 1px solid #f1f5f9; &:first-of-type { border-top: 0; } .main { flex: 1; min-width: 0; font-size: 14px; color: #334155; strong { font-size: 15px; color: #0f172a; } } .sub { font-size: 13px; color: #64748b; } .btns { display: flex; gap: 6px; flex-wrap: wrap; margin-top: 8px; } }
    .main .tag { margin-left: 6px; } .hl { background: #fefce8; border-radius: 10px; padding-left: 10px; padding-right: 10px; }`],
  template: `
    <div class="bar"><app-scan-box #scan placeholder="Scan a pass or ID card, or type the pass number" (code)="find($event)" />
      <button class="btn btn-primary" (click)="form = 'now'"><i class="bi bi-person-plus"></i> New visitor</button><button class="btn btn-outline-primary" (click)="passForm = 'Staff'"><i class="bi bi-box-arrow-right"></i> Staff member goes out</button>@if (o.isAdmin) { <button class="btn btn-outline-primary" (click)="passForm = 'Child'"><i class="bi bi-backpack"></i> Child leaves early</button> }</div>
    <div class="cols">
      <section class="col"><h4>At the gate ({{ o.atGate.length }})</h4>
        @for (v of o.atGate; track v.id) { <div class="row1" [class.hl]="shown === 'v' + v.id"><app-gate-face [visitId]="v.hasPhoto ? v.id : null" /><div class="main"><strong>{{ v.name }}</strong> <span class="tag {{ visitTone[v.status] }}">{{ visitWords[v.status] }}</span><div>{{ v.purpose }}, to meet {{ v.host }}{{ v.child ? ', about ' + v.child : '' }}</div>
          <div class="sub">{{ v.phone }} · since {{ v.arrivedAt }}{{ v.people > 1 ? ' · ' + v.people + ' people' : '' }}</div>@if (v.answer) { <div class="sub">{{ v.status === 'Blocked' ? 'Blocked because: ' : v.answeredBy + ': ' }}{{ v.answer }}</div> }
          <div class="btns">@if (o.isAdmin || (v.status !== 'Refused' && v.status !== 'Blocked')) { <button class="btn btn-sm" [class.btn-primary]="v.status === 'Approved'" [class.btn-outline-primary]="v.status !== 'Approved'" (click)="letIn(v)" [disabled]="busy">{{ v.status === 'Approved' ? 'Let in' : v.status === 'Waiting' ? 'Let in without an answer' : 'Let in anyway' }}</button> }
            <button class="btn btn-sm btn-outline-secondary" (click)="run(api.close(v.id), v.name + ' is taken off the list.')" [disabled]="busy">{{ v.status === 'Refused' || v.status === 'Blocked' ? 'Sent away' : 'Went away' }}</button></div></div></div> } @empty { <p>Nobody is waiting.</p> }
      </section>
      <section class="col"><h4>Inside now ({{ o.inside.length }})</h4>
        @for (v of o.inside; track v.id) { <div class="row1" [class.hl]="shown === 'v' + v.id"><app-gate-face [visitId]="v.hasPhoto ? v.id : null" /><div class="main"><strong>{{ v.name }}</strong><div>{{ v.purpose }}, to meet {{ v.host }}</div><div class="sub">In at {{ v.inAt }} · {{ v.phone }}{{ v.people > 1 ? ' · ' + v.people + ' people' : '' }}{{ v.vehicleNo ? ' · ' + v.vehicleNo : '' }}{{ v.cardNo ? ' · card ' + v.cardNo : '' }}</div>
          <div class="btns"><button class="btn btn-sm btn-primary" (click)="run(api.left(v.id), v.name + ' has left.')" [disabled]="busy">Left</button><button class="btn btn-sm btn-outline-secondary" (click)="api.print(v)"><i class="bi bi-printer"></i> Pass</button></div></div></div> } @empty { <p>No visitors inside.</p> }
      </section>
      <section class="col"><h4>Children leaving, and people who come back ({{ o.passes.length + o.outNow.length }})</h4>
        @for (p of o.passes; track p.id) { <div class="row1" [class.hl]="shown === 'p' + p.id"><div class="main"><strong>{{ p.person }}</strong> {{ p.className }} <span class="tag {{ passTone[p.status] }}">{{ passWords[p.status] }}</span><div>With {{ p.collector }} ({{ p.collectorAs }})</div><div class="sub">{{ p.reason }}{{ p.willReturn ? ' · comes back' + (p.returnBy ? ' by ' + p.returnBy : '') : '' }}</div>
          <div class="btns"><button class="btn btn-sm" [class.btn-primary]="p.status === 'Approved'" [class.btn-outline-primary]="p.status !== 'Approved'" (click)="out = p" [disabled]="busy">Child leaves</button></div></div></div> }
        @for (p of o.outNow; track p.id) { <div class="row1" [class.hl]="shown === 'p' + p.id"><div class="main"><strong>{{ p.person }}</strong> {{ p.className || 'Staff' }}<div>Out since {{ p.outAt }}{{ p.returnBy ? ', back by ' + p.returnBy : '' }}</div><div class="sub">{{ p.reason }}</div><div class="btns"><button class="btn btn-sm btn-primary" (click)="run(api.back(p.id), p.person + ' is back.')" [disabled]="busy">Back</button></div></div></div> }
        @if (!o.passes.length && !o.outNow.length) { <p>No open gate passes.</p> }
      </section>
      <section class="col"><h4>Expected today ({{ o.expected.length }})</h4>
        @for (v of o.expected; track v.id) { <div class="row1" [class.hl]="shown === 'v' + v.id"><div class="main"><strong>{{ v.name }}</strong>{{ v.expectedAt ? ' at ' + v.expectedAt : '' }}<div>{{ v.purpose }}, to meet {{ v.host }}</div><div class="sub">{{ v.phone }}{{ v.from ? ' · ' + v.from : '' }}</div>
          <div class="btns"><button class="btn btn-sm btn-primary" (click)="come = v" [disabled]="busy">Has come</button><button class="btn btn-sm btn-outline-secondary" (click)="run(api.cancelExpected(v.id), v.name + ' is taken off the list.')" [disabled]="busy">Not coming</button></div></div></div> } @empty { <p>Nobody is expected.</p> }
        <div class="mt-2"><button class="btn btn-sm btn-outline-primary" (click)="form = 'later'"><i class="bi bi-plus-lg"></i> Expected visitor</button></div>
      </section>
    </div>
    @if (form) { <app-gate-visitor-form [later]="form === 'later'" [today]="o.today" [purposes]="o.purposes" [hosts]="o.hosts" [branches]="o.branches" [photoRequired]="o.photoRequired" [approval]="o.approval" (closed)="form = null" (saved)="saved($event)" (expectedFound)="form = null; come = $event" /> }
    @if (come) { <app-gate-visitor-form [visit]="come" [today]="o.today" [purposes]="o.purposes" [hosts]="o.hosts" [photoRequired]="o.photoRequired" (closed)="come = null" (saved)="saved($event)" /> }
    @if (passForm) { <app-gate-pass-form [kind]="passForm" [isAdmin]="o.isAdmin" [hosts]="o.hosts" [branches]="o.branches" (closed)="passForm = null" (saved)="passForm = null; changed.emit()" /> }
    @if (out) { <app-gate-out-dialog [p]="out" (closed)="out = null; changed.emit()" /> }`
})
export class GateNowComponent {
  @Input({ required: true }) o!: GateOverview;
  @Output() changed = new EventEmitter<void>();
  @ViewChild('scan') private scan!: ScanBoxComponent;
  readonly api = inject(GateService);
  private toast = inject(ToastService);
  private cdr = inject(ChangeDetectorRef);
  readonly visitWords = VISIT_WORDS;
  readonly visitTone = VISIT_TONE;
  readonly passWords = PASS_WORDS;
  readonly passTone = PASS_TONE;
  form: 'now' | 'later' | null = null;
  /** An expected visitor (or one without the photo the school wants) being let in. */
  come: GateVisit | null = null;
  passForm: 'Child' | 'Staff' | null = null;
  out: GatePass | null = null;
  /** What was scanned last: "v12" or "p5". */
  shown = '';
  busy = false;

  letIn(v: GateVisit): void {
    if (v.status === 'Blocked' && !confirm(`${v.name} is blocked: ${v.answer}. Let them in anyway?`)) return;
    if (this.o.photoRequired && !v.hasPhoto) { this.come = v; return; }
    this.run(this.api.letIn(v.id, {}), `${v.name} is inside.`);
  }
  saved(v: GateVisit): void { this.form = null; this.come = null; this.shown = 'v' + v.id; this.changed.emit(); }

  run(work: Observable<unknown>, done: string): void {
    if (this.busy) return;
    this.busy = true;
    work.subscribe({
      next: () => { this.busy = false; this.toast.success('Gate', done); this.changed.emit(); this.cdr.markForCheck(); },
      error: err => { this.busy = false; this.toast.error('Gate', err?.error?.message ?? 'Please try again.'); this.changed.emit(); this.cdr.markForCheck(); }
    });
  }

  /** A scanned pass of someone inside signs them out at once; everything else opens. */
  find(code: string): void {
    if (!code) return;
    this.api.scan(code).subscribe({
      next: r => {
        this.scan.focus();
        this.shown = r.visit ? 'v' + r.visit.id : 'p' + r.pass!.id;
        if (r.visit?.status === 'Inside') this.run(this.api.left(r.visit.id), `${r.visit.name} has left.`);
        else if (r.visit?.status === 'Expected') this.come = r.visit;
        else if (r.pass && (r.pass.status === 'Approved' || r.pass.status === 'Pending')) this.out = r.pass;
        else if (r.pass?.status === 'Out' && r.pass.willReturn) this.run(this.api.back(r.pass.id), `${r.pass.person} is back.`);
        else if (r.visit && this.o.atGate.some(v => v.id === r.visit!.id)) this.toast.info('Gate', `${r.visit.name}: ${VISIT_WORDS[r.visit.status]}.`);
        else this.scan.fail(r.visit ? `${r.visit.name}: this pass is finished (${VISIT_WORDS[r.visit.status].toLowerCase()}).` : `${r.pass!.person}: this pass is finished (${PASS_WORDS[r.pass!.status].toLowerCase()}).`);
        this.cdr.markForCheck();
      },
      error: err => this.scan.fail(err?.error?.message ?? 'Please try again.', code)
    });
  }
}
