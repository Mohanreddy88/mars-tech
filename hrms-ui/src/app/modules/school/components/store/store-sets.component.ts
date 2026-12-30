import { ChangeDetectorRef, Component, EventEmitter, Input, OnInit, Output, inject } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { StoreItem, StoreOverview, StoreService, StoreSet, StoreSetLine, StoreSize } from '../../../../core/services/store.service';
import { ToastService } from '../../../../core/services/toast.service';
import { ConfirmModalComponent } from '../../../../shared/components/confirm-modal/confirm-modal.component';
import { MoneyPipe } from '../../../../shared/pipes/money.pipe';
import { StorePickComponent } from './store-pick.component';

/** Add or change a class set: its classes and its things. */
@Component({
  selector: 'app-store-set-form',
  standalone: true,
  imports: [FormsModule, StorePickComponent],
  styleUrls: ['../../school-shared.scss'],
  styles: [`.ln { display: flex; gap: 10px; align-items: center; padding: 7px 0; border-bottom: 1px solid #f1f5f9; font-size: 14px; .t { flex: 1; min-width: 0; font-weight: 600; } select, input { padding: 6px 8px; border: 1.5px solid #cbd5e1; border-radius: 8px; font-size: 13.5px; background: #fff; } input { width: 64px; } } .x { border: 0; background: none; color: #94a3b8; } .cls { display: flex; flex-wrap: wrap; gap: 6px 16px; max-height: 130px; overflow-y: auto; label { display: inline-flex; gap: 6px; align-items: center; font-size: 14px; margin: 0; font-weight: 400; } } :host { --pick-height: 240px; }`],
  template: `
    <div class="modal-overlay"><div class="modal-box wide" role="dialog" aria-label="Class set">
      <div class="modal-header-row"><h5>{{ set ? set.name : 'Add class set' }}</h5><button class="btn-close-modal" (click)="closed.emit(false)" [disabled]="busy" aria-label="Close"><i class="bi bi-x-lg"></i></button></div>
      <div class="modal-form">
        @if (error) { <div class="alert alert-danger py-2">{{ error }}</div> }
        @if (o.branches.length && !set) { <div class="form-group"><label for="c-branch">Branch *</label><select id="c-branch" [(ngModel)]="f.branchId" (ngModelChange)="f.lines = []; f.classIds = []"><option [ngValue]="null" disabled>Choose</option>@for (b of o.branches; track b.id) { <option [ngValue]="b.id">{{ b.name }}</option> }</select></div> }
        <div class="form-group"><label for="c-name">Name *</label><input id="c-name" type="text" maxlength="100" [(ngModel)]="f.name" placeholder="Class 3 book set" autocomplete="off" /></div>
        <div class="form-group"><label>For the classes</label><div class="cls">@for (c of classes; track c.id) { <label><input type="checkbox" [checked]="f.classIds.includes(c.id)" (change)="toggle(c.id)" /> {{ c.name }}</label> }</div></div>
        <div class="section-title">Things in the set</div>
        @for (l of f.lines; track l; let i = $index) { @if (item(l.itemId); as it) { <div class="ln"><span class="t">{{ it.name }}</span>
          @if (it.sizes.length > 1) { <select [(ngModel)]="l.sizeId" [attr.aria-label]="'Size of ' + it.name"><option [ngValue]="null">Size chosen at the counter</option>@for (s of it.sizes; track s.id) { <option [ngValue]="s.id">{{ s.size }}</option> }</select> }
          <input type="number" min="1" [(ngModel)]="l.qty" [attr.aria-label]="'How many ' + it.name" /><button type="button" class="x" (click)="f.lines.splice(i, 1)" [attr.aria-label]="'Take out ' + it.name"><i class="bi bi-x-lg"></i></button></div> } }
        @if (ready) { <app-store-pick class="d-block mt-3" [items]="own" [categories]="o.categories" [sell]="true" (picked)="add($event.item, $event.size)" /> }
      </div>
      <div class="modal-footer-row"><button class="btn btn-secondary" (click)="closed.emit(false)" [disabled]="busy">Cancel</button><button class="btn btn-primary" (click)="save()" [disabled]="busy">@if (busy) { <span class="spinner-border spinner-border-sm me-1"></span> } Save</button></div>
    </div></div>`
})
export class StoreSetFormComponent implements OnInit {
  @Input({ required: true }) o!: StoreOverview;
  @Input({ required: true }) items!: StoreItem[];
  @Input() set: StoreSet | null = null;
  @Output() closed = new EventEmitter<boolean>();
  private api = inject(StoreService);
  private toast = inject(ToastService);
  private cdr = inject(ChangeDetectorRef);
  f = { branchId: null as number | null, name: '', classIds: [] as number[], lines: [] as StoreSetLine[] };
  busy = false;
  error = '';

