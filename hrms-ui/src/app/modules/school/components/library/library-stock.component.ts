import { ChangeDetectorRef, Component, EventEmitter, Input, OnInit, Output, inject } from '@angular/core';
import { DatePipe } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { saveBlob } from '../../../../core/file-preview';
import { blobError } from '../../../../core/services/expenses.service';
import { LibraryOverview, LibraryService, LibraryTable, StockScan, StockState } from '../../../../core/services/library.service';
import { ToastService } from '../../../../core/services/toast.service';
import { LibraryTableComponent } from './library-table.component';
import { ScanBoxComponent } from './scan-box.component';

/** Stock check: scan every book on the shelves; what was not seen is missing. It can go on for several days. */
@Component({
  selector: 'app-library-stock',
  standalone: true,
  imports: [DatePipe, FormsModule, LibraryTableComponent, ScanBoxComponent],
  styleUrls: ['../../school-shared.scss'],
  styles: [`.run { background: #fff; border-radius: 14px; padding: 18px 20px; margin-bottom: 16px; box-shadow: 0 1px 2px rgba(15, 23, 42, .05), 0 2px 8px rgba(15, 23, 42, .04); } .nums { display: flex; gap: 26px; align-items: center; flex-wrap: wrap; margin-bottom: 16px; strong { display: block; font-size: 24px; font-weight: 800; } span { font-size: 13px; color: #475569; } .acts { margin-left: auto; display: flex; gap: 8px; } }
    app-scan-box { max-width: 460px; } .seen { list-style: none; padding: 0; margin: 14px 0 0; li { padding: 7px 0; font-size: 14px; border-bottom: 1px solid #f1f5f9; } } h4 { font-size: 15.5px; font-weight: 700; margin: 22px 0 10px; } .which { display: flex; gap: 10px; align-items: center; margin-bottom: 14px; font-size: 14px; select { padding: 8px 12px; border: 1.5px solid #d1d5db; border-radius: 8px; background: #fff; } }
    .lost { display: flex; gap: 9px; align-items: flex-start; font-size: 14px; margin-top: 12px; }`],
  template: `
    @if (o.branches.length) { <div class="which"><label for="s-branch" class="mb-0 fw-semibold">Branch</label><select id="s-branch" [(ngModel)]="branchId" (ngModelChange)="load()">@for (b of o.branches; track b.id) { <option [ngValue]="b.id">{{ b.name }}</option> }</select></div> }
    @if (!s) { <div class="text-center py-5"><div class="spinner-border text-primary"></div></div> }
    @else {
      @if (s.running; as r) {
        <section class="run">
          <div class="nums"><div><strong>{{ r.seen }}</strong><span>seen</span></div><div><strong>{{ r.missing }}</strong><span>still to scan</span></div><span>Started {{ r.startedOn | date: 'dd-MM-yyyy' }} by {{ r.startedBy }}</span>
            <span class="acts"><button class="btn btn-sm btn-outline-primary" (click)="showMissing()">{{ missing ? 'Hide the list' : 'Still to scan' }}</button><button class="btn btn-sm btn-primary" (click)="markLost = false; finishing = true" [disabled]="!r.seen">Finish</button></span></div>
          <app-scan-box #box label="Scan the books on the shelf" placeholder="Scan the label, or type the book number" (code)="scan($event, box)" />
          @if (last.length) { <ul class="seen">@for (x of last; track $index) { <li><strong>{{ x.accessionNo }}</strong> {{ x.title }} @if (x.again) { <span class="tag muted">scanned before</span> } @if (x.note) { <span class="tag warn">{{ x.note }}</span> }</li> }</ul> }
        </section>
        @if (missing) { <app-library-table [t]="missing" /> }
      } @else {
        <div class="table-card empty-state"><i class="bi bi-upc-scan"></i><h5>Check the shelves once a year</h5><p>Scan every book in the library, over as many days as you need. The app then shows which books are missing.</p>
          <button class="btn btn-primary" (click)="start()" [disabled]="busy">Start a stock check</button></div>
      }
      @if (s.earlier.length) {
        <h4>Earlier checks</h4>
        <div class="table-card"><table class="table align-middle mb-0"><thead><tr><th>Finished</th><th>Seen</th><th>Missing</th><th></th></tr></thead><tbody>
          @for (c of s.earlier; track c.id) { <tr><td>{{ c.finishedOn | date: 'dd-MM-yyyy' }}<div class="cell-sub">{{ c.finishedBy }}</div></td><td>{{ c.seen }}</td><td>{{ c.missing }}</td>
            <td class="actions-cell">@if (c.missing) { <button class="btn btn-sm btn-outline-primary" (click)="file(c.id, 'pdf')" [disabled]="busy">PDF of missing</button> <button class="btn btn-sm btn-outline-primary ms-1" (click)="file(c.id, 'xlsx')" [disabled]="busy">Excel</button> }</td></tr> }</tbody></table></div>
      }
      @if (finishing && s.running) {
        <div class="modal-overlay"><div class="modal-box" role="dialog" aria-label="Finish the stock check">
          <div class="modal-header-row"><h5>Finish the stock check?</h5><button class="btn-close-modal" (click)="finishing = false" [disabled]="busy" aria-label="Close"><i class="bi bi-x-lg"></i></button></div>
          <div class="modal-form"><p class="mb-0">{{ s.running.missing ? s.running.missing + ' books were not scanned and are written down as missing.' : 'Every book was seen.' }} You can't scan more books after this.</p>
            @if (s.running.missing) { <label class="lost"><input type="checkbox" [(ngModel)]="markLost" /> <span>Also mark these {{ s.running.missing }} books as lost, so they can't be given out. Leave it off if you still want to look for them.</span></label> }</div>
          <div class="modal-footer-row"><button class="btn btn-secondary" (click)="finishing = false" [disabled]="busy">Go on scanning</button><button class="btn btn-primary" (click)="finish()" [disabled]="busy">Finish</button></div>
        </div></div>
      }
    }`
})
export class LibraryStockComponent implements OnInit {
  @Input({ required: true }) o!: LibraryOverview;
  @Output() changed = new EventEmitter<void>();
  private api = inject(LibraryService);
  private toast = inject(ToastService);
  private cdr = inject(ChangeDetectorRef);
  branchId: number | null = null;
  s: StockState | null = null;
  last: StockScan[] = [];
  missing: LibraryTable | null = null;
  finishing = false;
  markLost = false;
  busy = false;

