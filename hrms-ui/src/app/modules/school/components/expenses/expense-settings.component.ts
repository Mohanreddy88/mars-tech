import { ChangeDetectorRef, Component, EventEmitter, OnInit, Output, inject } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ExpenseSettings, ExpensesService, MoneyType } from '../../../../core/services/expenses.service';
import { ToastService } from '../../../../core/services/toast.service';

/** Expense settings (head office): which staff may add expenses, the notice amount, and the types. */
@Component({
  selector: 'app-expense-settings',
  standalone: true,
  imports: [FormsModule],
  styleUrls: ['../../school-shared.scss'],
  styles: [`.hint { font-size: 12px; color: #6b7280; margin: 4px 0 10px; } .kinds { display: flex; gap: 8px; margin-bottom: 10px; }
    .types { border: 1px solid #e5e7eb; border-radius: 10px; max-height: 260px; overflow-y: auto; }
    .type { display: flex; align-items: center; gap: 12px; padding: 7px 12px; font-size: 14px; border-bottom: 1px solid #f1f5f9; &:last-child { border: 0; } &.off .nm { color: #94a3b8; text-decoration: line-through; }
      .nm { flex: 1; min-width: 0; } label { display: flex; gap: 6px; align-items: center; font-size: 12.5px; color: #475569; margin: 0; white-space: nowrap; } }
    .new { display: flex; gap: 8px; margin-top: 10px; input { flex: 1; padding: 8px 12px; border: 1.5px solid #d1d5db; border-radius: 8px; font-size: 14px; } }`],
  template: `
    <div class="modal-overlay"><div class="modal-box" role="dialog" aria-label="Expense settings">
      <div class="modal-header-row"><h5>Expense settings</h5>
        <button class="btn-close-modal" (click)="closed.emit(changed)" [disabled]="busy" aria-label="Close"><i class="bi bi-x-lg"></i></button></div>
      <div class="modal-form">
        @if (error) { <div class="alert alert-danger py-2">{{ error }}</div> }
        @if (s; as s) {
          <div class="section-title">Staff who may add expenses</div>
          <div class="hint">Admins always can. Staff you tick can add expenses and see only their own. They can't cancel, close a day or see reports.</div>
          <div class="pick-list">
            @for (p of s.staff; track p.userId) { <label><input type="checkbox" [(ngModel)]="p.chosen" /> {{ p.name }}</label> }
            @empty { <div class="hint p-2">No staff logins found.</div> }
          </div>
          <div class="form-group mt-3"><label for="s-from">Tell admins about a staff expense from (₹)</label><input id="s-from" type="number" min="0" step="100" [(ngModel)]="s.notifyFrom" />
            <div class="hint">0 means no notices.</div></div>
          <div class="section-title">Types</div>
          <div class="kinds"><button type="button" class="btn btn-sm" [class.btn-primary]="kind === 'Expense'" [class.btn-outline-secondary]="kind !== 'Expense'" (click)="kind = 'Expense'">Expenses</button>
            <button type="button" class="btn btn-sm" [class.btn-primary]="kind === 'Income'" [class.btn-outline-secondary]="kind !== 'Income'" (click)="kind = 'Income'">Other money in</button></div>
          <div class="types">
            @for (t of types; track t.id) {
              <div class="type" [class.off]="!t.isActive"><span class="nm">{{ t.name }}</span>
                @if (kind === 'Expense') { <label><input type="checkbox" [checked]="t.monthly" [disabled]="busy" (change)="saveType(t, { monthly: !t.monthly })" /> Every month</label> }
                <label><input type="checkbox" [checked]="t.isActive" [disabled]="busy" (change)="saveType(t, { isActive: !t.isActive })" /> In use</label></div>
            }
          </div>
          <form class="new" (ngSubmit)="addType()"><input type="text" name="newType" maxlength="60" [(ngModel)]="newType" placeholder="New type" aria-label="New type" autocomplete="off" /><button class="btn btn-outline-primary" [disabled]="busy || !newType.trim()">Add</button></form>
        } @else if (!error) { <div class="text-center py-4"><div class="spinner-border text-primary"></div></div> }
      </div>
      <div class="modal-footer-row">
        <button class="btn btn-secondary" (click)="closed.emit(changed)" [disabled]="busy">Close</button>
        <button class="btn btn-primary" (click)="save()" [disabled]="!s || busy">@if (busy) { <span class="spinner-border spinner-border-sm me-1"></span> } Save</button>
      </div>
    </div></div>`
})
export class ExpenseSettingsComponent implements OnInit {
  @Output() closed = new EventEmitter<boolean>();
  private api = inject(ExpensesService);
  private toast = inject(ToastService);
  private cdr = inject(ChangeDetectorRef);
  s: ExpenseSettings | null = null;
  kind: 'Expense' | 'Income' = 'Expense';
  newType = '';
  busy = false;
  changed = false;
  error = '';

  get types(): MoneyType[] { return this.s?.types.filter(t => t.kind === this.kind) ?? []; }
  private failed = (err: { error?: { message?: string } }) => { this.busy = false; this.error = err?.error?.message ?? 'Could not save.'; this.cdr.markForCheck(); };

  ngOnInit(): void { this.api.settings().subscribe({ next: s => { this.s = s; this.cdr.markForCheck(); }, error: this.failed }); }

  /** Types are saved at once; the rest with Save. */
  saveType(t: MoneyType, change: Partial<MoneyType>): void { this.sendType({ ...t, ...change }); }
  addType(): void { this.sendType({ id: null, kind: this.kind, name: this.newType.trim(), monthly: false, isActive: true }, () => this.newType = ''); }
  private sendType(t: Omit<MoneyType, 'id'> & { id: number | null }, done?: () => void): void {
    this.busy = true; this.error = '';
    this.api.saveType(t).subscribe({
      next: saved => {
        const list = this.s!.types, i = list.findIndex(x => x.id === saved.id);
        if (i < 0) list.push(saved); else list[i] = saved;
        this.busy = false; this.changed = true; done?.(); this.cdr.markForCheck();
      }, error: this.failed
    });
  }

  save(): void {
    this.busy = true; this.error = '';
    this.api.saveSettings(Number(this.s!.notifyFrom) || 0, this.s!.staff.filter(p => p.chosen).map(p => p.userId)).subscribe({
      next: () => { this.toast.success('Expenses', 'Settings saved.'); this.closed.emit(true); }, error: this.failed
    });
  }
}
