import { ChangeDetectorRef, Component, EventEmitter, Input, OnInit, Output, inject } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { AddedCopies, BookDetail, BookFields, LibraryOverview, LibraryService } from '../../../../core/services/library.service';

/** Numbers as typed: 101, 102, 105 or one per line; "101-110" = every number from 101 to 110. */
export function typedNumbers(text: string): string[] {
  return text.split(/[\n,;]+/).map(t => t.trim()).filter(Boolean).flatMap(t => {
    const r = /^(\d{1,9})\s*(?:-|to)\s*(\d{1,9})$/i.exec(t);
    if (!r) return [t];
    const from = +r[1], to = +r[2];
    // The other way round or far too many (a number like 2024-1 has a dash of its own): kept as typed
    return to > from && to - from < 200 ? Array.from({ length: to - from + 1 }, (_, i) => String(from + i).padStart(r[1].length, '0')) : [t];
  });
}

/** A new book with its copies, a change to a book (`book`), or more copies of it (`copiesOnly`). */
@Component({
  selector: 'app-book-form',
  standalone: true,
  imports: [FormsModule],
  styleUrls: ['../../school-shared.scss'],
  styles: [`.hint { font-size: 12.5px; color: #6b7280; margin-top: 4px; } .own { display: flex; gap: 8px; align-items: center; font-size: 14px; margin: 4px 0 12px; }`],
  template: `
    <div class="modal-overlay"><div class="modal-box" [class.wide]="!copiesOnly" role="dialog" [attr.aria-label]="title">
      <div class="modal-header-row"><h5>{{ title }}</h5><button class="btn-close-modal" (click)="closed.emit(null)" [disabled]="busy" aria-label="Close"><i class="bi bi-x-lg"></i></button></div>
      <form class="modal-form" id="book-form" (ngSubmit)="save()">
        @if (error) { <div class="alert alert-danger py-2">{{ error }}</div> }
        @if (copiesOnly) { <p><strong>{{ book!.title }}</strong></p> }
        @else {
          <div class="form-grid">
            @if (!book && o.branches.length) { <div class="form-group"><label for="b-branch">Branch *</label><select id="b-branch" name="branch" [(ngModel)]="branchId"><option [ngValue]="null">Choose</option>@for (b of o.branches; track b.id) { <option [ngValue]="b.id">{{ b.name }}</option> }</select></div> }
            <div class="form-group span-2"><label for="b-title">Title *</label><input id="b-title" name="title" type="text" maxlength="200" [(ngModel)]="f.title" /></div>
            <div class="form-group"><label for="b-author">Author</label><input id="b-author" name="author" type="text" maxlength="150" [(ngModel)]="f.author" /></div>
            <div class="form-group"><label for="b-pub">Publisher</label><input id="b-pub" name="publisher" type="text" maxlength="150" [(ngModel)]="f.publisher" /></div>
            <div class="form-group"><label for="b-cat">Category</label><select id="b-cat" name="category" [(ngModel)]="f.categoryId"><option [ngValue]="null">None</option>@for (c of categories; track c.id) { <option [ngValue]="c.id">{{ c.name }}</option> }</select></div>
            <div class="form-group"><label for="b-shelf">Shelf</label><input id="b-shelf" name="shelf" type="text" maxlength="40" [(ngModel)]="f.shelf" placeholder="e.g. A3" /></div>
            <div class="form-group"><label for="b-subject">Subject</label><input id="b-subject" name="subject" type="text" maxlength="60" [(ngModel)]="f.subject" /></div>
            <div class="form-group"><label for="b-lang">Language</label><input id="b-lang" name="language" type="text" maxlength="30" [(ngModel)]="f.language" list="b-langs" /><datalist id="b-langs"><option>English</option><option>Telugu</option><option>Hindi</option><option>Urdu</option></datalist></div>
            <div class="form-group"><label for="b-level">Class level</label><input id="b-level" name="level" type="text" maxlength="40" [(ngModel)]="f.classLevel" placeholder="e.g. 3rd to 5th" /></div>
            <div class="form-group"><label for="b-price">Price (₹)</label><input id="b-price" name="price" type="number" min="0" [(ngModel)]="f.price" /></div>
            <div class="form-group"><label for="b-isbn">ISBN</label><input id="b-isbn" name="isbn" type="text" maxlength="20" [(ngModel)]="f.isbn" /></div>
          </div>
        }
        @if (!book || copiesOnly) {
          @if (!copiesOnly) { <div class="section-title">Copies</div> }
          <label class="own"><input type="checkbox" name="own" [(ngModel)]="own" /> The books have numbers already</label>
          @if (own) {
            <div class="form-group"><label for="b-numbers">Accession numbers</label><textarea id="b-numbers" name="numbers" rows="3" [(ngModel)]="numbers" placeholder="e.g. 1201, 1202 or 1201-1210"></textarea>
              <div class="hint">{{ list.length === 1 ? '1 copy' : list.length + ' copies' }}</div></div>
          } @else { <div class="form-group"><label for="b-count">How many copies</label><input id="b-count" name="count" type="number" min="1" max="200" [(ngModel)]="count" /><div class="hint">The next free numbers are given.</div></div> }
        }
      </form>
      <div class="modal-footer-row"><button class="btn btn-secondary" (click)="closed.emit(null)" [disabled]="busy">Cancel</button>
        <button class="btn btn-primary" type="submit" form="book-form" [disabled]="busy || !ready">@if (busy) { <span class="spinner-border spinner-border-sm me-1"></span> } Save</button></div>
    </div></div>`
})
export class BookFormComponent implements OnInit {
  @Input({ required: true }) o!: LibraryOverview;
  @Input() book: BookDetail | null = null;
  @Input() copiesOnly = false;
  /** null = nothing saved; the copies are empty when only the book's details changed. */
  @Output() closed = new EventEmitter<AddedCopies | null>();
  private api = inject(LibraryService);
  private cdr = inject(ChangeDetectorRef);
  f: BookFields = { title: '', author: null, publisher: null, subject: null, language: null, classLevel: null, isbn: null, price: null, shelf: null, categoryId: null };
  branchId: number | null = null;
  own = false;
  numbers = '';
  count = 1;
  busy = false;
  error = '';

