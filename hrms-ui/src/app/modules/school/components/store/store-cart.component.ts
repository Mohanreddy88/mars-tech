import { Component, EventEmitter, Input, OnChanges, Output } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { StoreItem, StoreLineSend, StoreSize, round2 } from '../../../../core/services/store.service';
import { MoneyPipe } from '../../../../shared/pipes/money.pipe';

/** One thing on the counter. `size` is null until it is chosen (a class set doesn't know the child's size). */
export interface CartLine { item: StoreItem; size: StoreSize | null; qty: number; /** All of it is given another day. */ later: boolean; /** A lower price (admins). */ price: number | null; }

export function cartPrice(l: CartLine): number { return l.price ?? l.size?.price ?? l.item.price; }
export function cartTotal(lines: CartLine[]): number { return round2(lines.reduce((sum, l) => sum + (l.qty || 0) * cartPrice(l), 0)); }
/** How many are given later: all if chosen so, else what is more than on the shelf. */
export function cartWaiting(l: CartLine): number { return l.later ? l.qty : Math.max(0, l.qty - (l.size?.stock ?? l.qty)); }
export function cartSend(lines: CartLine[]): StoreLineSend[] {
  return lines.map(l => ({ sizeId: l.size!.id, qty: l.qty, waiting: cartWaiting(l), price: l.price !== null && l.price !== l.size!.price ? l.price : null }));
}
/** What is still wrong with the list, in words. */
export function cartProblem(lines: CartLine[]): string {
  const noSize = lines.find(l => !l.size);
  if (noSize) return `Choose the size of ${noSize.item.name}.`;
  const qty = lines.find(l => !Number.isInteger(l.qty) || l.qty < 1);
  if (qty) return `Check how many of ${qty.item.name}.`;
  const price = lines.find(l => l.price !== null && (l.price < 0 || l.price > l.size!.price));
  return price ? `The price of ${price.item.name} can only be lowered.` : '';
}
/** Adds one thing; the same size again counts up. */
export function cartAdd(lines: CartLine[], item: StoreItem, size: StoreSize | null, qty = 1): void {
  const same = size && lines.find(l => l.size?.id === size.id);
  if (same) same.qty += qty; else lines.push({ item, size, qty, later: false, price: null });
}
/** After the store was loaded again: the same things with their new stock and price. */
export function cartRefresh(lines: CartLine[], items: StoreItem[]): CartLine[] {
  return lines.flatMap(l => { const item = items.find(i => i.id === l.item.id); return item ? [{ ...l, item, size: item.sizes.find(s => s.id === l.size?.id) ?? null }] : []; });
}

