import { Component, OnInit, ChangeDetectorRef, inject } from '@angular/core';
import { CommonModule, DatePipe } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { IndiaPreview, IndiaRateSet, IndiaStatutoryService } from '../../../../core/services/india-statutory.service';
import { ToastService } from '../../../../core/services/toast.service';
import { ConfirmModalComponent } from '../../../../shared/components/confirm-modal/confirm-modal.component';
import { MoneyPipe } from '../../../../shared/pipes/money.pipe';

import { DateInputComponent } from '../../../../shared/components/date-input/date-input.component';
/**
 * Master → Statutory Rates for an Indian company: PF, ESI, Professional Tax (state slabs) and
 * TDS (new regime) by effective date. Payroll uses the set starting on or before the payroll
 * month; when a rate or slab changes, add a new set from that date. "Try it" shows a month's
 * deductions for a salary without saving.
 */
@Component({
  selector: 'app-india-statutory-rates',
  standalone: true,
  imports: [DateInputComponent, CommonModule, FormsModule, DatePipe, MoneyPipe, ConfirmModalComponent],
  templateUrl: './india-statutory-rates.component.html',
  styleUrls: ['./statutory-rates-component.scss', './india-statutory-rates.component.scss']
})
export class IndiaStatutoryRatesComponent implements OnInit {
  private api = inject(IndiaStatutoryService);
  private toast = inject(ToastService);
  private cdr = inject(ChangeDetectorRef);

  sets: IndiaRateSet[] = [];
  loading = true;
  form: IndiaRateSet | null = null;
  error = '';
  saving = false;
  confirmDelete: IndiaRateSet | null = null;

  // Try it
  tryGross = 25000;
  tryBasicDa = 15000;
  tryAge: number | null = 30;
  preview: IndiaPreview | null = null;

  ngOnInit(): void { this.load(); }

  load(): void {
    this.api.list().subscribe({
      next: s => { this.sets = s; this.loading = false; this.cdr.markForCheck(); },
      error: err => { this.loading = false; this.toast.error('Statutory Rates', err?.error?.message ?? 'Could not load.'); this.cdr.markForCheck(); }
    });
  }

  edit(s: IndiaRateSet): void {
    this.form = JSON.parse(JSON.stringify({ ...s, effectiveFrom: s.effectiveFrom.substring(0, 10) }));
    this.error = '';
    this.preview = null;
  }

  /** A new set starting next April, copied from the newest one (change what the government changed). */
  addNew(): void {
    const base = this.sets[0];
    if (!base) return;
    const startYear = new Date().getMonth() >= 3 ? new Date().getFullYear() + 1 : new Date().getFullYear();
    this.edit({ ...base, id: undefined, payrollsUsing: 0, isCurrent: false,
      name: `India FY ${startYear}-${String((startYear + 1) % 100).padStart(2, '0')}`, effectiveFrom: `${startYear}-04-01` });
  }

  addPt(): void { this.form!.ptSlabs.splice(this.form!.ptSlabs.length - 1, 0, { upTo: 0, amount: 0 }); }
  addTds(): void { this.form!.tdsBands.splice(this.form!.tdsBands.length - 1, 0, { upTo: 0, rate: 0 }); }

  private body(): IndiaRateSet {
    const f = this.form!;
    const n = (v: unknown) => Number(v);
    return {
      ...f, name: f.name.trim(), notes: f.notes?.trim() || null,
      pfEmployeeRate: n(f.pfEmployeeRate), pfEmployerRate: n(f.pfEmployerRate), epsRate: n(f.epsRate), pfWageCeiling: n(f.pfWageCeiling),
      epsAgeLimit: n(f.epsAgeLimit), esiEmployeeRate: n(f.esiEmployeeRate), esiEmployerRate: n(f.esiEmployerRate), esiWageLimit: n(f.esiWageLimit),
      ptSlabs: f.ptSlabs.map((s, i) => ({ upTo: i === f.ptSlabs.length - 1 ? null : n(s.upTo), amount: n(s.amount) })),
      tdsBands: f.tdsBands.map((b, i) => ({ upTo: i === f.tdsBands.length - 1 ? null : n(b.upTo), rate: n(b.rate) })),
      tdsStandardDeduction: n(f.tdsStandardDeduction), tdsRebateLimit: n(f.tdsRebateLimit), tdsRebateMax: n(f.tdsRebateMax), tdsCessRate: n(f.tdsCessRate)
    };
  }

  save(): void {
    if (!this.form) return;
    this.saving = true;
    this.error = '';
    const b = this.body();
    (b.id ? this.api.update(b.id, b) : this.api.create(b)).subscribe({
      next: () => { this.saving = false; this.form = null; this.toast.success('Statutory Rates', `${b.name} saved.`); this.load(); },
      error: err => { this.saving = false; this.error = err?.error?.message ?? 'Could not save.'; this.cdr.markForCheck(); }
    });
  }

  tryIt(): void {
    if (!this.form) return;
    this.api.preview(this.body(), Number(this.tryGross) || 0, Number(this.tryBasicDa) || 0, this.tryAge).subscribe({
      next: p => { this.preview = p; this.error = ''; this.cdr.markForCheck(); },
      error: err => { this.error = err?.error?.message ?? 'Could not work it out.'; this.cdr.markForCheck(); }
    });
  }

  remove(): void {
    const s = this.confirmDelete;
    this.confirmDelete = null;
    if (!s?.id) return;
    this.api.delete(s.id).subscribe({
      next: () => { this.toast.success('Statutory Rates', `${s.name} deleted.`); this.load(); },
      error: err => this.toast.error('Statutory Rates', err?.error?.message ?? 'Could not delete.')
    });
  }

  slabText(s: IndiaRateSet): string {
    let from = 0;
    return s.ptSlabs.map(p => {
      const t = p.upTo == null ? `above ₹${from.toLocaleString('en-IN')}: ₹${p.amount}` : `₹${from.toLocaleString('en-IN')}–${p.upTo.toLocaleString('en-IN')}: ₹${p.amount}`;
      from = (p.upTo ?? 0) + 1;
      return t;
    }).join(' · ');
  }
}
