import { ChangeDetectorRef, Component, EventEmitter, Input, OnInit, Output, inject } from '@angular/core';
import { DatePipe } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { StoreItem, StoreMove, StoreOverview, StoreService } from '../../../../core/services/store.service';
import { ToastService } from '../../../../core/services/toast.service';
import { DateInputComponent } from '../../../../shared/components/date-input/date-input.component';
import { MOVE_WORDS } from './store-items.component';
import { StockLine, StoreLinesComponent, linesProblem } from './store-lines.component';

/** What leaves the store without a sale: used by the school, damaged, missing. */
@Component({
  selector: 'app-store-out',
  standalone: true,
  imports: [DatePipe, FormsModule, DateInputComponent, StoreLinesComponent],
  styleUrls: ['../../school-shared.scss'],
  styles: [`.dates { display: flex; align-items: center; gap: 8px; font-size: 14px; app-date-input { width: 160px; } } .right { display: inline-flex; gap: 8px; margin-left: auto; flex-wrap: wrap; }`],
  template: `
    <div class="filters-row"><span class="dates"><app-date-input ariaLabel="From" [(ngModel)]="from" (ngModelChange)="load()" [max]="o.today" /> to <app-date-input ariaLabel="To" [(ngModel)]="to" (ngModelChange)="load()" [max]="o.today" /></span>
      <span class="right"><button class="btn btn-sm btn-outline-primary" (click)="open('Damaged')" [disabled]="!items.length">Damaged or missing</button><button class="btn btn-sm btn-primary" (click)="open('Used')" [disabled]="!items.length"><i class="bi bi-plus-lg"></i> Give to a teacher or department</button></span></div>
    @if (!rows) { <div class="text-center py-5"><div class="spinner-border text-primary"></div></div> }
    @else if (!rows.length) { <div class="table-card empty-state"><i class="bi bi-box-arrow-right"></i><h5>Nothing in these dates</h5><p>Chalk, paper or cleaning things the school uses itself, and what is damaged or missing.</p></div> }
    @else { <div class="table-card"><table class="table align-middle mb-0"><thead><tr><th>Date</th><th>Item</th><th>How many</th><th>What</th><th>By</th></tr></thead><tbody>
      @for (m of rows; track m.id) { <tr><td class="text-nowrap">{{ m.date | date: 'dd-MM-yyyy' }}</td><td><strong>{{ m.item }}</strong></td><td>{{ -m.qty }}</td><td><span class="tag" [class.info]="m.kind === 'Used'" [class.bad]="m.kind !== 'Used'">{{ m.kind === 'Used' ? 'Given to ' + m.party : words[m.kind] }}</span>@if (m.note) { <div class="cell-sub">{{ m.note }}</div> }</td><td>{{ m.byName }}</td></tr> }</tbody></table></div> }
    @if (kind) {
      <div class="modal-overlay"><div class="modal-box wide" role="dialog" aria-label="Take out of the store">
        <div class="modal-header-row"><h5>{{ kind === 'Used' ? 'Give to a teacher or department' : 'Damaged or missing' }}</h5><button class="btn-close-modal" (click)="kind = null" [disabled]="busy" aria-label="Close"><i class="bi bi-x-lg"></i></button></div>
        <div class="modal-form">
          @if (kind === 'Used') { <div class="form-group"><label for="o-who">Who gets it *</label><input id="o-who" type="text" maxlength="150" [(ngModel)]="party" placeholder="Name of the teacher, or for example Office" autocomplete="off" /></div> }
          @else { <div class="form-group"><label for="o-kind">What happened</label><select id="o-kind" [(ngModel)]="kind"><option value="Damaged">Damaged</option><option value="Missing">Missing</option></select></div> }
          <div class="form-group"><label for="o-note">{{ kind === 'Used' ? 'Note (optional)' : 'Reason *' }}</label><input id="o-note" type="text" maxlength="300" [(ngModel)]="note" autocomplete="off" /></div>
          <app-store-lines [o]="o" [items]="items" [lines]="lines" />
        </div>
        @if (error) { <div class="alert alert-danger py-2 mx-4 mb-2" role="alert">{{ error }}</div> }
        <div class="modal-footer-row"><button class="btn btn-secondary" (click)="kind = null" [disabled]="busy">Cancel</button><button class="btn btn-primary" (click)="save()" [disabled]="busy">@if (busy) { <span class="spinner-border spinner-border-sm me-1"></span> } Save</button></div>
      </div></div>
    }`
})
export class StoreOutComponent implements OnInit {
  @Input({ required: true }) o!: StoreOverview;
  @Input({ required: true }) items!: StoreItem[];
  @Output() changed = new EventEmitter<void>();
  private api = inject(StoreService);
  private toast = inject(ToastService);
  private cdr = inject(ChangeDetectorRef);
  readonly words = MOVE_WORDS;
  from: string | null = null;
  to: string | null = null;
  rows: StoreMove[] | null = null;
  kind: 'Used' | 'Damaged' | 'Missing' | null = null;
  party = '';
  note = '';
  lines: StockLine[] = [];
  busy = false;
  error = '';

  ngOnInit(): void { this.from = this.o.today.slice(0, 8) + '01'; this.to = this.o.today; this.load(); }
  load(): void { this.api.out({ from: this.from, to: this.to }).subscribe({ next: r => { this.rows = r; this.cdr.markForCheck(); }, error: err => { this.rows ??= []; this.toast.error('School store', err?.error?.message ?? 'Could not load the list.'); this.cdr.markForCheck(); } }); }
  open(kind: 'Used' | 'Damaged'): void { this.kind = kind; this.party = this.note = this.error = ''; this.lines = []; }
  save(): void {
    const over = this.lines.find(l => (l.qty ?? 0) > l.size.stock);
    this.error = this.kind === 'Used' && !this.party.trim() ? 'Enter who gets it.' : this.kind !== 'Used' && !this.note.trim() ? 'Write the reason.' : linesProblem(this.lines, false) || (over ? `Only ${over.size.stock} of ${over.item.name} are left.` : '');
    if (this.error) return;
    this.busy = true;
    this.api.takeOut({ kind: this.kind!, party: this.kind === 'Used' ? this.party.trim() : null, note: this.note.trim() || null, lines: this.lines.map(l => ({ sizeId: l.size.id, qty: l.qty! })) }).subscribe({
      next: () => { this.busy = false; this.kind = null; this.toast.success('School store', 'Saved. The stock is lower now.'); this.load(); this.changed.emit(); this.cdr.markForCheck(); },
      error: err => { this.busy = false; this.error = err?.error?.message ?? 'Could not save.'; this.cdr.markForCheck(); }
    });
  }
}
