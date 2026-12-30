import { ChangeDetectorRef, Component, Input, inject } from '@angular/core';
import { CommonModule } from '@angular/common';
import { saveBlob } from '../../../../core/file-preview';
import { EnquiryReport, EnquiryReportRow, EnquiryService } from '../../../../core/services/enquiry.service';
import { ToastService } from '../../../../core/services/toast.service';

/** One academic year's enquiries by class, source and person, and why parents didn't join (admins). */
@Component({
  selector: 'app-enquiry-report',
  standalone: true,
  imports: [CommonModule],
  template: `
    @if (error) { <div class="alert alert-danger">{{ error }}</div> }
    @else if (!r) { <div class="text-center py-5"><div class="spinner-border text-primary"></div></div> }
    @else if (!r.total.total) { <div class="table-card empty-state"><i class="bi bi-bar-chart"></i><h5>No enquiries for {{ r.year }}</h5></div> }
    @else {
      <div class="stat-tiles">
        <div class="stat-tile"><i class="bi bi-telephone"></i><div><div class="label">Enquiries</div><div class="value">{{ r.total.total }}</div></div></div>
        <div class="stat-tile tone-green"><i class="bi bi-person-check"></i><div><div class="label">Admitted</div><div class="value">{{ r.total.admitted }}</div><div class="sub">{{ percent(r.total) }}% of enquiries</div></div></div>
        <div class="stat-tile tone-amber"><i class="bi bi-hourglass-split"></i><div><div class="label">Still open</div><div class="value">{{ r.total.open }}</div></div></div>
        <div class="stat-tile tone-red"><i class="bi bi-person-x"></i><div><div class="label">Not joining</div><div class="value">{{ r.total.notJoining }}</div></div></div>
      </div>
      <div class="text-end mb-3"><button class="btn btn-outline-primary btn-sm" (click)="excel()" [disabled]="busy"><i class="bi bi-file-earmark-excel"></i> Excel</button></div>
      <div class="grid">
        @for (t of tables; track t.title) {
          <div class="table-card">
            <table class="table mb-0">
              <thead><tr><th>{{ t.title }}</th><th class="n">Enquiries</th><th class="n">Admitted</th><th class="n">Not joining</th><th class="n">Open</th></tr></thead>
              <tbody>@for (x of t.rows; track x.name) { <tr><td>{{ x.name }}</td><td class="n">{{ x.total }}</td><td class="n">{{ x.admitted }}</td><td class="n">{{ x.notJoining }}</td><td class="n">{{ x.open }}</td></tr> }</tbody>
            </table>
          </div>
        }
        @if (r.reasons.length) {
          <div class="table-card">
            <table class="table mb-0">
              <thead><tr><th>Why not joining</th><th class="n">Enquiries</th></tr></thead>
              <tbody>@for (x of r.reasons; track x.name) { <tr><td>{{ x.name }}</td><td class="n">{{ x.count }}</td></tr> }</tbody>
            </table>
          </div>
        }
      </div>
    }`,
  styles: [`.grid { display: grid; grid-template-columns: repeat(auto-fit, minmax(min(100%, 440px), 1fr)); gap: 14px; align-items: start; }
    .table-card table { min-width: 400px; } .n { text-align: right; }`],
  styleUrls: ['../../school-shared.scss']
})
export class EnquiryReportComponent {
  private api = inject(EnquiryService);
  private toast = inject(ToastService);
  private cdr = inject(ChangeDetectorRef);

  r: EnquiryReport | null = null;
  error = '';
  busy = false;
  tables: { title: string; rows: EnquiryReportRow[] }[] = [];
  private asked = '';

  @Input({ required: true }) set year(y: string) {
    this.asked = y; this.r = null; this.error = '';
    this.api.report(y).subscribe({
      next: r => {
        if (this.asked !== y) return;
        this.r = r;
        this.tables = [{ title: 'Class', rows: r.byClass }, { title: 'How they heard', rows: r.bySource }, { title: 'Handled by', rows: r.byPerson }];
        this.cdr.markForCheck();
      },
      error: err => { if (this.asked === y) { this.error = err?.error?.message ?? 'Could not load the report.'; this.cdr.markForCheck(); } }
    });
  }

  percent(x: EnquiryReportRow): number { return Math.round(100 * x.admitted / x.total); }

  excel(): void {
    this.busy = true;
    const y = this.asked;
    this.api.exportReport(y).subscribe({
      next: b => { this.busy = false; saveBlob(b, `Enquiries-${y}.xlsx`); this.cdr.markForCheck(); },
      error: () => { this.busy = false; this.toast.error('Excel', 'Could not make the file.'); this.cdr.markForCheck(); }
    });
  }
}
