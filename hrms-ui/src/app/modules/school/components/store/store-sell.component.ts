import { AfterViewInit, ChangeDetectorRef, Component, EventEmitter, Input, OnChanges, OnInit, Output, SimpleChanges, ViewChild, inject } from '@angular/core';
import { DatePipe } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { PersonHit } from '../../../../core/services/library.service';
import { StoreBuyer, StoreItem, StoreOverview, StoreSale, StoreSaleLine, StoreService, StoreSet, StoreSize, round2 } from '../../../../core/services/store.service';
import { ToastService } from '../../../../core/services/toast.service';
import { MoneyPipe } from '../../../../shared/pipes/money.pipe';
import { ScanBoxComponent } from '../library/scan-box.component';
import { CartLine, StoreCartComponent, cartAdd, cartProblem, cartRefresh, cartSend, cartTotal } from './store-cart.component';
import { StorePickComponent } from './store-pick.component';
import { StoreSaleComponent, openStoreReceipt } from './store-sale.component';

/** The counter: who, what, and how it is paid. */
@Component({
  selector: 'app-store-sell',
  standalone: true,
  imports: [DatePipe, FormsModule, MoneyPipe, ScanBoxComponent, StoreCartComponent, StorePickComponent, StoreSaleComponent],
  styleUrls: ['../../school-shared.scss'],
  styles: [`.desk { display: grid; grid-template-columns: repeat(auto-fit, minmax(340px, 1fr)); gap: 16px; align-items: start; }
    .side { background: #fff; border-radius: 14px; padding: 18px 20px; box-shadow: 0 1px 2px rgba(15, 23, 42, .05), 0 2px 8px rgba(15, 23, 42, .04); min-width: 0; } h6 { font-size: 13px; font-weight: 600; color: #374151; margin: 18px 0 8px; }
    .who { display: flex; align-items: flex-start; gap: 12px; margin-top: 16px; padding-top: 16px; border-top: 1px solid #eef2f7; h5 { margin: 0; font-size: 17px; font-weight: 700; } > div { flex: 1; min-width: 0; } }
    .sets { display: flex; gap: 8px; flex-wrap: wrap; align-items: center; select { padding: 7px 10px; border: 1.5px solid #d1d5db; border-radius: 8px; font-size: 13.5px; background: #fff; max-width: 100%; } }
    .row1 { display: flex; align-items: center; gap: 10px; padding: 8px 0; border-bottom: 1px solid #f1f5f9; font-size: 14px; &:last-child { border: 0; } .t { flex: 1; min-width: 0; } } .open { border: 0; background: none; padding: 0; font-weight: 600; color: var(--area, #2563eb); text-align: left; }
    .total { display: flex; justify-content: space-between; align-items: baseline; font-size: 16px; font-weight: 600; margin: 14px 0; strong { font-size: 24px; } } .quiet { color: #64748b; font-size: 13.5px; margin: 14px 0 0; }
    .how { display: grid; grid-template-columns: 1fr 1fr; gap: 8px; margin-bottom: 14px; button { border: 1.5px solid #cbd5e1; background: #fff; border-radius: 10px; padding: 10px; font-weight: 600; font-size: 14px; small { display: block; font-weight: 400; color: #64748b; } &.on { border-color: var(--area, #2563eb); background: var(--area-tint, #eff6ff); } &:disabled { opacity: .5; } } }
    .pay { display: flex; gap: 8px; margin-bottom: 8px; flex-wrap: wrap; select, input { padding: 9px 10px; border: 1.5px solid #d1d5db; border-radius: 8px; font-size: 14px; background: #fff; min-width: 0; } .amt { width: 110px; } .ref { flex: 1 1 130px; } } .lk { border: 0; background: none; padding: 0; color: var(--area, #2563eb); font-weight: 600; font-size: 13.5px; }
    .note { width: 100%; padding: 9px 12px; border: 1.5px solid #d1d5db; border-radius: 8px; font-size: 14px; margin: 6px 0 14px; } .done { background: #dcfce7; color: #14532d; border-radius: 12px; padding: 18px; h5 { font-weight: 700; margin: 0 0 4px; } .b { display: flex; gap: 8px; margin-top: 14px; flex-wrap: wrap; } }`],
  template: `
    <div class="desk">
      <section class="side">
        <app-scan-box #whoBox [people]="true" [search]="api.people" label="1. Child or staff" placeholder="Type a name or number, or scan the ID card" (picked)="pick($event)" (code)="scan($event)" />
        @if (buyer; as b) {
          <div class="who"><div><h5>{{ b.name }}</h5><div class="cell-sub">{{ b.detail }}</div></div><button class="btn btn-sm btn-outline-secondary" (click)="next()">Next person</button></div>
          @if (waiting.length) { <h6>Paid before, still to be given</h6>
            @for (w of waiting; track w.line.id) { <div class="row1"><span class="t">{{ w.line.name }}{{ w.line.waiting > 1 ? ' × ' + w.line.waiting : '' }}<div class="cell-sub">Bought on {{ w.sale.date | date: 'dd-MM-yyyy' }}</div></span>
              @if (canGive(w.line); as n) { <button class="btn btn-sm btn-primary" (click)="give(w.line, n)" [disabled]="busy">Give {{ n < w.line.waiting ? n : 'now' }}</button> } @else { <span class="tag warn">Out of stock</span> }</div> } }
        }
        @if (!done) {
          <h6>2. What</h6>
          @if (setButtons.length || otherSets.length) { <div class="sets mb-2">
            @for (s of setButtons; track s.id) { <button class="btn btn-sm btn-primary" (click)="addSet(s)"><i class="bi bi-collection"></i> {{ s.name }} · {{ setPrice(s) | money }}</button> }
            @if (otherSets.length) { <select [ngModel]="null" (ngModelChange)="addOther($event); other.selectedIndex = 0" #other aria-label="Add a set"><option [ngValue]="null">{{ setButtons.length ? 'Another set' : 'Add a set' }}</option>@for (s of otherSets; track s.id) { <option [ngValue]="s.id">{{ s.name }}</option> }</select> }</div> }
          <app-store-pick [items]="own" [categories]="o.categories" [branches]="buyer ? [] : o.branches" [sell]="true" (picked)="add($event.item, $event.size)" />
        }
      </section>

      <section class="side">
        @if (done; as d) {
          <div class="done" role="status"><h5>{{ d.total | money }} · {{ d.person }}</h5>
            <div>{{ d.invoice ? 'Added to the fees: invoice ' + d.invoice.invoiceNo + '. The parents are told.' : 'Paid. Sale ' + d.saleNo + '.' }}</div>
            @if (later(d); as n) { <div class="mt-1"><strong>{{ n }} still to be given.</strong></div> }
            <div class="b"><button class="btn btn-primary" (click)="next()">Next person</button><button class="btn btn-outline-primary bg-white" (click)="receipt(d, 'a5')"><i class="bi bi-printer"></i> Receipt</button><button class="btn btn-outline-primary bg-white" (click)="receipt(d, 'thermal')">Small receipt</button></div></div>
        } @else {
          <h6 class="mt-0">3. List and payment</h6>
          @if (cart.length) {
            <app-store-cart [lines]="cart" [canDiscount]="o.isAdmin" (changed)="error = ''" />
            <div class="total"><span>Total</span><strong>{{ total | money }}</strong></div>
            @if (total > 0) {
              <div class="how"><button type="button" [class.on]="!toFees" (click)="toFees = false" [attr.aria-pressed]="!toFees">Pay now<small>Receipt at once</small></button>
                <button type="button" [class.on]="toFees" (click)="toFees = true" [attr.aria-pressed]="toFees" [disabled]="buyer?.kind === 'staff'">Add to fees<small>{{ buyer?.kind === 'staff' ? 'Not for staff' : 'Parents pay with the fees' }}</small></button></div>
              @if (!toFees) {
                @for (p of pays; track p; let i = $index) { <div class="pay"><select [(ngModel)]="p.method" [attr.aria-label]="'Paid by ' + (i + 1)">@for (m of o.methods; track m) { <option>{{ m }}</option> }</select>
                  @if (pays.length > 1) { @if (i === 0) { <input class="amt" type="text" [value]="first | money" disabled aria-label="Amount 1" /> } @else { <input class="amt" type="number" min="0" step="0.01" [(ngModel)]="p.amount" placeholder="Amount" aria-label="Amount 2" /> } }
                  @if (p.method !== 'Cash') { <input class="ref" type="text" maxlength="100" [(ngModel)]="p.reference" placeholder="Reference (optional)" [attr.aria-label]="'Reference ' + (i + 1)" /> }</div> }
                <button type="button" class="lk mb-2" (click)="split()">{{ pays.length > 1 ? 'Paid in one way' : 'Paid in two ways' }}</button>
              }
            }
            <input class="note" type="text" maxlength="300" [(ngModel)]="note" placeholder="Note (optional)" aria-label="Note" autocomplete="off" />
            @if (error) { <div class="alert alert-danger py-2" role="alert">{{ error }}</div> }
            <button class="btn btn-primary w-100 py-2" (click)="save()" [disabled]="busy || !buyer">@if (busy) { <span class="spinner-border spinner-border-sm me-1"></span> } {{ !buyer ? 'Choose who it is for' : toFees && total > 0 ? 'Add ' + (total | money) + ' to the fees' : 'Paid ' + (total | money) }}</button>
          } @else { <p class="quiet mt-0">Press a size on the left to add it{{ sets.length ? ', or add a whole class set' : '' }}.</p> }
        }
        @if (buyer?.sales?.length) { <h6 class="mt-4">Bought before</h6>
          @for (s of buyer!.sales; track s.id) { <div class="row1"><span class="t"><button type="button" class="open" (click)="opened = s.id">{{ s.saleNo }}</button><div class="cell-sub">{{ s.date | date: 'dd-MM-yyyy' }} · {{ names(s) }}</div></span><strong>{{ s.total | money }}</strong></div> }
          <p class="quiet mt-2">Open a sale to return or exchange something.</p> }
      </section>
    </div>
    @if (opened !== null) { <app-store-sale [id]="opened" [items]="items" [o]="o" (closed)="saleClosed($event)" /> }`
})
export class StoreSellComponent implements OnInit, OnChanges, AfterViewInit {
  @Input({ required: true }) o!: StoreOverview;
  @Input({ required: true }) items!: StoreItem[];
  /** Something was sold or given: the stock and the numbers on top load again. */
  @Output() changed = new EventEmitter<void>();
  @ViewChild('whoBox') private whoBox!: ScanBoxComponent;
  readonly api = inject(StoreService);
  private toast = inject(ToastService);
  private cdr = inject(ChangeDetectorRef);
  sets: StoreSet[] = [];
  buyer: StoreBuyer | null = null;
  cart: CartLine[] = [];
  toFees = false;
  pays: { method: string; reference: string; amount: number | null }[] = [{ method: 'Cash', reference: '', amount: null }];
  note = '';
  done: StoreSale | null = null;
  opened: number | null = null;
  busy = false;
  error = '';
  /** The same for one list until it is saved, so pressing twice sells once. */
  private key = newKey();

