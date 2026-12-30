import { ChangeDetectorRef, Component, EventEmitter, Input, OnInit, Output, inject } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { FeeStructureService } from '../../../../core/services/fee-structure.service';
import { ToastService } from '../../../../core/services/toast.service';
import { BusFeeRow, BusRoute, TransportService } from '../../../../core/services/transport.service';
import { MoneyPipe } from '../../../../shared/pipes/money.pipe';
import { BusStops, BusStopsPickerComponent } from './bus-stops-picker.component';

export interface BusDialogChild { id: number; fullName: string; branchId?: number | null; }
interface FeeEdit extends BusFeeRow { on: boolean; slabId: number | null; amount: number | null; }

/**
 * The bus of one or many children: first the stops, then — only when the transport fee doesn't go with them —
 * the fees, which change only for the children the office leaves ticked. `feesOnly` starts at the fees.
 */
@Component({
  selector: 'app-bus-child-dialog',
  standalone: true,
  imports: [CommonModule, FormsModule, MoneyPipe, BusStopsPickerComponent],
  styleUrls: ['../../school-shared.scss'],
  styles: [`
    .who { font-size: 13.5px; color: #475569; margin: 0 0 14px; }
    table { font-size: 13.5px; } td { vertical-align: middle; }
    td select, td input[type="number"] { padding: 7px 9px; border: 1.5px solid #d1d5db; border-radius: 8px; font-size: 13.5px; background: #fff; }
    td input[type="number"] { width: 100px; } .fee-wrap { overflow-x: auto; } .send { display: flex; gap: 8px; align-items: center; font-size: 14px; margin-top: 14px; }
  `],
  template: `
    <div class="modal-overlay"><div class="modal-box wide" role="dialog" aria-label="School bus">
      <div class="modal-header-row">
        <h5>{{ rows ? 'Transport fee' : 'School bus' }}{{ children.length === 1 ? ' · ' + children[0].fullName : '' }}</h5>
        <button class="btn-close-modal" (click)="close()" [disabled]="busy" aria-label="Close"><i class="bi bi-x-lg"></i></button>
      </div>
      <div class="modal-form">
        @if (error) { <div class="alert alert-danger py-2 mb-3">{{ error }}</div> }
        @if (warning) { <div class="alert alert-warning py-2 mb-3">{{ warning }}</div> }
        @if (rows) {
          <p class="who">{{ feesOnly ? '' : 'The bus is saved. ' }}Tick whose fee to change. Terms already paid stay as they are; only the unpaid ones change.</p>
          <div class="fee-wrap"><table class="table mb-0">
            <thead><tr><th></th><th>Child</th><th>Pays now</th><th>New slab</th><th>Fee for the year</th></tr></thead>
            <tbody>
              @for (r of rows; track r.studentId) {
                <tr>
                  <td>@if (r.hasPlan) { <input type="checkbox" class="form-check-input" [(ngModel)]="r.on" [attr.aria-label]="'Change the fee of ' + r.fullName" /> }</td>
                  <td><strong>{{ r.fullName }}</strong><div class="cell-sub">{{ r.className }}{{ r.onBus ? (r.oneWay ? ' · one way only' : '') : ' · no bus' }}</div></td>
                  @if (r.hasPlan) {
                    <td>@if (r.feeNow > 0) { {{ r.feeNow | money }}<div class="cell-sub">{{ r.slabNow }}</div> } @else { Nothing }</td>
                    <td><select [(ngModel)]="r.slabId" (ngModelChange)="slabPicked(r)" [attr.aria-label]="'Slab for ' + r.fullName">
                      <option [ngValue]="null">No transport fee</option>
                      @for (s of r.slabs; track s.id) { <option [ngValue]="s.id">{{ s.name }}</option> }
                    </select></td>
                    <td>@if (r.slabId != null) { <input type="number" min="0" [(ngModel)]="r.amount" (ngModelChange)="r.on = true" [attr.aria-label]="'Yearly transport fee of ' + r.fullName" /> } @else { — }</td>
                  } @else { <td colspan="3" class="cell-sub">No fees set for this year yet. Set them on Fee Collection or Edit child, with the transport slab.</td> }
                </tr>
              }
            </tbody>
          </table></div>
          <label class="send"><input type="checkbox" [(ngModel)]="send" /> Send the changed invoices to the parents (app and email)</label>
        } @else if (feesOnly) { <div class="text-center py-4"><div class="spinner-border text-primary"></div></div>
        } @else {
          @if (children.length > 1) { <p class="who"><strong>{{ children.length }} children:</strong> {{ names }}</p> }
          @if (!anyRoute) { <div class="alert alert-info py-2">There are no bus routes yet. Add them under Transport → Routes first.</div> }
          <app-bus-stops-picker [routes]="routes" [branchId]="branch" [(stops)]="stops" />
          <div class="cell-sub">For one way only, choose "No bus" for the other way.</div>
        }
      </div>
      <div class="modal-footer-row">
        <button class="btn btn-secondary" (click)="close()" [disabled]="busy">{{ rows ? 'Leave the fees' : 'Cancel' }}</button>
        @if (rows) { <button class="btn btn-primary" (click)="saveFees()" [disabled]="busy || !ticked">@if (busy) { <span class="spinner-border spinner-border-sm me-1"></span> } Change {{ ticked === 1 ? 'the fee' : ticked + ' fees' }}</button> }
        @else { <button class="btn btn-primary" (click)="save()" [disabled]="busy || feesOnly">@if (busy) { <span class="spinner-border spinner-border-sm me-1"></span> } Save</button> }
      </div>
    </div></div>`
})
export class BusChildDialogComponent implements OnInit {
  @Input({ required: true }) children: BusDialogChild[] = [];
  @Input({ required: true }) routes: BusRoute[] = [];
  @Input() stops: BusStops = { morning: null, evening: null };
  @Input() feesOnly = false;
  /** true = something was saved. */
  @Output() closed = new EventEmitter<boolean>();