  private failed = (err: { error?: { message?: string } }) => { this.busy = false; this.toast.error('Stock check', err?.error?.message ?? 'Please try again.'); this.cdr.markForCheck(); };
  ngOnInit(): void { this.branchId = this.o.branches[0]?.id ?? null; this.load(); }
  load(): void {
    const b = this.branchId;
    this.s = null; this.last = []; this.missing = null; this.finishing = false;
    this.api.stock(b).subscribe({ next: s => { if (b === this.branchId) { this.s = s; this.busy = false; this.cdr.markForCheck(); } }, error: this.failed });
  }
  start(): void { this.busy = true; this.api.startStock(this.branchId).subscribe({ next: () => this.load(), error: this.failed }); }
  scan(code: string, box: ScanBoxComponent): void {
    if (!code) return;
    // Scans aren't held back: a fast scanner sends the next one before the first is answered
    this.api.scanStock(this.s!.running!.id, code).subscribe({
      next: r => {
        this.last = [r, ...this.last].slice(0, 8);
        const run = this.s?.running;
        if (run) { run.seen = Math.max(run.seen, r.seen); run.missing = Math.min(run.missing, r.missing); }
        this.missing = null;
        this.cdr.markForCheck();
      },
      error: err => box.fail(err?.error?.message ?? 'Could not save this one. Scan it again.', code)
    });
  }
  showMissing(): void {
    if (this.missing) { this.missing = null; return; }
    this.api.missing(this.s!.running!.id).subscribe({ next: t => { this.missing = { ...t, empty: 'Every book is scanned.' }; this.cdr.markForCheck(); }, error: this.failed });
  }
  finish(): void {
    this.busy = true;
    this.api.finishStock(this.s!.running!.id, this.markLost).subscribe({
      next: r => { this.toast.success('Stock check finished', r.missing ? `${r.missing} books are missing.` : 'Every book was seen.'); this.load(); this.changed.emit(); }, error: this.failed
    });
  }
  file(id: number, format: 'pdf' | 'xlsx'): void {
    this.busy = true;
    this.api.missingFile(id, format).subscribe({
      next: b => { this.busy = false; saveBlob(b, `Missing-books.${format}`); this.cdr.markForCheck(); },
      error: async err => { this.busy = false; this.toast.error('Stock check', await blobError(err, 'Could not make the file.')); this.cdr.markForCheck(); }
    });
  }
}
