import { ChangeDetectorRef, Component, EventEmitter, Input, OnInit, Output, inject } from '@angular/core';
import { DatePipe } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { StoreItem, StoreOverview, StoreSale, StoreService } from '../../../../core/services/store.service';
import { ToastService } from '../../../../core/services/toast.service';
import { DateInputComponent } from '../../../../shared/components/date-input/date-input.component';
import { MoneyPipe } from '../../../../shared/pipes/money.pipe';
import { StoreSaleComponent } from './store-sale.component';

/** Every sale; one opens for the receipt, a return or a cancel. */
@Component({
  selector: 'app-store-sales',
  standalone: true,
  imports: [DatePipe, FormsModule, DateInputComponent, MoneyPipe, StoreSaleComponent],
  styleUrls: ['../../school-shared.scss'],
  styles: [`.list-search { position: relative; i { position: absolute; left: 12px; top: 50%; transform: translateY(-50%); color: #94a3b8; } input { width: 100%; padding: 8px 12px 8px 34px; border: 1.5px solid #d1d5db; border-radius: 8px; font-size: 14px; } }
    .dates { display: flex; align-items: center; gap: 8px; font-size: 14px; app-date-input { width: 160px; } } tbody tr { cursor: pointer; &.off td { color: #94a3b8; } } .open { border: 0; background: none; padding: 0; font-weight: 700; color: inherit; } .foot { margin-top: 12px; font-size: 13.5px; color: #475569; }`],
  template: `
    <div class="filters-row">
      <div class="list-search"><i class="bi bi-search"></i><input type="search" [(ngModel)]="f.q" (ngModelChange)="soon()" placeholder="Name, class, item or sale number" aria-label="Search sales" /></div>
      <span class="dates"><app-date-input ariaLabel="From" [(ngModel)]="f.from" (ngModelChange)="load()" [max]="o.today" /> to <app-date-input ariaLabel="To" [(ngModel)]="f.to" (ngModelChange)="load()" [max]="o.today" /></span>
      <select [(ngModel)]="f.show" (ngModelChange)="load()" aria-label="Show"><option value="all">All sales</option><option value="fees">Added to the fees</option><option value="cancelled">Cancelled</option></select>
    </div>
    @if (!d) { <div class="text-center py-5"><div class="spinner-border text-primary"></div></div> }
    @else if (!d.rows.length) { <div class="table-card empty-state"><i class="bi bi-bag"></i><h5>No sales in these dates</h5></div> }
    @else {
      <div class="table-card"><table class="table align-middle mb-0"><thead><tr><th>Sale</th><th>For</th><th>Items</th><th>Amount</th><th>Paid</th></tr></thead>
        <tbody>@for (s of d.rows; track s.id) { <tr (click)="opened = s.id" [class.off]="s.status === 'Cancelled'"><td class="text-nowrap"><button type="button" class="open">{{ s.saleNo }}</button><div class="cell-sub">{{ s.date | date: 'dd-MM-yyyy' }} · {{ s.byName }}</div></td>
          <td><strong>{{ s.person }}</strong><div class="cell-sub">{{ s.className || (s.kind === 'staff' ? 'Staff' : 'No class') }}</div></td><td>{{ items3(s) }}@if (later(s)) { <div><span class="tag warn">{{ later(s) }} to be given</span></div> }</td><td class="text-nowrap"><strong>{{ s.total | money }}</strong></td>
          <td>@if (s.status === 'Cancelled') { <span class="tag bad">Cancelled</span> } @else if (s.invoice; as i) { <span class="tag" [class.ok]="i.balance <= 0" [class.info]="i.balance > 0">{{ i.balance > 0 ? 'On the fees' : 'Fees, paid' }}</span> } @else { {{ ways(s) || 'Nothing to pay' }} }</td></tr> }</tbody></table></div>
      <div class="foot">{{ d.count }} {{ d.count === 1 ? 'sale' : 'sales' }}{{ f.show !== 'cancelled' ? ', ' + (d.total | money) : '' }}@if (d.count > d.rows.length) { . The newest {{ d.rows.length }} are shown. }</div>
    }
    @if (opened !== null) { <app-store-sale [id]="opened" [items]="items" [o]="o" (closed)="closedSale($event)" /> }`
})
export class StoreSalesComponent implements OnInit {
  @Input({ required: true }) o!: StoreOverview;
  @Input({ required: true }) items!: StoreItem[];
  @Output() changed = new EventEmitter<void>();
  private api = inject(StoreService);
  private toast = inject(ToastService);
  private cdr = inject(ChangeDetectorRef);
  f = { from: null as string | null, to: null as string | null, q: '', show: 'all' };
  d: { count: number; total: number; rows: StoreSale[] } | null = null;
  opened: number | null = null;
  private timer?: ReturnType<typeof setTimeout>;

  ngOnInit(): void { this.f.from = this.o.today.slice(0, 8) + '01'; this.f.to = this.o.today; this.load(); }
  soon(): void { clearTimeout(this.timer); this.timer = setTimeout(() => this.load(), 250); }
  load(): void {
    const asked = JSON.stringify(this.f);
    this.api.sales(this.f).subscribe({
      next: d => { if (asked === JSON.stringify(this.f)) { this.d = d; this.cdr.markForCheck(); } },
      error: err => { this.toast.error('Sales', err?.error?.message ?? 'Could not load the sales.'); this.cdr.markForCheck(); }
    });
  }
  items3(s: StoreSale): string { const n = s.lines.map(l => l.name + (l.qty > 1 ? ` × ${l.qty}` : '')); return n.slice(0, 3).join(', ') + (n.length > 3 ? ` and ${n.length - 3} more` : ''); }
  later(s: StoreSale): number { return s.lines.reduce((n, l) => n + l.waiting, 0); }
  ways(s: StoreSale): string { return [...new Set(s.payments.map(p => p.method))].join(', '); }
  closedSale(changed: boolean): void { this.opened = null; if (changed) { this.load(); this.changed.emit(); } }
}
