import { ChangeDetectorRef, Component, EventEmitter, Input, OnInit, Output, inject } from '@angular/core';
import { DatePipe } from '@angular/common';
import { saveBlob } from '../../../../core/file-preview';
import { blobError } from '../../../../core/services/expenses.service';
import { StoreItem, StoreOverview, StoreSale, StoreService } from '../../../../core/services/store.service';
import { ToastService } from '../../../../core/services/toast.service';
import { InputModalComponent } from '../../../../shared/components/input-modal/input-modal.component';
import { MoneyPipe } from '../../../../shared/pipes/money.pipe';
import { StoreReturnComponent } from './store-return.component';

/** One sale: the things, the money, what came back; receipt, return or exchange, cancel. */
@Component({
  selector: 'app-store-sale',
  standalone: true,
  imports: [DatePipe, InputModalComponent, MoneyPipe, StoreReturnComponent],
  styleUrls: ['../../school-shared.scss'],
  styles: [`.meta { font-size: 14px; margin-bottom: 14px; } table { font-size: 14px; } td.r, th.r { text-align: right; } h6 { font-size: 14px; font-weight: 700; margin: 18px 0 6px; } .off { background: #fee2e2; color: #991b1b; border-radius: 10px; padding: 10px 14px; font-size: 14px; margin-bottom: 12px; } .left { margin-right: auto; }`],
  template: `
    <div class="modal-overlay"><div class="modal-box wide" role="dialog" aria-label="Sale">
      <div class="modal-header-row"><h5>{{ s ? s.saleNo : 'Sale' }}</h5><button class="btn-close-modal" (click)="closed.emit(changed)" [disabled]="busy" aria-label="Close"><i class="bi bi-x-lg"></i></button></div>
      <div class="modal-form">
        @if (error) { <div class="alert alert-danger py-2">{{ error }}</div> }
        @if (s; as s) {
          @if (s.status === 'Cancelled') { <div class="off"><strong>Cancelled</strong> by {{ s.cancelledByName }}: {{ s.cancelReason }}</div> }
          <div class="meta"><strong>{{ s.person }}</strong> · {{ s.className || (s.kind === 'staff' ? 'Staff' : 'No class') }}<div class="cell-sub">{{ s.date | date: 'dd-MM-yyyy' }}, sold by {{ s.byName }}{{ s.note ? ' · ' + s.note : '' }}</div></div>
          <div class="scroll"><table class="table align-middle mb-0"><thead><tr><th>Item</th><th class="r">Price</th><th class="r">How many</th><th class="r">Amount</th></tr></thead><tbody>
            @for (l of s.lines; track l.id) { <tr><td>{{ l.name }}@if (l.date !== s.date) { <div class="cell-sub">Taken on {{ l.date | date: 'dd-MM-yyyy' }}</div> }<div>@if (l.waiting) { <span class="tag warn">{{ l.waiting }} to be given</span> }@if (l.returned) { <span class="tag muted">{{ l.returned }} returned</span> }</div></td>
              <td class="r">@if (l.fullPrice) { <s class="cell-sub">{{ l.fullPrice | money }}</s> } {{ l.price | money }}</td><td class="r">{{ l.qty }}</td><td class="r">{{ l.qty * l.price | money }}</td></tr> }
            @for (r of s.returns; track r.id) { <tr><td>Returned: {{ r.name }}<div class="cell-sub">{{ r.date | date: 'dd-MM-yyyy' }}, {{ r.byName }}</div></td><td></td><td class="r">−{{ r.qty }}</td><td class="r">−{{ r.amount | money }}</td></tr> }
            <tr><td colspan="3"><strong>Total</strong></td><td class="r"><strong>{{ s.total | money }}</strong></td></tr></tbody></table></div>
          @if (s.invoice; as i) { <h6>Added to the fees</h6><div class="meta mb-0">Invoice {{ i.invoiceNo }}: {{ i.total | money }}. @if (i.status === 'Void') { <span class="tag muted">Cancelled</span> } @else if (i.balance > 0) { <span class="tag warn">{{ i.balance | money }} not paid yet</span> } @else { <span class="tag ok">Paid</span> }</div> }
          @if (s.payments.length) { <h6>Money at the store</h6>
            <table class="table mb-0"><tbody>@for (p of s.payments; track p.id) { <tr><td>{{ p.date | date: 'dd-MM-yyyy' }}</td><td>{{ p.amount < 0 ? 'Given back' : 'Paid' }} by {{ p.method }}{{ p.reference ? ' (' + p.reference + ')' : '' }}<div class="cell-sub">{{ p.byName }}</div></td><td class="r">{{ p.amount < 0 ? '−' : '' }}{{ (p.amount < 0 ? -p.amount : p.amount) | money }}</td></tr> }</tbody></table> }
        } @else if (!error) { <div class="text-center py-4"><div class="spinner-border text-primary"></div></div> }
      </div>
      <div class="modal-footer-row">
        @if (s?.status === 'Active') {
          @if (o.isAdmin) { <button class="btn btn-outline-danger left" (click)="cancelling = true" [disabled]="busy">Cancel sale</button> }
          <button class="btn btn-outline-primary" (click)="receipt('thermal')" [disabled]="busy">Small receipt</button><button class="btn btn-outline-primary" (click)="receipt('a5')" [disabled]="busy"><i class="bi bi-printer"></i> Receipt</button>
          @if (canReturn) { <button class="btn btn-primary" (click)="returning = true" [disabled]="busy">Return or exchange</button> }
        } @else { <button class="btn btn-secondary" (click)="closed.emit(changed)">Close</button> }
      </div>
    </div></div>
    @if (returning && s) { <app-store-return [sale]="s" [items]="items" [o]="o" (closed)="returned($event)" /> }
    <app-input-modal [show]="cancelling" title="Cancel this sale?" message="Only for a sale entered by mistake. The things go back on the shelf and the money leaves the day book. Why is it cancelled?" placeholder="Reason" [required]="true" confirmText="Cancel sale" cancelText="Keep it" (confirmed)="cancel($event)" (cancelled)="cancelling = false" />`
})
export class StoreSaleComponent implements OnInit {
  @Input({ required: true }) id!: number;
  @Input({ required: true }) items!: StoreItem[];
  @Input({ required: true }) o!: StoreOverview;
  /** true = something changed. */
  @Output() closed = new EventEmitter<boolean>();
  private api = inject(StoreService);
  private toast = inject(ToastService);
  private cdr = inject(ChangeDetectorRef);
  s: StoreSale | null = null;
  returning = false;
  cancelling = false;
  changed = false;
  busy = false;
  error = '';

