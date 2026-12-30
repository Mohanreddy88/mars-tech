import { ChangeDetectorRef, Component, EventEmitter, Input, OnInit, Output, inject } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { LibraryLoan, LibraryService } from '../../../../core/services/library.service';

/** A given-out book is lost, or came back damaged. For a child an amount can be asked; the office confirms it. */
@Component({
  selector: 'app-lost-book',
  standalone: true,
  imports: [FormsModule],
  styleUrls: ['../../school-shared.scss'],
  styles: [`.pick { display: flex; gap: 10px; margin-bottom: 14px; label { flex: 1; display: flex; gap: 8px; align-items: center; border: 1.5px solid #d1d5db; border-radius: 10px; padding: 10px 14px; font-size: 14px; cursor: pointer; &.on { border-color: var(--area, #2563eb); background: var(--area-tint, #eff6ff); font-weight: 600; } } }
    .hint { font-size: 12.5px; color: #6b7280; margin-top: 4px; }`],
  template: `
    <div class="modal-overlay"><div class="modal-box" role="dialog" aria-label="Lost or damaged">
      <div class="modal-header-row"><h5>Lost or damaged</h5><button class="btn-close-modal" (click)="closed.emit(false)" [disabled]="busy" aria-label="Close"><i class="bi bi-x-lg"></i></button></div>
      <div class="modal-form">
        @if (error) { <div class="alert alert-danger py-2">{{ error }}</div> }
        <p><strong>{{ loan.title }}</strong> (no. {{ loan.accessionNo }})<br /><span class="cell-sub">{{ loan.person }}{{ loan.className ? ' · ' + loan.className : '' }}</span></p>
        <div class="pick">
          <label [class.on]="outcome === 'Lost'"><input type="radio" name="outcome" value="Lost" [(ngModel)]="outcome" /> Lost</label>
          <label [class.on]="outcome === 'Damaged'"><input type="radio" name="outcome" value="Damaged" [(ngModel)]="outcome" /> Came back damaged</label>
        </div>
        @if (loan.personKind === 'child') {
          <div class="form-group"><label for="l-amount">Amount to charge (₹)</label><input id="l-amount" type="number" min="0" [(ngModel)]="amount" />
            <div class="hint">{{ loan.price ? 'The price of the book is filled in. ' : '' }}The office checks it before the parents get a bill. Leave it empty for no charge.</div></div>
        }
        <div class="form-group"><label for="l-note">Note</label><input id="l-note" type="text" maxlength="300" [(ngModel)]="note" placeholder="e.g. pages torn" /></div>
      </div>
      <div class="modal-footer-row"><button class="btn btn-secondary" (click)="closed.emit(false)" [disabled]="busy">Cancel</button>
        <button class="btn btn-primary" (click)="save()" [disabled]="busy">@if (busy) { <span class="spinner-border spinner-border-sm me-1"></span> } Save</button></div>
    </div></div>`
})
export class LostBookComponent implements OnInit {
  @Input({ required: true }) loan!: LibraryLoan;
  /** true = saved. */
  @Output() closed = new EventEmitter<boolean>();
  private api = inject(LibraryService);
  private cdr = inject(ChangeDetectorRef);
  outcome: 'Lost' | 'Damaged' = 'Lost';
  amount: number | null = null;
  note = '';
  busy = false;
  error = '';

  ngOnInit(): void { if (this.loan.personKind === 'child') this.amount = this.loan.price; }
  save(): void {
    this.busy = true; this.error = '';
    this.api.lost(this.loan.id, this.outcome, this.amount || null, this.note.trim() || null).subscribe({
      next: () => this.closed.emit(true),
      error: err => { this.busy = false; this.error = err?.error?.message ?? 'Could not save.'; this.cdr.markForCheck(); }
    });
  }
}
