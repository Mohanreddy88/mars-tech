import { ChangeDetectorRef, Component, OnInit, inject } from '@angular/core';
import { CommonModule, Location } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute } from '@angular/router';
import { toSignal } from '@angular/core/rxjs-interop';
import { saveBlob } from '../../../../core/file-preview';
import { BranchService } from '../../../../core/services/branch.service';
import { ExpenseOptions, ExpensesService, MoneyEntry, MoneyFilter, MoneyList, MoneyListData, blobError } from '../../../../core/services/expenses.service';
import { ToastService } from '../../../../core/services/toast.service';
import { DateInputComponent } from '../../../../shared/components/date-input/date-input.component';
import { InputModalComponent } from '../../../../shared/components/input-modal/input-modal.component';
import { MoneyPipe } from '../../../../shared/pipes/money.pipe';
import { DayBookComponent } from '../../components/expenses/day-book.component';
import { ExpenseFormComponent } from '../../components/expenses/expense-form.component';
import { ExpenseSettingsComponent } from '../../components/expenses/expense-settings.component';
import { MoneyReportComponent } from '../../components/expenses/money-report.component';
import { RepeatBillsComponent } from '../../components/expenses/repeat-bills.component';

type Tab = 'day' | 'expenses' | 'income' | 'bank' | 'report';
const LISTS: Partial<Record<Tab, MoneyList>> = { expenses: 'Expense', income: 'Income', bank: 'Transfer' };

/** Expenses & Day Book (India). Admins: everything; staff the school chose: add expenses and see their own. */
@Component({
  selector: 'app-expenses',
  standalone: true,
  imports: [CommonModule, FormsModule, DateInputComponent, InputModalComponent, MoneyPipe, DayBookComponent, ExpenseFormComponent, ExpenseSettingsComponent, MoneyReportComponent, RepeatBillsComponent],
  templateUrl: './expenses.component.html',
  styleUrls: ['../../school-shared.scss', './expenses.component.scss']
})
export class ExpensesComponent implements OnInit {
  private api = inject(ExpensesService);
  private toast = inject(ToastService);
  private cdr = inject(ChangeDetectorRef);
  private route = inject(ActivatedRoute);
  private location = inject(Location);
  readonly branch = toSignal(inject(BranchService).info$);
  readonly tabs: { key: Tab; label: string }[] = [{ key: 'day', label: 'Day book' }, { key: 'expenses', label: 'Expenses' }, { key: 'income', label: 'Other money in' }, { key: 'bank', label: 'Cash and bank' }, { key: 'report', label: 'Reports' }];

  options: ExpenseOptions | null = null;
  error = '';
  tab: Tab = 'day';
  /** Raised after every change, so the day book and report load again. */
  version = 0;
  dayBranch: number | null = null;

  data: MoneyListData | null = null;
  f: MoneyFilter = { kind: 'Expense', from: null, to: null, typeId: null, method: null, busId: null, branchId: null, q: null };

  form: { list: MoneyList; entry: MoneyEntry | null } | null = null;
  repeating = false;
  settings = false;
  cancelling: MoneyEntry | null = null;
  busy = false;

  get list(): MoneyList | null { return LISTS[this.tab] ?? null; }
  get types() { return this.options!.types.filter(t => t.kind === this.f.kind); }
  get filtered(): boolean { const f = this.f; return !!(f.typeId || f.method || f.busId || f.q); }

  ngOnInit(): void { this.loadOptions(true); }

  loadOptions(first = false): void {
    this.api.options().subscribe({
      next: o => {
        this.options = o;
        if (first) {
          const t = this.route.snapshot.queryParamMap.get('tab') as Tab | null;
          this.f.from = o.today.slice(0, 8) + '01'; this.f.to = o.today;
          this.tab = !o.isAdmin ? 'expenses' : t && this.tabs.some(x => x.key === t) ? t : 'day';
          this.showList();
        }
        this.cdr.markForCheck();
      },
      error: err => { this.error = err?.status === 403 ? 'You don\'t have access to expenses. Ask the office.' : err?.error?.message ?? 'Could not load expenses.'; this.cdr.markForCheck(); }
    });
  }

  go(t: Tab): void { this.tab = t; this.location.replaceState('/school/expenses', `tab=${t}`); this.showList(); }
  private showList(): void {
    const kind = this.list;
    if (!kind) return;
    if (this.f.kind !== kind) { this.f = { ...this.f, kind, typeId: null, method: null, busId: null, q: null }; this.data = null; }
    this.load();
  }
  load(): void {
    const asked = JSON.stringify(this.f);
    this.api.list(this.f).subscribe({
      next: d => { if (asked === JSON.stringify(this.f)) { this.data = d; this.cdr.markForCheck(); } },
      error: err => { this.toast.error('Expenses', err?.error?.message ?? 'Could not load the list.'); this.cdr.markForCheck(); }
    });
  }
  setDay(branchId: number): void { queueMicrotask(() => { this.dayBranch = branchId; this.cdr.markForCheck(); }); }
  typeName(id: number): string { return this.options!.types.find(t => t.id === id)?.name ?? 'Other'; }
  branchName(id: number | null): string { return this.options!.branches.find(b => b.id === id)?.name ?? ''; }

  add(): void { this.form = { list: this.list ?? 'Expense', entry: null }; }
  closed(saved: boolean): void { this.form = null; this.repeating = false; if (saved) this.changed(); }
  settingsClosed(saved: boolean): void { this.settings = false; if (saved) this.loadOptions(); }
  private changed(): void { this.version++; if (this.list) this.load(); this.cdr.markForCheck(); }

  cancel(reason: string): void {
    const e = this.cancelling!;
    this.cancelling = null;
    this.api.cancel(e.id, reason).subscribe({
      next: () => { this.toast.success('Cancelled', `${e.voucherNo} is cancelled.${e.dayClosed ? ' Its day is closed, so the correction shows on today\'s page.' : ''}`); this.changed(); },
      error: err => { this.toast.error('Could not cancel', err?.error?.message ?? 'Please try again.'); this.cdr.markForCheck(); }
    });
  }

  open(e: MoneyEntry, what: 'file' | 'voucher'): void {
    this.api.file(e.id, what).subscribe({
      next: b => saveBlob(b, what === 'voucher' ? `Voucher-${e.voucherNo}.pdf` : `Bill-${e.voucherNo}${b.type.includes('pdf') ? '.pdf' : b.type.includes('png') ? '.png' : '.jpg'}`),
      error: async err => this.toast.error('File', await blobError(err, 'Could not open the file.'))
    });
  }
  download(format: 'pdf' | 'xlsx'): void {
    this.busy = true;
    this.api.exportList(this.f, format).subscribe({
      next: b => { this.busy = false; saveBlob(b, `${{ Expense: 'Expenses', Income: 'Other-money-in', Transfer: 'Cash-and-bank' }[this.f.kind]}.${format}`); this.cdr.markForCheck(); },
      error: async err => { this.busy = false; this.toast.error('List', await blobError(err, 'Could not make the list.')); this.cdr.markForCheck(); }
    });
  }
}
