import { ChangeDetectorRef, Component, EventEmitter, Input, OnInit, Output, inject } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ToastService } from '../../../../core/services/toast.service';
import { BusRoute, TransportData, TransportService, TripDirection } from '../../../../core/services/transport.service';

/** A message to one route's parents (`route`), or the transport settings. */
@Component({
  selector: 'app-bus-message',
  standalone: true,
  imports: [FormsModule],
  styleUrls: ['../../school-shared.scss'],
  styles: [`.on { display: flex; gap: 8px; align-items: center; font-size: 14px; font-weight: 600; } .hint { font-size: 12.5px; color: #64748b; margin: 4px 0 18px 24px; }`],
  template: `
    <div class="modal-overlay"><div class="modal-box" role="dialog">
      <div class="modal-header-row"><h5>{{ route ? 'Message to ' + route.name : 'Transport settings' }}</h5>
        <button class="btn-close-modal" (click)="closed.emit(false)" [disabled]="busy" aria-label="Close"><i class="bi bi-x-lg"></i></button></div>
      <div class="modal-form">
        @if (error) { <div class="alert alert-danger py-2 mb-3">{{ error }}</div> }
        @if (route) {
          <div class="form-group"><label for="m-to">To the parents of</label>
            <select id="m-to" [(ngModel)]="direction"><option [ngValue]="null">All children on this route</option>
              <option value="Morning">Morning children ({{ route.morning }})</option><option value="Evening">Evening children ({{ route.evening }})</option></select></div>
          <div class="form-group"><label for="m-text">Message</label><textarea id="m-text" maxlength="300" rows="3" [(ngModel)]="text" placeholder="Bus 3 is 20 minutes late this evening."></textarea>
            <div class="hint" style="margin-left: 0">Arrives as a notification in the parents' app.</div></div>
        } @else {
          <label class="on"><input type="checkbox" [(ngModel)]="s.busAttendance" /> Bus attendance in the phone app</label>
          <div class="hint">The driver or attendant marks each child on and off the bus, and the parents are told each time. They sign in with their own staff login and see only their own route.</div>
          <label class="on"><input type="checkbox" [(ngModel)]="s.showDriverPhone" /> Parents see the driver's number</label>
          <div class="hint">The attendant's number is always shown. Leave this off so that nobody rings the driver while driving.</div>
        }
      </div>
      <div class="modal-footer-row">
        <button class="btn btn-secondary" (click)="closed.emit(false)" [disabled]="busy">Cancel</button>
        <button class="btn btn-primary" (click)="save()" [disabled]="busy || (!!route && !text.trim())">@if (busy) { <span class="spinner-border spinner-border-sm me-1"></span> } {{ route ? 'Send' : 'Save' }}</button>
      </div>
    </div></div>`
})
export class BusMessageComponent implements OnInit {
  @Input({ required: true }) data!: TransportData;
  @Input() route: BusRoute | null = null;
  @Output() closed = new EventEmitter<boolean>();
  private api = inject(TransportService);
  private toast = inject(ToastService);
  private cdr = inject(ChangeDetectorRef);
  s = { busAttendance: false, showDriverPhone: false };
  text = '';
  direction: TripDirection | null = null;
  busy = false;
  error = '';

  ngOnInit(): void { this.s = { ...this.data.settings }; }

  save(): void {
    this.busy = true; this.error = '';
    const failed = (err: { error?: { message?: string } }) => { this.busy = false; this.error = err?.error?.message ?? 'Could not save.'; this.cdr.markForCheck(); };
    if (!this.route) {
      this.api.saveSettings(this.s).subscribe({ next: () => { this.toast.success('Transport', 'Settings saved.'); this.closed.emit(true); }, error: failed });
      return;
    }
    this.api.message(this.route.id, this.text.trim(), this.direction).subscribe({
      next: r => {
        const missed = r.withoutApp ? ` ${r.withoutApp} ${r.withoutApp === 1 ? 'child has' : 'children have'} no parent with the app: please call them.` : '';
        const sent = `Sent to ${r.parents} ${r.parents === 1 ? 'parent' : 'parents'}.${missed}`;
        if (r.parents) this.toast.success('Message', sent); else this.toast.warning('Message', sent);
        this.closed.emit(true);
      }, error: failed
    });
  }
}
