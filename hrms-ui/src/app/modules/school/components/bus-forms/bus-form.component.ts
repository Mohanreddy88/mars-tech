import { ChangeDetectorRef, Component, EventEmitter, Input, OnInit, Output, inject } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { ToastService } from '../../../../core/services/toast.service';
import { Bus, BusPerson, BusRole, TransportData, TransportService } from '../../../../core/services/transport.service';
import { DateInputComponent } from '../../../../shared/components/date-input/date-input.component';
import { PhoneInputComponent } from '../../../../shared/components/phone-input/phone-input.component';

/** Add or change a bus, or a driver / attendant (`person`). */
@Component({
  selector: 'app-bus-form',
  standalone: true,
  imports: [CommonModule, FormsModule, DateInputComponent, PhoneInputComponent],
  styleUrls: ['../../school-shared.scss'],
  styles: [`.in-use { display: flex; gap: 8px; align-items: center; font-size: 14px; }`],
  template: `
    <div class="modal-overlay"><div class="modal-box wide" role="dialog" [attr.aria-label]="title">
      <div class="modal-header-row"><h5>{{ title }}</h5>
        <button class="btn-close-modal" (click)="closed.emit(false)" [disabled]="busy" aria-label="Close"><i class="bi bi-x-lg"></i></button></div>
      <form class="modal-form" id="bus-form" (ngSubmit)="save()">
        @if (error) { <div class="alert alert-danger py-2 mb-3">{{ error }}</div> }
        <div class="form-grid">
          @if (data.branches.length && !id) {
            <div class="form-group span-2"><label for="b-branch">Branch</label>
              <select id="b-branch" name="branch" [(ngModel)]="branchId"><option [ngValue]="null" disabled>Choose</option>
                @for (b of data.branches; track b.id) { <option [ngValue]="b.id">{{ b.name }}</option> }</select></div>
          }
          @if (kind === 'bus') {
            <div class="form-group"><label for="b-name">Bus name</label><input id="b-name" type="text" name="name" maxlength="50" placeholder="Bus 3" [(ngModel)]="b.name" autocomplete="off" /></div>
            <div class="form-group"><label for="b-no">Registration number</label><input id="b-no" type="text" name="number" maxlength="20" placeholder="TS 09 UB 1234" [(ngModel)]="b.number" autocomplete="off" /></div>
            <div class="form-group"><label for="b-seats">Seats for children</label><input id="b-seats" type="number" name="seats" min="1" max="100" [(ngModel)]="b.seats" /></div>
            <div class="section-title">Papers: valid until</div>
            <div class="form-group"><label for="b-ins">Insurance</label><app-date-input inputId="b-ins" name="ins" [(ngModel)]="b.insuranceUntil" /></div>
            <div class="form-group"><label for="b-fit">Fitness certificate</label><app-date-input inputId="b-fit" name="fit" [(ngModel)]="b.fitnessUntil" /></div>
            <div class="form-group"><label for="b-per">Permit</label><app-date-input inputId="b-per" name="per" [(ngModel)]="b.permitUntil" /></div>
            <div class="form-group"><label for="b-pol">Pollution certificate</label><app-date-input inputId="b-pol" name="pol" [(ngModel)]="b.pollutionUntil" /></div>
            <div class="form-group span-2"><label for="b-notes">Notes (optional)</label><input id="b-notes" type="text" name="notes" maxlength="500" [(ngModel)]="b.notes" /></div>
          } @else {
            <div class="form-group"><label for="p-role">Works as</label><select id="p-role" name="role" [(ngModel)]="p.role"><option value="Driver">Driver</option><option value="Attendant">Attendant</option></select></div>
            <div class="form-group"><label for="p-emp">Person</label>
              <select id="p-emp" name="emp" [(ngModel)]="p.employeeId" (ngModelChange)="staffPicked()"><option [ngValue]="null">Not on our staff (hired bus)</option>
                @for (e of staff; track e.id) { <option [ngValue]="e.id">{{ e.name }}{{ e.designation ? ' (' + e.designation + ')' : '' }}</option> }</select>
              @if (chosen; as e) { <div class="hint">{{ e.hasLogin ? 'Can mark the bus trips in the app with their own login.' : 'Has no login yet. Give one under Master → Users to mark the bus trips in the app.' }}</div> }
              @else { <div class="hint">Bus attendance in the app needs a staff member with a login.</div> }</div>
            @if (p.employeeId == null) { <div class="form-group"><label for="p-name">Name</label><input id="p-name" type="text" name="pname" maxlength="150" [(ngModel)]="p.name" autocomplete="off" /></div> }
            <div class="form-group"><label for="p-mob">Mobile</label><app-phone-input inputId="p-mob" name="mob" [(ngModel)]="p.mobile" /></div>
            @if (p.role === 'Driver') {
              <div class="form-group"><label for="p-lic">Driving licence number</label><input id="p-lic" type="text" name="lic" maxlength="30" [(ngModel)]="p.licenceNo" autocomplete="off" /></div>
              <div class="form-group"><label for="p-until">Licence valid until</label><app-date-input inputId="p-until" name="until" [(ngModel)]="p.licenceUntil" /></div>
            }
          }
          @if (id) { <label class="in-use span-2"><input type="checkbox" name="active" [(ngModel)]="active" /> {{ kind === 'bus' ? 'In use' : 'Still works for the school buses' }}</label> }
        </div>
      </form>
      <div class="modal-footer-row">
        <button class="btn btn-secondary" (click)="closed.emit(false)" [disabled]="busy">Cancel</button>
        <button class="btn btn-primary" type="submit" form="bus-form" [disabled]="busy">@if (busy) { <span class="spinner-border spinner-border-sm me-1"></span> } Save</button>
      </div>
    </div></div>`
})
export class BusFormComponent implements OnInit {
  @Input({ required: true }) data!: TransportData;
  @Input({ required: true }) kind!: 'bus' | 'person';
  @Input() bus: Bus | null = null;
  @Input() person: BusPerson | null = null;
  @Output() closed = new EventEmitter<boolean>();
  private api = inject(TransportService);
  private toast = inject(ToastService);
  private cdr = inject(ChangeDetectorRef);

