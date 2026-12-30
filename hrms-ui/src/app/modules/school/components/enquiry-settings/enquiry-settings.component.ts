import { ChangeDetectorRef, Component, EventEmitter, OnInit, Output, inject } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { saveBlob } from '../../../../core/file-preview';
import { EnquirySettings, EnquiryService } from '../../../../core/services/enquiry.service';
import { ToastService } from '../../../../core/services/toast.service';

/** Enquiry settings (head office): the public form with its link and QR code, and which staff may use enquiries. */
@Component({
  selector: 'app-enquiry-settings',
  standalone: true,
  imports: [CommonModule, FormsModule],
  template: `
    <div class="modal-overlay"><div class="modal-box">
      <div class="modal-header-row"><h5>Enquiry settings</h5>
        <button class="btn-close-modal" (click)="closed.emit(false)" [disabled]="saving" aria-label="Close"><i class="bi bi-x-lg"></i></button></div>
      <div class="modal-form">
        @if (error) { <div class="alert alert-danger py-2">{{ error }}</div> }
        @if (s) {
          <div class="section-title">Online form</div>
          <label class="on"><input type="checkbox" [(ngModel)]="s.formEnabled" /> Parents can send an enquiry themselves</label>
          <div class="hint">They open the link or scan the code, without a login. Each one arrives as a New enquiry and the office is told.</div>
          @if (s.formEnabled) {
            <div class="share">
              <img [src]="s.formQr" alt="QR code of the enquiry form" />
              <div><a [href]="s.formUrl" target="_blank" rel="noopener">{{ s.formUrl }}</a>
                <div class="buttons"><button type="button" class="btn btn-sm btn-outline-primary" (click)="copy()"><i class="bi bi-clipboard"></i> Copy link</button>
                <button type="button" class="btn btn-sm btn-outline-primary" (click)="qr()"><i class="bi bi-qr-code"></i> QR code</button></div>
                @if (!wasOn) { <div class="hint">Works after you press Save.</div> }</div>
            </div>
          }
          <div class="section-title mt-4">Staff who may use Enquiries</div>
          <div class="hint mb-2">Admins always can. Staff you tick (e.g. the receptionist) can add enquiries and write follow-ups. Admissions stay with admins.</div>
          @if (s.staff.length > 8) { <input type="text" class="search" [(ngModel)]="q" placeholder="Find a name" aria-label="Find a name" /> }
          <div class="pick-list">
            @for (p of shown; track p.userId) { <label><input type="checkbox" [(ngModel)]="p.chosen" /> {{ p.name }}</label> }
            @empty { <div class="hint p-2">No staff logins found.</div> }
          </div>
        } @else if (!error) { <div class="text-center py-4"><div class="spinner-border text-primary"></div></div> }
      </div>
      <div class="modal-footer-row">
        <button class="btn btn-secondary" (click)="closed.emit(false)" [disabled]="saving">Cancel</button>
        <button class="btn btn-primary" (click)="save()" [disabled]="!s || saving">@if (saving) { <span class="spinner-border spinner-border-sm me-1"></span> } Save</button>
      </div>
    </div></div>`,
  styles: [`.on { display: flex; gap: 8px; align-items: center; font-size: 14px; font-weight: 600; } .hint { font-size: 12px; color: #6b7280; margin-top: 4px; }
    .share { display: flex; gap: 16px; align-items: center; margin-top: 12px; flex-wrap: wrap; img { width: 120px; height: 120px; border: 1px solid #e5e7eb; border-radius: 8px; } a { font-size: 14px; overflow-wrap: anywhere; } }
    .share > div { flex: 1; min-width: 200px; } .buttons { display: flex; flex-wrap: wrap; gap: 8px; margin-top: 8px; }
    .search { width: 100%; padding: 8px 12px; border: 1.5px solid #d1d5db; border-radius: 8px; font-size: 14px; margin-bottom: 8px; }`],
  styleUrls: ['../../school-shared.scss']
})
export class EnquirySettingsComponent implements OnInit {
  @Output() closed = new EventEmitter<boolean>();
  private api = inject(EnquiryService);
  private toast = inject(ToastService);
  private cdr = inject(ChangeDetectorRef);

  s: EnquirySettings | null = null;
  wasOn = false;
  q = '';
  error = '';
  saving = false;

  ngOnInit(): void {
    this.api.settings().subscribe({
      next: s => { this.s = s; this.wasOn = s.formEnabled; this.cdr.markForCheck(); },
      error: err => { this.error = err?.error?.message ?? 'Could not load the settings.'; this.cdr.markForCheck(); }
    });
  }

  get shown() { const q = this.q.trim().toLowerCase(); return this.s!.staff.filter(p => !q || p.name.toLowerCase().includes(q)); }

  copy(): void {
    navigator.clipboard?.writeText(this.s!.formUrl).then(
      () => this.toast.success('Link', 'Copied.'), () => this.toast.error('Link', 'Could not copy. Select the link and copy it.'));
  }

  qr(): void {
    const bytes = Uint8Array.from(atob(this.s!.formQr.split(',')[1]), c => c.charCodeAt(0));
    saveBlob(new Blob([bytes], { type: 'image/png' }), 'Enquiry-form-QR.png');
  }

  save(): void {
    this.saving = true; this.error = '';
    this.api.saveSettings(this.s!.formEnabled, this.s!.staff.filter(p => p.chosen).map(p => p.userId)).subscribe({
      next: () => { this.toast.success('Enquiries', 'Settings saved.'); this.closed.emit(true); },
      error: err => { this.saving = false; this.error = err?.error?.message ?? 'Could not save.'; this.cdr.markForCheck(); }
    });
  }
}
