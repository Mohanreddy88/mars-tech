import { Component, Input } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { StoreItem, StoreOverview, StoreSize, sizeName } from '../../../../core/services/store.service';
import { StorePickComponent } from './store-pick.component';

export interface StockLine { item: StoreItem; size: StoreSize; qty: number | null; cost: number | null; }

/** A list of things with how many (and, for a bill, what one cost); all from one branch. */
@Component({
  selector: 'app-store-lines',
  standalone: true,
  imports: [FormsModule, StorePickComponent],
  styleUrls: ['../../school-shared.scss'],
  styles: [`:host { display: block; --pick-height: 230px; } .ln { display: flex; gap: 10px; align-items: center; padding: 7px 0; border-bottom: 1px solid #f1f5f9; font-size: 14px; .t { flex: 1; min-width: 0; font-weight: 600; } label { display: inline-flex; align-items: center; gap: 6px; font-size: 13px; color: #64748b; margin: 0; } input { width: 78px; padding: 7px 9px; border: 1.5px solid #cbd5e1; border-radius: 8px; font-size: 14px; &.c { width: 96px; } } } .x { border: 0; background: none; color: #94a3b8; } app-store-pick { display: block; margin-top: 12px; }`],
  template: `
    @for (l of lines; track l; let i = $index) { <div class="ln"><span class="t">{{ name(l.item, l.size) }}<span class="cell-sub d-block">{{ l.size.stock }} in stock</span></span>
      <label>How many <input type="number" min="1" [(ngModel)]="l.qty" [ngModelOptions]="{ standalone: true }" [attr.aria-label]="'How many ' + name(l.item, l.size)" /></label>
      @if (costs) { <label>Cost of one ₹ <input class="c" type="number" min="0" step="0.01" [(ngModel)]="l.cost" [ngModelOptions]="{ standalone: true }" [attr.aria-label]="'Cost of one ' + name(l.item, l.size)" /></label> }
      <button type="button" class="x" (click)="lines.splice(i, 1)" [attr.aria-label]="'Take off ' + name(l.item, l.size)"><i class="bi bi-x-lg"></i></button></div> }
    <app-store-pick [items]="own" [categories]="o.categories" [branches]="lines.length ? [] : o.branches" [taking]="!costs" (picked)="add($event.item, $event.size)" />`
})
export class StoreLinesComponent {
  @Input({ required: true }) o!: StoreOverview;
  @Input({ required: true }) items!: StoreItem[];
  @Input({ required: true }) lines!: StockLine[];
  @Input() costs = false;
  readonly name = sizeName;
  get own(): StoreItem[] { return this.lines.length ? this.items.filter(i => i.branchId === this.lines[0].item.branchId) : this.items; }
  add(item: StoreItem, size: StoreSize): void {
    const same = this.lines.find(l => l.size.id === size.id);
    if (same) same.qty = (same.qty ?? 0) + 1; else this.lines.push({ item, size, qty: 1, cost: size.cost === null ? null : Math.round(size.cost * 100) / 100 });
  }
}
/** What is wrong with the list, in words. */
export function linesProblem(lines: StockLine[], costs: boolean): string {
  if (!lines.length) return 'Add the things.';
  const bad = lines.find(l => !Number.isInteger(l.qty) || l.qty! < 1);
  if (bad) return `Check how many of ${sizeName(bad.item, bad.size)}.`;
  const cost = costs && lines.find(l => (l.cost ?? 0) < 0);
  return cost ? `Check the cost of ${sizeName(cost.item, cost.size)}.` : '';
}