  branchId: number | null = null;
  active = true;
  b = { name: '', number: '', seats: null as number | null, insuranceUntil: null as string | null, fitnessUntil: null as string | null, permitUntil: null as string | null, pollutionUntil: null as string | null, notes: null as string | null };
  p = { role: 'Driver' as BusRole, employeeId: null as number | null, name: '', mobile: null as string | null, licenceNo: null as string | null, licenceUntil: null as string | null };
  busy = false;
  error = '';

  get id(): number | null { return (this.kind === 'bus' ? this.bus?.id : this.person?.id) ?? null; }
  get title(): string { return this.kind === 'bus' ? (this.bus ? `Edit ${this.bus.name}` : 'Add bus') : this.person ? `Edit ${this.person.name}` : 'Add driver or attendant'; }
  get staff() { return this.data.staff.filter(e => this.branchId == null || e.branchId == null || e.branchId === this.branchId); }
  get chosen() { return this.data.staff.find(e => e.id === this.p.employeeId); }

  ngOnInit(): void {
    const { bus, person } = this;
    if (bus) { this.b = { name: bus.name, number: bus.number, seats: bus.seats, insuranceUntil: bus.insuranceUntil, fitnessUntil: bus.fitnessUntil, permitUntil: bus.permitUntil, pollutionUntil: bus.pollutionUntil, notes: bus.notes }; }
    if (person) { this.p = { role: person.role, employeeId: person.employeeId, name: person.name, mobile: person.mobile, licenceNo: person.licenceNo, licenceUntil: person.licenceUntil }; }
    this.branchId = (bus ?? person)?.branchId ?? null;
    this.active = (bus ?? person)?.isActive ?? true;
  }

  staffPicked(): void { if (this.chosen?.mobile) this.p.mobile = this.chosen.mobile; }

  save(): void {
    this.busy = true; this.error = '';
    const body = { branchId: this.branchId, isActive: this.active, ...(this.kind === 'bus' ? { ...this.b, seats: Number(this.b.seats) || 0 } : this.p) };
    this.api.save(this.kind === 'bus' ? 'buses' : 'people', this.id, body).subscribe({
      next: () => { this.toast.success('Transport', 'Saved.'); this.closed.emit(true); },
      error: err => { this.busy = false; this.error = err?.error?.message ?? 'Could not save.'; this.cdr.markForCheck(); }
    });
  }
}
