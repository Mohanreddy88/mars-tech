import { Component, OnInit, ChangeDetectorRef, inject } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { ToastService } from '../../../../core/services/toast.service';
import { MoneyPipe } from '../../../../shared/pipes/money.pipe';
import { BranchService, Branch } from '../../../../core/services/branch.service';
import {
  FeeStructure, FeeStructureService, FeeStructuresData, StructureItem, StructureItemKind, StructureTerm, YearOption, splitByPercent
} from '../../../../core/services/fee-structure.service';

import { DateInputComponent } from '../../../../shared/components/date-input/date-input.component';
interface TermRow { name: string; dueDate: string; percent: number | null; }
interface ItemRow { id: number | null; name: string; amount: number | null; }
interface ClassRow { classId: number; name: string; branchId: number | null; amount: number | null; }

interface StructureForm {
  id: number | null;
  name: string;
  notes: string;
  branchId: number | null;
  classes: ClassRow[];
  tuitionTerms: TermRow[];
  transportTerms: TermRow[];
  transport: ItemRow[];
  oneTime: ItemRow[];
  deposits: ItemRow[];
  error: string;
}

/**
 * Fees Master → Fee Structure (India, term-wise fees): a year's yearly tuition per class, transport
 * slabs, one-time admission fees and the refundable deposit, with the terms tuition and transport are
 * paid in — shown like the school's printed fee card (each class's fee per term). Copy to the next
 * year with an increase, and set the next year's fees for the promoted children in one go.
 */
@Component({
  selector: 'app-fee-structure',
  standalone: true,
  imports: [DateInputComponent, CommonModule, FormsModule, MoneyPipe],
  templateUrl: './fee-structure.component.html',
  styleUrls: ['../../school-shared.scss', './fee-structure.component.scss']
})
export class FeeStructureComponent implements OnInit {
  private api = inject(FeeStructureService);
  private toast = inject(ToastService);
  private cdr = inject(ChangeDetectorRef);
  private branchService = inject(BranchService);

  data: FeeStructuresData | null = null;
  loading = true;
  busy = false;
  yearId: number | null = null;
  form: StructureForm | null = null;
  deleting: FeeStructure | null = null;
  copying: { from: FeeStructure; toYearId: number | null; increase: number; error: string } | null = null;
  nextYear: { yearId: number | null; keepDiscount: boolean; result: { created: number; skipped: string[] } | null; error: string } | null = null;

  branches: Branch[] = [];
  get pickBranch(): boolean { return this.branches.length > 0 && !this.branchService.isBranchAdmin && this.branchService.currentBranchId == null; }
  branchName(id: number | null | undefined): string { return id == null ? 'All branches' : this.branches.find(b => b.id === id)?.name ?? ''; }

  ngOnInit(): void {
    this.load();
    this.branchService.load().subscribe(i => { this.branches = (i?.branches ?? []).filter(b => b.isActive); this.cdr.markForCheck(); });
  }

  load(): void {
    this.loading = true;
    this.api.get(this.yearId).subscribe({
      next: d => { this.data = d; this.yearId = d.yearId; this.loading = false; this.cdr.markForCheck(); },
      error: err => {
        this.loading = false;
        this.toast.error('Load Failed', err?.error?.message ?? 'Could not load the fee structure.');
        this.cdr.markForCheck();
      }
    });
  }

  get year(): YearOption | undefined { return this.data?.years.find(y => y.id === this.yearId); }

  // ── Showing a structure like the printed fee card ──

  tuitionTerms(s: FeeStructure): StructureTerm[] { return s.terms.filter(t => t.category === 'Tuition'); }
  transportTerms(s: FeeStructure): StructureTerm[] { return s.terms.filter(t => t.category === 'Transport'); }
  items(s: FeeStructure, kind: StructureItemKind): StructureItem[] { return s.items.filter(i => i.kind === kind); }
  shares(total: number, terms: StructureTerm[]): number[] { return splitByPercent(total, terms.map(t => t.percent)); }

