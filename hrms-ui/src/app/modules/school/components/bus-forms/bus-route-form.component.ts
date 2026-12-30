import { ChangeDetectorRef, Component, EventEmitter, Input, OnInit, Output, inject } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { ToastService } from '../../../../core/services/toast.service';
import { BusRoute, TransportData, TransportService } from '../../../../core/services/transport.service';
import { TimeInputComponent } from '../../../../shared/components/time-input/time-input.component';
import { MoneyPipe } from '../../../../shared/pipes/money.pipe';

interface StopEdit { id: number | null; name: string; pickupTime: string | null; dropTime: string | null; slabName: string | null; children: number; }

/** Add or change a route: its bus and people, and the stops in the order the bus reaches them in the morning. */
@Component({
  selector: 'app-bus-route-form',
  standalone: true,
  imports: [CommonModule, FormsModule, TimeInputComponent, MoneyPipe],
  styleUrls: ['../../school-shared.scss'],
  styles: [`
    .modal-box.wide { max-width: 960px; }
    .stops { overflow-x: auto; } .stops table { min-width: 760px; font-size: 13.5px; margin: 0; } .stops td { padding: 6px 6px; vertical-align: middle; }
    .stops input[type="text"], .stops select { width: 100%; padding: 8px 10px; border: 1.5px solid #d1d5db; border-radius: 8px; font-size: 13.5px; background: #fff; }
    .time { width: 135px; } .slab { width: 210px; } .move { white-space: nowrap; width: 1%; }
    .in-use { display: flex; gap: 8px; align-items: center; font-size: 14px; margin-top: 14px; }
  `],
  template: `
    <div class="modal-overlay"><div class="modal-box wide" role="dialog" [attr.aria-label]="route ? 'Edit route' : 'Add route'">
      <div class="modal-header-row"><h5>{{ route ? 'Edit ' + route.name : 'Add route' }}</h5>
        <button class="btn-close-modal" (click)="closed.emit(false)" [disabled]="busy" aria-label="Close"><i class="bi bi-x-lg"></i></button></div>
      <form class="modal-form" id="route-form" (ngSubmit)="save()">
        @if (error) { <div class="alert alert-danger py-2 mb-3">{{ error }}</div> }
        <div class="form-grid">
          @if (data.branches.length && !route) {
            <div class="form-group"><label for="r-branch">Branch</label>
              <select id="r-branch" name="branch" [(ngModel)]="f.branchId" (ngModelChange)="f.busId = f.driverId = f.attendantId = null"><option [ngValue]="null" disabled>Choose</option>
                @for (b of data.branches; track b.id) { <option [ngValue]="b.id">{{ b.name }}</option> }</select></div>
          }
          <div class="form-group"><label for="r-name">Route name</label><input id="r-name" type="text" name="name" maxlength="100" placeholder="Route 1 - Kukatpally" [(ngModel)]="f.name" autocomplete="off" /></div>
          <div class="form-group"><label for="r-bus">Bus</label>
            <select id="r-bus" name="bus" [(ngModel)]="f.busId"><option [ngValue]="null">Not chosen yet</option>
              @for (b of buses; track b.id) { <option [ngValue]="b.id">{{ b.name }} ({{ b.number }}), {{ b.seats }} seats</option> }</select></div>
          <div class="form-group"><label for="r-drv">Driver</label>
            <select id="r-drv" name="drv" [(ngModel)]="f.driverId"><option [ngValue]="null">Not chosen yet</option>
              @for (p of people('Driver'); track p.id) { <option [ngValue]="p.id">{{ p.name }}</option> }</select></div>
          <div class="form-group"><label for="r-att">Attendant</label>
            <select id="r-att" name="att" [(ngModel)]="f.attendantId"><option [ngValue]="null">Not chosen yet</option>
              @for (p of people('Attendant'); track p.id) { <option [ngValue]="p.id">{{ p.name }}</option> }</select></div>
        </div>
        <div class="section-title">Stops, in the order of the morning trip</div>
        <div class="stops"><table class="table">
          <thead><tr><th>Stop</th><th class="time">Morning pick-up</th><th class="time">Evening drop</th><th class="slab">Transport fee slab</th><th></th></tr></thead>
          <tbody>
            @for (s of stops; track s; let i = $index; let first = $first; let last = $last) {
              <tr>
                <td><input type="text" [name]="'s' + i" maxlength="100" [(ngModel)]="s.name" placeholder="Stop name" [attr.aria-label]="'Stop ' + (i + 1)" autocomplete="off" />
                  @if (s.children) { <div class="cell-sub">{{ s.children }} {{ s.children === 1 ? 'child' : 'children' }}</div> }</td>
                <td class="time"><app-time-input [name]="'m' + i" [(ngModel)]="s.pickupTime" ariaLabel="Morning pick-up time" /></td>
                <td class="time"><app-time-input [name]="'e' + i" [(ngModel)]="s.dropTime" ariaLabel="Evening drop time" /></td>
                <td class="slab"><select [name]="'f' + i" [(ngModel)]="s.slabName" aria-label="Transport fee slab"><option [ngValue]="null">Not chosen</option>
                  @if (s.slabName && !hasSlab(s.slabName)) { <option [ngValue]="s.slabName">{{ s.slabName }} (not in this year's fees)</option> }
                  @for (x of slabs; track x.name) { <option [ngValue]="x.name">{{ x.name }}, {{ x.amount | money }}</option> }</select></td>
                <td class="move">
                  <button type="button" class="btn btn-sm btn-outline-secondary" (click)="move(i, -1)" [disabled]="first" title="Move up" aria-label="Move up"><i class="bi bi-arrow-up"></i></button>
                  <button type="button" class="btn btn-sm btn-outline-secondary ms-1" (click)="move(i, 1)" [disabled]="last" title="Move down" aria-label="Move down"><i class="bi bi-arrow-down"></i></button>
                  <button type="button" class="btn btn-sm btn-outline-danger ms-1" (click)="stops.splice(i, 1)" [disabled]="s.children > 0" [title]="s.children ? 'Children use this stop' : 'Remove'" aria-label="Remove"><i class="bi bi-trash"></i></button>
                </td>
              </tr>
            }
          </tbody>
        </table></div>
        <button type="button" class="btn btn-sm btn-outline-primary mt-2" (click)="add()"><i class="bi bi-plus-lg"></i> Add stop</button>
        @if (!data.slabs.length) { <div class="cell-sub mt-2">There are no transport slabs in this year's fee structure. Add them under Fees Master → Fee Structure to link the fees.</div> }
        @if (route) { <label class="in-use"><input type="checkbox" name="active" [(ngModel)]="f.isActive" /> In use</label> }
      </form>
      <div class="modal-footer-row">
        <button class="btn btn-secondary" (click)="closed.emit(false)" [disabled]="busy">Cancel</button>
        <button class="btn btn-primary" type="submit" form="route-form" [disabled]="busy">@if (busy) { <span class="spinner-border spinner-border-sm me-1"></span> } Save</button>
      </div>
    </div></div>`
})
export class BusRouteFormComponent implements OnInit {
  @Input({ required: true }) data!: TransportData;
  @Input() route: BusRoute | null = null;
  @Output() closed = new EventEmitter<boolean>();
  private api = inject(TransportService);
  private toast = inject(ToastService);
  private cdr = inject(ChangeDetectorRef);

