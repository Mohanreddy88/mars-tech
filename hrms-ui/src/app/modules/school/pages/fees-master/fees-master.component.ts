import { Component, OnInit, ChangeDetectorRef, inject } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { ToastService } from '../../../../core/services/toast.service';
import {
  FeeFrequency, FeeHead, FeeHeadSave, FeeHeadsService, FeesMasterData, FeeSessionMonth
} from '../../../../core/services/fee-heads.service';
import { MoneyPipe } from '../../../../shared/pipes/money.pipe';
import { money } from '../../../../core/country';
import { BranchService, Branch } from '../../../../core/services/branch.service';

interface FeeHeadForm {
  id: number | null;
  name: string;
  frequency: FeeFrequency;
  dueDate: string;
  allClasses: boolean;
  amount: number | null;
  autoGenerate: boolean;
  isActive: boolean;
  /** One row per class (amount empty = the fee doesn't apply to that class). */
  classAmounts: { classId: number; name: string; amount: number | null; branchId: number | null }[];
  /** School groups: the branch this fee is for (null = every branch). */
  branchId: number | null;
  error: string;
  field: string;
}

/**
 * School → Fees Master (India schools): the school's fee heads — tuition every month, an ID card
 * every April, an annual charge every August, a trip once — with one amount for every class or an
 * amount per class. Generating adds them to the children's monthly invoices (School → Fee Invoices):
 * automatically when they fall due, for one month, or for the whole April–March session at once.
 * Generating again only adds what is missing.
 */
@Component({
  selector: 'app-fees-master',
  standalone: true,
  imports: [CommonModule, FormsModule, RouterLink, MoneyPipe],
  templateUrl: './fees-master.component.html',
  styleUrls: ['../../school-shared.scss', './fees-master.component.scss']
})
export class FeesMasterComponent implements OnInit {
  private api = inject(FeeHeadsService);
  private toast = inject(ToastService);
  private cdr = inject(ChangeDetectorRef);
  private branchService = inject(BranchService);
  /** School groups: on "All branches" the head office chooses which branch a fee is for. */
  branches: Branch[] = [];
  get pickBranch(): boolean { return this.branches.length > 0 && !this.branchService.isBranchAdmin && this.branchService.currentBranchId == null; }
  branchName(id: number | null | undefined): string { return id == null ? 'All branches' : this.branches.find(b => b.id === id)?.name ?? ''; }
  /** The class rows for the fee's branch (a fee for one branch only lists its classes). */
  classRows(f: FeeHeadForm) { return f.classAmounts.filter(c => f.branchId == null || c.branchId == null || c.branchId === f.branchId); }

  data: FeesMasterData | null = null;
  loading = true;
  busy = false;
  form: FeeHeadForm | null = null;
  deleting: FeeHead | null = null;
  /** Months ticked for "Generate selected months" ("2026-11"). */
  selected = new Set<string>();

  ngOnInit(): void {
    this.load();
    this.branchService.load().subscribe(i => { this.branches = (i?.branches ?? []).filter(b => b.isActive); this.cdr.markForCheck(); });
  }

  load(): void {
    this.api.get().subscribe({
      next: d => {
        this.data = d;
        this.loading = false;
        // Start with the months up to now that still have nothing generated
        if (this.selected.size === 0)
          d.months.filter(m => !m.isFuture && m.lines === 0).forEach(m => this.selected.add(this.key(m)));
        this.cdr.markForCheck();
      },
      error: err => {
        this.loading = false;
        this.toast.error('Fees Master', err?.error?.message ?? 'Could not load the fees.');
        this.cdr.markForCheck();
      }
    });
  }

  // ── list ──

  when(h: FeeHead): string {
    if (h.frequency === 'Monthly') return 'Every month (on the 1st)';
    const d = h.dueDate ? new Date(h.dueDate + 'T00:00:00') : null;
    if (!d) return h.frequency === 'Yearly' ? 'Every year' : 'Once';
    return h.frequency === 'Yearly'
      ? 'Every year on ' + d.toLocaleDateString('en-GB', { day: 'numeric', month: 'short' })
      : 'Once, ' + d.toLocaleDateString('en-GB', { day: 'numeric', month: 'short', year: 'numeric' });
  }

  amountText(h: FeeHead): string {
    if (h.allClasses) return `${money(h.amount)} · all classes`;
    const amounts = h.classes.map(c => c.amount);
    if (amounts.length === 0) return '—';
    const lo = Math.min(...amounts), hi = Math.max(...amounts);
    const n = amounts.length;
    return `${lo === hi ? money(lo) : money(lo) + ' – ' + money(hi)} · ${n} class${n === 1 ? '' : 'es'}`;
  }

  /** Is this head due in the current month (so "Add to this month" makes sense)? */
  dueThisMonth(h: FeeHead): boolean {
    if (!this.data || !h.isActive) return false;
    if (h.frequency === 'Monthly') return true;
    if (!h.dueDate) return false;
    const [y, m] = h.dueDate.split('-').map(Number);
    const [ty, tm] = this.data.today.split('-').map(Number);
    return h.frequency === 'Yearly' ? m === tm && ty >= y : y === ty && m === tm;
  }

  generateNow(h: FeeHead): void {
    if (!this.data) return;
    const [year, month] = this.data.today.split('-').map(Number);
    this.runGenerate([{ year, month }], h.id, h.name);
  }

  toggle(h: FeeHead): void {
    this.api.save(h.id, { ...h, isActive: !h.isActive }).subscribe({
      next: () => { this.toast.success(h.isActive ? 'Switched off' : 'Switched on', h.name); this.load(); },
      error: err => this.toast.error('Fees Master', err?.error?.message ?? 'Could not save.')
    });
  }