  // ── Editing ──

  add(): void {
    const y = this.year;
    const start = y?.startDate ? new Date(y.startDate) : new Date();
    const at = (months: number) => {
      const d = new Date(start.getFullYear(), start.getMonth() + months, start.getDate());
      return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`;
    };
    this.form = {
      id: null, name: `Fee structure ${y?.name ?? ''}`.trim(), notes: '', branchId: this.branchService.currentBranchId ?? null,
      classes: this.classRows(null),
      tuitionTerms: [
        { name: 'Term 1', dueDate: at(0), percent: 40 },
        { name: 'Term 2', dueDate: at(4), percent: 30 },
        { name: 'Term 3', dueDate: at(8), percent: 30 }
      ],
      transportTerms: [
        { name: 'Instalment 1', dueDate: at(0), percent: 50 },
        { name: 'Instalment 2', dueDate: at(6), percent: 50 }
      ],
      transport: [{ id: null, name: 'Up to 5 km', amount: null }],
      oneTime: [{ id: null, name: 'Registration fee', amount: null }],
      deposits: [{ id: null, name: 'Caution deposit', amount: null }],
      error: ''
    };
  }

  edit(s: FeeStructure): void {
    const row = (i: StructureItem): ItemRow => ({ id: i.id ?? null, name: i.name, amount: i.amount });
    const term = (t: StructureTerm): TermRow => ({ name: t.name, dueDate: t.dueDate, percent: t.percent });
    this.form = {
      id: s.id, name: s.name, notes: s.notes ?? '', branchId: s.branchId,
      classes: this.classRows(s),
      tuitionTerms: this.tuitionTerms(s).map(term),
      transportTerms: this.transportTerms(s).map(term),
      transport: this.items(s, 'Transport').map(row),
      oneTime: this.items(s, 'OneTime').map(row),
      deposits: this.items(s, 'Deposit').map(row),
      error: ''
    };
  }

  private classRows(s: FeeStructure | null): ClassRow[] {
    return (this.data?.classes ?? []).map(c => ({
      classId: c.id, name: c.name, branchId: c.branchId,
      amount: s?.classes.find(x => x.classId === c.id)?.amount ?? null
    }));
  }

  /** The class rows for the structure's branch. */
  formClasses(f: StructureForm): ClassRow[] { return f.classes.filter(c => f.branchId == null || c.branchId == null || c.branchId === f.branchId); }

  /** "↓": the same fee for the next class (Class I to V all ₹2,24,700). */
  copyDown(f: StructureForm, i: number): void {
    const rows = this.formClasses(f);
    if (i + 1 < rows.length) rows[i + 1].amount = rows[i].amount;
  }

  percentTotal(rows: TermRow[]): number { return rows.reduce((a, r) => a + (Number(r.percent) || 0), 0); }

  addTerm(rows: TermRow[], prefix: string): void {
    const last = rows[rows.length - 1];
    rows.push({ name: `${prefix} ${rows.length + 1}`, dueDate: last?.dueDate ?? '', percent: null });
  }

  save(): void {
    const f = this.form;
    if (!f || !this.yearId) return;
    f.error = '';
    if (!f.name.trim()) { f.error = 'Give the fee structure a name.'; return; }
    const items: StructureItem[] = [
      ...f.transport.map(r => ({ id: r.id, kind: 'Transport' as const, name: r.name.trim(), amount: Number(r.amount) || 0 })),
      ...f.oneTime.map(r => ({ id: r.id, kind: 'OneTime' as const, name: r.name.trim(), amount: Number(r.amount) || 0 })),
      ...f.deposits.map(r => ({ id: r.id, kind: 'Deposit' as const, name: r.name.trim(), amount: Number(r.amount) || 0 }))
    ].filter(i => i.name);
    const hasTransport = items.some(i => i.kind === 'Transport');
    const terms: StructureTerm[] = [
      ...f.tuitionTerms.map(t => ({ category: 'Tuition' as const, name: t.name.trim(), dueDate: t.dueDate, percent: Number(t.percent) || 0 })),
      ...(hasTransport ? f.transportTerms.map(t => ({ category: 'Transport' as const, name: t.name.trim(), dueDate: t.dueDate, percent: Number(t.percent) || 0 })) : [])
    ];
    if (this.percentTotal(f.tuitionTerms) !== 100) { f.error = `Tuition terms must add up to 100% (now ${this.percentTotal(f.tuitionTerms)}%).`; return; }
    if (hasTransport && this.percentTotal(f.transportTerms) !== 100) { f.error = `Transport instalments must add up to 100% (now ${this.percentTotal(f.transportTerms)}%).`; return; }
    if (terms.some(t => !t.dueDate)) { f.error = 'Every term needs a due date.'; return; }

    const body = {
      academicYearId: this.yearId, branchId: f.branchId, name: f.name.trim(), notes: f.notes.trim() || null,
      classes: this.formClasses(f).filter(c => (Number(c.amount) || 0) > 0).map(c => ({ classId: c.classId, amount: Number(c.amount) })),
      items, terms
    };
    this.busy = true;
    (f.id ? this.api.update(f.id, body) : this.api.create(body)).subscribe({
      next: () => {
        this.busy = false;
        this.form = null;
        this.toast.success('Saved', f.id ? 'Fee structure changed. Fees already set for children stay as they are — change a child under Fee Collection.' : 'Fee structure added.');
        this.load();
      },
      error: err => { this.busy = false; f.error = err?.error?.message ?? 'Could not save.'; this.cdr.markForCheck(); }
    });
  }

  confirmDelete(): void {
    const s = this.deleting;
    if (!s) return;
    this.busy = true;
    this.api.delete(s.id).subscribe({
      next: () => { this.busy = false; this.deleting = null; this.toast.success('Deleted', `${s.name} was deleted.`); this.load(); },
      error: err => { this.busy = false; this.deleting = null; this.toast.error('Not Deleted', err?.error?.message ?? 'Could not delete.'); this.cdr.markForCheck(); }
    });
  }

  // ── Next year ──

  /** Years after the one shown (newest first in the list). */
  get laterYears(): YearOption[] {
    const y = this.year;
    return (this.data?.years ?? []).filter(x => !y?.startDate || !x.startDate || x.startDate > y.startDate);
  }

  startCopy(s: FeeStructure): void {
    const later = this.laterYears;
    this.copying = { from: s, toYearId: later.length ? later[later.length - 1].id : null, increase: 10, error: '' };
  }

  doCopy(): void {
    const c = this.copying;
    if (!c) return;
    if (!c.toYearId) { c.error = 'Choose the year. Add it under School → Academic Year first.'; return; }
    this.busy = true;
    this.api.copy(c.from.id, c.toYearId, Number(c.increase) || 0).subscribe({
      next: s => {
        this.busy = false;
        this.copying = null;
        this.toast.success('Copied', `${s.name} is ready. Check the due dates and amounts.`);
        this.yearId = s.academicYearId;
        this.load();
      },
      error: err => { this.busy = false; c.error = err?.error?.message ?? 'Could not copy.'; this.cdr.markForCheck(); }
    });
  }

  startNextYear(): void { this.nextYear = { yearId: this.yearId, keepDiscount: true, result: null, error: '' }; }

  doNextYear(): void {
    const n = this.nextYear;
    if (!n?.yearId) return;
    this.busy = true;
    this.api.nextYear(n.yearId, n.keepDiscount).subscribe({
      next: r => { this.busy = false; n.result = r; this.load(); this.cdr.markForCheck(); },
      error: err => { this.busy = false; n.error = err?.error?.message ?? 'Could not set the fees.'; this.cdr.markForCheck(); }
    });
  }
}
