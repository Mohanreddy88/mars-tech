import { ChangeDetectorRef, Component, EventEmitter, Input, OnInit, Output, inject } from '@angular/core';
import { DatePipe } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { saveBlob } from '../../../../core/file-preview';
import { blobError } from '../../../../core/services/expenses.service';
import { StoreItem, StoreOverview, StorePurchase, StoreService } from '../../../../core/services/store.service';
import { ToastService } from '../../../../core/services/toast.service';
import { DateInputComponent } from '../../../../shared/components/date-input/date-input.component';
import { InputModalComponent } from '../../../../shared/components/input-modal/input-modal.component';
import { MoneyPipe } from '../../../../shared/pipes/money.pipe';
import { StorePurchaseFormComponent } from './store-purchase-form.component';

/** Stock in: the suppliers' bills. */
@Component({
  selector: 'app-store-purchases',
  standalone: true,
  imports: [DatePipe, FormsModule, DateInputComponent, InputModalComponent, MoneyPipe, StorePurchaseFormComponent],
  styleUrls: ['../../school-shared.scss'],
  styles: [`.list-search { position: relative; i { position: absolute; left: 12px; top: 50%; transform: translateY(-50%); color: #94a3b8; } input { width: 100%; padding: 8px 12px 8px 34px; border: 1.5px solid #d1d5db; border-radius: 8px; font-size: 14px; } }
    .dates { display: flex; align-items: center; gap: 8px; font-size: 14px; app-date-input { width: 160px; } } .right { margin-left: auto; } tr.off td { color: #94a3b8; } .foot { margin-top: 12px; font-size: 13.5px; color: #475569; }`],
  template: `
    <div class="filters-row">
      <div class="list-search"><i class="bi bi-search"></i><input type="search" [(ngModel)]="f.q" (ngModelChange)="soon()" placeholder="Supplier, bill number or item" aria-label="Search bills" /></div>
      <span class="dates"><app-date-input ariaLabel="From" [(ngModel)]="f.from" (ngModelChange)="load()" [max]="o.today" /> to <app-date-input ariaLabel="To" [(ngModel)]="f.to" (ngModelChange)="load()" [max]="o.today" /></span>
      <button class="btn btn-sm btn-primary right" (click)="adding = true" [disabled]="!items.length"><i class="bi bi-plus-lg"></i> Add stock</button>
    </div>
    @if (!d) { <div class="text-center py-5"><div class="spinner-border text-primary"></div></div> }
    @else if (!d.rows.length) { <div class="table-card empty-state"><i class="bi bi-box-seam"></i><h5>Nothing was bought in these dates</h5>@if (!items.length) { <p>Add the items first.</p> }</div> }
    @else {
      <div class="table-card"><table class="table align-middle mb-0"><thead><tr><th>Bought from</th><th>Things</th><th>Total</th><th>Bill</th><th></th></tr></thead>
        <tbody>@for (p of d.rows; track p.id) { <tr [class.off]="p.status === 'Cancelled'"><td><strong>{{ p.supplier }}</strong><div class="cell-sub">{{ p.date | date: 'dd-MM-yyyy' }}{{ p.billNo ? ' · bill ' + p.billNo : '' }} · {{ p.byName }}</div></td>
          <td>{{ things(p) }}@if (p.note) { <div class="cell-sub">{{ p.note }}</div> }</td>
          <td class="text-nowrap"><strong>{{ p.total | money }}</strong><div>@if (p.status === 'Cancelled') { <span class="tag bad" [title]="p.cancelReason ?? ''">Cancelled</span> } @else if (p.voucherNo) { <span class="tag ok">Expense {{ p.voucherNo }}</span> }</div></td>
          <td class="text-nowrap">@if (p.hasFile) { <button class="btn btn-sm btn-outline-primary" (click)="open(p)"><i class="bi bi-eye"></i> Open</button> } @else if (p.status === 'Active') { <label class="btn btn-sm btn-outline-secondary mb-0"><i class="bi bi-paperclip"></i> Attach<input type="file" hidden accept="image/jpeg,image/png,application/pdf" (change)="attach(p, $any($event.target))" /></label> }</td>
          <td class="actions-cell text-end">@if (o.isAdmin && p.status === 'Active') { <button class="btn btn-sm btn-outline-danger" (click)="cancelling = p" title="Cancel" [attr.aria-label]="'Cancel the bill of ' + p.supplier"><i class="bi bi-x-circle"></i></button> }</td></tr> }</tbody></table></div>
      <div class="foot">Total {{ d.total | money }}</div>
    }
    @if (adding) { <app-store-purchase-form [o]="o" [items]="items" [suppliers]="d?.suppliers ?? []" (closed)="added($event)" /> }
    <app-input-modal [show]="!!cancelling" title="Cancel this bill?" message="Only for a bill entered by mistake. The stock goes down again, and its expense is cancelled too. Why?" placeholder="Reason" [required]="true" confirmText="Cancel bill" cancelText="Keep it" (confirmed)="cancel($event)" (cancelled)="cancelling = null" />`
})
export class StorePurchasesComponent implements OnInit {
  @Input({ required: true }) o!: StoreOverview;
  @Input({ required: true }) items!: StoreItem[];
  @Output() changed = new EventEmitter<void>();
  private api = inject(StoreService);
  private toast = inject(ToastService);
  private cdr = inject(ChangeDetectorRef);
  f = { from: null as string | null, to: null as string | null, q: '' };
  d: { total: number; suppliers: string[]; rows: StorePurchase[] } | null = null;
  adding = false;
  cancelling: StorePurchase | null = null;
  private timer?: ReturnType<typeof setTimeout>;
  private failed = (err: { error?: { message?: string } }) => { this.toast.error('School store', err?.error?.message ?? 'Please try again.'); this.cdr.markForCheck(); };

  ngOnInit(): void { const [y, m] = this.o.today.split('-').map(Number); this.f.from = `${m >= 4 ? y : y - 1}-04-01`; this.f.to = this.o.today; this.load(); }   // this academic year
  soon(): void { clearTimeout(this.timer); this.timer = setTimeout(() => this.load(), 250); }
  load(): void { const asked = JSON.stringify(this.f); this.api.purchases(this.f).subscribe({ next: d => { if (asked === JSON.stringify(this.f)) { this.d = d; this.cdr.markForCheck(); } }, error: this.failed }); }
  things(p: StorePurchase): string { const n = p.lines.map(l => `${l.name} × ${l.qty}`); return n.slice(0, 4).join(', ') + (n.length > 4 ? ` and ${n.length - 4} more` : ''); }
  added(saved: boolean): void { this.adding = false; if (saved) { this.load(); this.changed.emit(); } }
  open(p: StorePurchase): void { this.api.bill(p.id).subscribe({ next: b => saveBlob(b, `Bill-${p.supplier}.${b.type === 'application/pdf' ? 'pdf' : b.type === 'image/png' ? 'png' : 'jpg'}`), error: async err => this.toast.error('Bill', await blobError(err, 'Could not open the bill.')) }); }
  attach(p: StorePurchase, input: HTMLInputElement): void {
    const file = input.files?.[0];
    input.value = '';
    if (file) this.api.attachBill(p.id, file).subscribe({ next: () => { this.toast.success('School store', 'The bill is attached.'); this.load(); }, error: this.failed });
  }
  cancel(reason: string): void {
    const p = this.cancelling!;
    this.cancelling = null;
    this.api.cancelPurchase(p.id, reason).subscribe({ next: () => { this.toast.success('School store', 'The bill is cancelled.'); this.load(); this.changed.emit(); }, error: this.failed });
  }
}
