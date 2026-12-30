import { ChangeDetectorRef, Component, OnInit, inject } from '@angular/core';
import { DatePipe } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { BookRow, LibraryService, PersonHit, Reservation } from '../../../../core/services/library.service';
import { ToastService } from '../../../../core/services/toast.service';
import { ScanBoxComponent } from './scan-box.component';

/** Who is waiting for which book, and a new reservation. */
@Component({
  selector: 'app-library-reserved',
  standalone: true,
  imports: [DatePipe, FormsModule, ScanBoxComponent],
  styleUrls: ['../../school-shared.scss'],
  styles: [`.scroll { overflow-x: auto; } .top { display: flex; align-items: center; gap: 12px; margin-bottom: 12px; p { flex: 1; margin: 0; } } .hit { display: flex; align-items: center; gap: 10px; width: 100%; text-align: left; border: 1px solid #e5e7eb; background: #fff; border-radius: 10px; padding: 9px 13px; margin-bottom: 6px; font-size: 14px; span:first-child { flex: 1; } &.on { border-color: var(--area, #2563eb); background: var(--area-tint, #eff6ff); } }
    .list { max-height: 260px; overflow-y: auto; }`],
  template: `
    <div class="top"><p class="cell-sub">When a book comes back, you are told to keep it for the next person here.</p><button class="btn btn-sm btn-primary" (click)="open()"><i class="bi bi-plus-lg"></i> Reserve a book</button></div>
    @if (!rows) { <div class="text-center py-5"><div class="spinner-border text-primary"></div></div> }
    @else if (!rows.length) { <div class="table-card empty-state"><i class="bi bi-bookmark"></i><h5>Nobody is waiting for a book</h5></div> }
    @else {
      <div class="table-card scroll"><table class="table align-middle mb-0"><thead><tr><th>Book</th><th>Reserved for</th><th>Since</th><th>Now</th><th></th></tr></thead><tbody>
        @for (r of rows; track r.id) { <tr><td><strong>{{ r.title }}</strong></td><td>{{ r.person }}<div class="cell-sub">{{ r.className }}</div></td><td class="text-nowrap">{{ r.on | date: 'dd-MM-yyyy' }}</td>
          <td>@if (r.free) { <span class="tag ok">In the library</span> } @else if (r.nextDue) { Back by {{ r.nextDue | date: 'dd-MM-yyyy' }} } @else { — }</td>
          <td class="actions-cell"><button class="btn btn-sm btn-outline-secondary" (click)="cancel(r)" [disabled]="busy">Remove</button></td></tr> }</tbody></table></div>
    }
    @if (adding) {
      <div class="modal-overlay"><div class="modal-box" role="dialog" aria-label="Reserve a book">
        <div class="modal-header-row"><h5>Reserve a book</h5><button class="btn-close-modal" (click)="adding = false" [disabled]="busy" aria-label="Close"><i class="bi bi-x-lg"></i></button></div>
        <div class="modal-form">
          @if (error) { <div class="alert alert-danger py-2">{{ error }}</div> }
          @if (person) { <div class="hit on"><span><strong>{{ person.name }}</strong><br /><span class="cell-sub">{{ person.detail }}</span></span><button class="btn btn-sm btn-outline-secondary" (click)="person = null">Change</button></div> }
          @else { <app-scan-box #who [people]="true" label="For whom" placeholder="Scan the ID card, or type a name or number" (picked)="person = $event" (code)="scan($event, who)" /> }
          <div class="form-group mt-3"><label for="r-q">Book</label><input id="r-q" type="search" [(ngModel)]="q" (ngModelChange)="search()" placeholder="Title, author or number" autocomplete="off" /></div>
          <div class="list">@for (b of books; track b.id) { <button type="button" class="hit" [class.on]="bookId === b.id" (click)="bookId = b.id"><span><strong>{{ b.title }}</strong><br /><span class="cell-sub">{{ b.author }}</span></span><span class="tag" [class.ok]="b.free">{{ b.free ? 'In the library' : 'Given out' }}</span></button> }</div>
        </div>
        <div class="modal-footer-row"><button class="btn btn-secondary" (click)="adding = false" [disabled]="busy">Cancel</button><button class="btn btn-primary" (click)="save()" [disabled]="busy || !person || bookId === null">Reserve</button></div>
      </div></div>
    }`
})
export class LibraryReservedComponent implements OnInit {
  private api = inject(LibraryService);
  private toast = inject(ToastService);
  private cdr = inject(ChangeDetectorRef);
  rows: Reservation[] | null = null;
  adding = false;
  person: PersonHit | null = null;
  q = '';
  books: BookRow[] = [];
  bookId: number | null = null;
  busy = false;
  error = '';

  ngOnInit(): void { this.load(); }
  private load(): void { this.api.reservations().subscribe({ next: r => { this.rows = r; this.cdr.markForCheck(); }, error: err => { this.toast.error('Library', err?.error?.message ?? 'Could not load the list.'); this.cdr.markForCheck(); } }); }
  open(): void { this.adding = true; this.person = null; this.q = ''; this.books = []; this.bookId = null; this.error = ''; }
  scan(code: string, box: ScanBoxComponent): void {
    if (!code) return;
    this.api.scan(code, 'person').subscribe({
      next: r => { if (r.person) this.person = r.person; else box.fail('This is a book, not a person.'); this.cdr.markForCheck(); },
      error: err => box.fail(err?.error?.message ?? 'Nobody found.', code)
    });
  }
  search(): void {
    const q = this.q.trim();
    this.bookId = null;
    if (q.length < 2 && !/^\d+$/.test(q)) { this.books = []; return; }
    this.api.books({ q, categoryId: null, show: 'all', page: 1 }).subscribe({ next: d => { if (q === this.q.trim()) { this.books = d.rows.slice(0, 20); this.cdr.markForCheck(); } }, error: () => {} });
  }
  save(): void {
    this.busy = true; this.error = '';
    this.api.reserve(this.bookId!, this.person!).subscribe({
      next: r => { this.busy = false; this.adding = false; this.toast.success('Reserved', r.place === 1 ? `${this.person!.name} is next in line.` : `${this.person!.name} is number ${r.place} in line.`); this.load(); this.cdr.markForCheck(); },
      error: err => { this.busy = false; this.error = err?.error?.message ?? 'Could not reserve the book.'; this.cdr.markForCheck(); }
    });
  }
  cancel(r: Reservation): void {
    this.busy = true;
    this.api.cancelReservation(r.id).subscribe({ next: () => { this.busy = false; this.load(); }, error: err => { this.busy = false; this.toast.error('Library', err?.error?.message ?? 'Please try again.'); this.cdr.markForCheck(); } });
  }
}
