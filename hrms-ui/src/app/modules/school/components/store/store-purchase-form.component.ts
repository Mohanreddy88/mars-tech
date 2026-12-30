import { ChangeDetectorRef, Component, EventEmitter, Input, OnInit, Output, inject } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { StoreItem, StoreOverview, StoreService, round2 } from '../../../../core/services/store.service';
import { ToastService } from '../../../../core/services/toast.service';
import { ConfirmModalComponent } from '../../../../shared/components/confirm-modal/confirm-modal.component';
import { DateInputComponent } from '../../../../shared/components/date-input/date-input.component';
import { CHEQUE_ERROR, validChequeNo } from '../../../../shared/india-ids';
import { MoneyPipe } from '../../../../shared/pipes/money.pipe';
import { StockLine, StoreLinesComponent, linesProblem } from './store-lines.component';

/** Stock in: the supplier's bill. Ticked, it is also an expense, so it is in the day book. */
@Component({
  selector: 'app-store-purchase-form',
  standalone: true,
  imports: [FormsModule, ConfirmModalComponent, DateInputComponent, MoneyPipe, StoreLinesComponent],
  styleUrls: ['../../school-shared.scss'],
  styles: [`.bill { display: flex; align-items: center; gap: 10px; flex-wrap: wrap; font-size: 13.5px; } .check { display: flex; gap: 8px; align-items: center; font-size: 14px; margin: 0 0 14px; } .sum { font-size: 14px; margin: 10px 0 14px; }`],
  template: `
    <div class="modal-overlay"><div class="modal-box wide" role="dialog" aria-label="Stock in">
      <div class="modal-header-row"><h5>Stock in</h5><button class="btn-close-modal" (click)="closed.emit(false)" [disabled]="busy" aria-label="Close"><i class="bi bi-x-lg"></i></button></div>
      <form class="modal-form" id="buy-form" (ngSubmit)="save()">
        <div class="form-grid">
          <div class="form-group"><label for="b-sup">Bought from *</label><input id="b-sup" type="text" name="sup" maxlength="150" [(ngModel)]="f.supplier" list="b-suppliers" autocomplete="off" /><datalist id="b-suppliers">@for (s of suppliers; track s) { <option [value]="s"></option> }</datalist></div>
          <div class="form-group"><label for="b-no">Bill number</label><input id="b-no" type="text" name="no" maxlength="50" [(ngModel)]="f.billNo" autocomplete="off" /></div>
          <div class="form-group"><label for="b-date">Date</label><app-date-input inputId="b-date" name="date" [(ngModel)]="f.date" [max]="o.today" /></div>
          <div class="form-group"><label>Bill (optional)</label><div class="bill"><label class="btn btn-sm btn-outline-primary mb-0"><i class="bi bi-paperclip"></i> {{ file ? 'Change' : 'Attach photo or PDF' }}<input type="file" hidden accept="image/jpeg,image/png,application/pdf" (change)="pick($any($event.target))" /></label>@if (file) { <span>{{ file.name }}</span> }</div></div>
        </div>
        <div class="section-title">What was bought</div>
        <app-store-lines [o]="o" [items]="items" [lines]="lines" [costs]="true" />
        @if (lines.length) { <div class="sum">All together <strong>{{ sum | money }}</strong></div> }
        <div class="form-grid">
          <div class="form-group"><label for="b-total">Total of the bill (₹)</label><input id="b-total" type="number" name="total" min="0" step="0.01" [(ngModel)]="f.total" [placeholder]="sum" /><div class="hint">Only when it is different: tax, transport or a discount.</div></div>
          <div class="form-group"><label for="b-note">Note (optional)</label><input id="b-note" type="text" name="note" maxlength="300" [(ngModel)]="f.note" autocomplete="off" /></div>
        </div>
        <label class="check"><input type="checkbox" name="exp" [(ngModel)]="f.expense" /> Paid now: add {{ f.total ?? sum | money }} to Expenses too</label>
        @if (f.expense) { <div class="form-grid"><div class="form-group"><label for="b-method">Paid by</label><select id="b-method" name="method" [(ngModel)]="f.method">@for (m of o.expenseMethods; track m) { <option>{{ m }}</option> }</select></div>
          @if (f.method !== 'Cash') { <div class="form-group"><label for="b-ref">{{ f.method === 'Cheque' ? 'Cheque number' : 'Reference (optional)' }}</label><input id="b-ref" type="text" name="ref" [maxlength]="f.method === 'Cheque' ? 6 : 100" [(ngModel)]="f.reference" autocomplete="off" /></div> }</div> }
      </form>
      @if (error) { <div class="alert alert-danger py-2 mx-4 mb-2" role="alert">{{ error }}</div> }
      <div class="modal-footer-row"><button class="btn btn-secondary" (click)="closed.emit(false)" [disabled]="busy">Cancel</button><button class="btn btn-primary" type="submit" form="buy-form" [disabled]="busy">@if (busy) { <span class="spinner-border spinner-border-sm me-1"></span> } Save</button></div>
    </div></div>
    <app-confirm-modal [show]="!!ask" title="Entered already?" [message]="ask" confirmText="Enter it again" cancelText="Don't enter it" (confirmed)="ask = ''; save(true)" (cancelled)="ask = ''" />`
})
export class StorePurchaseFormComponent implements OnInit {
  @Input({ required: true }) o!: StoreOverview;
  @Input({ required: true }) items!: StoreItem[];
  @Input() suppliers: string[] = [];
  @Output() closed = new EventEmitter<boolean>();
  private api = inject(StoreService);
  private toast = inject(ToastService);
  private cdr = inject(ChangeDetectorRef);
  f = { supplier: '', billNo: '', date: '', total: null as number | null, note: '', expense: false, method: 'Cash', reference: '' };
  lines: StockLine[] = [];
  file: File | null = null;
  ask = '';
  busy = false;
  error = '';

