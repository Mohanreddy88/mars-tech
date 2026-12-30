import { ChangeDetectorRef, Component, EventEmitter, Input, Output, inject } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { saveBlob } from '../../../../core/file-preview';
import { blobError } from '../../../../core/services/expenses.service';
import { LibraryService } from '../../../../core/services/library.service';
import { DateInputComponent } from '../../../../shared/components/date-input/date-input.component';

/** Sticker sheet with QR codes: for the given copies, or for all books added from a day on. */
@Component({
  selector: 'app-label-print',
  standalone: true,
  imports: [FormsModule, DateInputComponent],
  styleUrls: ['../../school-shared.scss'],
  styles: [`.hint { font-size: 12.5px; color: #6b7280; margin-top: 4px; }`],
  template: `
    <div class="modal-overlay"><div class="modal-box" role="dialog" aria-label="Print labels">
      <div class="modal-header-row"><h5>Print labels</h5><button class="btn-close-modal" (click)="closed.emit()" [disabled]="busy" aria-label="Close"><i class="bi bi-x-lg"></i></button></div>
      <div class="modal-form">
        @if (error) { <div class="alert alert-danger py-2">{{ error }}</div> }
        @if (added) { <div class="alert alert-success py-2">{{ added }}</div> }
        @if (copyIds) { <p>{{ copyIds.length === 1 ? 'One label' : copyIds.length + ' labels' }} with the QR code, number and title.</p> }
        @else { <div class="form-group"><label>Books added from</label><app-date-input ariaLabel="Books added from" [(ngModel)]="from" [max]="today" /></div> }
        <div class="form-group"><label for="p-skip">Stickers already used on the first sheet</label><input id="p-skip" type="number" min="0" max="23" [(ngModel)]="skip" />
          <div class="hint">For A4 sticker sheets of 24 (3 across, 8 down). Print at 100% size, not "fit to page".</div></div>
      </div>
      <div class="modal-footer-row"><button class="btn btn-secondary" (click)="closed.emit()" [disabled]="busy">{{ added ? 'Later' : 'Cancel' }}</button>
        <button class="btn btn-primary" (click)="print()" [disabled]="busy || (!copyIds && !from)">@if (busy) { <span class="spinner-border spinner-border-sm me-1"></span> } <i class="bi bi-printer"></i> Print labels</button></div>
    </div></div>`
})
export class LabelPrintComponent {
  @Input({ required: true }) set day(d: string) { this.today = d; this.from ??= d; }
  @Input() copyIds: number[] | null = null;
  @Input() added = '';
  @Output() closed = new EventEmitter<void>();
  private api = inject(LibraryService);
  private cdr = inject(ChangeDetectorRef);
  today = '';
  from: string | null = null;
  skip = 0;
  busy = false;
  error = '';
  print(): void {
    this.busy = true; this.error = '';
    this.api.labels(this.copyIds ? { copyIds: this.copyIds } : { addedFrom: this.from! }, Math.min(23, Math.max(0, Number(this.skip) || 0))).subscribe({
      next: b => { this.closed.emit(); saveBlob(b, 'Library-labels.pdf'); },
      error: async err => { this.error = await blobError(err, 'Could not make the labels.'); this.busy = false; this.cdr.markForCheck(); }
    });
  }
}
