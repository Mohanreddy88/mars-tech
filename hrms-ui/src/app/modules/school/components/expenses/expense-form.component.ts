import { ChangeDetectorRef, Component, EventEmitter, Input, OnInit, Output, inject } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { catchError, map, of, switchMap } from 'rxjs';
import { ExpenseOptions, ExpensesService, MoneyEntry, MoneyKind, MoneyList } from '../../../../core/services/expenses.service';
import { ToastService } from '../../../../core/services/toast.service';
import { CHEQUE_ERROR, validChequeNo } from '../../../../shared/india-ids';
import { DateInputComponent } from '../../../../shared/components/date-input/date-input.component';
import { MoneyPipe } from '../../../../shared/pipes/money.pipe';

/** Adds an expense, other money in or a cash and bank move; or changes the details of a saved one (its money never changes). */
@Component({
  selector: 'app-expense-form',
  standalone: true,
  imports: [CommonModule, FormsModule, DateInputComponent, MoneyPipe],
  styleUrls: ['../../school-shared.scss'],
  styles: [`.fixed { background: #f8fafc; border-radius: 10px; padding: 10px 14px; margin-bottom: 16px; font-size: 14px; } .bill { display: flex; align-items: center; gap: 10px; flex-wrap: wrap; font-size: 13.5px; }`],
  template: `
    <div class="modal-overlay"><div class="modal-box wide" role="dialog" [attr.aria-label]="title">
      <div class="modal-header-row"><h5>{{ title }}</h5>
        <button class="btn-close-modal" (click)="closed.emit(false)" [disabled]="busy" aria-label="Close"><i class="bi bi-x-lg"></i></button></div>
      <form class="modal-form" id="money-form" (ngSubmit)="save()">
        @if (error) { <div class="alert alert-danger py-2 mb-3">{{ error }}</div> }
        @if (entry; as x) {
          <div class="fixed"><strong>{{ x.amount | money }}</strong> · {{ x.date | date: 'dd-MM-yyyy' }} · {{ x.method }}
            <div class="cell-sub">The amount, date and way of paying can't be changed. If one is wrong, cancel this entry and add it again.</div></div>
        }
        <div class="form-grid">
          @if (options.branches.length && !entry) {
            <div class="form-group span-2"><label for="x-branch">Branch</label>
              <select id="x-branch" name="branch" [(ngModel)]="f.branchId"><option [ngValue]="null" disabled>Choose</option>
                @for (b of options.branches; track b.id) { <option [ngValue]="b.id">{{ b.name }}</option> }</select></div>
          }
          @if (move) {
            <div class="form-group span-2"><label for="x-kind">What happened</label><select id="x-kind" name="kind" [(ngModel)]="f.kind" [disabled]="!!entry">
              <option value="ToBank">Cash put in the bank</option><option value="FromBank">Cash taken from the bank</option></select></div>
          } @else {
            <div class="form-group"><label for="x-type">{{ f.kind === 'Expense' ? 'What it was for' : 'Where it came from' }}</label>
              <select id="x-type" name="type" [(ngModel)]="f.typeId"><option [ngValue]="null" disabled>Choose</option>
                @for (t of types; track t.id) { <option [ngValue]="t.id">{{ t.name }}</option> }</select></div>
            <div class="form-group"><label for="x-party">{{ f.kind === 'Expense' ? 'Paid to' : 'Received from (optional)' }}</label><input id="x-party" type="text" name="party" maxlength="150" [(ngModel)]="f.party" autocomplete="off" /></div>
          }
          @if (!entry) {
            <div class="form-group"><label for="x-amount">Amount (₹)</label><input id="x-amount" type="number" name="amount" min="0" step="0.01" [(ngModel)]="f.amount" /></div>
            <div class="form-group"><label for="x-date">Date</label><app-date-input inputId="x-date" name="date" [(ngModel)]="f.date" [max]="options.today" /></div>
            @if (!move) {
              <div class="form-group"><label for="x-method">{{ f.kind === 'Expense' ? 'Paid by' : 'Received by' }}</label>
                <select id="x-method" name="method" [(ngModel)]="f.method">@for (m of options.methods; track m) { <option>{{ m }}</option> }</select></div>
            }
            @if (move || f.method !== 'Cash') {
              <div class="form-group"><label for="x-ref">{{ f.method === 'Cheque' ? 'Cheque number' : 'Reference (optional)' }}</label>
                <input id="x-ref" type="text" name="ref" [maxlength]="f.method === 'Cheque' ? 6 : 100" [(ngModel)]="f.reference" autocomplete="off" /></div>
            }
          }
          @if (f.kind === 'Expense' && buses.length) {
            <div class="form-group"><label for="x-bus">School bus (optional)</label><select id="x-bus" name="bus" [(ngModel)]="f.busId"><option [ngValue]="null">Not for a bus</option>
              @for (b of buses; track b.id) { <option [ngValue]="b.id">{{ b.name }} ({{ b.number }})</option> }</select></div>
          }
          <div class="form-group span-2"><label for="x-note">Note (optional)</label><input id="x-note" type="text" name="note" maxlength="500" [(ngModel)]="f.note" autocomplete="off" /></div>
          <div class="form-group span-2 mb-0"><label>{{ move ? 'Bank slip' : 'Bill' }} (optional)</label>
            <div class="bill">
              <label class="btn btn-sm btn-outline-primary mb-0"><i class="bi bi-paperclip"></i> {{ file || entry?.hasFile ? 'Change' : 'Attach photo or PDF' }}
                <input type="file" hidden accept="image/jpeg,image/png,application/pdf" (change)="pick($any($event.target))" /></label>
              @if (file) { <span>{{ file.name }}</span> } @else if (entry?.hasFile) { <span class="cell-sub">One is attached already.</span> }
            </div></div>
        </div>
      </form>
      <div class="modal-footer-row">
        <button class="btn btn-secondary" (click)="closed.emit(false)" [disabled]="busy">Cancel</button>
        <button class="btn btn-primary" type="submit" form="money-form" [disabled]="busy">@if (busy) { <span class="spinner-border spinner-border-sm me-1"></span> } Save</button>
      </div>
    </div></div>`
})
export class ExpenseFormComponent implements OnInit {
  @Input({ required: true }) options!: ExpenseOptions;
  @Input({ required: true }) list!: MoneyList;
  @Input() entry: MoneyEntry | null = null;
  @Input() branchId: number | null = null;
  @Output() closed = new EventEmitter<boolean>();
  private api = inject(ExpensesService);
  private toast = inject(ToastService);
  private cdr = inject(ChangeDetectorRef);

