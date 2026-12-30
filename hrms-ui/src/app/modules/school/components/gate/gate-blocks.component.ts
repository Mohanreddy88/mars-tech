import { ChangeDetectorRef, Component, OnInit, inject } from '@angular/core';
import { DatePipe } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { GateBlock, GateService } from '../../../../core/services/gate.service';
import { ToastService } from '../../../../core/services/toast.service';
import { PhoneInputComponent } from '../../../../shared/components/phone-input/phone-input.component';

/** People who must not come in or collect a child (admins). */
@Component({
  selector: 'app-gate-blocks',
  standalone: true,
  imports: [DatePipe, FormsModule, PhoneInputComponent],
  styleUrls: ['../../school-shared.scss'],
  styles: [`.lead { font-size: 14px; color: #475569; margin: 0; flex: 1 1 320px; }`],
  template: `
    <div class="filters-row"><p class="lead">The gate finds a blocked person by the mobile number, doesn't let them in, and the office is told. They can't collect a child either.</p><button class="btn btn-sm btn-primary" (click)="open()"><i class="bi bi-plus-lg"></i> Block a person</button></div>
    @if (!rows) { <div class="text-center py-5"><div class="spinner-border text-primary"></div></div> }
    @else if (!rows.length) { <div class="table-card empty-state"><i class="bi bi-shield-check"></i><h5>Nobody is blocked</h5></div> }
    @else { <div class="table-card"><table class="table align-middle mb-0"><thead><tr><th>Name</th><th>Reason</th><th>Since</th><th></th></tr></thead><tbody>
      @for (b of rows; track b.id) { <tr><td><strong>{{ b.name }}</strong><div class="cell-sub">{{ b.phone }}</div></td><td>{{ b.reason }}</td><td class="text-nowrap">{{ b.date | date: 'dd-MM-yyyy' }}<div class="cell-sub">{{ b.by }}{{ b.branch ? ' · ' + b.branch : '' }}</div></td><td class="actions-cell"><button class="btn btn-sm btn-outline-secondary" (click)="lift(b)" [disabled]="busy">Remove the block</button></td></tr> }</tbody></table></div> }
    @if (form) { <div class="modal-overlay"><div class="modal-box" role="dialog" aria-label="Block a person"><div class="modal-header-row"><h5>Block a person</h5><button class="btn-close-modal" (click)="form = false" [disabled]="busy" aria-label="Close"><i class="bi bi-x-lg"></i></button></div>
      <div class="modal-form"><div class="form-group"><label for="b-name">Name *</label><input id="b-name" type="text" maxlength="100" [(ngModel)]="f.name" autocomplete="off" /></div>
        <div class="form-group"><label for="b-phone">Mobile number *</label><app-phone-input inputId="b-phone" [(ngModel)]="f.phone" /></div>
        <div class="form-group"><label for="b-why">Reason *</label><input id="b-why" type="text" maxlength="300" [(ngModel)]="f.reason" autocomplete="off" /><div class="hint">Only the gate and the office see it.</div></div></div>
      @if (error) { <div class="alert alert-danger py-2 mx-4 mb-2" role="alert">{{ error }}</div> }
      <div class="modal-footer-row"><button class="btn btn-secondary" (click)="form = false" [disabled]="busy">Cancel</button><button class="btn btn-danger" (click)="save()" [disabled]="busy">Block</button></div></div></div> }`
})
export class GateBlocksComponent implements OnInit {
  private api = inject(GateService);
  private toast = inject(ToastService);
  private cdr = inject(ChangeDetectorRef);
  rows: GateBlock[] | null = null;
  form = false;
  f = { name: '', phone: '', reason: '' };
  busy = false;
  error = '';
  ngOnInit(): void { this.api.blocks().subscribe({ next: r => { this.rows = r; this.cdr.markForCheck(); }, error: err => { this.rows = []; this.toast.error('Blocked people', err?.error?.message ?? 'Could not load the list.'); this.cdr.markForCheck(); } }); }
  open(): void { this.f = { name: '', phone: '', reason: '' }; this.error = ''; this.form = true; }
  save(): void {
    this.busy = true; this.error = '';
    this.api.block(this.f).subscribe({ next: r => { this.rows = r; this.busy = false; this.form = false; this.toast.success('Blocked people', `${this.f.name} is blocked.`); this.cdr.markForCheck(); }, error: err => { this.busy = false; this.error = err?.error?.message ?? 'Please try again.'; this.cdr.markForCheck(); } });
  }
  lift(b: GateBlock): void {
    if (!confirm(`Remove the block of ${b.name}? They may come in again.`)) return;
    this.busy = true;
    this.api.lift(b.id).subscribe({ next: r => { this.rows = r; this.busy = false; this.cdr.markForCheck(); }, error: err => { this.busy = false; this.toast.error('Blocked people', err?.error?.message ?? 'Please try again.'); this.cdr.markForCheck(); } });
  }
}