/** The things chosen: size, how many, given now or later, price. */
@Component({
  selector: 'app-store-cart',
  standalone: true,
  imports: [FormsModule, MoneyPipe],
  styleUrls: ['../../school-shared.scss'],
  styles: [`.ln { padding: 10px 0; border-bottom: 1px solid #f1f5f9; display: grid; grid-template-columns: 1fr auto auto auto; gap: 4px 12px; align-items: center; font-size: 14px; } .nm { min-width: 0; font-weight: 600; } .sum { min-width: 84px; text-align: right; font-weight: 700; }
    .q { display: inline-flex; border: 1.5px solid #cbd5e1; border-radius: 9px; overflow: hidden; button { width: 32px; border: 0; background: #f8fafc; font-size: 17px; line-height: 1; color: #334155; &:hover { background: #e2e8f0; } } input { width: 44px; border: 0; text-align: center; font-size: 14px; padding: 6px 0; -moz-appearance: textfield; &::-webkit-inner-spin-button { display: none; } &:focus { outline: none; background: #f1f5f9; } } }
    .x { border: 0; background: none; color: #94a3b8; font-size: 16px; padding: 4px; &:hover { color: #b91c1c; } } .more { grid-column: 1 / -1; display: flex; gap: 8px 12px; align-items: center; flex-wrap: wrap; font-size: 13px; color: #64748b; }
    select, .pr { padding: 5px 8px; border: 1.5px solid #cbd5e1; border-radius: 8px; font-size: 13px; background: #fff; &.need { border-color: #dc2626; } } .pr { width: 92px; } .lk { border: 0; background: none; padding: 0; color: var(--area, #2563eb); font-weight: 600; font-size: 13px; }`],
  template: `
    @for (l of lines; track l) {
      <div class="ln"><div class="nm">{{ l.item.name }}</div>
        <span class="q"><button type="button" (click)="step(l, -1)" [disabled]="l.qty <= 1" aria-label="One less">−</button><input type="number" min="1" [(ngModel)]="l.qty" (ngModelChange)="changed.emit()" [attr.aria-label]="'How many ' + l.item.name" /><button type="button" (click)="step(l, 1)" aria-label="One more">+</button></span>
        <span class="sum">{{ (l.qty || 0) * price(l) | money }}</span><button type="button" class="x" (click)="remove(l)" [attr.aria-label]="'Take off ' + l.item.name"><i class="bi bi-x-lg"></i></button>
        <div class="more">
          @if (sizes(l).length > 1) { <select [ngModel]="l.size?.id ?? null" (ngModelChange)="setSize(l, $event)" [class.need]="!l.size" [attr.aria-label]="'Size of ' + l.item.name"><option [ngValue]="null" disabled>Choose size</option>@for (s of sizes(l); track s.id) { <option [ngValue]="s.id">{{ s.size }} ({{ s.stock ? s.stock + ' left' : 'none left' }})</option> }</select> }
          @if (editing === l) { <span>₹ <input class="pr" type="number" min="0" [max]="l.size?.price ?? l.item.price" step="0.01" [ngModel]="price(l)" (ngModelChange)="setPrice(l, $event)" [attr.aria-label]="'Price of ' + l.item.name" /> instead of {{ full(l) | money }}</span> <button type="button" class="lk" (click)="editing = null">Done</button> }
          @else { <span>{{ price(l) | money }} each@if (price(l) !== full(l)) { <s class="ms-1">{{ full(l) | money }}</s> }</span>@if (canDiscount) { <button type="button" class="lk" (click)="editing = l">Lower the price</button> } }
          @if (l.size) { @if (waiting(l); as w) { <span class="tag warn">{{ w === l.qty ? 'To be given later' : w + ' to be given later' }}</span> }
            @if (l.later) { @if (l.size.stock) { <button type="button" class="lk" (click)="l.later = false; changed.emit()">Give now</button> } } @else if (l.size.stock) { <button type="button" class="lk" (click)="l.later = true; changed.emit()">Give later</button> } }
        </div></div>
    }`
})
export class StoreCartComponent implements OnChanges {
  @Input({ required: true }) lines!: CartLine[];
  @Input() canDiscount = false;
  @Output() changed = new EventEmitter<void>();
  editing: CartLine | null = null;
  readonly price = cartPrice;
  readonly waiting = cartWaiting;

  ngOnChanges(): void { this.editing = null; }
  sizes(l: CartLine): StoreSize[] { return l.item.sizes.filter(s => s.isActive); }
  full(l: CartLine): number { return l.size?.price ?? l.item.price; }
  step(l: CartLine, by: number): void { l.qty = Math.max(1, (l.qty || 0) + by); this.changed.emit(); }
  setSize(l: CartLine, id: number): void {
    const size = l.item.sizes.find(s => s.id === id)!, same = this.lines.find(x => x !== l && x.size?.id === id);
    if (same) { same.qty += l.qty; this.remove(l); return; }
    l.size = size; l.price = null; this.changed.emit();
  }
  setPrice(l: CartLine, v: number | null): void { l.price = v === null || v === this.full(l) ? null : round2(Number(v)); this.changed.emit(); }
  remove(l: CartLine): void { this.lines.splice(this.lines.indexOf(l), 1); if (this.editing === l) this.editing = null; this.changed.emit(); }
}
