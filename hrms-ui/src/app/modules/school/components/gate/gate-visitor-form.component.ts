import { ChangeDetectorRef, Component, EventEmitter, Input, OnDestroy, OnInit, Output, inject } from '@angular/core';
import { DatePipe } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { GateBranch, GateHost, GatePerson, GateService, GateVisit, newKey } from '../../../../core/services/gate.service';
import { ToastService } from '../../../../core/services/toast.service';
import { DateInputComponent } from '../../../../shared/components/date-input/date-input.component';
import { PhoneInputComponent } from '../../../../shared/components/phone-input/phone-input.component';
import { TimeInputComponent } from '../../../../shared/components/time-input/time-input.component';
import { GateFaceComponent } from './gate-face.component';
import { GatePhotoComponent } from './gate-photo.component';

/**
 * A visitor: at the gate now ("now"), or announced for a day ("later"). A known mobile number fills in who it is. Staff announce their own
 * visitors (no list of hosts). `visit` = an announced visitor who has come: only what the gate adds is asked.
 */
@Component({
  selector: 'app-gate-visitor-form',
  standalone: true,
  imports: [DatePipe, FormsModule, DateInputComponent, PhoneInputComponent, TimeInputComponent, GateFaceComponent, GatePhotoComponent],
  styleUrls: ['../../school-shared.scss'],
  styles: [`.top { display: flex; gap: 20px; flex-wrap: wrap; > div { flex: 1 1 300px; } app-gate-photo { flex: none; } } .known { display: flex; gap: 10px; align-items: center; background: #f0f9ff; border-radius: 10px; padding: 8px 12px; margin-bottom: 14px; font-size: 13.5px; color: #0c4a6e; } .come { font-size: 14.5px; margin-bottom: 14px; }`],
  template: `
    <div class="modal-overlay"><div class="modal-box wide" role="dialog" [attr.aria-label]="title">
      <div class="modal-header-row"><h5>{{ title }}</h5><button class="btn-close-modal" (click)="closed.emit()" [disabled]="busy" aria-label="Close"><i class="bi bi-x-lg"></i></button></div>
      <div class="modal-form">
        @if (visit; as v) {
          <div class="come"><strong>{{ v.name }}</strong> · {{ v.phone }}<br />{{ v.purpose }}, to meet {{ v.host }}@if (v.from) { , from {{ v.from }} }</div>
        }
        @if (blocked) { <div class="alert alert-danger"><strong>This person is blocked. Don't let them in.</strong><br />{{ blocked }}</div> }
        @if (known && !blocked && known.inside) { <div class="alert alert-warning py-2">This person is inside already. Mark the earlier visit as left first.</div> }
        <div class="top">
          <div>
            @if (!visit) {
              <div class="form-group"><label for="v-phone">Mobile number *</label><app-phone-input inputId="v-phone" [(ngModel)]="f.phone" (ngModelChange)="lookSoon()" /></div>
              @if (known?.name && !blocked) { <div class="known"><app-gate-face [visitId]="known!.photoOf" /><span>{{ known!.isParent ? 'A parent of the school.' : known!.children.length ? 'An approved pick-up person.' : 'Has been here before.' }}@if (known!.lastVisit) { Last visit {{ known!.lastVisit | date: 'dd-MM-yyyy' }}. }</span></div> }
              <div class="form-group"><label for="v-name">Name *</label><input id="v-name" type="text" maxlength="100" [(ngModel)]="f.name" (ngModelChange)="typed = true" autocomplete="off" /></div>
            }
            @if (later) { <div class="form-grid"><div class="form-group"><label>Day *</label><app-date-input ariaLabel="Day" [(ngModel)]="date" [min]="today" /></div><div class="form-group"><label>Time (optional)</label><app-time-input [(ngModel)]="time" /></div></div> }
          </div>
          @if (!later) { <app-gate-photo [required]="photoRequired" (changed)="photo = $event" /> }
        </div>
        <div class="form-grid">
          @if (!visit) {
            <div class="form-group"><label for="v-why">Purpose *</label><select id="v-why" [(ngModel)]="f.purpose">@for (p of purposes; track p) { <option>{{ p }}</option> }</select></div>
            @if (hosts) { <div class="form-group"><label for="v-host">To meet *</label><select id="v-host" [(ngModel)]="hostId" (ngModelChange)="hostChosen()"><option [ngValue]="null">Office</option>@for (h of hosts; track h.id) { <option [ngValue]="h.id">{{ h.name }}{{ h.detail ? ' (' + h.detail + ')' : '' }}</option> }</select></div> }
            @if (known?.children?.length) { <div class="form-group"><label for="v-child">About which child</label><select id="v-child" [(ngModel)]="studentId"><option [ngValue]="null">No child</option>@for (c of known!.children; track c.id) { <option [ngValue]="c.id">{{ c.name }}{{ c.className ? ' (' + c.className + ')' : '' }}</option> }</select></div> }
            @if (branches.length) { <div class="form-group"><label for="v-branch">Branch *</label><select id="v-branch" [(ngModel)]="branchId"><option [ngValue]="null">Choose</option>@for (b of branches; track b.id) { <option [ngValue]="b.id">{{ b.name }}</option> }</select></div> }
            <div class="form-group"><label for="v-from">Company or place</label><input id="v-from" type="text" maxlength="100" [(ngModel)]="f.from" autocomplete="off" /></div>
          }
          <div class="form-group"><label for="v-people">How many people</label><input id="v-people" type="number" min="1" max="50" [(ngModel)]="people" /></div>
          @if (!later) {
            <div class="form-group"><label for="v-car">Vehicle number</label><input id="v-car" type="text" maxlength="20" [(ngModel)]="f.vehicleNo" autocomplete="off" /></div>
            <div class="form-group"><label for="v-card">Visitor card number</label><input id="v-card" type="text" maxlength="20" [(ngModel)]="cardNo" autocomplete="off" /><div class="hint">The school's own card. Never an Aadhaar number.</div></div>
          }
          @if (!visit) { <div class="form-group"><label for="v-note">Note</label><input id="v-note" type="text" maxlength="300" [(ngModel)]="f.note" autocomplete="off" /></div> }
        </div>
      </div>
      @if (error) { <div class="alert alert-danger py-2 mx-4 mb-2" role="alert">{{ error }}</div> }
      <div class="modal-footer-row"><button class="btn btn-secondary" (click)="closed.emit()" [disabled]="busy">Cancel</button>
        <button class="btn" [class.btn-primary]="!blocked" [class.btn-danger]="blocked" (click)="save()" [disabled]="busy">@if (busy) { <span class="spinner-border spinner-border-sm me-1"></span> } {{ button }}</button></div>
    </div></div>`
})
export class GateVisitorFormComponent implements OnInit, OnDestroy {
  @Input() later = false;
  @Input() visit: GateVisit | null = null;
  @Input({ required: true }) today!: string;
  @Input({ required: true }) purposes!: string[];
  /** null = a staff member's own visitor. */
  @Input() hosts: GateHost[] | null = null;
  @Input() branches: GateBranch[] = [];
  @Input() photoRequired = false;
  @Input() approval = false;
  @Output() closed = new EventEmitter<void>();
  @Output() saved = new EventEmitter<GateVisit>();
  /** The number has an appointment today: the page opens that one. */
  @Output() expectedFound = new EventEmitter<GateVisit>();
  private api = inject(GateService);
  private toast = inject(ToastService);
  private cdr = inject(ChangeDetectorRef);
  f = { phone: '', name: '', purpose: 'Meeting', from: '', vehicleNo: '', note: '' };
  hostId: number | null = null;
  studentId: number | null = null;
  branchId: number | null = null;
  people = 1;
  cardNo = '';
  date: string | null = null;
  time: string | null = null;
  photo: string | null = null;
  known: GatePerson | null = null;
  typed = false;
  busy = false;
  error = '';
  private key = newKey();
  private timer?: ReturnType<typeof setTimeout>;

