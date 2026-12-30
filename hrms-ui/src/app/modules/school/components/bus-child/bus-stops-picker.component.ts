import { Component, EventEmitter, Input, Output } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { BusRoute, BusStop, clockText } from '../../../../core/services/transport.service';

export interface BusStops { morning: number | null; evening: number | null; }

/** Morning and evening stop. Choosing the morning stop fills the evening too, until the office picks another one there. */
@Component({
  selector: 'app-bus-stops-picker',
  standalone: true,
  imports: [CommonModule, FormsModule],
  styleUrls: ['../../school-shared.scss'],
  styles: [`.modal-form.picker { padding: 0; overflow: visible; } .form-group { margin-bottom: 8px; }`],
  template: `
    <div class="modal-form picker"><div class="form-grid">
      <div class="form-group">
        <label for="bus-m">Morning, to school</label>
        <select id="bus-m" name="busMorning" [ngModel]="stops.morning" (ngModelChange)="pick('morning', $event)">
          <option [ngValue]="null">No bus</option>
          @for (r of usable; track r.id) {
            <optgroup [label]="r.name">@for (s of r.stops; track s.id) { <option [ngValue]="s.id">{{ s.name }}{{ time(s.pickupTime) }}</option> }</optgroup>
          }
        </select>
        @if (seats(stops.morning, 'morning'); as t) { <div class="hint">{{ t }}</div> }
      </div>
      <div class="form-group">
        <label for="bus-e">Evening, to home</label>
        <select id="bus-e" name="busEvening" [ngModel]="stops.evening" (ngModelChange)="pick('evening', $event)">
          <option [ngValue]="null">No bus</option>
          @for (r of usable; track r.id) {
            <optgroup [label]="r.name">@for (s of r.stops; track s.id) { <option [ngValue]="s.id">{{ s.name }}{{ time(s.dropTime) }}</option> }</optgroup>
          }
        </select>
        @if (seats(stops.evening, 'evening'); as t) { <div class="hint">{{ t }}</div> }
      </div>
    </div></div>`
})
export class BusStopsPickerComponent {
  @Input({ required: true }) routes: BusRoute[] = [];
  /** Children of one branch only see its routes; undefined = all. */
  @Input() branchId?: number | null;
  @Input() stops: BusStops = { morning: null, evening: null };
  @Output() stopsChange = new EventEmitter<BusStops>();

  get usable(): BusRoute[] { return this.routes.filter(r => r.isActive && (this.branchId === undefined || r.branchId === this.branchId)); }

  pick(way: keyof BusStops, id: number | null): void {
    const follows = way === 'morning' && this.stops.evening === this.stops.morning;
    this.stops = follows ? { morning: id, evening: id } : { ...this.stops, [way]: id };
    this.stopsChange.emit(this.stops);
  }

  time(t: string | null): string { return t ? ` (${clockText(t)})` : ''; }

  seats(stopId: number | null, way: 'morning' | 'evening'): string {
    const r = this.routes.find(x => x.stops.some(s => s.id === stopId));
    return !r ? '' : r.seats ? `${r.busName}: ${r[way]} of ${r.seats} seats used` : `${r.name} has no bus yet`;
  }
}

/** The stop with this id, on any route. */
export function findStop(routes: BusRoute[], id: number | null): { route: BusRoute; stop: BusStop } | null {
  for (const route of routes) { const stop = route.stops.find(s => s.id === id); if (stop) return { route, stop }; }
  return null;
}
