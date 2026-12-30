import { ChangeDetectorRef, Component, EventEmitter, Input, OnInit, Output, inject } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { StoreItem, StoreItemSave, StoreOverview, StoreService } from '../../../../core/services/store.service';
import { ToastService } from '../../../../core/services/toast.service';
import { ConfirmModalComponent } from '../../../../shared/components/confirm-modal/confirm-modal.component';

type SizeRow = StoreItemSave['sizes'][number] & { now?: number };

/** Add or change an item with its sizes (admins). Stock is typed only for a new size; later it changes through the stock pages. */
@Component({
  selector: 'app-store-item-form',
  standalone: true,
  imports: [FormsModule, ConfirmModalComponent],
  styleUrls: ['../../school-shared.scss'],
  styles: [`.scroll { overflow-x: auto; } .sizes { width: 100%; font-size: 13.5px; margin-bottom: 10px; th { font-size: 12.5px; font-weight: 600; color: #64748b; padding: 0 6px 6px 0; white-space: nowrap; } td { padding: 3px 6px 3px 0; } input[type="text"], input[type="number"] { width: 100%; min-width: 74px; padding: 7px 9px; border: 1.5px solid #d1d5db; border-radius: 8px; } }
    .check { display: flex; gap: 8px; align-items: center; font-size: 14px; margin: 0 0 12px; } .quick { display: flex; gap: 8px; margin-bottom: 14px; input { flex: 1; min-width: 0; padding: 8px 12px; border: 1.5px solid #d1d5db; border-radius: 8px; font-size: 14px; } } .left { margin-right: auto; } .x { border: 0; background: none; color: #94a3b8; &:hover { color: #b91c1c; } }`],
  template: `
    <div class="modal-overlay"><div class="modal-box wide" role="dialog" [attr.aria-label]="item ? 'Change item' : 'Add item'">
      <div class="modal-header-row"><h5>{{ item ? item.name : 'Add item' }}</h5><button class="btn-close-modal" (click)="closed.emit(false)" [disabled]="busy" aria-label="Close"><i class="bi bi-x-lg"></i></button></div>
      <form class="modal-form" id="item-form" (ngSubmit)="save()">
        @if (error) { <div class="alert alert-danger py-2">{{ error }}</div> }
        <div class="form-grid">
          @if (o.branches.length && !item) { <div class="form-group span-2"><label for="s-branch">Branch *</label><select id="s-branch" name="branch" [(ngModel)]="f.branchId"><option [ngValue]="null" disabled>Choose</option>@for (b of o.branches; track b.id) { <option [ngValue]="b.id">{{ b.name }}</option> }</select></div> }
          <div class="form-group"><label for="s-name">Name *</label><input id="s-name" type="text" name="name" maxlength="100" [(ngModel)]="f.name" autocomplete="off" placeholder="Shirt" /></div>
          <div class="form-group"><label for="s-cat">Category</label><select id="s-cat" name="cat" [(ngModel)]="f.category">@for (c of o.categories; track c) { <option>{{ c }}</option> }</select></div>
          <div class="form-group"><label for="s-price">Selling price (₹)</label><input id="s-price" type="number" name="price" min="0" step="0.01" [(ngModel)]="f.price" [disabled]="!f.forSale" /></div>
          <div class="form-group"><label for="s-low">Tell the office when only this many are left</label><input id="s-low" type="number" name="low" min="0" step="1" [(ngModel)]="f.lowStock" /><div class="hint">For each size. 0 = never.</div></div>
        </div>
        <label class="check"><input type="checkbox" name="own" [ngModel]="!f.forSale" (ngModelChange)="f.forSale = !$event" /> Only for the school's own use (chalk, paper, cleaning), not sold</label>
        <label class="check"><input type="checkbox" name="sized" [ngModel]="sized" (ngModelChange)="setSized($event)" [disabled]="sized && f.sizes.length > 1" /> It has sizes</label>
        @if (sized) { <div class="quick"><input type="text" name="quick" [(ngModel)]="quick" (keydown.enter)="$event.preventDefault(); addSizes()" placeholder="Sizes with commas: 28, 30, 32, 34" aria-label="Sizes" autocomplete="off" /><button type="button" class="btn btn-outline-primary" (click)="addSizes()" [disabled]="!quick.trim()">Add sizes</button></div> }
        @if (f.sizes.length) {
          <div class="scroll"><table class="sizes"><thead><tr>@if (sized) { <th>Size</th><th>Own price (₹)</th> }<th>Cost of one (₹)</th><th>In stock</th>@if (sized) { <th>In use</th><th></th> }</tr></thead><tbody>
            @for (s of f.sizes; track s; let i = $index) { <tr>
              @if (sized) { <td><input type="text" maxlength="30" [name]="'z' + i" [(ngModel)]="s.size" [attr.aria-label]="'Size ' + (i + 1)" /></td><td><input type="number" min="0" step="0.01" [name]="'p' + i" [(ngModel)]="s.price" [placeholder]="f.price ?? ''" [disabled]="!f.forSale" [attr.aria-label]="'Price of size ' + s.size" /></td> }
              <td><input type="number" min="0" step="0.01" [name]="'c' + i" [(ngModel)]="s.cost" placeholder="Optional" [attr.aria-label]="'Cost ' + s.size" /></td>
              <td>@if (s.id === null) { <input type="number" min="0" step="1" [name]="'n' + i" [(ngModel)]="s.stock" [attr.aria-label]="'In stock ' + s.size" /> } @else { <span class="px-2">{{ s.now }}</span> }</td>
              @if (sized) { <td class="text-center"><input type="checkbox" [name]="'a' + i" [(ngModel)]="s.isActive" [attr.aria-label]="'In use ' + s.size" /></td><td><button type="button" class="x" (click)="f.sizes.splice(i, 1)" [attr.aria-label]="'Remove size ' + s.size"><i class="bi bi-x-lg"></i></button></td> }</tr> }
          </tbody></table></div>
        }
        @if (item) { <div class="hint cell-sub mb-2">The stock changes with Stock in, sales, and a stock count.</div> <label class="check mb-0"><input type="checkbox" name="active" [(ngModel)]="f.isActive" /> In use</label> }
      </form>
      <div class="modal-footer-row">@if (item) { <button class="btn btn-outline-danger left" (click)="removing = true" [disabled]="busy">Delete</button> }<button class="btn btn-secondary" (click)="closed.emit(false)" [disabled]="busy">Cancel</button>
        <button class="btn btn-primary" type="submit" form="item-form" [disabled]="busy">@if (busy) { <span class="spinner-border spinner-border-sm me-1"></span> } Save</button></div>
    </div></div>
    <app-confirm-modal [show]="removing" title="Delete this item?" message="Only an item that was never sold, bought or counted can be deleted. Others are switched off." confirmText="Delete" variant="danger" (confirmed)="remove()" (cancelled)="removing = false" />`
})
export class StoreItemFormComponent implements OnInit {
  @Input({ required: true }) o!: StoreOverview;
  @Input() item: StoreItem | null = null;
  @Output() closed = new EventEmitter<boolean>();
  private api = inject(StoreService);
  private toast = inject(ToastService);
  private cdr = inject(ChangeDetectorRef);
  f = { branchId: null as number | null, name: '', category: '', price: null as number | null, lowStock: 0 as number | null, forSale: true, isActive: true, sizes: [] as SizeRow[] };
  sized = false;
  quick = '';
  removing = false;
  busy = false;
  error = '';