  ngOnInit(): void { const s = this.set; if (s) this.f = { branchId: s.branchId, name: s.name, classIds: [...s.classIds], lines: s.lines.map(l => ({ ...l })) }; }
  get ready(): boolean { return !this.o.branches.length || this.f.branchId !== null; }
  private get many(): boolean { return this.o.branches.length > 0; }
  get classes() { return this.o.classes.filter(c => !this.many || c.branchId === this.f.branchId); }
  get own(): StoreItem[] { return this.many ? this.items.filter(i => i.branchId === this.f.branchId) : this.items; }
  item(id: number): StoreItem | undefined { return this.items.find(i => i.id === id); }
  toggle(id: number): void { this.f.classIds = this.f.classIds.includes(id) ? this.f.classIds.filter(x => x !== id) : [...this.f.classIds, id]; }
  add(item: StoreItem, size: StoreSize): void {
    const same = this.f.lines.find(l => l.itemId === item.id && l.sizeId === size.id);
    if (same) same.qty++; else this.f.lines.push({ itemId: item.id, sizeId: size.id, qty: 1 });
  }
  save(): void {
    this.error = !this.ready ? 'Choose the branch.' : !this.f.name.trim() ? 'Enter the name of the set.' : !this.f.lines.length ? 'Add the things of the set.' : '';
    if (this.error) return;
    this.busy = true;
    this.api.saveSet({ id: this.set?.id ?? null, ...this.f, name: this.f.name.trim() }).subscribe({
      next: () => { this.toast.success('School store', `${this.f.name.trim()} is saved.`); this.closed.emit(true); },
      error: err => { this.busy = false; this.error = err?.error?.message ?? 'Could not save.'; this.cdr.markForCheck(); }
    });
  }
}

/** Class sets (admins): one press at the counter adds everything. */
@Component({
  selector: 'app-store-sets',
  standalone: true,
  imports: [ConfirmModalComponent, MoneyPipe, StoreSetFormComponent],
  styleUrls: ['../../school-shared.scss'],
  styles: [`.bar { display: flex; gap: 12px; align-items: center; margin-bottom: 12px; font-size: 14px; color: #475569; button { margin-left: auto; white-space: nowrap; } }`],
  template: `
    <div class="bar"><span>One press at the counter adds the whole set. What a child doesn't want is taken off there.</span><button class="btn btn-sm btn-primary" (click)="edit(null)" [disabled]="!items.length"><i class="bi bi-plus-lg"></i> Add class set</button></div>
    @if (!sets) { <div class="text-center py-5"><div class="spinner-border text-primary"></div></div> }
    @else if (!sets.length) { <div class="table-card empty-state"><i class="bi bi-collection"></i><h5>No class sets yet</h5><p>{{ items.length ? 'For example "Class 3 book set" with its books and notebooks.' : 'Add the items first.' }}</p></div> }
    @else { <div class="table-card"><table class="table align-middle mb-0"><thead><tr><th>Set</th><th>Classes</th><th>Things</th><th>Price</th><th></th></tr></thead><tbody>
      @for (s of sets; track s.id) { <tr><td><strong>{{ s.name }}</strong>@if (o.branches.length) { <div class="cell-sub">{{ branch(s.branchId) }}</div> }</td><td>{{ classNames(s) || 'Any' }}</td><td>{{ things(s) }}</td><td class="text-nowrap">{{ price(s) | money }}</td>
        <td class="actions-cell text-end"><button class="btn btn-sm btn-outline-primary" (click)="edit(s)" title="Change" [attr.aria-label]="'Change ' + s.name"><i class="bi bi-pencil"></i></button><button class="btn btn-sm btn-outline-danger ms-1" (click)="removing = s" title="Delete" [attr.aria-label]="'Delete ' + s.name"><i class="bi bi-trash"></i></button></td></tr> }</tbody></table></div> }
    @if (editing) { <app-store-set-form [o]="o" [items]="items" [set]="edited" (closed)="editing = false; $event && load()" /> }
    <app-confirm-modal [show]="!!removing" title="Delete this set?" [message]="(removing?.name ?? '') + ' is deleted. Its items and earlier sales stay.'" confirmText="Delete" variant="danger" (confirmed)="remove()" (cancelled)="removing = null" />`
})
export class StoreSetsComponent implements OnInit {
  @Input({ required: true }) o!: StoreOverview;
  @Input({ required: true }) items!: StoreItem[];
  private api = inject(StoreService);
  private toast = inject(ToastService);
  private cdr = inject(ChangeDetectorRef);
  sets: StoreSet[] | null = null;
  editing = false;
  edited: StoreSet | null = null;
  removing: StoreSet | null = null;

  ngOnInit(): void { this.load(); }
  load(): void { this.api.sets().subscribe({ next: s => { this.sets = s; this.cdr.markForCheck(); }, error: err => { this.sets ??= []; this.toast.error('Class sets', err?.error?.message ?? 'Could not load the sets.'); this.cdr.markForCheck(); } }); }
  edit(s: StoreSet | null): void { this.edited = s; this.editing = true; }
  branch(id: number | null): string { return this.o.branches.find(b => b.id === id)?.name ?? ''; }
  classNames(s: StoreSet): string { return this.o.classes.filter(c => s.classIds.includes(c.id)).map(c => c.name).join(', '); }
  private item(id: number): StoreItem | undefined { return this.items.find(i => i.id === id); }
  things(s: StoreSet): string { const n = s.lines.map(l => { const i = this.item(l.itemId), z = i?.sizes.find(x => x.id === l.sizeId)?.size; return `${i?.name ?? '?'}${z ? ` (${z})` : ''}${l.qty > 1 ? ` × ${l.qty}` : ''}`; }); return n.slice(0, 5).join(', ') + (n.length > 5 ? ` and ${n.length - 5} more` : ''); }
  price(s: StoreSet): number { return s.lines.reduce((sum, l) => { const i = this.item(l.itemId); return sum + l.qty * (i?.sizes.find(z => z.id === l.sizeId)?.price ?? i?.price ?? 0); }, 0); }
  remove(): void {
    const s = this.removing!;
    this.removing = null;
    this.api.deleteSet(s.id).subscribe({ next: () => { this.toast.success('School store', `${s.name} is deleted.`); this.load(); }, error: err => { this.toast.error('School store', err?.error?.message ?? 'Could not delete.'); this.cdr.markForCheck(); } });
  }
}
