import { ChangeDetectorRef, Component, EventEmitter, Input, Output, inject } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Collector, GateBranch, GateHost, GatePass, GateService, newKey } from '../../../../core/services/gate.service';
import { PersonHit } from '../../../../core/services/library.service';
import { ToastService } from '../../../../core/services/toast.service';
import { PhoneInputComponent } from '../../../../shared/components/phone-input/phone-input.component';
import { TimeInputComponent } from '../../../../shared/components/time-input/time-input.component';
import { ScanBoxComponent } from '../library/scan-box.component';

/** A child leaving early (office and class teachers), or a staff member going out now (the gate). */
@Component({
  selector: 'app-gate-pass-form',
  standalone: true,
  imports: [FormsModule, PhoneInputComponent, TimeInputComponent, ScanBoxComponent],
  styleUrls: ['../../school-shared.scss'],
  styles: [`.child { display: flex; justify-content: space-between; align-items: center; gap: 12px; background: #f8fafc; border-radius: 10px; padding: 10px 14px; margin-bottom: 16px; } .back { display: flex; align-items: center; gap: 12px; flex-wrap: wrap; font-size: 14px; label { display: inline-flex; gap: 8px; align-items: center; margin: 0; } app-time-input { width: 130px; } } .who { max-height: 260px; }`],
  template: `
    <div class="modal-overlay"><div class="modal-box" role="dialog" [attr.aria-label]="title">
      <div class="modal-header-row"><h5>{{ title }}</h5><button class="btn-close-modal" (click)="closed.emit()" [disabled]="busy" aria-label="Close"><i class="bi bi-x-lg"></i></button></div>
      <div class="modal-form">
        @if (kind === 'Child') {
          @if (!child) { <div class="form-group"><app-scan-box label="Child *" placeholder="Type a name or admission number" [people]="true" [search]="api.children" (picked)="choose($event)" (code)="byNumber($event)" #box /></div> }
          @else {
            <div class="child"><div><strong>{{ child.name }}</strong><div class="cell-sub">{{ child.detail }}</div></div><button type="button" class="btn btn-sm btn-outline-secondary" (click)="child = null; people = null">Change</button></div>
            <div class="form-group"><label>Who collects the child *</label>
              @if (!people) { <div class="spinner-border spinner-border-sm text-primary"></div> }
              @else { <div class="pick-list who">@for (c of people; track c.key) { <label><input type="radio" name="collector" [value]="c.key" [(ngModel)]="collector" /> {{ c.name }}<small>{{ c.as }}</small></label> }<label><input type="radio" name="collector" value="" [(ngModel)]="collector" /> Someone else<small>{{ isAdmin ? 'You allow it' : 'The office must allow it' }}</small></label></div> }</div>
            @if (collector === '') { <div class="form-grid"><div class="form-group"><label for="p-name">Name *</label><input id="p-name" type="text" maxlength="100" [(ngModel)]="other.name" autocomplete="off" /></div><div class="form-group"><label for="p-as">Relation to the child</label><input id="p-as" type="text" maxlength="60" [(ngModel)]="other.as" placeholder="For example neighbour" autocomplete="off" /></div>
              <div class="form-group span-2"><label for="p-phone">Mobile number *</label><app-phone-input inputId="p-phone" [(ngModel)]="other.phone" /></div></div> }
          }
        } @else {
          <div class="form-group"><label for="p-staff">Staff member *</label><select id="p-staff" [(ngModel)]="employeeId"><option [ngValue]="null">Choose</option>@for (h of hosts; track h.id) { <option [ngValue]="h.id">{{ h.name }}{{ h.detail ? ' (' + h.detail + ')' : '' }}</option> }</select></div>
          @if (needsBranch) { <div class="form-group"><label for="p-branch">Branch *</label><select id="p-branch" [(ngModel)]="branchId"><option [ngValue]="null">Choose</option>@for (b of branches; track b.id) { <option [ngValue]="b.id">{{ b.name }}</option> }</select></div> }
          <div class="form-group"><label for="p-ok">Allowed by *</label><input id="p-ok" type="text" maxlength="100" [(ngModel)]="allowedBy" placeholder="For example the principal" autocomplete="off" /></div>
        }
        <div class="form-group"><label for="p-why">Reason *</label><input id="p-why" type="text" maxlength="300" [(ngModel)]="reason" autocomplete="off" /></div>
        <div class="back"><label><input type="checkbox" [(ngModel)]="willReturn" /> Comes back today</label>@if (willReturn) { <span>by</span><app-time-input [(ngModel)]="returnBy" /> }</div>
        @if (kind === 'Staff') { <p class="cell-sub mt-3 mb-0">Attendance and salary don't change.</p> }
      </div>
      @if (error) { <div class="alert alert-danger py-2 mx-4 mb-2" role="alert">{{ error }}</div> }
      <div class="modal-footer-row"><button class="btn btn-secondary" (click)="closed.emit()" [disabled]="busy">Cancel</button><button class="btn btn-primary" (click)="save()" [disabled]="busy">@if (busy) { <span class="spinner-border spinner-border-sm me-1"></span> } {{ kind === 'Staff' ? 'Goes out now' : collector === '' && !isAdmin ? 'Ask the office' : 'Make the pass' }}</button></div>
    </div></div>`
})
export class GatePassFormComponent {
  @Input({ required: true }) kind!: 'Child' | 'Staff';
  @Input() isAdmin = false;
  @Input() hosts: GateHost[] = [];
  @Input() branches: GateBranch[] = [];
  @Output() closed = new EventEmitter<void>();
  @Output() saved = new EventEmitter<GatePass>();
  readonly api = inject(GateService);
  private toast = inject(ToastService);
  private cdr = inject(ChangeDetectorRef);
  child: PersonHit | null = null;
  people: Collector[] | null = null;
  /** The key of someone known; '' = someone else; null = not chosen yet. */
  collector: string | null = null;
  other = { name: '', as: '', phone: '' };
  employeeId: number | null = null;
  branchId: number | null = null;
  allowedBy = '';
  reason = '';
  willReturn = false;
  returnBy: string | null = null;
  busy = false;
  error = '';
  private key = newKey();

