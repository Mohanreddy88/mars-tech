import { ChangeDetectorRef, Component, EventEmitter, Input, OnInit, Output, inject } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { StoreItem, StoreOverview, StoreSale, StoreSaleLine, StoreService, StoreSize, round2 } from '../../../../core/services/store.service';
import { ToastService } from '../../../../core/services/toast.service';
import { MoneyPipe } from '../../../../shared/pipes/money.pipe';
import { CartLine, StoreCartComponent, cartAdd, cartProblem, cartSend, cartTotal } from './store-cart.component';
import { StorePickComponent } from './store-pick.component';

interface Back { line: StoreSaleLine; given: number; qty: number; notGiven: number; damaged: boolean; }

/** Things brought back, and what is taken instead; the difference is paid or given back. */
@Component({
  selector: 'app-store-return',
  standalone: true,
  imports: [FormsModule, MoneyPipe, StoreCartComponent, StorePickComponent],
  styleUrls: ['../../school-shared.scss'],
  styles: [`.bk { display: flex; align-items: center; gap: 8px 16px; flex-wrap: wrap; padding: 10px 0; border-bottom: 1px solid #f1f5f9; font-size: 14px; .t { flex: 1 1 200px; font-weight: 600; } label { display: inline-flex; gap: 7px; align-items: center; margin: 0; font-size: 13.5px; color: #475569; } input[type="number"] { width: 66px; padding: 6px 8px; border: 1.5px solid #cbd5e1; border-radius: 8px; } }
    .sum { margin-top: 16px; padding: 13px 16px; border-radius: 10px; background: #f1f5f9; font-size: 15px; display: flex; gap: 10px 16px; align-items: center; flex-wrap: wrap; strong { font-size: 17px; } select, input { padding: 8px 10px; border: 1.5px solid #cbd5e1; border-radius: 8px; font-size: 14px; background: #fff; } } .hint { font-size: 13px; color: #64748b; margin: 6px 0 0; } :host { --pick-height: 230px; }`],
  template: `
    <div class="modal-overlay"><div class="modal-box wide" role="dialog" aria-label="Return or exchange">
      <div class="modal-header-row"><h5>Return or exchange</h5><button class="btn-close-modal" (click)="closed.emit(null)" [disabled]="busy" aria-label="Close"><i class="bi bi-x-lg"></i></button></div>
      <div class="modal-form">
        @if (error) { <div class="alert alert-danger py-2">{{ error }}</div> }
        <div class="section-title mt-0">What comes back from {{ sale.person }}</div>
        @for (b of back; track b.line.id) {
          <div class="bk"><span class="t">{{ b.line.name }}<div class="cell-sub">{{ b.line.price | money }} each</div></span>
            @if (b.given) { <label>Brought back <input type="number" min="0" [max]="b.given" [(ngModel)]="b.qty" [attr.aria-label]="'Brought back: ' + b.line.name" /> of {{ b.given }}</label>
              @if (b.qty) { <label><input type="checkbox" [(ngModel)]="b.damaged" /> Damaged, can't be sold again</label> } }
            @if (b.line.waiting) { <label>Not given yet, not wanted <input type="number" min="0" [max]="b.line.waiting" [(ngModel)]="b.notGiven" [attr.aria-label]="'Not wanted: ' + b.line.name" /> of {{ b.line.waiting }}</label> }</div>
        }
        <div class="section-title mt-4">What is taken instead</div>
        @if (cart.length) { <app-store-cart [lines]="cart" [canDiscount]="o.isAdmin" /> }
        @if (picking) { <app-store-pick class="d-block mt-2" [items]="own" [categories]="o.categories" [sell]="true" (picked)="add($event.item, $event.size)" /> }
        @else { <button class="btn btn-sm btn-outline-primary mt-2" (click)="picking = true"><i class="bi bi-plus-lg"></i> Add something</button> }
        <div class="sum">
          @if (money < 0) { <span>Give back <strong>{{ -money | money }}</strong></span> } @else if (money > 0) { <span>To pay <strong>{{ money | money }}</strong></span> } @else { <span>{{ sale.invoice && difference ? 'No money at the store' : 'Nothing to pay or give back' }}</span> }
          @if (money) { <select [(ngModel)]="method" aria-label="Way of paying">@for (m of o.methods; track m) { <option>{{ m }}</option> }</select>@if (method !== 'Cash') { <input type="text" maxlength="100" [(ngModel)]="reference" placeholder="Reference (optional)" aria-label="Reference" /> } }
        </div>
        @if (sale.invoice && difference) { <p class="hint">This sale is on the fees: invoice {{ sale.invoice.invoiceNo }} changes from {{ sale.invoice.total | money }} to {{ sale.invoice.total + difference - money | money }}.{{ money ? ' It was paid already, so the difference is given back here.' : '' }}</p> }
        <div class="form-group mt-3 mb-0"><label for="r-why">Reason (optional)</label><input id="r-why" type="text" maxlength="300" [(ngModel)]="reason" placeholder="Wrong size" autocomplete="off" /></div>
      </div>
      <div class="modal-footer-row"><button class="btn btn-secondary" (click)="closed.emit(null)" [disabled]="busy">Cancel</button>
        <button class="btn btn-primary" (click)="save()" [disabled]="busy || !any">@if (busy) { <span class="spinner-border spinner-border-sm me-1"></span> } Save</button></div>
    </div></div>`
})
export class StoreReturnComponent implements OnInit {
  @Input({ required: true }) sale!: StoreSale;
  @Input({ required: true }) items!: StoreItem[];
  @Input({ required: true }) o!: StoreOverview;
  /** The sale as it is now, or null when nothing was saved. */
  @Output() closed = new EventEmitter<StoreSale | null>();
  private api = inject(StoreService);
  private toast = inject(ToastService);
  private cdr = inject(ChangeDetectorRef);
  back: Back[] = [];
  cart: CartLine[] = [];
  picking = false;
  method = 'Cash';
  reference = '';
  reason = '';
  busy = false;
  error = '';

