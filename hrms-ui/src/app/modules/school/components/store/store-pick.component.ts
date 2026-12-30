import { Component, EventEmitter, Input, Output } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { NamedId } from '../../../../core/services/expenses.service';
import { StoreItem, StoreSize } from '../../../../core/services/store.service';
import { MoneyPipe } from '../../../../shared/pipes/money.pipe';

export interface Picked { item: StoreItem; size: StoreSize; }

/** The things of the store to press on: search, category, and one button per size with what is on the shelf. */
@Component({
  selector: 'app-store-pick',
  standalone: true,
  imports: [FormsModule, MoneyPipe],
  styleUrls: ['../../school-shared.scss'],
  styles: [`.top { display: flex; gap: 8px; margin-bottom: 8px; flex-wrap: wrap; .find { position: relative; flex: 1 1 180px; i { position: absolute; left: 12px; top: 50%; transform: translateY(-50%); color: #94a3b8; } input { width: 100%; padding: 9px 12px 9px 34px; } }
      input, select { border: 1.5px solid #d1d5db; border-radius: 8px; font-size: 14px; background: #fff; } select { padding: 8px 10px; } }
    .list { max-height: var(--pick-height, 420px); overflow-y: auto; border: 1px solid #e5e7eb; border-radius: 10px; }
    .it { padding: 9px 12px; border-bottom: 1px solid #f1f5f9; &:last-child { border: 0; } .n { display: flex; justify-content: space-between; gap: 10px; font-size: 14px; font-weight: 600; } .sizes { display: flex; flex-wrap: wrap; gap: 6px; margin-top: 6px; } }
    .sz { border: 1.5px solid #cbd5e1; background: #fff; border-radius: 8px; padding: 5px 11px; font-size: 13px; line-height: 1.3; cursor: pointer; b { font-weight: 700; } small { color: #64748b; margin-left: 5px; } &:hover, &:focus-visible { border-color: var(--area, #2563eb); background: var(--area-tint, #eff6ff); outline: none; } &.none { border-style: dashed; small { color: #b45309; } } &:disabled { opacity: .5; cursor: default; } }
    .quiet { color: #64748b; font-size: 13.5px; padding: 16px; margin: 0; text-align: center; }`],
  template: `
    <div class="top"><div class="find"><i class="bi bi-search"></i><input type="search" [(ngModel)]="q" [ngModelOptions]="{ standalone: true }" placeholder="Search the store" aria-label="Search the store" /></div>
      <select [(ngModel)]="category" [ngModelOptions]="{ standalone: true }" aria-label="Category"><option value="">All</option>@for (c of categories; track c) { <option>{{ c }}</option> }</select></div>
    <div class="list">
      @for (i of found.slice(0, most); track i.id) {
        <div class="it"><div class="n"><span>{{ i.name }}@if (branches.length && i.branchId !== null) { <span class="cell-sub"> · {{ branch(i) }}</span> }</span>@if (sell && onePrice(i)) { <span>{{ i.price | money }}</span> }</div>
          <div class="sizes">@for (s of active(i); track s.id) {
            <button type="button" class="sz" [class.none]="!s.stock" [disabled]="taking && !s.stock" (click)="picked.emit({ item: i, size: s })"><b>{{ s.size || 'Add' }}</b> <small>{{ s.stock ? s.stock + ' left' : 'none left' }}@if (sell && !onePrice(i)) { · {{ s.price | money }} }</small></button> }</div></div>
      } @empty { <p class="quiet">{{ items.length ? 'Nothing found.' : 'No items in the store yet.' }}</p> }
      @if (found.length > most) { <p class="quiet">{{ found.length - most }} more. Type a name to find them.</p> }
    </div>`
})
export class StorePickComponent {
  @Input({ required: true }) items!: StoreItem[];
  @Input({ required: true }) categories!: string[];
  @Input() branches: NamedId[] = [];
  /** For selling: prices are shown, and only what is for sale. */
  @Input() sell = false;
  /** Taking off the shelf: what is out of stock can't be chosen. */
  @Input() taking = false;
  @Output() picked = new EventEmitter<Picked>();
  readonly most = 60;
  q = '';
  category = '';

  get found(): StoreItem[] {
    const words = this.q.toLowerCase().split(/\s+/).filter(Boolean);
    return this.items.filter(i => i.isActive && (!this.sell || i.forSale) && (!this.category || i.category === this.category) && words.every(w => `${i.name} ${i.category} ${i.sizes.map(s => s.size).join(' ')}`.toLowerCase().includes(w)));
  }
  active(i: StoreItem): StoreSize[] { return i.sizes.filter(s => s.isActive); }
  onePrice(i: StoreItem): boolean { return this.active(i).every(s => s.price === i.price); }
  branch(i: StoreItem): string { return this.branches.find(b => b.id === i.branchId)?.name ?? ''; }
}
