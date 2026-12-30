import { ChangeDetectorRef, Component, EventEmitter, Input, OnInit, Output, inject } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Collector, GatePass, GateService } from '../../../../core/services/gate.service';
import { ToastService } from '../../../../core/services/toast.service';

/** The child goes now: the gate checks who has come. Another person on the child's list may collect instead. */
@Component({
  selector: 'app-gate-out-dialog',
  standalone: true,
  imports: [FormsModule],
  styleUrls: ['../../school-shared.scss'],
  styles: [`h6 { font-weight: 700; margin: 0 0 2px; font-size: 17px; } .who { background: #f8fafc; border-radius: 10px; padding: 12px 14px; margin: 14px 0; font-size: 15px; strong { display: block; font-size: 16.5px; } }`],
  template: `
    <div class="modal-overlay"><div class="modal-box" role="dialog" aria-label="The child leaves">
      <div class="modal-header-row"><h5>The child leaves</h5><button class="btn-close-modal" (click)="closed.emit(false)" [disabled]="busy" aria-label="Close"><i class="bi bi-x-lg"></i></button></div>
      <div class="modal-form">
        <h6>{{ p.person }}</h6><div class="cell-sub">{{ p.className }} · {{ p.reason }}</div>
        <div class="who">Collected by<strong>{{ p.collector }}</strong>{{ p.collectorAs }}@if (p.collectorPhone) { · {{ p.collectorPhone }} }</div>
        @if (p.status === 'Pending') { <div class="alert alert-warning py-2">The office hasn't allowed this person yet. Only someone on the child's list can collect now.</div> }
        @if (others.length) { <div class="form-group"><label for="o-who">Has someone else come?</label><select id="o-who" [(ngModel)]="other"><option [ngValue]="null">{{ p.status === 'Pending' ? 'Choose' : 'No, ' + p.collector + ' is here' }}</option>@for (c of others; track c.key) { <option [ngValue]="c.key">{{ c.name }} ({{ c.as }})</option> }</select>
          <div class="hint">Parents, approved pick-up people and today's note from the parent. For anyone else, ask the office.</div></div> }
      </div>
      @if (error) { <div class="alert alert-danger py-2 mx-4 mb-2" role="alert">{{ error }}</div> }
      <div class="modal-footer-row"><button class="btn btn-secondary" (click)="closed.emit(false)" [disabled]="busy">Cancel</button><button class="btn btn-primary" (click)="save()" [disabled]="busy || (p.status === 'Pending' && !other)">@if (busy) { <span class="spinner-border spinner-border-sm me-1"></span> } The child leaves now</button></div>
    </div></div>`
})
export class GateOutDialogComponent implements OnInit {
  @Input({ required: true }) p!: GatePass;
  @Output() closed = new EventEmitter<boolean>();
  private api = inject(GateService);
  private toast = inject(ToastService);
  private cdr = inject(ChangeDetectorRef);
  others: Collector[] = [];
  other: string | null = null;
  busy = false;
  error = '';
  ngOnInit(): void { this.api.collectors(this.p.studentId!).subscribe({ next: c => { this.others = c.filter(x => x.name !== this.p.collector); this.cdr.markForCheck(); }, error: () => {} }); }
  save(): void {
    this.busy = true; this.error = '';
    this.api.out(this.p.id, this.other).subscribe({
      next: p => { this.toast.success('Gate pass', `${p.person} left with ${p.collector}. The parents are told.`); this.closed.emit(true); },
      error: err => { this.busy = false; this.error = err?.error?.message ?? 'Please try again.'; this.cdr.markForCheck(); }
    });
  }
}