  ngOnInit(): void { this.api.sets().subscribe({ next: s => { this.sets = s; this.cdr.markForCheck(); }, error: () => {} }); }
  ngOnChanges(c: SimpleChanges): void { if (c['items'] && !c['items'].firstChange) this.cart = cartRefresh(this.cart, this.items); }
  ngAfterViewInit(): void { setTimeout(() => this.whoBox.focus()); }

  /** A child buys in the store of their own branch; one sale is always from one branch. */
  private get branchId(): number | null | undefined { return this.buyer?.kind === 'child' ? this.buyer.branchId : this.cart[0]?.item.branchId; }
  get own(): StoreItem[] { const b = this.branchId; return b === undefined ? this.items : this.items.filter(i => i.branchId === b); }
  private get ownSets(): StoreSet[] { const b = this.branchId; return b === undefined ? this.sets : this.sets.filter(s => s.branchId === b); }
  get setButtons(): StoreSet[] { return this.ownSets.filter(s => this.buyer?.setIds.includes(s.id)); }
  get otherSets(): StoreSet[] { return this.ownSets.filter(s => !this.buyer?.setIds.includes(s.id)); }
  get total(): number { return cartTotal(this.cart); }
  get first(): number { return round2(this.total - (this.pays[1]?.amount ?? 0)); }
  get waiting(): { sale: StoreSale; line: StoreSaleLine }[] { return this.done ? [] : this.buyer!.sales.flatMap(sale => sale.lines.filter(l => l.waiting).map(line => ({ sale, line }))); }
  names(s: StoreSale): string { return s.lines.map(l => l.name).join(', '); }
  later(s: StoreSale): number { return s.lines.reduce((n, l) => n + l.waiting, 0); }
  canGive(l: StoreSaleLine): number { return Math.min(l.waiting, this.items.flatMap(i => i.sizes).find(s => s.id === l.sizeId)?.stock ?? 0); }

