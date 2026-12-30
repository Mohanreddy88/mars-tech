import { Component, Input } from '@angular/core';
import { CommonModule } from '@angular/common';
import { ChildBus, ChildBusWay, clockText } from '../../../../core/services/transport.service';
import { formatPhone } from '../../../../shared/phone';

/** A child's school bus: morning and evening with the stop, time, today's marks and who to call (parents' page and the student's page). */
@Component({
  selector: 'app-bus-ways',
  standalone: true,
  imports: [CommonModule],
  styles: [`
    .ways { display: grid; grid-template-columns: repeat(auto-fit, minmax(260px, 1fr)); gap: 16px; }
    .way { border: 1px solid #e2e8f0; border-radius: 12px; padding: 14px 16px; background: #fff; }
    h6 { margin: 0 0 8px; font-size: 13px; font-weight: 700; color: #475569; }
    .stop { font-size: 17px; font-weight: 700; color: #0f172a; overflow-wrap: anywhere; } .bus { font-size: 13.5px; color: #475569; margin-top: 2px; }
    .mark { margin-top: 10px; padding: 8px 10px; border-radius: 8px; background: #dcfce7; color: #166534; font-size: 13.5px; font-weight: 600; }
    .person { display: flex; justify-content: space-between; align-items: center; gap: 10px; border-top: 1px solid #f1f5f9; margin-top: 10px; padding-top: 10px; font-size: 13.5px; }
    .person small { display: block; color: #64748b; } .muted { color: #64748b; font-size: 13.5px; margin: 10px 0 0; }
  `],
  template: `
    @if (bus.morning || bus.evening) {
      <div class="ways">
        @for (w of ways; track w.label) {
          <div class="way">
            <h6>{{ w.label }}</h6>
            @if (w.way; as x) {
              <div class="stop">{{ x.stop }}{{ x.time ? ', ' + clock(x.time) : '' }}</div>
              <div class="bus">{{ x.busName ? x.busName + (x.busNumber ? ' (' + x.busNumber + ')' : '') + ' · ' : '' }}{{ x.route }}</div>
              @if (x.onAt) { <div class="mark">{{ x.offAt ? 'Got off at ' + clock(x.offAt) + ', got on at ' + clock(x.onAt) : 'On the bus since ' + clock(x.onAt) }}</div> }
              @for (p of x.people; track p.role) {
                <div class="person"><span>{{ p.name }}<small>{{ p.role }}</small></span>
                  @if (p.phone) { <a class="btn btn-sm btn-outline-primary" [href]="'tel:' + p.phone"><i class="bi bi-telephone"></i> {{ phone(p.phone) }}</a> }</div>
              }
              @if (!canCall(x) && bus.officePhone) { <p class="muted">Questions about the bus? Call the school office: <a [href]="'tel:' + bus.officePhone">{{ bus.officePhone }}</a></p> }
            } @else { <p class="muted mt-0">Not on the school bus this way.</p> }
          </div>
        }
      </div>
    } @else { <p class="muted mt-0 mb-0">Not on the school bus.</p> }`
})
export class BusWaysComponent {
  @Input({ required: true }) bus!: ChildBus;
  readonly clock = clockText;
  readonly phone = formatPhone;
  get ways(): { label: string; way: ChildBusWay | null }[] { return [{ label: 'Morning, to school', way: this.bus.morning }, { label: 'Evening, to home', way: this.bus.evening }]; }
  canCall(w: ChildBusWay): boolean { return w.people.some(p => p.phone); }
}