  private api = inject(TransportService);
  private feeApi = inject(FeeStructureService);
  private toast = inject(ToastService);
  private cdr = inject(ChangeDetectorRef);

  rows: FeeEdit[] | null = null;
  send = true;
  busy = false;
  error = '';
  warning = '';
  private saved = false;

  get names(): string { return this.children.slice(0, 6).map(c => c.fullName).join(', ') + (this.children.length > 6 ? ` and ${this.children.length - 6} more` : ''); }
  get branch(): number | null | undefined { return this.children[0]?.branchId; }
  get anyRoute(): boolean { return this.routes.some(r => r.isActive); }
  get ticked(): number { return this.rows?.filter(r => r.on && r.hasPlan).length ?? 0; }

  ngOnInit(): void { if (this.feesOnly) this.loadFees(); }

  close(): void { if (!this.busy) this.closed.emit(this.saved); }

  save(): void {
    this.busy = true; this.error = '';
    this.api.assign(this.children.map(c => c.id), this.stops.morning, this.stops.evening).subscribe({
      next: r => { this.saved = true; this.warning = r.warning ?? ''; this.loadFees(); },
      error: err => this.fail(err, 'Could not save the bus.')
    });
  }

  private loadFees(): void {
    this.api.feePreview(this.children.map(c => c.id)).subscribe({
      next: p => {
        this.busy = false;
        const rows = p.rows.filter(r => this.feesOnly || r.change || (!r.hasPlan && r.onBus));
        if (!rows.length) {
          this.toast.success('School bus', 'Saved.');
          if (this.warning) this.toast.warning('Bus is full', this.warning);
          this.closed.emit(true);
          return;
        }
        this.rows = rows.map(r => ({ ...r, on: r.change, slabId: r.onBus ? r.suggestedId : null, amount: r.onBus && r.suggestedId ? r.suggestedAmount : null }));
        this.cdr.markForCheck();
      },
      error: err => this.fail(err, 'The bus is saved, but the fees could not be loaded.')
    });
  }

  slabPicked(r: FeeEdit): void { r.amount = r.slabs.find(s => s.id === r.slabId)?.amount ?? null; r.on = true; }

  saveFees(): void {
    const items = this.rows!.filter(r => r.on && r.hasPlan);
    if (items.some(r => r.slabId != null && (r.amount == null || r.amount < 0))) { this.error = 'Enter the fee for the year.'; return; }
    this.busy = true; this.error = '';
    this.api.saveFees(items.map(r => ({ studentId: r.studentId, slabId: r.slabId, amount: r.slabId != null ? r.amount : null }))).subscribe({
      next: r => {
        this.saved = this.saved || r.changed > 0;
        const done = () => {
          this.busy = false;
          if (r.changed) this.toast.success('Transport fee', r.changed === 1 ? 'Changed.' : `Changed for ${r.changed} children.`);
          if (!r.problems.length) { this.closed.emit(true); return; }
          // Whoever couldn't be changed stays on the list with the reason
          this.error = r.problems.join(' ');
          this.rows = this.rows!.filter(x => r.problems.some(p => p.startsWith(x.fullName + ':')));
          this.cdr.markForCheck();
        };
        if (!this.send || !r.invoiceIds.length) { done(); return; }
        this.feeApi.sendInvoices(r.invoiceIds).subscribe({
          next: done, error: () => { this.toast.error('Transport fee', 'The invoices could not be sent. Send them from Fees → Invoices.'); done(); }
        });
      },
      error: err => this.fail(err, 'Could not change the fees.')
    });
  }

  private fail(err: { error?: { message?: string } }, text: string): void { this.busy = false; this.error = err?.error?.message ?? text; this.cdr.markForCheck(); }
}
