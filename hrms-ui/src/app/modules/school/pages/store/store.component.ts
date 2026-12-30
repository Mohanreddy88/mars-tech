import { ChangeDetectorRef, Component, OnInit, inject } from '@angular/core';
import { Location } from '@angular/common';
import { ActivatedRoute } from '@angular/router';
import { toSignal } from '@angular/core/rxjs-interop';
import { forkJoin } from 'rxjs';
import { BranchService } from '../../../../core/services/branch.service';
import { StoreItem, StoreOverview, StoreService } from '../../../../core/services/store.service';
import { MoneyPipe } from '../../../../shared/pipes/money.pipe';
import { StoreCountComponent } from '../../components/store/store-count.component';
import { StoreItemsComponent } from '../../components/store/store-items.component';
import { StoreOutComponent } from '../../components/store/store-out.component';
import { StorePurchasesComponent } from '../../components/store/store-purchases.component';
import { StoreReportsComponent } from '../../components/store/store-reports.component';
import { StoreSalesComponent } from '../../components/store/store-sales.component';
import { StoreSellComponent } from '../../components/store/store-sell.component';
import { StoreSetsComponent } from '../../components/store/store-sets.component';
import { StoreSettingsComponent } from '../../components/store/store-settings.component';
import { StoreWaitingComponent } from '../../components/store/store-waiting.component';

type Tab = 'sell' | 'sales' | 'waiting' | 'items' | 'sets' | 'in' | 'out' | 'count' | 'reports';

/** School store (India). Admins and the store staff the school chose; class sets and settings are for admins. */
@Component({
  selector: 'app-store',
  standalone: true,
  imports: [MoneyPipe, StoreCountComponent, StoreItemsComponent, StoreOutComponent, StorePurchasesComponent, StoreReportsComponent, StoreSalesComponent, StoreSellComponent, StoreSetsComponent, StoreSettingsComponent, StoreWaitingComponent],
  styleUrls: ['../../school-shared.scss'],
  styles: [`.reg-tabs { display: flex; flex-wrap: wrap; button { border: 0; background: none; cursor: pointer; white-space: nowrap; } } .n { background: #b45309; color: #fff; border-radius: 999px; padding: 1px 7px; font-size: 11.5px; margin-left: 4px; }`],
  template: `
    <div class="school-page">
      <div class="page-header">
        <div><h3>School Store</h3><p>Uniforms, books and stationery: sales, stock and what is still to be given.</p></div>
        <div class="header-actions">@if (o?.isAdmin && !branch()?.isBranchAdmin) { <button class="btn btn-outline-secondary" (click)="settings = true"><i class="bi bi-gear"></i> Settings</button> }</div>
      </div>
      @if (error) { <div class="alert alert-danger">{{ error }}</div> }
      @else if (!o) { <div class="text-center py-5"><div class="spinner-border text-primary"></div></div> }
      @else {
        <div class="reg-tabs" role="tablist">@for (t of tabs; track t.key) { <button type="button" role="tab" [attr.aria-selected]="tab === t.key" [class.active]="tab === t.key" (click)="go(t.key)">{{ t.label }}@if (t.key === 'waiting' && o.waiting) { <span class="n">{{ o.waiting }}</span> }</button> }</div>
        @if (tab === 'sell') {
          <div class="stat-tiles">
            <div class="stat-tile tone-green"><i class="bi bi-bag-check"></i><div><div class="label">Sold today</div><div class="value">{{ o.soldToday | money }}</div><div class="sub">{{ o.salesToday }} {{ o.salesToday === 1 ? 'sale' : 'sales' }}</div></div></div>
            <div class="stat-tile tone-purple"><i class="bi bi-hourglass-split"></i><div><div class="label">To be given</div><div class="value">{{ o.waiting }}</div></div></div>
            <div class="stat-tile" [class.tone-red]="o.low" [class.tone-green]="!o.low"><i class="bi bi-box-seam"></i><div><div class="label">Low stock</div><div class="value">{{ o.low }}</div></div></div>
          </div>
        }
        @switch (tab) {
          @case ('sell') { <app-store-sell [o]="o" [items]="items" (changed)="load()" /> }
          @case ('sales') { <app-store-sales [o]="o" [items]="items" (changed)="load()" /> }
          @case ('waiting') { <app-store-waiting (changed)="load()" /> }
          @case ('items') { <app-store-items [o]="o" [items]="items" [show]="show" (changed)="load()" /> }
          @case ('sets') { <app-store-sets [o]="o" [items]="items" /> }
          @case ('in') { <app-store-purchases [o]="o" [items]="items" (changed)="load()" /> }
          @case ('out') { <app-store-out [o]="o" [items]="items" (changed)="load()" /> }
          @case ('count') { <app-store-count [o]="o" [items]="items" (changed)="load()" /> }
          @case ('reports') { <app-store-reports [o]="o" /> }
        }
      }
    </div>
    @if (settings) { <app-store-settings (closed)="settings = false" /> }`
})
export class StoreComponent implements OnInit {
  private api = inject(StoreService);
  private cdr = inject(ChangeDetectorRef);
  private route = inject(ActivatedRoute);
  private location = inject(Location);
  readonly branch = toSignal(inject(BranchService).info$);
  private readonly allTabs: { key: Tab; label: string }[] = [{ key: 'sell', label: 'Sell' }, { key: 'sales', label: 'Sales' }, { key: 'waiting', label: 'To be given' }, { key: 'items', label: 'Items' }, { key: 'sets', label: 'Class sets' },
    { key: 'in', label: 'Stock in' }, { key: 'out', label: 'Used and damaged' }, { key: 'count', label: 'Stock count' }, { key: 'reports', label: 'Reports' }];
  o: StoreOverview | null = null;
  items: StoreItem[] = [];
  tab: Tab = 'sell';
  /** What the items list starts with (a low-stock notice opens the low ones). */
  show = 'all';
  settings = false;
  error = '';

  get tabs() { return this.allTabs.filter(t => t.key !== 'sets' || this.o!.isAdmin); }
  ngOnInit(): void {
    // Also when a notice is opened while the page is open already
    this.route.queryParamMap.subscribe(q => {
      const t = q.get('tab') as Tab | null;
      if (t && this.allTabs.some(x => x.key === t)) this.tab = t;
      this.show = q.get('show') === 'low' ? 'low' : 'all';
      this.load();
    });
  }
  load(): void {
    forkJoin({ o: this.api.overview(), items: this.api.items() }).subscribe({
      next: r => { this.o = r.o; this.items = r.items; this.error = ''; if (this.tab === 'sets' && !r.o.isAdmin) this.tab = 'sell'; this.cdr.markForCheck(); },
      error: err => { if (!this.o) this.error = err?.status === 403 ? 'You don\'t have access to the school store. Ask the office.' : err?.error?.message ?? 'Could not load the store.'; this.cdr.markForCheck(); }
    });
  }
  go(t: Tab): void { this.tab = t; this.show = 'all'; this.location.replaceState('/school/store', `tab=${t}`); }
}