  get title(): string { return this.kind === 'Child' ? 'Child leaves early' : 'Staff member goes out'; }
  get needsBranch(): boolean { return this.branches.length > 0 && this.employeeId !== null && this.hosts.find(h => h.id === this.employeeId)?.branchId == null; }

  choose(h: PersonHit): void {
    this.child = h; this.people = null; this.collector = null; this.error = '';
    this.api.collectors(h.id).subscribe({ next: c => { if (this.child === h) { this.people = c; this.cdr.markForCheck(); } }, error: err => this.fail(err) });
  }
  byNumber(code: string): void {
    // A typed number, or a scanned ID card (it has a line "Adm No: …")
    const q = /Adm No\s*:\s*(\S+)/i.exec(code)?.[1] ?? code.trim();
    if (q.length < 2) return;
    this.api.children(q).subscribe({ next: h => { if (h.length === 1) this.choose(h[0]); else this.error = h.length ? 'Choose the child from the names shown while typing.' : 'No child found that you can make a pass for.'; this.cdr.markForCheck(); }, error: err => this.fail(err) });
  }

  save(): void {
    this.error = this.missing();
    if (this.error) return;
    this.busy = true;
    const base = { key: this.key, reason: this.reason.trim(), willReturn: this.willReturn, returnBy: this.willReturn ? this.returnBy : null };
    (this.kind === 'Child'
      ? this.api.childPass({ ...base, studentId: this.child!.id, collector: this.collector || null, otherName: this.other.name, otherPhone: this.other.phone, otherAs: this.other.as })
      : this.api.staffPass({ ...base, employeeId: this.employeeId!, branchId: this.branchId, allowedBy: this.allowedBy.trim() })).subscribe({
      next: p => { this.busy = false; this.toast.success('Gate pass', p.status === 'Pending' ? 'The office is asked.' : p.kind === 'Staff' ? `${p.person} is out.` : 'The pass is ready. The gate sees it now.'); this.saved.emit(p); },
      error: err => this.fail(err)
    });
  }
  private missing(): string {
    if (this.kind === 'Child') {
      if (!this.child) return 'Choose the child.';
      if (this.collector === null) return 'Choose who collects the child.';
      if (this.collector === '' && (!this.other.name.trim() || !this.other.phone)) return 'Enter the name and mobile number of the person.';
    } else {
      if (this.employeeId === null) return 'Choose the staff member.';
      if (this.needsBranch && this.branchId === null) return 'Choose the branch.';
      if (!this.allowedBy.trim()) return 'Enter who allowed it.';
    }
    return this.reason.trim() ? '' : 'Enter the reason.';
  }
  private fail(err: { error?: { message?: string } }): void { this.busy = false; this.error = err?.error?.message ?? 'Please try again.'; this.cdr.markForCheck(); }
}