  pick(h: PersonHit): void { this.find({ kind: h.kind, id: h.id }); }
  scan(code: string): void { if (code) this.find({ code }, code); }
  private find(p: Parameters<StoreService['buyer']>[0], typed = ''): void {
    this.api.buyer(p).subscribe({
      next: b => {
        if (this.done) this.clear();
        this.buyer = b;
        if (b.kind === 'staff') this.toFees = false;
        else if (this.cart.some(l => l.item.branchId !== b.branchId)) { this.cart = []; this.toast.info('School store', `The list was from another branch. Choose from ${b.name}'s branch.`); }
        this.cdr.markForCheck();
      },
      error: err => { this.whoBox.fail(err?.error?.message ?? 'Nobody found.', typed); this.cdr.markForCheck(); }
    });
  }

  add(item: StoreItem, size: StoreSize): void { cartAdd(this.cart, item, size); this.error = ''; }
  setPrice(s: StoreSet): number { return cartTotal(this.setLines(s)); }
  private setLines(s: StoreSet): CartLine[] {
    return s.lines.flatMap(l => {
      const item = this.items.find(i => i.id === l.itemId && i.isActive && i.forSale), sizes = item?.sizes.filter(x => x.isActive) ?? [];
      return item && sizes.length ? [{ item, size: sizes.find(x => x.id === l.sizeId) ?? (sizes.length === 1 ? sizes[0] : null), qty: l.qty, later: false, price: null }] : [];
    });
  }
  addSet(s: StoreSet): void {
    const lines = this.setLines(s);
    for (const l of lines) cartAdd(this.cart, l.item, l.size, l.qty);
    this.error = '';
    if (lines.length < s.lines.length) this.toast.info(s.name, 'Something in this set isn\'t sold any more and was left out.');
  }
  addOther(id: number | null): void { const s = this.sets.find(x => x.id === id); if (s) this.addSet(s); }
  split(): void { this.pays = this.pays.length > 1 ? [this.pays[0]] : [this.pays[0], { method: this.pays[0].method === 'Cash' ? 'UPI' : 'Cash', reference: '', amount: null }]; }