  ngOnInit(): void { this.f.date = this.o.today; }
  get sum(): number { return round2(this.lines.reduce((n, l) => n + (l.qty ?? 0) * (l.cost ?? 0), 0)); }
  pick(input: HTMLInputElement): void {
    const file = input.files?.[0] ?? null;
    input.value = '';
    if (file && file.size > 10 * 1024 * 1024) { this.error = 'The file must be 10 MB or smaller.'; return; }
    this.file = file; this.error = '';
  }
  save(confirm = false): void {
    const f = this.f;
    this.error = !f.supplier.trim() ? 'Enter who it was bought from.' : !f.date ? 'Choose the date.' : linesProblem(this.lines, true) || (f.expense && f.method === 'Cheque' && !validChequeNo(f.reference) ? CHEQUE_ERROR : '');
    if (this.error) return;
    this.busy = true;
    this.api.addPurchase({
      date: f.date, supplier: f.supplier.trim(), billNo: f.billNo.trim() || null, total: f.total, note: f.note.trim() || null, lines: this.lines.map(l => ({ sizeId: l.size.id, qty: l.qty!, cost: l.cost ?? 0 })),
      expense: f.expense, method: f.expense ? f.method : null, reference: f.expense && f.method !== 'Cash' ? f.reference.trim() || null : null, confirm
    }).subscribe({
      next: p => {
        const ok = () => { this.toast.success('School store', `The stock is added${p.voucherNo ? `. Expense ${p.voucherNo}` : ''}.`); this.closed.emit(true); };
        if (!this.file) { ok(); return; }
        // The stock is saved already: a file that fails is attached again from the list
        this.api.attachBill(p.id, this.file).subscribe({ next: ok, error: err => { this.toast.error('The stock is saved, the bill photo is not', `${err?.error?.message ?? 'Please try again.'} Attach it from the list.`); this.closed.emit(true); } });
      },
      error: err => {
        this.busy = false;
        const m = err?.error?.message ?? 'Could not save.';
        if (err?.error?.confirm) this.ask = m; else this.error = m;
        this.cdr.markForCheck();
      }
    });
  }
}