  f = { kind: 'Expense' as MoneyKind, branchId: null as number | null, typeId: null as number | null, party: '' as string | null, amount: null as number | null, date: '', method: 'Cash', reference: '' as string | null, note: '' as string | null, busId: null as number | null };
  file: File | null = null;
  busy = false;
  error = '';

  get move(): boolean { return this.list === 'Transfer'; }
  get title(): string {
    if (this.entry) return `Change ${this.entry.voucherNo}`;
    return this.move ? 'Cash and bank' : this.f.kind === 'Expense' ? 'Add expense' : 'Add money in';
  }
  get types() { return this.options.types.filter(t => t.kind === this.f.kind && (t.isActive || t.id === this.entry?.typeId)); }
  get buses() {
    const branch = this.entry?.branchId ?? this.f.branchId;
    return this.options.buses.filter(b => (b.isActive || b.id === this.entry?.busId) && (!this.options.branches.length || b.branchId === branch));
  }

  ngOnInit(): void {
    this.f.kind = this.entry?.kind ?? (this.list === 'Transfer' ? 'ToBank' : this.list);
    this.f.date = this.options.today;
    this.f.branchId = this.branchId;
    const e = this.entry;
    if (e) Object.assign(this.f, { typeId: e.typeId, party: e.party, note: e.note, busId: e.busId });
  }

  pick(input: HTMLInputElement): void {
    const file = input.files?.[0] ?? null;
    input.value = '';
    if (file && file.size > 10 * 1024 * 1024) { this.error = 'The file must be 10 MB or smaller.'; return; }
    this.file = file; this.error = '';
  }

  private problem(): string {
    const f = this.f;
    if (!this.entry && this.options.branches.length && f.branchId == null) return 'Choose the branch.';
    if (!this.move && f.typeId == null) return f.kind === 'Expense' ? 'Choose what it was for.' : 'Choose where the money came from.';
    if (f.kind === 'Expense' && !f.party?.trim()) return 'Enter who was paid.';
    if (this.entry) return '';
    if (!(Number(f.amount) > 0)) return 'Enter the amount.';
    if (!f.date) return 'Choose the date.';
    if (f.method === 'Cheque' && !validChequeNo(f.reference ?? '')) return CHEQUE_ERROR;
    return '';
  }

  save(): void {
    this.error = this.problem();
    if (this.error || this.busy) return;
    this.busy = true;
    const f = this.f;
    const bus = this.buses.some(b => b.id === f.busId) ? f.busId : null;
    const saving = this.entry ? this.api.update(this.entry.id, { typeId: f.typeId, party: f.party, note: f.note, busId: bus })
      : this.api.add({ ...f, amount: Number(f.amount), busId: bus, method: this.move ? 'Cash' : f.method, reference: this.move || f.method !== 'Cash' ? f.reference : null });
    // The entry is saved first: a bill that fails to upload can be attached again from the list
    saving.pipe(switchMap(e => !this.file ? of({ e, missed: '' })
      : this.api.addFile(e.id, this.file).pipe(map(() => ({ e, missed: '' })), catchError(err => of({ e, missed: err?.error?.message ?? 'Please try again.' }))))).subscribe({
      next: ({ e, missed }) => {
        if (missed) this.toast.warning(`${e.voucherNo} saved without the bill`, `${missed} Use Edit to attach it.`);
        else this.toast.success('Saved', `Voucher ${e.voucherNo}.`);
        this.closed.emit(true);
      },
      error: err => { this.busy = false; this.error = err?.error?.message ?? 'Could not save.'; this.cdr.markForCheck(); }
    });
  }
}
