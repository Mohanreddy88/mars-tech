import { Component, OnInit, ChangeDetectorRef, inject } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { Observable } from 'rxjs';
import { IndiaReturns, IndiaReturnsService } from '../../../../core/services/india-returns.service';
import { saveBlob } from '../../../../core/services/admission.service';
import { ToastService } from '../../../../core/services/toast.service';
import { MoneyPipe } from '../../../../shared/pipes/money.pipe';

type Tab = 'pf' | 'esi' | 'pt';

/**
 * Payroll → India Returns: the month's PF ECR file (EPFO portal), ESI contribution sheet (ESIC
 * portal) and professional tax summary, from the saved payrolls. Nothing is recalculated here.
 */
@Component({
  selector: 'app-india-returns',
  standalone: true,
  imports: [CommonModule, FormsModule, MoneyPipe],
  templateUrl: './india-returns.component.html',
  styleUrls: ['./india-returns.component.scss']
})
export class IndiaReturnsComponent implements OnInit {
  private api = inject(IndiaReturnsService);
  private toast = inject(ToastService);
  private cdr = inject(ChangeDetectorRef);

  readonly months = ['January', 'February', 'March', 'April', 'May', 'June', 'July', 'August', 'September', 'October', 'November', 'December'];
  years: number[] = [];
  month: number;
  year: number;
  tab: Tab = 'pf';

  data: IndiaReturns | null = null;
  loading = false;
  error = '';
  downloading = '';

  constructor() {
    // Returns are filed for the month just paid: start on last month
    const d = new Date();
    d.setDate(1);
    d.setMonth(d.getMonth() - 1);
    this.month = d.getMonth() + 1;
    this.year = d.getFullYear();
    const now = new Date().getFullYear();
    for (let y = now - 3; y <= now; y++) this.years.push(y);
  }

  ngOnInit(): void { this.load(); }

  load(): void {
    this.loading = true;
    this.error = '';
    this.api.get(this.year, this.month).subscribe({
      next: d => { this.data = d; this.loading = false; this.cdr.detectChanges(); },
      error: err => {
        this.data = null;
        this.loading = false;
        this.error = err?.error?.message ?? 'Could not load the returns.';
        this.cdr.detectChanges();
      }
    });
  }

  get monthLabel(): string { return `${this.months[this.month - 1]} ${this.year}`; }

  hasUan(uan: string | null): boolean { return (uan ?? '').replace(/\D/g, '').length === 12; }
  hasIp(ip: string | null): boolean { const n = (ip ?? '').replace(/\D/g, '').length; return n === 10 || n === 17; }

  get uanMissing(): number { return this.data?.pf.rows.filter(r => !this.hasUan(r.uan)).length ?? 0; }

  downloadPf(): void {
    this.download('pf', this.api.pfEcr(this.year, this.month), `PF_ECR_${this.year}_${this.pad(this.month)}.txt`);
  }
  downloadEsi(): void {
    this.download('esi', this.api.esi(this.year, this.month), `ESI_Contribution_${this.year}_${this.pad(this.month)}.xlsx`);
  }
  downloadPt(format: 'pdf' | 'xlsx'): void {
    this.download('pt-' + format, this.api.pt(this.year, this.month, format), `Professional_Tax_${this.year}_${this.pad(this.month)}.${format}`);
  }

  private download(key: string, call: Observable<Blob>, name: string): void {
    this.downloading = key;
    call.subscribe({
      next: b => { saveBlob(b, name); this.downloading = ''; this.cdr.detectChanges(); },
      error: () => { this.downloading = ''; this.toast.error('Download', 'Could not create the file.'); this.cdr.detectChanges(); }
    });
  }

  private pad(n: number): string { return String(n).padStart(2, '0'); }
}