  save(): void {
    if (this.busy || !this.buyer) return;
    const second = this.pays[1]?.amount ?? 0;
    this.error = cartProblem(this.cart) || (!this.toFees && this.pays.length > 1 && this.total > 0 && !(second > 0 && second < this.total) ? 'Enter how much was paid the second way.' : '');
    if (this.error) return;
    const money = this.toFees || this.total === 0 ? [] : this.pays.map((p, i) => ({ method: p.method, amount: i ? round2(p.amount!) : this.first, reference: p.method === 'Cash' ? null : p.reference.trim() || null }));
    this.busy = true;
    this.api.sell({ kind: this.buyer.kind, personId: this.buyer.id, lines: cartSend(this.cart), toFees: this.toFees && this.total > 0, money, total: this.total, note: this.note.trim() || null, key: this.key }).subscribe({
      next: s => { this.busy = false; this.done = s; this.reload(); this.changed.emit(); this.cdr.markForCheck(); },
      // The stock or a price may have changed: it is loaded again, the list stays
      error: err => { this.busy = false; this.error = err?.error?.message ?? 'Could not save. Check the internet and press again: it is never saved twice.'; if (err?.status === 400) this.changed.emit(); this.cdr.markForCheck(); }
    });
  }
  give(l: StoreSaleLine, n: number): void {
    this.busy = true;
    this.api.give(l.id, n).subscribe({
      next: () => { this.busy = false; this.toast.success('School store', `${l.name} is given to ${this.buyer?.name}.`); this.reload(); this.changed.emit(); this.cdr.markForCheck(); },
      error: err => { this.busy = false; this.toast.error('School store', err?.error?.message ?? 'Please try again.'); this.changed.emit(); this.cdr.markForCheck(); }
    });
  }
  receipt(s: StoreSale, format: 'a5' | 'thermal'): void { openStoreReceipt(this.api, this.toast, s, format); }
  saleClosed(changed: boolean): void { this.opened = null; if (changed) { this.reload(); this.changed.emit(); } }
  /** The person again, with what they bought now. */
  private reload(): void {
    const b = this.buyer;
    if (b) this.api.buyer({ kind: b.kind, id: b.id }).subscribe({ next: n => { if (this.buyer?.id === n.id && this.buyer.kind === n.kind) this.buyer = n; this.cdr.markForCheck(); }, error: () => {} });
  }
  private clear(): void { this.buyer = null; this.cart = []; this.done = null; this.toFees = false; this.pays = [{ method: 'Cash', reference: '', amount: null }]; this.note = ''; this.error = ''; this.key = newKey(); }
  next(): void { this.clear(); this.whoBox.focus(); }
}

function newKey(): string { return `${Date.now().toString(36)}-${Math.random().toString(36).slice(2, 12)}`; }
