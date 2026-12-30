import { ChangeDetectorRef, Component, EventEmitter, Input, Output, inject } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { StoreItem, StoreOverview, StoreService, StoreSize, sizeName } from '../../../../core/services/store.service';
import { ToastService } from '../../../../core/services/toast.service';
import { ConfirmModalComponent } from '../../../../shared/components/confirm-modal/confirm-modal.component';

/** Stock count: what is really on the shelf against what the app says. A part can be counted at a time. */
@Component({
  selector: 'app-store-count',
  standalone: true,
  imports: [FormsModule, ConfirmModalComponent],
  styleUrls: ['../../school-shared.scss'],
  styles: [`p { font-size: 14px; color: #475569; margin: 0 0 12px; } td input { width: 92px; padding: 7px 10px; border: 1.5px solid #cbd5e1; border-radius: 8px; font-size: 14px; } .end { display: flex; gap: 12px; align-items: center; margin-top: 14px; flex-wrap: wrap; position: sticky; bottom: 0; background: #fff; border-radius: 12px; padding: 12px 84px 12px 16px; box-shadow: 0 -2px 12px rgba(15, 23, 42, .08); input { flex: 1 1 220px; padding: 9px 12px; border: 1.5px solid #d1d5db; border-radius: 8px; font-size: 14px; } }`],
  template: `
    <p>Count what is on the shelf and type the number. Leave a box empty for what you didn't count. Things kept aside for someone count too, until they are given.</p>
    <div class="filters-row">
      @if (o.branches.length) { <select [(ngModel)]="branchId" aria-label="Branch"><option [ngValue]="null">All branches</option>@for (b of o.branches; track b.id) { <option [ngValue]="b.id">{{ b.name }}</option> }</select> }
      <select [(ngModel)]="category" aria-label="Category"><option value="">All categories</option>@for (c of o.categories; track c) { <option>{{ c }}</option> }</select>
    </div>
    @if (!rows.length) { <div class="table-card empty-state"><i class="bi bi-clipboard-check"></i><h5>Nothing to count</h5></div> }
    @else {
      <div class="table-card"><table class="table align-middle mb-0"><thead><tr><th>Item</th><th>In the app</th><th>Counted</th><th>Difference</th></tr></thead><tbody>
        @for (r of rows; track r.size.id) { <tr><td><strong>{{ name(r.item, r.size) }}</strong><div class="cell-sub">{{ r.item.category }}</div></td><td>{{ r.size.stock }}</td>
          <td><input type="number" min="0" step="1" [(ngModel)]="counted[r.size.id]" [attr.aria-label]="'Counted: ' + name(r.item, r.size)" /></td>
          <td>@if (typed(r.size.id)) { @if (counted[r.size.id]! - r.size.stock; as n) { <span class="tag" [class.bad]="n < 0" [class.warn]="n > 0">{{ n > 0 ? n + ' more' : -n + ' missing' }}</span> } @else { <span class="tag ok">Right</span> } }</td></tr> }</tbody></table></div>
      <div class="end"><strong>{{ done.length }} counted, {{ different }} different</strong><input type="text" maxlength="300" [(ngModel)]="note" placeholder="Note (optional)" aria-label="Note" autocomplete="off" />
        <button class="btn btn-primary" (click)="check()" [disabled]="!done.length || busy">@if (busy) { <span class="spinner-border spinner-border-sm me-1"></span> } Save the count</button></div>
    }
    <app-confirm-modal [show]="asking" title="Save the count?" [message]="different ? different + (different === 1 ? ' item is' : ' items are') + ' different. The stock in the app is changed to what you counted.' : 'Everything is right. The count is kept in the history.'" confirmText="Save" (confirmed)="save()" (cancelled)="asking = false" />`
})
export class StoreCountComponent {
  @Input({ required: true }) o!: StoreOverview;
  @Input({ required: true }) items!: StoreItem[];
  @Output() changed = new EventEmitter<void>();
  private api = inject(StoreService);
  private toast = inject(ToastService);
  private cdr = inject(ChangeDetectorRef);
  readonly name = sizeName;
  counted: Record<number, number | null> = {};
  branchId: number | null = null;
  category = '';
  note = '';
  asking = false;
  busy = false;

  private get all(): { item: StoreItem; size: StoreSize }[] { return this.items.flatMap(item => item.sizes.filter(s => (item.isActive && s.isActive) || s.stock > 0).map(size => ({ item, size }))); }
  get rows() { return this.all.filter(r => (this.branchId === null || r.item.branchId === this.branchId) && (!this.category || r.item.category === this.category)); }
  typed(id: number): boolean { return this.counted[id] !== null && this.counted[id] !== undefined; }
  /** Everything typed, also what the filter hides now. */
  get done() { return this.all.filter(r => this.typed(r.size.id)); }
  get different(): number { return this.done.filter(r => this.counted[r.size.id] !== r.size.stock).length; }
  check(): void {
    const bad = this.done.find(r => !Number.isInteger(this.counted[r.size.id]) || this.counted[r.size.id]! < 0);
    if (bad) this.toast.error('Stock count', `Check the number of ${sizeName(bad.item, bad.size)}.`); else this.asking = true;
  }
  save(): void {
    this.asking = false; this.busy = true;
    this.api.count(this.done.map(r => ({ sizeId: r.size.id, counted: this.counted[r.size.id]!, expected: r.size.stock })), this.note.trim() || null).subscribe({
      next: r => { this.busy = false; this.counted = {}; this.note = ''; this.toast.success('Stock count', `${r.counted} counted, ${r.differences} corrected.`); this.changed.emit(); this.cdr.markForCheck(); },
      error: err => { this.busy = false; this.toast.error('Stock count', err?.error?.message ?? 'Could not save.'); this.changed.emit(); this.cdr.markForCheck(); }
    });
  }
}
