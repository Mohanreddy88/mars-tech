import { ChangeDetectorRef, Component, Input, OnInit, inject } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { saveBlob } from '../../../../core/file-preview';
import { blobError } from '../../../../core/services/expenses.service';
import { LibraryOverview, LibraryReport, LibraryService, LibraryTable, ReportFilter } from '../../../../core/services/library.service';
import { ToastService } from '../../../../core/services/toast.service';
import { DateInputComponent } from '../../../../shared/components/date-input/date-input.component';
import { LibraryTableComponent } from './library-table.component';

@Component({
  selector: 'app-library-reports',
  standalone: true,
  imports: [FormsModule, DateInputComponent, LibraryTableComponent],
  styleUrls: ['../../school-shared.scss'],
  styles: [`.dates { display: flex; align-items: center; gap: 8px; font-size: 14px; app-date-input { width: 160px; } } .right { display: inline-flex; gap: 8px; margin-left: auto; }`],
  template: `
    <div class="filters-row">
      <select [(ngModel)]="kind" (ngModelChange)="load()" aria-label="Report">@for (k of kinds; track k.key) { <option [ngValue]="k.key">{{ k.label }}</option> }</select>
      @if (byClass) { <select [(ngModel)]="f.classId" (ngModelChange)="load()" aria-label="Class"><option [ngValue]="null">All classes and staff</option>@for (c of o.classes; track c.id) { <option [ngValue]="c.id">{{ c.name }}</option> }</select> }
      @if (byDates) { <span class="dates"><app-date-input ariaLabel="From" [(ngModel)]="f.from" (ngModelChange)="load()" [max]="o.today" /> to <app-date-input ariaLabel="To" [(ngModel)]="f.to" (ngModelChange)="load()" [max]="o.today" /></span> }
      <span class="right"><button class="btn btn-sm btn-outline-primary" (click)="download('pdf')" [disabled]="busy || !t?.rows?.length"><i class="bi bi-file-earmark-pdf"></i> PDF</button>
        <button class="btn btn-sm btn-outline-primary" (click)="download('xlsx')" [disabled]="busy || !t?.rows?.length"><i class="bi bi-file-earmark-excel"></i> Excel</button></span>
    </div>
    @if (error) { <div class="alert alert-danger">{{ error }}</div> }
    @else if (!t) { <div class="text-center py-5"><div class="spinner-border text-primary"></div></div> }
    @else { <app-library-table [t]="t" /> }`
})
export class LibraryReportsComponent implements OnInit {
  @Input({ required: true }) o!: LibraryOverview;
  @Input() kind: LibraryReport = 'late';
  private api = inject(LibraryService);
  private toast = inject(ToastService);
  private cdr = inject(ChangeDetectorRef);
  readonly kinds: { key: LibraryReport; label: string }[] = [{ key: 'late', label: 'Late books' }, { key: 'out', label: 'Books given out' }, { key: 'register', label: 'Accession register' },
    { key: 'popular', label: 'Most read books' }, { key: 'unread', label: 'Books nobody borrowed' }, { key: 'lost', label: 'Lost and damaged books' }];
  f: ReportFilter = { from: null, to: null, classId: null };
  t: LibraryTable | null = null;
  busy = false;
  error = '';

  get byClass(): boolean { return this.kind === 'late' || this.kind === 'out'; }
  get byDates(): boolean { return this.kind === 'popular' || this.kind === 'unread'; }
  /** Only what the chosen report uses. */
  private get filter(): ReportFilter { return { from: this.byDates ? this.f.from : null, to: this.byDates ? this.f.to : null, classId: this.byClass ? this.f.classId : null }; }

  ngOnInit(): void {
    const [y, m] = this.o.today.split('-').map(Number);
    this.f.from = `${m >= 4 ? y : y - 1}-04-01`; this.f.to = this.o.today;   // this academic year
    this.load();
  }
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
