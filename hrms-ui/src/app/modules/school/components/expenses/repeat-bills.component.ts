import { ChangeDetectorRef, Component, EventEmitter, Input, OnInit, Output, inject } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { ExpenseOptions, ExpensesService, RepeatBill } from '../../../../core/services/expenses.service';
import { ToastService } from '../../../../core/services/toast.service';
import { CHEQUE_ERROR, validChequeNo } from '../../../../shared/india-ids';
import { DateInputComponent } from '../../../../shared/components/date-input/date-input.component';

/** Last month's rent, electricity, internet…: tick, correct the amount, save. */
@Component({
  selector: 'app-repeat-bills',
  standalone: true,
  imports: [CommonModule, FormsModule, DateInputComponent],
  styleUrls: ['../../school-shared.scss'],
  styles: [`.bills { overflow-x: auto; table { min-width: 700px; } td { padding: 8px 6px; } input[type=number], input[type=text], select { width: 100%; padding: 7px 9px; border: 1.5px solid #d1d5db; border-radius: 8px; font-size: 14px; }
    .amt { width: 130px; } .how { width: 150px; } } .paid { max-width: 220px; margin-bottom: 14px; } tr.off { opacity: .55; }`],
  template: `
    <div class="modal-overlay"><div class="modal-box wide" role="dialog" aria-label="Repeat last month">
      <div class="modal-header-row"><h5>Repeat last month's bills</h5>
        <button class="btn-close-modal" (click)="closed.emit(false)" [disabled]="busy" aria-label="Close"><i class="bi bi-x-lg"></i></button></div>
      <div class="modal-form">
        @if (error) { <div class="alert alert-danger py-2 mb-3">{{ error }}</div> }
        @if (!rows) { @if (!error) { <div class="text-center py-4"><div class="spinner-border text-primary"></div></div> } }
        @else if (!rows.length) { <p class="mb-0">There is nothing to repeat: last month has no monthly bills, or they are all entered this month already.</p> }
        @else {
          <div class="form-group paid"><label for="r-date">Paid on</label><app-date-input inputId="r-date" [(ngModel)]="date" [max]="options.today" /></div>
          <div class="bills"><table class="table align-middle mb-0">
            <thead><tr><th></th><th>Bill</th><th>Amount (₹)</th><th>Paid by</th><th>Reference</th></tr></thead>
            <tbody>
              @for (r of rows; track r.id) {
                <tr [class.off]="!r.on"><td><input type="checkbox" class="form-check-input" [(ngModel)]="r.on" [attr.aria-label]="'Add ' + r.type" /></td>
                  <td><strong>{{ r.type }}</strong><div class="cell-sub">{{ r.party }}{{ options.branches.length ? ' · ' + branch(r) : '' }}</div></td>
                  <td class="amt"><input type="number" min="0" step="0.01" [(ngModel)]="r.amount" [attr.aria-label]="'Amount of ' + r.type" /></td>
                  <td class="how"><select [(ngModel)]="r.method" [attr.aria-label]="'How ' + r.type + ' was paid'">@for (m of options.methods; track m) { <option>{{ m }}</option> }</select></td>
                  <td>@if (r.method !== 'Cash') { <input type="text" maxlength="100" [(ngModel)]="r.reference" [placeholder]="r.method === 'Cheque' ? 'Cheque number' : ''" [attr.aria-label]="'Reference of ' + r.type" /> }</td></tr>
              }
            </tbody>
          </table></div>
        }
      </div>
      <div class="modal-footer-row">
        <button class="btn btn-secondary" (click)="closed.emit(false)" [disabled]="busy">{{ rows?.length ? 'Cancel' : 'Close' }}</button>
        @if (rows?.length) { <button class="btn btn-primary" (click)="save()" [disabled]="busy || !picked.length">@if (busy) { <span class="spinner-border spinner-border-sm me-1"></span> } Add {{ picked.length }} {{ picked.length === 1 ? 'bill' : 'bills' }}</button> }
      </div>
    </div></div>`
})
export class RepeatBillsComponent implements OnInit {
  @Input({ required: true }) options!: ExpenseOptions;
  @Input() branchId: number | null = null;
  @Output() closed = new EventEmitter<boolean>();
  private api = inject(ExpensesService);
  private toast = inject(ToastService);
  private cdr = inject(ChangeDetectorRef);
  rows: (RepeatBill & { on: boolean; reference: string })[] | null = null;
  date = '';
  busy = false;
  error = '';

  get picked() { return this.rows?.filter(r => r.on) ?? []; }
  branch(r: RepeatBill): string { return this.options.branches.find(b => b.id === r.branchId)?.name ?? ''; }

  ngOnInit(): void {
    this.date = this.options.today;
    this.api.repeat(this.branchId).subscribe({
      next: r => { this.rows = r.map(x => ({ ...x, on: true, reference: '' })); this.cdr.markForCheck(); },
      error: err => { this.error = err?.error?.message ?? 'Could not load.'; this.cdr.markForCheck(); }
    });
  }

  save(): void {
    const wrong = this.picked.find(r => !(Number(r.amount) > 0) || (r.method === 'Cheque' && !validChequeNo(r.reference)));
    this.error = !this.date ? 'Choose the date.' : !wrong ? '' : `${wrong.type}: ${Number(wrong.amount) > 0 ? CHEQUE_ERROR : 'Enter the amount.'}`;
    if (this.error) return;
    this.busy = true;
    this.api.addMany(this.picked.map(r => ({
      kind: 'Expense', branchId: r.branchId, date: this.date, typeId: r.typeId, amount: Number(r.amount), party: r.party, method: r.method, reference: r.method === 'Cash' ? null : r.reference, note: r.note, busId: r.busId
    }))).subscribe({
      next: r => { this.toast.success('Expenses', `${r.added} ${r.added === 1 ? 'bill' : 'bills'} added.`); this.closed.emit(true); },
      error: err => { this.busy = false; this.error = err?.error?.message ?? 'Could not save.'; this.cdr.markForCheck(); }
    });
  }
}
