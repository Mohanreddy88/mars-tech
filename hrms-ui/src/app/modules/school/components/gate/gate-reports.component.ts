import { ChangeDetectorRef, Component, Input, OnInit, inject } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { saveBlob } from '../../../../core/file-preview';
import { blobError } from '../../../../core/services/expenses.service';
import { GateOverview, GateReport, GateService } from '../../../../core/services/gate.service';
import { LibraryTable } from '../../../../core/services/library.service';
import { ToastService } from '../../../../core/services/toast.service';
import { DateInputComponent } from '../../../../shared/components/date-input/date-input.component';
import { LibraryTableComponent } from '../library/library-table.component';

@Component({
  selector: 'app-gate-reports',
  standalone: true,
  imports: [FormsModule, DateInputComponent, LibraryTableComponent],
  styleUrls: ['../../school-shared.scss'],
  styles: [`.dates { display: flex; align-items: center; gap: 8px; font-size: 14px; app-date-input { width: 160px; } } .right { display: inline-flex; gap: 8px; margin-left: auto; }`],
  template: `
    <div class="filters-row">
      <select [(ngModel)]="kind" (ngModelChange)="load()" aria-label="Report">@for (k of kinds; track k.key) { <option [ngValue]="k.key">{{ k.label }}</option> }</select>
      <span class="dates"><app-date-input ariaLabel="From" [(ngModel)]="from" (ngModelChange)="load()" [max]="o.today" /> to <app-date-input ariaLabel="To" [(ngModel)]="to" (ngModelChange)="load()" [max]="o.today" /></span>
      @if (kind === 'visitors' || kind === 'hosts') { <select [(ngModel)]="purpose" (ngModelChange)="load()" aria-label="Purpose"><option value="">Every purpose</option>@for (p of o.purposes; track p) { <option>{{ p }}</option> }</select> }
      <span class="right"><button class="btn btn-sm btn-outline-primary" (click)="download('pdf')" [disabled]="busy || !t?.rows?.length"><i class="bi bi-file-earmark-pdf"></i> PDF</button>
        <button class="btn btn-sm btn-outline-primary" (click)="download('xlsx')" [disabled]="busy || !t?.rows?.length"><i class="bi bi-file-earmark-excel"></i> Excel</button></span>
    </div>
    @if (error) { <div class="alert alert-danger">{{ error }}</div> }
    @else if (!t) { <div class="text-center py-5"><div class="spinner-border text-primary"></div></div> }
    @else { <app-library-table [t]="t" /> }`
})
export class GateReportsComponent implements OnInit {
  @Input({ required: true }) o!: GateOverview;
  private api = inject(GateService);
  private toast = inject(ToastService);
  private cdr = inject(ChangeDetectorRef);
  readonly kinds: { key: GateReport; label: string }[] = [{ key: 'visitors', label: 'Visitors' }, { key: 'purposes', label: 'Visitors by purpose' }, { key: 'hosts', label: 'Visitors by person met' }, { key: 'open', label: 'Never signed out' },
    { key: 'children', label: 'Children who left early' }, { key: 'staff', label: 'Staff who went out' }];
  kind: GateReport = 'visitors';
  from: string | null = null;
  to: string | null = null;
  purpose = '';
  t: LibraryTable | null = null;
  busy = false;
  error = '';
  private get filter() { return { from: this.from, to: this.to, purpose: this.kind === 'visitors' || this.kind === 'hosts' ? this.purpose : '' }; }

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
