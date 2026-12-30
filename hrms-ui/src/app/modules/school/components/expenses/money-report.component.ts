import { ChangeDetectorRef, Component, Input, OnChanges, inject } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { saveBlob } from '../../../../core/file-preview';
import { ExpensesService, MoneyReport, MoneyRow, MoneySum, blobError } from '../../../../core/services/expenses.service';
import { ToastService } from '../../../../core/services/toast.service';
import { DateInputComponent } from '../../../../shared/components/date-input/date-input.component';
import { MoneyPipe } from '../../../../shared/pipes/money.pipe';

/** Money in and out: by month, type, bus and branch. */
@Component({
  selector: 'app-money-report',
  standalone: true,
  imports: [CommonModule, FormsModule, DateInputComponent, MoneyPipe],
  styleUrls: ['../../school-shared.scss'],
  styles: [`.dates { display: flex; align-items: center; gap: 8px; font-size: 14px; app-date-input { width: 160px; } } .right { display: inline-flex; gap: 8px; margin-left: auto; }
    .num th:not(:first-child), .num td:not(:first-child) { text-align: right; white-space: nowrap; } tr.total td { font-weight: 700; background: #f8fafc; } .neg { color: #b91c1c; }
    .three { display: grid; grid-template-columns: repeat(auto-fit, minmax(300px, 1fr)); gap: 16px; margin: 16px 0; align-items: start; }
    .sums { background: #fff; border-radius: 14px; padding: 16px 18px; box-shadow: 0 1px 2px rgba(15, 23, 42, .05), 0 2px 8px rgba(15, 23, 42, .04); h5 { font-size: 15.5px; font-weight: 700; margin: 0 0 10px; } }
    .row1 { display: flex; justify-content: space-between; gap: 10px; font-size: 14px; margin-top: 10px; } .bar { height: 6px; border-radius: 3px; background: #f1f5f9; margin-top: 4px; overflow: hidden; span { display: block; height: 100%; border-radius: 3px; background: var(--area, #15803d); } }`],
  template: `
    <div class="filters-row">
      <select [(ngModel)]="period" (ngModelChange)="pick()" aria-label="Period">
        <option value="year">This academic year</option><option value="last">Last academic year</option><option value="month">This month</option><option value="lastMonth">Last month</option><option value="own">Choose dates</option></select>
      @if (period === 'own') { <span class="dates"><app-date-input ariaLabel="From" [(ngModel)]="from" (ngModelChange)="load()" /> to <app-date-input ariaLabel="To" [(ngModel)]="to" (ngModelChange)="load()" /></span> }
      <span class="right"><button class="btn btn-sm btn-outline-primary" (click)="download('pdf')" [disabled]="busy || !r"><i class="bi bi-file-earmark-pdf"></i> PDF</button>
        <button class="btn btn-sm btn-outline-primary" (click)="download('xlsx')" [disabled]="busy || !r"><i class="bi bi-file-earmark-excel"></i> Excel</button></span>
    </div>
    @if (error) { <div class="alert alert-danger">{{ error }}</div> }
    @else if (!r) { <div class="text-center py-5"><div class="spinner-border text-primary"></div></div> }
    @else if (!r.startDate) { <div class="table-card empty-state"><i class="bi bi-bar-chart"></i><h5>No report yet</h5><p>Start the day book first. The report counts money from that day on.</p></div> }
    @else {
      @if (r.startDate > from) { <p class="cell-sub">Counted from {{ r.startDate | date: 'dd-MM-yyyy' }}, the first day of the day book.</p> }
      <div class="stat-tiles">
        <div class="stat-tile tone-green"><i class="bi bi-box-arrow-in-down"></i><div><div class="label">Fees</div><div class="value">{{ r.total.fees | money }}</div></div></div>
        <div class="stat-tile tone-blue"><i class="bi bi-plus-circle"></i><div><div class="label">Other money in</div><div class="value">{{ r.total.other | money }}</div></div></div>
        <div class="stat-tile tone-orange"><i class="bi bi-box-arrow-up"></i><div><div class="label">Expenses</div><div class="value">{{ r.total.expenses | money }}</div>@if (r.total.refunds) { <div class="sub">and {{ r.total.refunds | money }} deposits returned</div> }</div></div>
        <div class="stat-tile" [class.tone-red]="r.total.left < 0" [class.tone-purple]="r.total.left >= 0"><i class="bi bi-wallet2"></i><div><div class="label">Left</div><div class="value">{{ r.total.left | money }}</div></div></div>
      </div>
      <ng-container *ngTemplateOutlet="table; context: { $implicit: r.months, first: 'Month', total: r.total }" />
      @if (r.cashDifference) { <p class="cell-sub mt-2">Cash counted when closing days: {{ r.cashDifference < 0 ? 'short by' : 'extra' }} {{ (r.cashDifference < 0 ? -r.cashDifference : r.cashDifference) | money }} in all. It is not part of the figures above.</p> }
      <div class="three">
        <ng-container *ngTemplateOutlet="sums; context: { $implicit: r.expenseTypes, title: 'Expenses by type' }" />
        <ng-container *ngTemplateOutlet="sums; context: { $implicit: r.incomeTypes, title: 'Other money in' }" />
        <ng-container *ngTemplateOutlet="sums; context: { $implicit: r.buses, title: 'Expenses by bus' }" />
      </div>
      @if (r.branches.length) { <ng-container *ngTemplateOutlet="table; context: { $implicit: r.branches, first: 'Branch', total: null }" /> }
    }
    <ng-template #table let-rows let-first="first" let-total="total">
      <div class="table-card"><table class="table align-middle mb-0 num"><thead><tr><th>{{ first }}</th><th>Fees</th><th>Other money in</th><th>Expenses</th><th>Deposits returned</th><th>Left</th></tr></thead>
        <tbody>@for (m of withTotal(rows, total); track $index) { <tr [class.total]="m === total"><td>{{ m.name }}</td><td>{{ m.fees | money }}</td><td>{{ m.other | money }}</td><td>{{ m.expenses | money }}</td><td>{{ m.refunds | money }}</td><td [class.neg]="m.left < 0">{{ m.left | money }}</td></tr> }</tbody></table></div>
    </ng-template>
    <ng-template #sums let-rows let-title="title">
      @if (rows.length) { <section class="sums"><h5>{{ title }}</h5>@for (x of rows; track x.name) { <div class="row1"><span>{{ x.name }}</span><strong>{{ x.amount | money }}</strong></div><div class="bar"><span [style.width.%]="share(x, rows)"></span></div> }</section> }
    </ng-template>`
})
export class MoneyReportComponent implements OnChanges {
  @Input({ required: true }) today!: string;
  @Input() branchId: number | null = null;
  @Input() version = 0;
  private api = inject(ExpensesService);
  private toast = inject(ToastService);
  private cdr = inject(ChangeDetectorRef);
  period = 'year';
  from = '';
  to = '';
  r: MoneyReport | null = null;
  busy = false;
  error = '';

