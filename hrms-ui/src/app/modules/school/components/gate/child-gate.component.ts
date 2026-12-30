import { Component, Input } from '@angular/core';
import { DatePipe } from '@angular/common';
import { ChildLeft } from '../../../../core/services/gate.service';

/** For parents: the times their child left school early, with whom and who allowed it. */
@Component({
  selector: 'app-child-gate',
  standalone: true,
  imports: [DatePipe],
  styleUrls: ['../../school-shared.scss'],
  styles: [`.one { background: #fff; border-radius: 14px; padding: 14px 18px; margin-bottom: 12px; font-size: 14.5px; box-shadow: 0 1px 2px rgba(15, 23, 42, .05), 0 2px 8px rgba(15, 23, 42, .04); .top { display: flex; justify-content: space-between; gap: 12px; strong { font-size: 15.5px; } } }`],
  template: `
    @for (p of rows; track p.id) { <div class="one"><div class="top"><strong>{{ p.date | date: 'dd-MM-yyyy' }}</strong><span>Left at <strong>{{ p.outAt }}</strong>{{ p.backAt ? ', back at ' + p.backAt : '' }}</span></div><div>With {{ p.collector }} ({{ p.collectorAs }})</div><div class="cell-sub">{{ p.reason }}{{ p.allowedBy ? ' · allowed by ' + p.allowedBy : '' }}</div></div> }
    @empty { <p class="text-muted">Your child hasn't left school early.</p> }`
})
export class ChildGateComponent { @Input({ required: true }) rows!: ChildLeft[]; }