  f = { branchId: null as number | null, name: '', busId: null as number | null, driverId: null as number | null, attendantId: null as number | null, notes: null as string | null, isActive: true };
  stops: StopEdit[] = [];
  busy = false;
  error = '';

  private mine(x: { branchId: number | null }): boolean { return !this.data.branches.length || x.branchId === this.f.branchId; }
  get buses() { return this.data.buses.filter(b => this.mine(b) && (b.isActive || b.id === this.f.busId)); }
  people(role: string) { return this.data.people.filter(p => p.role === role && this.mine(p) && (p.isActive || p.id === this.f.driverId || p.id === this.f.attendantId)); }
  get slabs() {
    const own = this.data.slabs.filter(s => s.branchId != null && s.branchId === this.f.branchId);
    return own.length ? own : this.data.slabs.filter(s => s.branchId == null || !this.data.branches.length);
  }
  hasSlab(name: string): boolean { return this.slabs.some(s => s.name === name); }

  ngOnInit(): void {
    const r = this.route;
    if (r) {
      this.f = { branchId: r.branchId, name: r.name, busId: r.busId, driverId: r.driverId, attendantId: r.attendantId, notes: r.notes, isActive: r.isActive };
      this.stops = r.stops.map(s => ({ ...s }));
    } else this.add();
  }

  add(): void { this.stops.push({ id: null, name: '', pickupTime: null, dropTime: null, slabName: this.stops.at(-1)?.slabName ?? null, children: 0 }); }
  move(i: number, by: number): void { const [s] = this.stops.splice(i, 1); this.stops.splice(i + by, 0, s); }

  save(): void {
    // An empty line at the end isn't a stop
    const stops = this.stops.filter(s => s.id != null || s.name.trim() || s.pickupTime || s.dropTime);
    this.busy = true; this.error = '';
    this.api.save('routes', this.route?.id ?? null, { ...this.f, stops: stops.map(({ id, name, pickupTime, dropTime, slabName }) => ({ id, name, pickupTime, dropTime, slabName })) }).subscribe({
      next: () => { this.toast.success('Transport', 'Route saved.'); this.closed.emit(true); },
      error: err => { this.busy = false; this.error = err?.error?.message ?? 'Could not save the route.'; this.cdr.markForCheck(); }
    });
  }
}
