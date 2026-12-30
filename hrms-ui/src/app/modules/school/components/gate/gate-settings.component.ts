import { ChangeDetectorRef, Component, EventEmitter, OnInit, Output, inject } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { GateService, GateSettings } from '../../../../core/services/gate.service';
import { ToastService } from '../../../../core/services/toast.service';
import { TimeInputComponent } from '../../../../shared/components/time-input/time-input.component';

/** Gate settings (head office): who works at the gate, asking first, photos, closing time. */
@Component({
  selector: 'app-gate-settings',
  standalone: true,
  imports: [FormsModule, TimeInputComponent],
  styleUrls: ['../../school-shared.scss'],
  styles: [`p { font-size: 13.5px; color: #6b7280; } .on { display: flex; gap: 10px; align-items: flex-start; font-size: 14.5px; margin-bottom: 14px; input { margin-top: 4px; } small { display: block; color: #6b7280; } } app-time-input { display: block; width: 150px; }`],
  template: `
    <div class="modal-overlay"><div class="modal-box" role="dialog" aria-label="Gate settings">
      <div class="modal-header-row"><h5>Gate settings</h5><button class="btn-close-modal" (click)="closed.emit()" [disabled]="busy" aria-label="Close"><i class="bi bi-x-lg"></i></button></div>
      <div class="modal-form">
        @if (error) { <div class="alert alert-danger py-2">{{ error }}</div> }
        @if (s; as s) {
          <label class="on"><input type="checkbox" [(ngModel)]="s.approval" /><span>Ask the person visited first<small>They answer in the app: send in, please wait, or can't meet. People without a login aren't asked.</small></span></label>
          <label class="on"><input type="checkbox" [(ngModel)]="s.photoRequired" /><span>A photo of every visitor is needed<small>Photos are deleted after {{ s.photoDays }} days. The register stays.</small></span></label>
          <div class="form-group"><label>Closing time</label><app-time-input [(ngModel)]="s.closeAt" /><div class="hint">The gate staff get a notice then about visitors still inside.</div></div>
          <div class="section-title">Gate staff</div>
          <p>Admins always can. Staff you tick write down visitors, let them in and out, and let children with a gate pass go. They don't see fees or marks.</p>
          <div class="pick-list">@for (p of s.staff; track p.userId) { <label><input type="checkbox" [(ngModel)]="p.chosen" /> {{ p.name }}</label> } @empty { <p class="p-2 mb-0">No staff logins found.</p> }</div>
        } @else if (!error) { <div class="text-center py-4"><div class="spinner-border text-primary"></div></div> }
      </div>
      <div class="modal-footer-row"><button class="btn btn-secondary" (click)="closed.emit()" [disabled]="busy">Close</button><button class="btn btn-primary" (click)="save()" [disabled]="!s || busy">@if (busy) { <span class="spinner-border spinner-border-sm me-1"></span> } Save</button></div>
    </div></div>`
})
export class GateSettingsComponent implements OnInit {
  @Output() closed = new EventEmitter<void>();
  private api = inject(GateService);
  private toast = inject(ToastService);
  private cdr = inject(ChangeDetectorRef);
  s: GateSettings | null = null;
  busy = false;
  error = '';
  private failed = (err: { error?: { message?: string } }) => { this.busy = false; this.error = err?.error?.message ?? 'Please try again.'; this.cdr.markForCheck(); };
  ngOnInit(): void { this.api.settings().subscribe({ next: s => { this.s = s; this.cdr.markForCheck(); }, error: this.failed }); }
  save(): void {
    const s = this.s!;
    this.busy = true; this.error = '';
    this.api.saveSettings({ approval: s.approval, photoRequired: s.photoRequired, closeAt: s.closeAt, staffUserIds: s.staff.filter(p => p.chosen).map(p => p.userId) }).subscribe({ next: () => { this.toast.success('Gate', 'Settings saved.'); this.closed.emit(); }, error: this.failed });
  }
}