  ngOnInit(): void {
    this.f.category = this.o.categories[0];
    const i = this.item;
    if (!i) { this.f.sizes = [this.row('')]; return; }
    Object.assign(this.f, { branchId: i.branchId, name: i.name, category: i.category, price: i.price, lowStock: i.lowStock, forSale: i.forSale, isActive: i.isActive });
    this.f.sizes = i.sizes.map(s => ({ id: s.id, size: s.size, price: s.ownPrice, cost: s.cost === null ? null : Math.round(s.cost * 100) / 100, stock: 0, now: s.stock, isActive: s.isActive }));
    this.sized = i.sizes.length > 1 || i.sizes.some(s => s.size);
  }
  private row(size: string): SizeRow { return { id: null, size, price: null, cost: null, stock: 0, isActive: true }; }
  setSized(on: boolean): void {
    this.sized = on;
    // A new item starts with one empty line: with sizes it isn't needed
    if (on) this.f.sizes = this.f.sizes.filter(s => s.id !== null || s.size || s.stock || s.cost); else this.f.sizes = [this.f.sizes[0] ? { ...this.f.sizes[0], size: '', price: null } : this.row('')];
  }
  addSizes(): void {
    for (const size of this.quick.split(',').map(s => s.trim().slice(0, 30)).filter(Boolean)) if (!this.f.sizes.some(s => s.size.toLowerCase() === size.toLowerCase())) this.f.sizes.push(this.row(size));
    this.quick = '';
  }
  private failed = (err: { error?: { message?: string } }) => { this.busy = false; this.error = err?.error?.message ?? 'Could not save. Check the numbers.'; this.cdr.markForCheck(); };

  save(): void {
    if (this.sized) this.addSizes();
    const f = this.f;
    this.error = this.o.branches.length && !this.item && f.branchId === null ? 'Choose the branch.' : !f.name.trim() ? 'Enter the name.' : !f.sizes.length ? 'Add the sizes.' : '';
    if (this.error) return;
    this.busy = true;
    const name = f.name.trim();
    this.api.saveItem({
      id: this.item?.id ?? null, branchId: f.branchId, name, category: f.category, price: f.price ?? 0, lowStock: f.lowStock ?? 0, forSale: f.forSale, isActive: f.isActive,
      sizes: f.sizes.map(s => ({ id: s.id, size: s.size.trim(), price: s.price ?? null, cost: s.cost ?? null, stock: s.stock || 0, isActive: s.isActive }))
    }).subscribe({ next: () => { this.toast.success('School store', `${name} is saved.`); this.closed.emit(true); }, error: this.failed });
  }
  remove(): void {
    this.removing = false; this.busy = true; this.error = '';
    this.api.deleteItem(this.item!.id).subscribe({ next: () => { this.toast.success('School store', `${this.item!.name} is deleted.`); this.closed.emit(true); }, error: this.failed });
  }
}
