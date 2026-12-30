import { Component, Input } from '@angular/core';
import { DatePipe } from '@angular/common';
import { LibraryLoan, ReaderBooks } from '../../../../core/services/library.service';

/** When a book has to be back, in words. */
export function dueWords(l: Pick<LibraryLoan, 'daysLate'>): string { return l.daysLate === 1 ? '1 day late' : `${l.daysLate} days late`; }

/** A reader's own books (a parent's child, or a staff member): what is at home now and what was read before. */
@Component({
  selector: 'app-reader-books',
  standalone: true,
  imports: [DatePipe],
  styleUrls: ['../../school-shared.scss'],
  styles: [`.book { display: flex; align-items: center; gap: 14px; background: #fff; border-radius: 14px; padding: 14px 16px; margin-bottom: 10px; box-shadow: 0 1px 2px rgba(15, 23, 42, .05), 0 2px 8px rgba(15, 23, 42, .04);
      > i { flex: none; width: 42px; height: 42px; border-radius: 11px; display: grid; place-items: center; font-size: 20px; background: var(--area-tint, #eff6ff); color: var(--area, #2563eb); }
      .t { flex: 1; min-width: 0; } .due { text-align: right; font-size: 13.5px; white-space: nowrap; } &.late > i { background: #fee2e2; color: #b91c1c; } }
    h4 { font-size: 15.5px; font-weight: 700; margin: 20px 0 10px; }`],
  template: `
    @for (l of books.now; track l.id) {
      <div class="book" [class.late]="l.daysLate"><i class="bi bi-book"></i>
        <div class="t"><strong>{{ l.title }}</strong><div class="cell-sub">{{ l.author ? l.author + ' · ' : '' }}No. {{ l.accessionNo }} · taken on {{ l.givenOn | date: 'dd-MM-yyyy' }}</div></div>
        <div class="due">Return by <strong>{{ l.dueOn | date: 'dd-MM-yyyy' }}</strong>@if (l.daysLate) { <div><span class="tag bad">{{ words(l) }}</span></div> }</div></div>
    } @empty { <p class="text-muted">{{ none }}</p> }
    @if (books.before.length) {
      <h4>Read before</h4>
      <div class="table-card"><table class="table align-middle mb-0"><thead><tr><th>Book</th><th>Taken</th><th>Returned</th></tr></thead>
        <tbody>@for (b of books.before; track b.id) { <tr><td><strong>{{ b.title }}</strong>@if (b.author) { <div class="cell-sub">{{ b.author }}</div> }</td><td class="text-nowrap">{{ b.givenOn | date: 'dd-MM-yyyy' }}</td><td class="text-nowrap">{{ b.returnedOn | date: 'dd-MM-yyyy' }}</td></tr> }</tbody></table></div>
    }`
})
export class ReaderBooksComponent {
  @Input({ required: true }) books!: ReaderBooks;
  @Input() none = 'No library books at the moment.';
  readonly words = dueWords;
}
