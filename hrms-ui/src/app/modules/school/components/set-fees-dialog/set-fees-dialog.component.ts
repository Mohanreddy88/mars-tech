import { ChangeDetectorRef, Component, EventEmitter, Input, OnInit, Output, inject } from '@angular/core';
import { FeeStructureService } from '../../../../core/services/fee-structure.service';
import { ToastService } from '../../../../core/services/toast.service';
import { FeePlanState } from '../fee-plan-form/fee-plan';
import { FeePlanFormComponent } from '../fee-plan-form/fee-plan-form.component';

/**
 * India: sets a child's yearly fees after the admission (they were left out then, or the child was imported) —
 * the same form as the Fees step of New admission. Opened from Edit child and Fee Collection.
 */
@Component({
  selector: 'app-set-fees-dialog',
  standalone: true,
  imports: [FeePlanFormComponent],
  styleUrls: ['../../school-shared.scss'],
  template: `
    <div class="modal-overlay" (click)="close()">
      <div class="modal-box wide" (click)="$event.stopPropagation()">
        <div class="modal-header-row">
          <h5>Set fees · {{ studentName }}</h5>
          <button class="btn-close-modal" (click)="close()" aria-label="Close"><i class="bi bi-x-lg"></i></button>
        </div>
        <div class="modal-form">
          @if (error) { <div class="alert alert-danger py-2 mb-3">{{ error }}</div> }
          @if (!classId) { <div class="alert alert-warning py-2">This child has no class yet. Choose the class first, or type the tuition fee yourself.</div> }
          <app-fee-plan-form [fees]="fees" />
        </div>
        <div class="modal-footer-row">
          <button class="btn btn-secondary" (click)="close()" [disabled]="busy">Cancel</button>
          <button class="btn btn-success" (click)="save()" [disabled]="busy || !fees.quote?.structure">
            @if (busy) { <span class="spinner-border spinner-border-sm me-1"></span> } Save fees
          </button>
        </div>
      </div>
    </div>`
})
export class SetFeesDialogComponent implements OnInit {
  @Input({ required: true }) studentId!: number;
  @Input() studentName = '';
  @Input() classId: number | null = null;
  @Input() className: string | null = null;
  /** true = the fees were saved. */
  @Output() closed = new EventEmitter<boolean>();

  private toast = inject(ToastService);
  private cdr = inject(ChangeDetectorRef);
  fees = new FeePlanState(inject(FeeStructureService), () => this.cdr.markForCheck());
  busy = false;
  error = '';

  ngOnInit(): void { this.fees.open(this.classId, this.className ?? ''); }

  close(): void { if (!this.busy) this.closed.emit(false); }

  save(): void {
    this.error = this.fees.problem;
    if (this.error) return;
    this.busy = true;
    this.fees.save(this.studentId).subscribe({
      next: r => {
        const saved = `${this.studentName}: fees set for ${this.fees.yearName}`;
        if (!this.fees.sendNow || !r.invoiceIds.length) { this.finish(saved + '.'); return; }
        this.fees.send(r.invoiceIds).subscribe({
          next: sent => this.finish(`${saved}; ${sent} invoice${sent === 1 ? '' : 's'} sent to the parents.`),
          error: () => this.finish(`${saved}, but the invoices could not be sent — send them from Fees → Invoices.`)
        });
      },
      error: err => { this.busy = false; this.error = err?.error?.message ?? 'Could not save the fees.'; this.cdr.markForCheck(); }
    });
  }

  private finish(message: string): void {
    this.busy = false;
    this.toast.success('Fees', message);
    this.closed.emit(true);
  }
}
