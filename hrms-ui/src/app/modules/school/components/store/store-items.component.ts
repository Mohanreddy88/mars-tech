import { ChangeDetectorRef, Component, EventEmitter, Input, Output, inject } from '@angular/core';
import { DatePipe } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { map } from 'rxjs';
import { StoreImportPreview, StoreItem, StoreMove, StoreOverview, StoreService } from '../../../../core/services/store.service';
import { ToastService } from '../../../../core/services/toast.service';
import { MoneyPipe } from '../../../../shared/pipes/money.pipe';
import { SheetImportComponent, SheetKind } from '../sheet-import.component';
import { StoreItemFormComponent } from './store-item-form.component';

/** Why the stock changed, in words. */
export const MOVE_WORDS: Record<StoreMove['kind'], string> = { Opening: 'First stock', In: 'Stock in', Sold: 'Sold', Return: 'Returned', Used: 'Used by the school', Damaged: 'Damaged', Missing: 'Missing', Count: 'Stock count', Cancelled: 'Cancelled' };

/** All items with price and stock. Admins add, change and import; everyone in the store sees the history. */
@Component({
  selector: 'app-store-items',
  standalone: true,
  imports: [DatePipe, FormsModule, SheetImportComponent, StoreItemFormComponent],
  styleUrls: ['../../school-shared.scss'],
  styles: [`.list-search { position: relative; i { position: absolute; left: 12px; top: 50%; transform: translateY(-50%); color: #94a3b8; } input { width: 100%; padding: 8px 12px 8px 34px; border: 1.5px solid #d1d5db; border-radius: 8px; font-size: 14px; } }
    .right { display: inline-flex; gap: 8px; margin-left: auto; flex-wrap: wrap; } .st { display: inline-block; border: 1px solid #e2e8f0; border-radius: 8px; padding: 2px 9px; font-size: 13px; margin: 2px 5px 2px 0; b { font-weight: 700; } &.low { background: #fef3c7; border-color: #fcd34d; color: #92400e; } &.off { opacity: .5; text-decoration: line-through; } } tr.off td { color: #94a3b8; }`],
  template: `
    <div class="filters-row">
      <div class="list-search"><i class="bi bi-search"></i><input type="search" [(ngModel)]="q" placeholder="Search items" aria-label="Search items" /></div>
      <select [(ngModel)]="category" aria-label="Category"><option value="">All categories</option>@for (c of o.categories; track c) { <option>{{ c }}</option> }</select>
      <select [(ngModel)]="show" aria-label="Show"><option value="all">In use</option><option value="low">Low stock</option><option value="off">Switched off</option></select>
      @if (o.isAdmin) { <span class="right"><button class="btn btn-sm btn-outline-primary" (click)="importing = true"><i class="bi bi-file-earmark-arrow-up"></i> Import from Excel</button><button class="btn btn-sm btn-primary" (click)="edit(null)"><i class="bi bi-plus-lg"></i> Add item</button></span> }
    </div>
    @if (!found.length) { <div class="table-card empty-state"><i class="bi bi-bag"></i><h5>{{ items.length ? (show === 'low' ? 'Nothing is low' : 'No item found') : 'No items yet' }}</h5>@if (!items.length) { <p>{{ o.isAdmin ? 'Add the items one by one, or import your list from Excel.' : 'The office adds the items.' }}</p> }</div> }
    @else {
      <div class="table-card"><table class="table align-middle mb-0"><thead><tr><th>Item</th><th>Price</th><th>In stock</th><th></th></tr></thead>
        <tbody>@for (i of found; track i.id) { <tr [class.off]="!i.isActive"><td><strong>{{ i.name }}</strong><div class="cell-sub">{{ i.category }}{{ o.branches.length ? ' · ' + branch(i.branchId) : '' }}</div></td>
          <td class="text-nowrap">{{ i.forSale ? price(i) : 'Own use' }}</td>
          <td>@for (s of i.sizes; track s.id) { <span class="st" [class.low]="s.low && s.isActive" [class.off]="!s.isActive">{{ s.size ? s.size + ': ' : '' }}<b>{{ s.stock }}</b>{{ s.waiting ? ', ' + s.waiting + ' to give' : '' }}</span> }</td>
          <td class="actions-cell text-end"><button class="btn btn-sm btn-outline-secondary" (click)="openHistory(i)" title="Stock history" [attr.aria-label]="'Stock history of ' + i.name"><i class="bi bi-clock-history"></i></button>
            @if (o.isAdmin) { <button class="btn btn-sm btn-outline-primary ms-1" (click)="edit(i)" title="Change" [attr.aria-label]="'Change ' + i.name"><i class="bi bi-pencil"></i></button> }</td></tr> }</tbody></table></div>
    }
    @if (editing) { <app-store-item-form [o]="o" [item]="edited" (closed)="editing = false; $event && changed.emit()" /> }
    @if (importing) { <app-sheet-import [kind]="kind" [branches]="o.branches" (closed)="importing = false; $event && changed.emit()" /> }
    @if (history; as h) {
      <div class="modal-overlay"><div class="modal-box wide" role="dialog" aria-label="Stock history">
        <div class="modal-header-row"><h5>Stock history: {{ h.item.name }}</h5><button class="btn-close-modal" (click)="history = null" aria-label="Close"><i class="bi bi-x-lg"></i></button></div>
        <div class="modal-form">@if (!h.rows) { <div class="text-center py-4"><div class="spinner-border text-primary"></div></div> }
          @else { <div class="scroll"><table class="table align-middle mb-0"><thead><tr><th>Date</th><th>What</th>@if (h.item.sizes.length > 1) { <th>Size</th> }<th>Change</th><th>Left</th><th>By</th></tr></thead><tbody>
            @for (m of h.rows; track m.id) { <tr><td class="text-nowrap">{{ m.date | date: 'dd-MM-yyyy' }}</td><td>{{ words[m.kind] }}<div class="cell-sub">{{ line(m) }}</div></td>@if (h.item.sizes.length > 1) { <td>{{ m.size }}</td> }<td [class.text-success]="m.qty > 0" [class.text-danger]="m.qty < 0">{{ m.qty > 0 ? '+' : '' }}{{ m.qty }}</td><td><strong>{{ m.stockAfter }}</strong></td><td>{{ m.byName }}</td></tr> }
            @empty { <tr><td colspan="6" class="text-muted">Nothing yet.</td></tr> }</tbody></table></div> }</div>
      </div></div>
    }`
})
export class StoreItemsComponent {
  @Input({ required: true }) o!: StoreOverview;
  @Input({ required: true }) items!: StoreItem[];
  @Input() show = 'all';
  @Output() changed = new EventEmitter<void>();
  private api = inject(StoreService);
  private toast = inject(ToastService);
  private cdr = inject(ChangeDetectorRef);
  private readonly money = new MoneyPipe();
  readonly words = MOVE_WORDS;
  q = '';
  category = '';
  editing = false;
  edited: StoreItem | null = null;
  importing = false;
  history: { item: StoreItem; rows: StoreMove[] | null } | null = null;
  readonly kind: SheetKind<StoreImportPreview> = {
    title: 'Import items from Excel', intro: 'Your own list can be used as it is. One row for each size.', templateName: 'Store-items.xlsx', first: 'First items', byBranch: true,
    count: p => `${p.items} ${p.items === 1 ? 'item' : 'items'}`, name: r => r.name,
    shown: [{ head: 'Item', text: r => r.name }, { head: 'Size', text: r => r.size }, { head: 'Category', text: r => r.category }, { head: 'Price', text: r => this.money.transform(r.price) }, { head: 'Cost', text: r => r.cost === null ? '' : this.money.transform(r.cost) }, { head: 'In stock', text: r => r.stock }],
    template: () => this.api.importTemplate(),
    preview: (file, columns, branchId) => this.api.importPreview(file, columns, branchId),
    run: (file, columns, branchId) => this.api.import(file, columns, branchId).pipe(map(r => `${r.items} ${r.items === 1 ? 'item is' : 'items are'} added${r.leftOut ? `, ${r.leftOut} rows left out` : ''}.`))
  };