  get title(): string { return this.visit ? 'The visitor has come' : this.later ? 'Expected visitor' : 'New visitor'; }
  get blocked(): string | null { return this.known?.blocked ?? null; }
  get button(): string { return this.visit ? 'Let in' : this.later ? 'Save' : this.blocked ? 'Write down, don\'t let in' : this.approval && this.hostId !== null ? 'Ask ' + this.hosts!.find(h => h.id === this.hostId)!.name : 'Let in'; }

  ngOnInit(): void {
    this.date = this.today;
    if (this.visit) { this.people = this.visit.people; this.f.vehicleNo = this.visit.vehicleNo ?? ''; this.look(this.visit.phone); }
  }
  ngOnDestroy(): void { clearTimeout(this.timer); }
  hostChosen(): void { const b = this.hosts?.find(h => h.id === this.hostId)?.branchId; if (b != null) this.branchId = b; }

  // Only the gate may look up who a number belongs to
  lookSoon(): void { clearTimeout(this.timer); this.known = null; if (this.hosts && (this.f.phone ?? '').length >= 11) this.timer = setTimeout(() => this.look(this.f.phone), 250); }
  private look(phone: string): void {
    this.api.person(phone).subscribe({
      next: p => {
        if (!this.visit && phone !== this.f.phone) return;
        this.known = p;
        if (!this.visit) {
          if (p.expected && !this.later && !p.blocked) { this.expectedFound.emit(p.expected); return; }
          if (p.name && !this.typed) this.f.name = p.name;
          this.f.from ||= p.from ?? ''; this.f.vehicleNo ||= p.vehicleNo ?? '';
          this.studentId = p.children.length === 1 ? p.children[0].id : null;
        }
        this.cdr.markForCheck();
      }, error: () => {}
    });
  }

  save(): void {
    this.error = '';
    if (!this.visit && !this.f.phone) { this.error = 'Enter the mobile number.'; return; }
    if (!this.visit && !this.f.name.trim()) { this.error = 'Enter the visitor\'s name.'; return; }
    if (this.branches.length && this.branchId === null && !this.visit) { this.error = 'Choose the branch.'; return; }
    if (this.later && !this.date) { this.error = 'Choose the day.'; return; }
    if (!this.later && this.photoRequired && !this.photo && !this.blocked && !this.visit?.hasPhoto) { this.error = 'Take a photo of the visitor first.'; return; }
    this.busy = true;
    const at = { people: this.people || 1, vehicleNo: this.f.vehicleNo || null, cardNo: this.cardNo || null, photo: this.photo };
    const all = { ...this.f, ...at, key: this.key, hostId: this.hostId, studentId: this.studentId, branchId: this.branchId };
    (this.visit ? this.api.letIn(this.visit.id, at) : this.later ? this.api.announce({ ...all, photo: null, date: this.date, time: this.time }) : this.api.arrive(all)).subscribe({
      next: v => {
        this.busy = false;
        const said = { Inside: `${v.name} is inside.`, Waiting: `${v.host} is asked.`, Expected: `${v.name} is on the list.`, Blocked: 'Written down. The office is told.' } as Record<string, string>;
        this.toast.success('Visitors', said[v.status] ?? 'Saved.');
        this.saved.emit(v);
      },
      error: err => { this.busy = false; this.error = err?.error?.message ?? 'Could not save. Please try again.'; this.cdr.markForCheck(); }
    });
  }
}
