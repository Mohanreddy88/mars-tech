import { ChangeDetectorRef, Component, EventEmitter, Input, OnInit, Output, inject } from '@angular/core';
import { DatePipe } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { AddedCopies, BookCopy, BookDetail, CopyStatus, LibraryOverview, LibraryService } from '../../../../core/services/library.service';
import { ToastService } from '../../../../core/services/toast.service';
import { MoneyPipe } from '../../../../shared/pipes/money.pipe';
import { BookFormComponent } from './book-form.component';
import { LabelPrintComponent } from './label-print.component';

/** One book: its details, every copy with where it is, who is waiting and who had it before. */
@Component({
  selector: 'app-book-detail',
  standalone: true,
  imports: [DatePipe, FormsModule, MoneyPipe, BookFormComponent, LabelPrintComponent],
  styleUrls: ['../../school-shared.scss'],
  styles: [`.facts { display: grid; grid-template-columns: repeat(auto-fill, minmax(150px, 1fr)); gap: 10px 16px; margin-bottom: 8px; font-size: 14px; span { display: block; font-size: 12px; color: #64748b; } }
    .head { display: flex; align-items: center; gap: 8px; margin: 18px 0 8px; h6 { flex: 1; margin: 0; font-size: 14.5px; font-weight: 700; } } .scroll { overflow-x: auto; } table { font-size: 13.5px; } td { vertical-align: middle; }
    td input, td select { width: 100%; min-width: 90px; padding: 7px 9px; border: 1.5px solid #d1d5db; border-radius: 8px; font-size: 13.5px; background: #fff; }`],
  template: `
    <div class="modal-overlay"><div class="modal-box wide" role="dialog" aria-label="Book">
      <div class="modal-header-row"><h5>{{ b?.title ?? 'Book' }}</h5><button class="btn-close-modal" (click)="closed.emit(changed)" [disabled]="busy" aria-label="Close"><i class="bi bi-x-lg"></i></button></div>
      <div class="modal-form">
        @if (error) { <div class="alert alert-danger py-2">{{ error }}</div> }
        @if (b; as b) {
          <div class="facts">
            <div><span>Author</span>{{ b.author || '—' }}</div><div><span>Publisher</span>{{ b.publisher || '—' }}</div><div><span>Category</span>{{ b.category || '—' }}</div><div><span>Shelf</span>{{ b.shelf || '—' }}</div>
            <div><span>Subject</span>{{ b.subject || '—' }}</div><div><span>Language</span>{{ b.language || '—' }}</div><div><span>Class level</span>{{ b.classLevel || '—' }}</div><div><span>Price</span>{{ b.price === null ? '—' : (b.price | money) }}</div>
            @if (b.isbn) { <div><span>ISBN</span>{{ b.isbn }}</div> }
          </div>
          <div class="head"><h6>Copies</h6><button class="btn btn-sm btn-outline-primary" (click)="form = 'copies'"><i class="bi bi-plus-lg"></i> Add copies</button>
            @if (printable.length) { <button class="btn btn-sm btn-outline-primary" (click)="printing = printable"><i class="bi bi-qr-code"></i> Labels</button> }</div>
          <div class="scroll"><table class="table mb-0"><thead><tr><th>Number</th><th>Now</th><th>Note</th><th>Added on</th><th></th></tr></thead><tbody>
            @for (c of b.copies; track c.id) {
              @if (editing?.id === c.id) {
                <tr><td><input type="text" maxlength="30" [(ngModel)]="editing!.accessionNo" aria-label="Number" /></td>
                  <td>@if (c.status === 'Out') { Given out } @else { <select [(ngModel)]="editing!.status" aria-label="Now">@for (s of states; track s.key) { <option [ngValue]="s.key">{{ s.label }}</option> }</select> }</td>
                  <td colspan="2"><input type="text" maxlength="300" [(ngModel)]="editing!.note" placeholder="Note" aria-label="Note" /></td>
                  <td class="actions-cell"><button class="btn btn-sm btn-primary" (click)="saveCopy()" [disabled]="busy || !editing!.accessionNo.trim()">Save</button> <button class="btn btn-sm btn-outline-secondary ms-1" (click)="editing = null" [disabled]="busy">Cancel</button></td></tr>
              } @else {
                <tr><td><strong>{{ c.accessionNo }}</strong></td>
                  <td><span class="tag" [class.ok]="c.status === 'In'" [class.info]="c.status === 'Out'" [class.bad]="c.status === 'Lost' || c.status === 'Damaged'">{{ label(c.status) }}</span>
                    @if (c.loan; as l) { <div class="cell-sub">{{ l.person }}{{ l.className ? ' · ' + l.className : '' }}, by {{ l.dueOn | date: 'dd-MM-yyyy' }}</div> }</td>
                  <td>{{ c.note || '' }}</td><td class="text-nowrap">{{ c.addedOn | date: 'dd-MM-yyyy' }}</td>
                  <td class="actions-cell"><button class="btn btn-sm btn-warning" (click)="edit(c)" title="Change" [attr.aria-label]="'Change copy ' + c.accessionNo"><i class="bi bi-pencil"></i></button>
                    @if (c.status === 'In' || c.status === 'Out') { <button class="btn btn-sm btn-outline-primary ms-1" (click)="printing = [c.id]" title="Label" [attr.aria-label]="'Label of ' + c.accessionNo"><i class="bi bi-qr-code"></i></button> }</td></tr>
              }
            }
          </tbody></table></div>
          @if (b.waiting.length) { <div class="head"><h6>Reserved for</h6></div>@for (w of b.waiting; track w.id) { <span class="tag info">{{ $index + 1 }}. {{ w.person }}</span> } }
          @if (b.history.length) {
            <div class="head"><h6>Who had it before</h6></div>
            <div class="scroll"><table class="table mb-0"><tbody>@for (l of b.history; track l.id) { <tr><td>{{ l.person }}<div class="cell-sub">{{ l.className }}</div></td><td>No. {{ l.accessionNo }}</td><td class="text-nowrap">{{ l.givenOn | date: 'dd-MM-yyyy' }} to {{ l.closedOn | date: 'dd-MM-yyyy' }}</td><td>@if (l.outcome !== 'Returned') { <span class="tag bad">{{ l.outcome }}</span> }</td></tr> }</tbody></table></div>
          }
        } @else if (!error) { <div class="text-center py-4"><div class="spinner-border text-primary"></div></div> }
      </div>
      <div class="modal-footer-row"><button class="btn btn-secondary" (click)="closed.emit(changed)" [disabled]="busy">Close</button>
        <button class="btn btn-primary" (click)="form = 'book'" [disabled]="!b || busy"><i class="bi bi-pencil"></i> Change the book</button></div>
    </div></div>
    @if (form && b) { <app-book-form [o]="o" [book]="b" [copiesOnly]="form === 'copies'" (closed)="formClosed($event)" /> }
    @if (printing) { <app-label-print [day]="o.today" [copyIds]="printing" [added]="added" (closed)="printing = null; added = ''" /> }`
})
export class BookDetailComponent implements OnInit {
  @Input({ required: true }) id!: number;
  @Input({ required: true }) o!: LibraryOverview;
  @Output() closed = new EventEmitter<boolean>();
  private api = inject(LibraryService);
  private toast = inject(ToastService);
  private cdr = inject(ChangeDetectorRef);
  readonly states: { key: CopyStatus; label: string }[] = [{ key: 'In', label: 'In the library' }, { key: 'Lost', label: 'Lost' }, { key: 'Damaged', label: 'Damaged' }, { key: 'Withdrawn', label: 'Withdrawn' }];
  b: BookDetail | null = null;
  editing: { id: number; accessionNo: string; status: CopyStatus; note: string | null } | null = null;
  form: 'book' | 'copies' | null = null;
  printing: number[] | null = null;
  added = '';
  changed = false;
  busy = false;
  error = '';

