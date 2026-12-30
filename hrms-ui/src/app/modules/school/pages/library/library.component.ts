import { ChangeDetectorRef, Component, OnInit, inject } from '@angular/core';
import { Location } from '@angular/common';
import { ActivatedRoute } from '@angular/router';
import { toSignal } from '@angular/core/rxjs-interop';
import { BranchService } from '../../../../core/services/branch.service';
import { LibraryOverview, LibraryService } from '../../../../core/services/library.service';
import { LibraryBooksComponent } from '../../components/library/library-books.component';
import { LibraryChargesComponent } from '../../components/library/library-charges.component';
import { LibraryClassComponent } from '../../components/library/library-class.component';
import { LibraryDeskComponent } from '../../components/library/library-desk.component';
import { LibraryReportsComponent } from '../../components/library/library-reports.component';
import { LibraryReservedComponent } from '../../components/library/library-reserved.component';
import { LibrarySettingsComponent } from '../../components/library/library-settings.component';
import { LibraryStockComponent } from '../../components/library/library-stock.component';

type Tab = 'desk' | 'class' | 'books' | 'reserved' | 'bills' | 'stock' | 'reports';

/** Library (India). Admins and the librarians the school chose; bills and settings are for admins. */
@Component({
  selector: 'app-library',
  standalone: true,
  imports: [LibraryBooksComponent, LibraryChargesComponent, LibraryClassComponent, LibraryDeskComponent, LibraryReportsComponent, LibraryReservedComponent, LibrarySettingsComponent, LibraryStockComponent],
  styleUrls: ['../../school-shared.scss'],
  styles: [`.reg-tabs { display: flex; flex-wrap: wrap; button { border: 0; background: none; cursor: pointer; white-space: nowrap; } } .n { background: #dc2626; color: #fff; border-radius: 999px; padding: 1px 7px; font-size: 11.5px; margin-left: 4px; }`],
  template: `
    <div class="school-page">
      <div class="page-header">
        <div><h3>Library</h3><p>Books, who has them, and when they come back.</p></div>
        <div class="header-actions">@if (o?.isAdmin && !branch()?.isBranchAdmin) { <button class="btn btn-outline-secondary" (click)="settings = true"><i class="bi bi-gear"></i> Settings</button> }</div>
      </div>
      @if (error) { <div class="alert alert-danger">{{ error }}</div> }
      @else if (!o) { <div class="text-center py-5"><div class="spinner-border text-primary"></div></div> }
      @else {
        <div class="reg-tabs" role="tablist">@for (t of tabs; track t.key) { <button type="button" role="tab" [attr.aria-selected]="tab === t.key" [class.active]="tab === t.key" (click)="go(t.key)">{{ t.label }}@if (t.key === 'bills' && o.toBill) { <span class="n">{{ o.toBill }}</span> }</button> }</div>
        @if (tab === 'desk') {
          <div class="stat-tiles">
            <div class="stat-tile tone-blue"><i class="bi bi-book"></i><div><div class="label">Books</div><div class="value">{{ o.copies }}</div><div class="sub">{{ o.titles }} titles</div></div></div>
            <div class="stat-tile tone-purple"><i class="bi bi-box-arrow-up-right"></i><div><div class="label">Given out</div><div class="value">{{ o.givenOut }}</div></div></div>
            <div class="stat-tile" [class.tone-red]="o.late" [class.tone-green]="!o.late"><i class="bi bi-alarm"></i><div><div class="label">Late</div><div class="value">{{ o.late }}</div></div></div>
          </div>
        }
        @switch (tab) {
          @case ('desk') { <app-library-desk [today]="o.today" (changed)="load()" /> }
          @case ('class') { <app-library-class [classes]="o.classes" (changed)="load()" /> }
          @case ('books') { <app-library-books [o]="o" (changed)="load()" /> }
          @case ('reserved') { <app-library-reserved /> }
          @case ('bills') { <app-library-charges (changed)="load()" /> }
          @case ('stock') { <app-library-stock [o]="o" (changed)="load()" /> }
          @case ('reports') { <app-library-reports [o]="o" /> }
        }
      }
    </div>
    @if (settings) { <app-library-settings (closed)="settings = false; $event && load()" /> }`
})
export class LibraryComponent implements OnInit {
  private api = inject(LibraryService);
  private cdr = inject(ChangeDetectorRef);
  private route = inject(ActivatedRoute);
  private location = inject(Location);
  readonly branch = toSignal(inject(BranchService).info$);
  private readonly allTabs: { key: Tab; label: string }[] = [{ key: 'desk', label: 'Give and take back' }, { key: 'class', label: 'Whole class' }, { key: 'books', label: 'Books' }, { key: 'reserved', label: 'Reserved' },
    { key: 'bills', label: 'Lost books to bill' }, { key: 'stock', label: 'Stock check' }, { key: 'reports', label: 'Reports' }];
  o: LibraryOverview | null = null;
  tab: Tab = 'desk';
  settings = false;
  error = '';

  get tabs() { return this.allTabs.filter(t => t.key !== 'bills' || this.o!.isAdmin); }
  ngOnInit(): void {
    const t = this.route.snapshot.queryParamMap.get('tab') as Tab | null;
    if (t && this.allTabs.some(x => x.key === t)) this.tab = t;
    this.load();
  }
  load(): void {
    this.api.overview().subscribe({
      next: o => { this.o = o; if (this.tab === 'bills' && !o.isAdmin) this.tab = 'desk'; this.cdr.markForCheck(); },
      error: err => { this.error = err?.status === 403 ? 'You don\'t have access to the library page. Ask the office.' : err?.error?.message ?? 'Could not load the library.'; this.cdr.markForCheck(); }
    });
  }
  go(t: Tab): void { this.tab = t; this.location.replaceState('/school/library', `tab=${t}`); }
}