  confirmDelete(): void {
    const h = this.deleting;
    if (!h) return;
    this.busy = true;
    this.api.delete(h.id).subscribe({
      next: r => { this.busy = false; this.deleting = null; this.toast.success(r.deleted ? 'Deleted' : 'Switched off', r.message); this.load(); },
      error: err => { this.busy = false; this.toast.error('Delete', err?.error?.message ?? 'Could not delete.'); this.cdr.markForCheck(); }
    });
  }

  // ── session months ──

  key(m: { year: number; month: number }): string { return `${m.year}-${m.month}`; }

  toggleMonth(m: FeeSessionMonth): void {
    const k = this.key(m);
    this.selected.has(k) ? this.selected.delete(k) : this.selected.add(k);
  }

  selectAll(on: boolean): void {
    this.selected.clear();
    if (on) this.data?.months.forEach(m => this.selected.add(this.key(m)));
  }

  generateSelected(): void {
    const months = (this.data?.months ?? []).filter(m => this.selected.has(this.key(m))).map(m => ({ year: m.year, month: m.month }));
    if (months.length === 0) { this.toast.error('Generate', 'Tick at least one month.'); return; }
    this.runGenerate(months);
  }

  private runGenerate(months: { year: number; month: number }[], headId?: number, headName?: string): void {
    this.busy = true;
    this.api.generate(months, headId).subscribe({
      next: r => {
        this.busy = false;
        if (r.linesAdded === 0)
          this.toast.success('Nothing to add', headName ? `${headName} is already on every invoice this month.` : 'Those months already have every fee.');
        else
          this.toast.success('Fees generated',
            `${r.linesAdded} fee${r.linesAdded === 1 ? '' : 's'} added (${money(r.amountAdded)})` +
            (r.invoicesCreated ? `, ${r.invoicesCreated} new invoice${r.invoicesCreated === 1 ? '' : 's'}` : '') + '.');
        if (!headId) this.selected.clear();
        this.load();
      },
      error: err => { this.busy = false; this.toast.error('Generate', err?.error?.message ?? 'Could not generate the fees.'); this.cdr.markForCheck(); }
    });
  }

  // ── form ──

  add(): void { this.form = this.toForm(null); }
  edit(h: FeeHead): void { this.form = this.toForm(h); }
  close(): void { if (!this.busy) this.form = null; }

  private toForm(h: FeeHead | null): FeeHeadForm {
    const classes = this.data?.classes ?? [];
    return {
      id: h?.id ?? null,
      name: h?.name ?? '',
      frequency: h?.frequency ?? 'Monthly',
      dueDate: h?.dueDate ?? this.data?.today ?? '',
      allClasses: h?.allClasses ?? true,
      amount: h?.allClasses ? h.amount : null,
      autoGenerate: h?.autoGenerate ?? true,
      isActive: h?.isActive ?? true,
      classAmounts: classes.map(c => ({ classId: c.id, name: this.pickBranch && c.branchName ? `${c.name} · ${c.branchName}` : c.name,
        amount: h?.classes.find(x => x.classId === c.id)?.amount ?? null, branchId: c.branchId ?? null })),
      branchId: h ? (h.branchId ?? null) : null,
      error: '', field: ''
    };
  }

  /** Fill every empty class amount with the first amount entered (quick start for per-class fees). */
  fillDown(f: FeeHeadForm): void {
    const first = f.classAmounts.find(c => c.amount != null && c.amount > 0)?.amount;
    if (!first) return;
    f.classAmounts.forEach(c => { if (c.amount == null || c.amount <= 0) c.amount = first; });
  }

  /** Enter in a class amount moves to the next one (like a spreadsheet). */
  nextAmount(event: Event, index: number): void {
    event.preventDefault();
    document.getElementById(`fh-class-${index + 1}`)?.focus();
  }

  save(): void {
    const f = this.form;
    if (!f) return;
    f.error = ''; f.field = '';
    if (!f.name.trim()) { f.error = 'Enter the fee name, e.g. Tuition fee.'; f.field = 'name'; return; }
    if (f.frequency !== 'Monthly' && !f.dueDate) { f.error = 'Choose the date this fee falls due.'; f.field = 'dueDate'; return; }
    if (f.allClasses && !(f.amount && f.amount > 0)) { f.error = 'Enter the amount.'; f.field = 'amount'; return; }
    if (!f.allClasses && !f.classAmounts.some(c => c.amount && c.amount > 0)) {
      f.error = 'Enter the amount for at least one class.'; f.field = 'classes'; return;
    }
    const body: FeeHeadSave = {
      name: f.name.trim(),
      frequency: f.frequency,
      dueDate: f.frequency === 'Monthly' ? null : f.dueDate,
      allClasses: f.allClasses,
      amount: f.allClasses ? Number(f.amount) : 0,
      autoGenerate: f.autoGenerate,
      isActive: f.isActive,
      classes: f.allClasses ? [] : this.classRows(f).filter(c => c.amount && c.amount > 0).map(c => ({ classId: c.classId, amount: Number(c.amount) })),
      branchId: f.branchId
    };
    this.busy = true;
    this.api.save(f.id, body).subscribe({
      next: () => {
        this.busy = false;
        this.form = null;
        this.toast.success('Saved', f.id ? `${body.name} was updated.` : `${body.name} was added.`);
        this.load();
      },
      error: err => {
        this.busy = false;
        f.error = err?.error?.message ?? 'Could not save.';
        f.field = err?.error?.field ?? '';
        this.cdr.markForCheck();
      }
    });
  }
}