  get canReturn(): boolean { return this.s!.lines.some(l => l.qty > l.returned); }
  ngOnInit(): void { this.api.sale(this.id).subscribe({ next: s => { this.s = s; this.cdr.markForCheck(); }, error: err => { this.error = err?.error?.message ?? 'Could not open the sale.'; this.cdr.markForCheck(); } }); }

  receipt(format: 'a5' | 'thermal'): void { openStoreReceipt(this.api, this.toast, this.s!, format); }
  returned(s: StoreSale | null): void { this.returning = false; if (s) { this.s = s; this.changed = true; } }
  cancel(reason: string): void {
    this.cancelling = false; this.busy = true; this.error = '';
    this.api.cancelSale(this.id, reason).subscribe({
      next: s => { this.s = s; this.busy = false; this.changed = true; this.toast.success('School store', `${s.saleNo} is cancelled.`); this.cdr.markForCheck(); },
      error: err => { this.busy = false; this.error = err?.error?.message ?? 'Could not cancel.'; this.cdr.markForCheck(); }
    });
  }
}

/** Opens a receipt in the preview window. */
export function openStoreReceipt(api: StoreService, toast: ToastService, s: Pick<StoreSale, 'id' | 'saleNo'>, format: 'a5' | 'thermal' = 'a5'): void {
  api.receipt(s.id, format).subscribe({ next: b => saveBlob(b, `Store-${s.saleNo}.pdf`), error: async err => toast.error('Receipt', await blobError(err, 'Could not make the receipt.')) });
}
