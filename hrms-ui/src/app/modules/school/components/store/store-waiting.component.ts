import { ChangeDetectorRef, Component, EventEmitter, OnInit, Output, inject } from '@angular/core';
import { DatePipe } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { StoreService, StoreWaiting } from '../../../../core/services/store.service';
import { ToastService } from '../../../../core/services/toast.service';

/** Bought but not given yet, oldest first; what is in stock can be given at once. */
@Component({
  selector: 'app-store-waiting',
  standalone: true,
  imports: [DatePipe, FormsModule],
  styleUrls: ['../../school-shared.scss'],
  styles: [`.list-search { position: relative; i { position: absolute; left: 12px; top: 50%; transform: translateY(-50%); color: #94a3b8; } input { width: 100%; padding: 8px 12px 8px 34px; border: 1.5px solid #d1d5db; border-radius: 8px; font-size: 14px; } }`],
  template: `
    @if (!rows) { <div class="text-center py-5"><div class="spinner-border text-primary"></div></div> }
    @else if (!rows.length) { <div class="table-card empty-state"><i class="bi bi-check2-circle"></i><h5>Everything is given</h5><p>What is sold while it is out of stock waits here until it is handed over.</p></div> }
    @else {
      <div class="filters-row"><div class="list-search"><i class="bi bi-search"></i><input type="search" [(ngModel)]="q" placeholder="Name, class or item" aria-label="Search" /></div>
        <label class="check"><input type="checkbox" [(ngModel)]="ready" /> Only what is in stock now</label></div>
      <div class="table-card"><table class="table align-middle mb-0"><thead><tr><th>Item</th><th>For</th><th>Bought on</th><th>To give</th><th>In stock</th><th></th></tr></thead>
        <tbody>@for (w of found; track w.id) { <tr><td><strong>{{ w.item }}</strong></td><td>{{ w.person }}<div class="cell-sub">{{ w.className || 'Staff' }}</div></td><td class="text-nowrap">{{ w.date | date: 'dd-MM-yyyy' }}<div class="cell-sub">{{ w.saleNo }}</div></td><td>{{ w.qty }}</td>
          <td><span class="tag" [class.ok]="w.stock > 0" [class.warn]="!w.stock">{{ w.stock || 'None left' }}</span></td><td class="actions-cell text-end"><button class="btn btn-sm btn-primary" (click)="give(w)" [disabled]="busy || !w.stock">Give {{ w.stock && w.stock < w.qty ? w.stock : '' }}</button></td></tr> }
          @empty { <tr><td colspan="6" class="text-center text-muted py-4">Nothing found.</td></tr> }</tbody></table></div>
    }`
})
export class StoreWaitingComponent implements OnInit {
  @Output() changed = new EventEmitter<void>();
  private api = inject(StoreService);
  private toast = inject(ToastService);
  private cdr = inject(ChangeDetectorRef);
  rows: StoreWaiting[] | null = null;
  q = '';
  ready = false;
  busy = false;

  get found(): StoreWaiting[] { const q = this.q.trim().toLowerCase(); return this.rows!.filter(w => (!this.ready || w.stock > 0) && `${w.item} ${w.person} ${w.className ?? 'staff'} ${w.saleNo}`.toLowerCase().includes(q)); }
  ngOnInit(): void { this.load(); }
  load(): void { this.api.waiting().subscribe({ next: r => { this.rows = r; this.cdr.markForCheck(); }, error: err => { this.rows ??= []; this.toast.error('To be given', err?.error?.message ?? 'Could not load the list.'); this.cdr.markForCheck(); } }); }
  give(w: StoreWaiting): void {
    this.busy = true;
    const done = () => { this.busy = false; this.load(); this.changed.emit(); this.cdr.markForCheck(); };
    this.api.give(w.id, Math.min(w.qty, w.stock)).subscribe({ next: () => { this.toast.success('School store', `${w.item} is given to ${w.person}.`); done(); }, error: err => { this.toast.error('School store', err?.error?.message ?? 'Please try again.'); done(); } });
  }
}