  get printable(): number[] { return this.b?.copies.filter(c => c.status === 'In' || c.status === 'Out').map(c => c.id) ?? []; }
  label(s: CopyStatus): string { return s === 'Out' ? 'Given out' : this.states.find(x => x.key === s)?.label ?? s; }
  ngOnInit(): void { this.load(); }
  private load(): void {
    this.api.book(this.id).subscribe({ next: b => { this.b = b; this.busy = false; this.cdr.markForCheck(); }, error: err => { this.busy = false; this.error = err?.error?.message ?? 'Could not load the book.'; this.cdr.markForCheck(); } });
  }
  edit(c: BookCopy): void { this.error = ''; this.editing = { id: c.id, accessionNo: c.accessionNo, status: c.status, note: c.note }; }
  saveCopy(): void {
    this.busy = true; this.error = '';
    this.api.updateCopy(this.editing!).subscribe({
      next: () => { this.editing = null; this.changed = true; this.load(); },
      error: err => { this.busy = false; this.error = err?.error?.message ?? 'Could not save.'; this.cdr.markForCheck(); }
    });
  }
  formClosed(r: AddedCopies | null): void {
    this.form = null;
    if (!r) return;
    this.changed = true;
    if (r.copyIds.length) { this.added = `Added: ${numbersText(r.accessionNos)}.`; this.printing = r.copyIds; } else this.toast.success('Library', 'Saved.');
    this.load();
  }
}

/** "number 12" or "numbers 12 to 15". */
export function numbersText(n: string[]): string { return n.length === 1 ? `number ${n[0]}` : n.length < 4 ? `numbers ${n.join(', ')}` : `${n.length} copies, numbers ${n[0]} to ${n[n.length - 1]}`; }
