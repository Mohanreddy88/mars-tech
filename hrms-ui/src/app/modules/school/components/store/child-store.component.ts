import { Component, Input, inject } from '@angular/core';
import { DatePipe } from '@angular/common';
import { StoreSale, StoreService } from '../../../../core/services/store.service';
import { ToastService } from '../../../../core/services/toast.service';
import { MoneyPipe } from '../../../../shared/pipes/money.pipe';
import { openStoreReceipt } from './store-sale.component';

/** For parents: what was bought for the child, and what the school still has to give. */
@Component({
  selector: 'app-child-store',
  standalone: true,
  imports: [DatePipe, MoneyPipe],
  styleUrls: ['../../school-shared.scss'],
  styles: [`.sale { background: #fff; border-radius: 14px; padding: 14px 18px; margin-bottom: 12px; box-shadow: 0 1px 2px rgba(15, 23, 42, .05), 0 2px 8px rgba(15, 23, 42, .04); .top { display: flex; justify-content: space-between; gap: 12px; align-items: flex-start; strong { font-size: 15.5px; } } } .ln { display: flex; justify-content: space-between; gap: 12px; padding: 7px 0; font-size: 14px; border-bottom: 1px solid #f1f5f9; } .end { display: flex; justify-content: space-between; align-items: center; gap: 10px; margin-top: 10px; flex-wrap: wrap; font-size: 14px; }`],
  template: `
    @for (s of sales; track s.id) { <div class="sale"><div class="top"><div><strong>{{ s.date | date: 'dd-MM-yyyy' }}</strong><div class="cell-sub">{{ s.saleNo }}</div></div><strong>{{ s.total | money }}</strong></div>
      @for (l of s.lines; track l.id) { <div class="ln"><span>{{ l.name }}{{ l.qty > 1 ? ' × ' + l.qty : '' }} @if (l.waiting) { <span class="tag warn">{{ l.qty > 1 ? l.waiting + ' ' : '' }}to be given</span> }@if (l.returned) { <span class="tag muted">{{ l.qty > 1 ? l.returned + ' ' : '' }}returned</span> }</span><span class="text-nowrap">{{ l.qty * l.price | money }}</span></div> }
      <div class="end"><span>@if (s.invoice; as i) { @if (i.balance > 0) { <span class="tag warn">{{ i.balance | money }} to pay with the fees</span> } @else { <span class="tag ok">Paid</span> } } @else { <span class="tag ok">Paid</span> }</span><button class="btn btn-sm btn-outline-primary" (click)="receipt(s)"><i class="bi bi-receipt"></i> {{ s.invoice ? 'List' : 'Receipt' }}</button></div></div>
    } @empty { <p class="text-muted">Nothing was bought from the school store yet.</p> }`
})
export class ChildStoreComponent {
  @Input({ required: true }) sales!: StoreSale[];
  private api = inject(StoreService);
  private toast = inject(ToastService);
  receipt(s: StoreSale): void { openStoreReceipt(this.api, this.toast, s); }
}