  get title(): string { return this.copiesOnly ? 'Add copies' : this.book ? 'Change the book' : 'Add a book'; }
  get list(): string[] { return typedNumbers(this.numbers); }
  get categories() { return this.o.categories.filter(c => c.isActive || c.id === this.book?.categoryId); }
  get ready(): boolean {
    const copies = this.book && !this.copiesOnly ? true : this.own ? this.list.length > 0 : this.count >= 1;
    return copies && (this.copiesOnly || !!this.f.title.trim()) && (!!this.book || !this.o.branches.length || this.branchId != null);
  }

  ngOnInit(): void {
    if (this.book) for (const k of Object.keys(this.f) as (keyof BookFields)[]) (this.f as unknown as Record<string, unknown>)[k] = this.book[k];
  }

  save(): void {
    if (!this.ready || this.busy) return;
    this.busy = true; this.error = '';
    const copies = { count: Number(this.count) || 1, accessionNos: this.own ? this.list : [] };
    const failed = (err: { error?: { message?: string } }) => { this.busy = false; this.error = err?.error?.message ?? 'Could not save. Check the details.'; this.cdr.markForCheck(); };
    if (this.book && !this.copiesOnly) this.api.updateBook(this.book.id, this.f).subscribe({ next: r => this.closed.emit({ id: r.id, copyIds: [], accessionNos: [] }), error: failed });
    else (this.book ? this.api.addCopies(this.book.id, copies) : this.api.addBook({ ...this.f, ...copies, branchId: this.branchId })).subscribe({ next: r => this.closed.emit(r), error: failed });
  }
}
