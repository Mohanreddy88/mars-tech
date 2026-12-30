import { ChangeDetectorRef, Component, EventEmitter, OnInit, Output, inject } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { StoreService, StoreSettings } from '../../../../core/services/store.service';
import { ToastService } from '../../../../core/services/toast.service';

/** School store settings (head office): who works in the store. */
@Component({
  selector: 'app-store-settings',
  standalone: true,
  imports: [FormsModule],
  styleUrls: ['../../school-shared.scss'],
  styles: [`p { font-size: 13.5px; color: #6b7280; }`],
  template: `
    <div class="modal-overlay"><div class="modal-box" role="dialog" aria-label="School store settings">
      <div class="modal-header-row"><h5>School store settings</h5><button class="btn-close-modal" (click)="closed.emit()" [disabled]="busy" aria-label="Close"><i class="bi bi-x-lg"></i></button></div>
      <div class="modal-form">
        @if (error) { <div class="alert alert-danger py-2">{{ error }}</div> }
        @if (s; as s) { <div class="section-title mt-0">Store staff</div>
          <p>Admins always can. Staff you tick can sell, take returns, add stock and see the reports. They don't see school fees or profit, and can't change items or prices, or cancel a sale.</p>
          <div class="pick-list">@for (p of s.staff; track p.userId) { <label><input type="checkbox" [(ngModel)]="p.chosen" /> {{ p.name }}</label> } @empty { <p class="p-2 mb-0">No staff logins found.</p> }</div>
        } @else if (!error) { <div class="text-center py-4"><div class="spinner-border text-primary"></div></div> }
      </div>
      <div class="modal-footer-row"><button class="btn btn-secondary" (click)="closed.emit()" [disabled]="busy">Close</button><button class="btn btn-primary" (click)="save()" [disabled]="!s || busy">@if (busy) { <span class="spinner-border spinner-border-sm me-1"></span> } Save</button></div>
    </div></div>`
})
export class StoreSettingsComponent implements OnInit {
  @Output() closed = new EventEmitter<void>();
  private api = inject(StoreService);
  private toast = inject(ToastService);
  private cdr = inject(ChangeDetectorRef);
  s: StoreSettings | null = null;
  busy = false;
  error = '';
  private failed = (err: { error?: { message?: string } }) => { this.busy = false; this.error = err?.error?.message ?? 'Please try again.'; this.cdr.markForCheck(); };

  ngOnInit(): void { this.api.settings().subscribe({ next: s => { this.s = s; this.cdr.markForCheck(); }, error: this.failed }); }
  save(): void { this.busy = true; this.error = ''; this.api.saveSettings(this.s!.staff.filter(p => p.chosen).map(p => p.userId)).subscribe({ next: () => { this.toast.success('School store', 'Settings saved.'); this.closed.emit(); }, error: this.failed }); }
}
