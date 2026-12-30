import { ChangeDetectorRef, Component, EventEmitter, OnInit, Output, inject } from '@angular/core';
import { DatePipe } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { BookCharge, LibraryService } from '../../../../core/services/library.service';
import { ToastService } from '../../../../core/services/toast.service';
import { ConfirmModalComponent } from '../../../../shared/components/confirm-modal/confirm-modal.component';
import { MoneyPipe } from '../../../../shared/pipes/money.pipe';

/** Lost and damaged books with an amount: the office sends the bill or lets it go. */
@Component({
  selector: 'app-library-charges',
  standalone: true,
  imports: [DatePipe, FormsModule, ConfirmModalComponent, MoneyPipe],
  styleUrls: ['../../school-shared.scss'],
  styles: [`.scroll { overflow-x: auto; } .amt { width: 110px; padding: 8px 10px; border: 1.5px solid #d1d5db; border-radius: 8px; font-size: 14px; } h4 { font-size: 15.5px; font-weight: 700; margin: 22px 0 10px; }`],
  template: `
    @if (!rows) { <div class="text-center py-5"><div class="spinner-border text-primary"></div></div> }
    @else {
      @if (!waiting.length) { <div class="table-card empty-state"><i class="bi bi-receipt"></i><h5>Nothing to bill</h5><p>Lost and damaged books with an amount come here first.</p></div> }
      @else {
        <div class="table-card scroll"><table class="table align-middle mb-0"><thead><tr><th>Child</th><th>Book</th><th>What happened</th><th>Amount (₹)</th><th></th></tr></thead><tbody>
          @for (c of waiting; track c.id) { <tr><td><strong>{{ c.person }}</strong><div class="cell-sub">{{ c.className }}</div></td><td>{{ c.title }}<div class="cell-sub">No. {{ c.accessionNo }}{{ c.price ? ' · price ' + (c.price | money) : '' }}</div></td>
            <td><span class="tag bad">{{ c.outcome }}</span> {{ c.closedOn | date: 'dd-MM-yyyy' }}<div class="cell-sub">{{ c.note ? c.note + ' · ' : '' }}{{ c.closedBy }}</div></td>
            <td><input class="amt" type="number" min="1" [(ngModel)]="c.amount" [attr.aria-label]="'Amount for ' + c.person" /></td>
            <td class="actions-cell"><button class="btn btn-sm btn-primary" (click)="bill(c)" [disabled]="busy || !(c.amount > 0)">Send the bill</button> <button class="btn btn-sm btn-outline-secondary ms-1" (click)="dropping = c" [disabled]="busy">No charge</button></td></tr> }</tbody></table></div>
      }
      @if (settled.length) {
        <h4>Settled</h4>
        <div class="table-card scroll"><table class="table align-middle mb-0"><thead><tr><th>Child</th><th>Book</th><th>Amount</th><th>Bill</th></tr></thead><tbody>
          @for (c of settled; track c.id) { <tr><td>{{ c.person }}<div class="cell-sub">{{ c.className }}</div></td><td>{{ c.title }}<div class="cell-sub">{{ c.outcome }} on {{ c.closedOn | date: 'dd-MM-yyyy' }}</div></td><td>{{ c.status === 'Billed' ? (c.amount | money) : '—' }}</td>
            <td>@if (c.status === 'Dropped') { <span class="tag muted">No charge</span> } @else { {{ c.invoiceNo ?? '—' }} @if (c.invoiceStatus) { <span class="tag" [class.ok]="c.invoiceStatus === 'Paid'" [class.warn]="c.invoiceStatus !== 'Paid'">{{ c.invoiceStatus === 'Paid' ? 'Paid' : c.invoiceStatus === 'Void' ? 'Cancelled' : 'Not paid yet' }}</span> } }</td></tr> }</tbody></table></div>
      }
    }
    <app-confirm-modal [show]="!!dropping" title="No charge?" [message]="(dropping?.person ?? '') + ' pays nothing for ' + (dropping?.title ?? '') + '.'" confirmText="No charge" cancelText="Back" variant="info" (confirmed)="drop()" (cancelled)="dropping = null" />`
})
export class LibraryChargesComponent implements OnInit {
  @Output() changed = new EventEmitter<void>();
  private api = inject(LibraryService);
  private toast = inject(ToastService);
  private cdr = inject(ChangeDetectorRef);
  rows: BookCharge[] | null = null;
  dropping: BookCharge | null = null;
  busy = false;
  get waiting() { return this.rows!.filter(c => c.status === 'Waiting'); }
  get settled() { return this.rows!.filter(c => c.status !== 'Waiting'); }

  ngOnInit(): void { this.load(); }
  private load(): void { this.api.charges().subscribe({ next: r => { this.rows = r; this.busy = false; this.cdr.markForCheck(); }, error: this.failed }); }
  private failed = (err: { error?: { message?: string } }) => { this.busy = false; this.toast.error('Library', err?.error?.message ?? 'Please try again.'); this.cdr.markForCheck(); };
  bill(c: BookCharge): void {
    this.busy = true;
    this.api.bill(c.id, Number(c.amount)).subscribe({ next: r => { this.toast.success('Bill sent', `Invoice ${r.invoiceNo} is with the parents of ${c.person}. Collect it under Fees.`); this.load(); this.changed.emit(); }, error: this.failed });
  }
  drop(): void {
    const c = this.dropping!;
    this.dropping = null; this.busy = true;
    this.api.drop(c.id).subscribe({ next: () => { this.load(); this.changed.emit(); }, error: this.failed });
  }
}
