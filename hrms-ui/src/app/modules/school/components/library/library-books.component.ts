import { ChangeDetectorRef, Component, EventEmitter, Input, OnInit, Output, inject } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { AddedCopies, BookPage, LibraryOverview, LibraryService } from '../../../../core/services/library.service';
import { ToastService } from '../../../../core/services/toast.service';
import { BookDetailComponent, numbersText } from './book-detail.component';
import { BookFormComponent } from './book-form.component';
import { BookImportComponent } from './book-import.component';
import { LabelPrintComponent } from './label-print.component';

/** All the books: search, add, import, labels; a click opens one. */
@Component({
  selector: 'app-library-books',
  standalone: true,
  imports: [FormsModule, BookDetailComponent, BookFormComponent, BookImportComponent, LabelPrintComponent],
  styleUrls: ['../../school-shared.scss'],
  styles: [`.list-search { position: relative; i { position: absolute; left: 12px; top: 50%; transform: translateY(-50%); color: #94a3b8; } input { width: 100%; padding: 8px 12px 8px 34px; border: 1.5px solid #d1d5db; border-radius: 8px; font-size: 14px; } }
    .right { display: inline-flex; gap: 8px; margin-left: auto; flex-wrap: wrap; } .scroll { overflow-x: auto; } tbody tr { cursor: pointer; } .open { border: 0; background: none; padding: 0; font-weight: 700; text-align: left; color: inherit; }
    .pages { display: flex; justify-content: space-between; align-items: center; gap: 10px; margin-top: 12px; font-size: 13.5px; color: #475569; }`],
  template: `
    <div class="filters-row">
      <div class="list-search"><i class="bi bi-search"></i><input type="search" [(ngModel)]="f.q" (ngModelChange)="searchSoon()" placeholder="Title, author, subject, ISBN or number" aria-label="Search books" /></div>
      <select [(ngModel)]="f.categoryId" (ngModelChange)="load(1)" aria-label="Category"><option [ngValue]="null">All categories</option>@for (c of o.categories; track c.id) { <option [ngValue]="c.id">{{ c.name }}</option> }</select>
      <select [(ngModel)]="f.show" (ngModelChange)="load(1)" aria-label="Show"><option value="all">All books</option><option value="in">In the library</option><option value="out">Given out</option></select>
      <span class="right"><button class="btn btn-sm btn-outline-primary" (click)="importing = true"><i class="bi bi-file-earmark-arrow-up"></i> Import from Excel</button>
        <button class="btn btn-sm btn-outline-primary" (click)="printing = { ids: null, added: '' }" [disabled]="!o.titles"><i class="bi bi-qr-code"></i> Labels</button>
        <button class="btn btn-sm btn-primary" (click)="adding = true"><i class="bi bi-plus-lg"></i> Add book</button></span>
    </div>
    @if (!data) { <div class="text-center py-5"><div class="spinner-border text-primary"></div></div> }
    @else if (!data.rows.length) {
      <div class="table-card empty-state"><i class="bi bi-book"></i><h5>{{ f.q || f.categoryId || f.show !== 'all' ? 'No book found' : 'No books yet' }}</h5>@if (!o.titles) { <p>Add the books one by one, or import your register from Excel.</p> }</div>
    } @else {
      <div class="table-card scroll"><table class="table align-middle mb-0"><thead><tr><th>Book</th><th>Category</th><th>Shelf</th><th>In the library</th></tr></thead>
        <tbody>@for (b of data.rows; track b.id) {
          <tr (click)="opened = b.id"><td><button type="button" class="open">{{ b.title }}</button><div class="cell-sub">{{ line(b) }}{{ o.branches.length ? ' · ' + branch(b.branchId) : '' }}</div></td>
            <td>{{ b.category || '—' }}</td><td>{{ b.shelf || '—' }}</td><td><span class="tag" [class.ok]="b.free > 0" [class.warn]="!b.free">{{ b.free }} of {{ b.copies }}</span></td></tr> }</tbody></table></div>
      <div class="pages"><span>{{ data.total }} {{ data.total === 1 ? 'book' : 'books' }}</span>
        @if (data.total > data.pageSize) { <span><button class="btn btn-sm btn-outline-secondary" (click)="load(data.page - 1)" [disabled]="data.page < 2">Back</button> Page {{ data.page }} of {{ last }} <button class="btn btn-sm btn-outline-secondary" (click)="load(data.page + 1)" [disabled]="data.page >= last">Next</button></span> }</div>
    }
    @if (adding) { <app-book-form [o]="o" (closed)="added($event)" /> }
    @if (importing) { <app-book-import [o]="o" (closed)="importing = false; done($event)" /> }
    @if (printing; as p) { <app-label-print [day]="o.today" [copyIds]="p.ids" [added]="p.added" (closed)="printing = null" /> }
    @if (opened !== null) { <app-book-detail [id]="opened" [o]="o" (closed)="opened = null; done($event)" /> }`
})
export class LibraryBooksComponent implements OnInit {
  @Input({ required: true }) o!: LibraryOverview;
  @Output() changed = new EventEmitter<void>();
  private api = inject(LibraryService);
  private toast = inject(ToastService);
  private cdr = inject(ChangeDetectorRef);
  f = { q: '', categoryId: null as number | null, show: 'all', page: 1 };
  data: BookPage | null = null;
  adding = false;
  importing = false;
  printing: { ids: number[] | null; added: string } | null = null;
  opened: number | null = null;
  private timer?: ReturnType<typeof setTimeout>;

  get last(): number { return Math.ceil(this.data!.total / this.data!.pageSize); }
  line(b: { author: string | null; subject: string | null; language: string | null; classLevel: string | null }): string { return [b.author, b.subject, b.language, b.classLevel].filter(Boolean).join(' · '); }
  branch(id: number | null): string { return this.o.branches.find(b => b.id === id)?.name ?? ''; }

  ngOnInit(): void { this.load(1); }
  searchSoon(): void { clearTimeout(this.timer); this.timer = setTimeout(() => this.load(1), 250); }
  load(page: number): void {
    this.f.page = page;
    const asked = JSON.stringify(this.f);
    this.api.books(this.f).subscribe({
      next: d => { if (asked === JSON.stringify(this.f)) { this.data = d; this.cdr.markForCheck(); } },
      error: err => { this.toast.error('Books', err?.error?.message ?? 'Could not load the books.'); this.cdr.markForCheck(); }
    });
  }
  added(r: AddedCopies | null): void {
    this.adding = false;
    if (!r) return;
    this.printing = { ids: r.copyIds, added: `The book is added: ${numbersText(r.accessionNos)}.` };
    this.done(true);
  }
  done(saved: boolean): void { if (saved) { this.load(this.f.page); this.changed.emit(); } }
}