  ngOnChanges(): void { if (this.from) this.load(); else this.pick(); }
  withTotal(rows: MoneyRow[], total: MoneyRow | null): MoneyRow[] { return total ? [...rows, total] : rows; }
  share(x: MoneySum, rows: MoneySum[]): number { return Math.max(0, x.amount * 100 / Math.max(...rows.map(r => r.amount), 1)); }

  pick(): void {
    if (this.period === 'own') return;
    const [y, m] = this.today.split('-').map(Number);
    const day = (year: number, month: number, d: number) => new Date(Date.UTC(year, month - 1, d)).toISOString().slice(0, 10);
    const start = m >= 4 ? y : y - 1;   // April to March
    [this.from, this.to] = this.period === 'year' ? [day(start, 4, 1), this.today] : this.period === 'last' ? [day(start - 1, 4, 1), day(start, 3, 31)]
      : this.period === 'month' ? [day(y, m, 1), this.today] : [day(y, m - 1, 1), day(y, m, 0)];
    this.load();
  }

  load(): void {
    if (!this.from || !this.to) return;
    this.busy = true;
    const asked = `${this.from}|${this.to}|${this.branchId}`;
    const still = () => asked === `${this.from}|${this.to}|${this.branchId}`;
    this.api.report(this.from, this.to, this.branchId).subscribe({
      next: r => { if (!still()) return; this.r = r; this.busy = false; this.error = ''; this.cdr.markForCheck(); },
      error: err => { if (!still()) return; this.busy = false; this.error = err?.error?.message ?? 'Could not load the report.'; this.cdr.markForCheck(); }
    });
  }

  download(format: 'pdf' | 'xlsx'): void {
    this.busy = true;
    this.api.exportReport(this.from, this.to, this.branchId, format).subscribe({
      next: b => { this.busy = false; saveBlob(b, `Money-in-and-out.${format}`); this.cdr.markForCheck(); },
      error: async err => { this.busy = false; this.toast.error('Report', await blobError(err, 'Could not make the file.')); this.cdr.markForCheck(); }
    });
  }
}