  get found(): StoreItem[] {
    const q = this.q.trim().toLowerCase();
    return this.items.filter(i => (this.show === 'off' ? !i.isActive : i.isActive) && (this.show !== 'low' || i.sizes.some(s => s.low && s.isActive)) && (!this.category || i.category === this.category) && i.name.toLowerCase().includes(q));
  }
  branch(id: number | null): string { return this.o.branches.find(b => b.id === id)?.name ?? ''; }
  price(i: StoreItem): string {
    const all = i.sizes.filter(s => s.isActive).map(s => s.price), low = Math.min(...all), high = Math.max(...all);
    return !all.length || low === high ? this.money.transform(all[0] ?? i.price) : `${this.money.transform(low)} to ${this.money.transform(high)}`;
  }
  line(m: StoreMove): string { return [m.party, m.note].filter(Boolean).join(' · '); }
  edit(i: StoreItem | null): void { this.edited = i; this.editing = true; }
  openHistory(item: StoreItem): void {
    const h: { item: StoreItem; rows: StoreMove[] | null } = { item, rows: null };
    this.history = h;
    this.api.history(item.id).subscribe({ next: r => { h.rows = r; this.cdr.markForCheck(); }, error: err => { this.history = null; this.toast.error('Stock history', err?.error?.message ?? 'Could not load it.'); this.cdr.markForCheck(); } });
  }
}
