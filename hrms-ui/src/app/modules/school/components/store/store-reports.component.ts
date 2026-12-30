import { ChangeDetectorRef, Component, Input, OnInit, inject } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { saveBlob } from '../../../../core/file-preview';
import { blobError } from '../../../../core/services/expenses.service';
import { LibraryTable } from '../../../../core/services/library.service';
import { StoreOverview, StoreReport, StoreService } from '../../../../core/services/store.service';
import { ToastService } from '../../../../core/services/toast.service';
import { DateInputComponent } from '../../../../shared/components/date-input/date-input.component';
import { LibraryTableComponent } from '../library/library-table.component';

@Component({
  selector: 'app-store-reports',
  standalone: true,
  imports: [FormsModule, DateInputComponent, LibraryTableComponent],
  styleUrls: ['../../school-shared.scss'],
  styles: [`.dates { display: flex; align-items: center; gap: 8px; font-size: 14px; app-date-input { width: 160px; } } .right { display: inline-flex; gap: 8px; margin-left: auto; }`],
  template: `
    <div class="filters-row">
      <select [(ngModel)]="kind" (ngModelChange)="load()" aria-label="Report">@for (k of kinds; track k.key) { <option [ngValue]="k.key">{{ k.label }}</option> }</select>
      @if (byDates) { <span class="dates"><app-date-input ariaLabel="From" [(ngModel)]="from" (ngModelChange)="load()" [max]="o.today" /> to <app-date-input ariaLabel="To" [(ngModel)]="to" (ngModelChange)="load()" [max]="o.today" /></span> }
      <span class="right"><button class="btn btn-sm btn-outline-primary" (click)="download('pdf')" [disabled]="busy || !t?.rows?.length"><i class="bi bi-file-earmark-pdf"></i> PDF</button>
        <button class="btn btn-sm btn-outline-primary" (click)="download('xlsx')" [disabled]="busy || !t?.rows?.length"><i class="bi bi-file-earmark-excel"></i> Excel</button></span>
    </div>
    @if (error) { <div class="alert alert-danger">{{ error }}</div> }
    @else if (!t) { <div class="text-center py-5"><div class="spinner-border text-primary"></div></div> }
    @else { <app-library-table [t]="t" /> }`
})
export class StoreReportsComponent implements OnInit {
  @Input({ required: true }) o!: StoreOverview;
  private api = inject(StoreService);
  private toast = inject(ToastService);
  private cdr = inject(ChangeDetectorRef);
  private readonly all: { key: StoreReport; label: string; dates?: boolean; admin?: boolean }[] = [{ key: 'stock', label: 'Stock and its value' }, { key: 'low', label: 'Low stock' }, { key: 'waiting', label: 'To be given' },
    { key: 'days', label: 'Sales by day', dates: true }, { key: 'items', label: 'Sales by item', dates: true }, { key: 'classes', label: 'Sales by class', dates: true }, { key: 'purchases', label: 'Purchases by supplier', dates: true },
    { key: 'profit', label: 'Profit per item', dates: true, admin: true }, { key: 'used', label: 'Used by the school', dates: true }, { key: 'losses', label: 'Damaged and missing', dates: true }];
  kind: StoreReport = 'stock';
  from: string | null = null;
  to: string | null = null;
  t: LibraryTable | null = null;
  busy = false;
  error = '';

  get kinds() { return this.all.filter(k => !k.admin || this.o.isAdmin); }
  get byDates(): boolean { return !!this.all.find(k => k.key === this.kind)!.dates; }
  private get filter() { return this.byDates ? { from: this.from, to: this.to } : { from: null, to: null }; }

  ngOnInit(): void { this.from = this.o.today.slice(0, 8) + '01'; this.to = this.o.today; this.load(); }
  load(): void {
    const key = () => this.kind + JSON.stringify(this.filter), asked = key();
    this.t = null; this.error = '';
    this.api.report(this.kind, this.filter).subscribe({
      next: t => { if (asked === key()) { this.t = t; this.cdr.markForCheck(); } },
      error: err => { if (asked === key()) { this.error = err?.error?.message ?? 'Could not load the report.'; this.cdr.markForCheck(); } }
    });
  }
  download(format: 'pdf' | 'xlsx'): void {
    this.busy = true;
    const name = this.t!.heading.replace(/ /g, '-');
    this.api.reportFile(this.kind, this.filter, format).subscribe({
      next: b => { this.busy = false; saveBlob(b, `${name}.${format}`); this.cdr.markForCheck(); },
      error: async err => { this.busy = false; this.toast.error('Report', await blobError(err, 'Could not make the file.')); this.cdr.markForCheck(); }
    });
  }
}