  ngOnInit(): void { this.back = this.sale.lines.filter(l => l.qty > l.returned).map(l => ({ line: l, given: l.qty - l.returned - l.waiting, qty: 0, notGiven: 0, damaged: false })); }
  get own(): StoreItem[] { return this.items.filter(i => i.branchId === this.sale.branchId); }
  get any(): boolean { return this.back.some(b => b.qty > 0 || b.notGiven > 0); }
  /** What the sale changes by: + dearer, − cheaper. */
  get difference(): number { return round2(cartTotal(this.cart) - this.back.reduce((n, b) => n + ((b.qty || 0) + (b.notGiven || 0)) * b.line.price, 0)); }
  /** The money at the store: on the fees only what was paid too much. */
  get money(): number { const i = this.sale.invoice; return i ? round2(Math.min(0, i.total + this.difference - i.paid)) : this.difference; }
  add(item: StoreItem, size: StoreSize): void { cartAdd(this.cart, item, size); this.picking = false; }

  save(): void {
    const wrong = this.back.find(b => b.qty < 0 || b.qty > b.given || b.notGiven < 0 || b.notGiven > b.line.waiting || !Number.isInteger(b.qty ?? 0) || !Number.isInteger(b.notGiven ?? 0));
    this.error = wrong ? `Check how many of ${wrong.line.name}.` : cartProblem(this.cart);
    if (this.error) return;
    this.busy = true;
    this.api.takeBack(this.sale.id, {
      lines: this.back.filter(b => b.qty || b.notGiven).map(b => ({ lineId: b.line.id, qty: b.qty || 0, notGiven: b.notGiven || 0, damaged: b.damaged && b.qty > 0 })), newLines: cartSend(this.cart),
      difference: this.difference, method: this.money ? this.method : null, reference: this.money && this.method !== 'Cash' ? this.reference.trim() || null : null, reason: this.reason.trim() || null
    }).subscribe({
      next: r => { this.toast.success('School store', r.money < 0 ? 'Saved. Give the money back.' : 'Saved.'); this.closed.emit(r.sale); },
      error: err => { this.busy = false; this.error = err?.error?.message ?? 'Could not save.'; this.cdr.markForCheck(); }
    });
  }
}
