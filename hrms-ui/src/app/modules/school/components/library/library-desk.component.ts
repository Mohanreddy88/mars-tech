import { AfterViewInit, ChangeDetectorRef, Component, EventEmitter, Input, Output, ViewChild, inject } from '@angular/core';
import { DatePipe } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { LibraryLoan, LibraryPerson, LibraryService, PersonHit, ScanResult, ScannedCopy } from '../../../../core/services/library.service';
import { ToastService } from '../../../../core/services/toast.service';
import { ConfirmModalComponent } from '../../../../shared/components/confirm-modal/confirm-modal.component';
import { DateInputComponent } from '../../../../shared/components/date-input/date-input.component';
import { LostBookComponent } from './lost-book.component';
import { dueWords } from './reader-books.component';
import { ScanBoxComponent } from './scan-box.component';

/** The librarian's desk: who, then the book. Everything works with a USB scanner; Enter in the empty book box says yes. */
@Component({
  selector: 'app-library-desk',
  standalone: true,
  imports: [DatePipe, FormsModule, ConfirmModalComponent, DateInputComponent, LostBookComponent, ScanBoxComponent],
  styleUrls: ['../../school-shared.scss'],
  styles: [`.desk { display: grid; grid-template-columns: repeat(auto-fit, minmax(340px, 1fr)); gap: 16px; align-items: start; }
    .side { background: #fff; border-radius: 14px; padding: 18px 20px; box-shadow: 0 1px 2px rgba(15, 23, 42, .05), 0 2px 8px rgba(15, 23, 42, .04); min-width: 0; }
    .who { display: flex; align-items: flex-start; gap: 12px; margin-top: 16px; padding-top: 16px; border-top: 1px solid #eef2f7; h5 { margin: 0; font-size: 17px; font-weight: 700; } > div { flex: 1; min-width: 0; } }
    .loan { padding: 11px 0; border-bottom: 1px solid #f1f5f9; display: flex; gap: 10px; align-items: center; flex-wrap: wrap; &:last-child { border: 0; } .t { flex: 1 1 170px; min-width: 0; font-size: 14px; } .acts { display: flex; gap: 6px; } }
    .book { margin-top: 16px; padding-top: 16px; border-top: 1px solid #eef2f7; h5 { margin: 0 0 2px; font-size: 17px; font-weight: 700; } }
    .row1 { display: flex; align-items: flex-end; gap: 12px; flex-wrap: wrap; margin-top: 14px; label { font-size: 13px; font-weight: 600; display: block; margin-bottom: 5px; } app-date-input { display: block; width: 165px; } }
    .keep { margin-top: 12px; padding: 11px 14px; border-radius: 10px; font-size: 14px; background: #dcfce7; color: #166534; &.amber { background: #fef3c7; color: #92400e; } }
    .quiet { color: #64748b; font-size: 13.5px; margin: 14px 0 0; }`],
  template: `
    <div class="desk">
      <section class="side">
        <app-scan-box #whoBox [people]="true" label="1. Child or staff" placeholder="Scan the ID card, or type a name or number" (picked)="pick($event)" (code)="scan($event, 'person')" />
        @if (person; as p) {
          <div class="who"><div><h5>{{ p.name }}</h5><div class="cell-sub">{{ p.detail }}</div>
              <span class="tag" [class.warn]="p.loans.length >= p.most">{{ p.loans.length }} of {{ p.most }} books</span>@if (p.reserved.length) { <span class="tag info">Waiting for {{ p.reserved.join(', ') }}</span> }</div>
            <button class="btn btn-sm btn-outline-secondary" (click)="clear()">Next person</button></div>
          @for (l of p.loans; track l.id) {
            <div class="loan"><div class="t"><strong>{{ l.title }}</strong><div class="cell-sub">No. {{ l.accessionNo }} · return by {{ l.dueOn | date: 'dd-MM-yyyy' }}</div>@if (l.daysLate) { <span class="tag bad">{{ words(l) }}</span> }</div>
              <div class="acts"><button class="btn btn-sm btn-primary" (click)="takeBack(l)" [disabled]="busy">Take back</button><button class="btn btn-sm btn-outline-primary" (click)="renew(l)" [disabled]="busy">Renew</button>
                <button class="btn btn-sm btn-outline-secondary" (click)="losing = l" [disabled]="busy">Lost</button></div></div>
          } @empty { <p class="quiet">No books at the moment.</p> }
        } @else { <p class="quiet">To take a book back you don't need this. Scan the book only.</p> }
      </section>

      <section class="side">
        <app-scan-box #bookBox label="2. Book" placeholder="Scan the label, or type the book number" (code)="scan($event, 'book')" />
        @if (copy; as c) {
          <div class="book"><h5>{{ c.title }}</h5><div class="cell-sub">{{ c.author ? c.author + ' · ' : '' }}No. {{ c.accessionNo }}{{ c.shelf ? ' · shelf ' + c.shelf : '' }}</div>
            @if (c.loan; as l) {
              <div class="keep amber">With <strong>{{ l.person }}</strong>{{ l.className ? ' (' + l.className + ')' : '' }}, to be returned by {{ l.dueOn | date: 'dd-MM-yyyy' }}{{ l.daysLate ? ' · ' + words(l) : '' }}</div>
              <div class="row1"><button class="btn btn-primary" (click)="takeBack(l)" [disabled]="busy">Take back</button><button class="btn btn-outline-primary" (click)="renew(l)" [disabled]="busy">Renew</button>
                <button class="btn btn-outline-secondary" (click)="losing = l" [disabled]="busy">Lost or damaged</button>
                @if (person && person.id !== l.personId) { <button class="btn btn-outline-primary" (click)="reserve(c)" [disabled]="busy">Reserve for {{ first(person.name) }}</button> }</div>
            } @else if (c.status === 'In') {
              @if (c.waiting.length) { <div class="keep amber">Reserved for {{ c.waiting[0] }}{{ c.waiting.length > 1 ? ' and ' + (c.waiting.length - 1) + ' more' : '' }}</div> }
              @if (person; as p) {
                <div class="row1"><div><label>Return by</label><app-date-input ariaLabel="Return by" [(ngModel)]="dueOn" [min]="today" /></div>
                  <button class="btn btn-primary" (click)="give()" [disabled]="busy || !dueOn">@if (busy) { <span class="spinner-border spinner-border-sm"></span> } Give to {{ first(p.name) }}</button></div>
                <p class="quiet">Or press Enter in the book box.</p>
              } @else { <p class="quiet">It is in the library. Choose who takes it.</p> }
            } @else { <div class="keep amber">This book is marked {{ c.status.toLowerCase() }}. Change it under Books if it is back.</div> }
          </div>
        } @else if (done) { <div class="keep" role="status">{{ done }}</div> @if (keep) { <div class="keep amber"><i class="bi bi-bookmark-fill"></i> Keep it aside for <strong>{{ keep }}</strong>, who reserved it.</div> } }
        @else { <p class="quiet">A label or number shows the book and who has it.</p> }
      </section>
    </div>
    @if (losing; as l) { <app-lost-book [loan]="l" (closed)="lostClosed($event)" /> }
    <app-confirm-modal [show]="!!ask" title="Give it anyway?" [message]="ask" confirmText="Give the book" cancelText="Don't give" (confirmed)="ask = ''; give(true)" (cancelled)="ask = ''; focusBook()" />`
})
export class LibraryDeskComponent implements AfterViewInit {
  @Input({ required: true }) today!: string;
  /** Something changed: the numbers on top load again. */
  @Output() changed = new EventEmitter<void>();
  @ViewChild('whoBox') private whoBox!: ScanBoxComponent;
  @ViewChild('bookBox') private bookBox!: ScanBoxComponent;
  private api = inject(LibraryService);
  private toast = inject(ToastService);
  private cdr = inject(ChangeDetectorRef);
  readonly words = dueWords;
  person: LibraryPerson | null = null;
  copy: ScannedCopy | null = null;
  losing: LibraryLoan | null = null;
  dueOn: string | null = null;
  done = '';
  keep: string | null = null;
  ask = '';
  busy = false;

  ngAfterViewInit(): void { setTimeout(() => this.whoBox.focus()); }
  first(name: string): string { return name.trim().split(/\s+/)[0]; }
  focusBook(): void { this.bookBox.focus(); }
  clear(): void { this.person = null; this.copy = null; this.done = ''; this.keep = null; this.whoBox.focus(); }

  pick(h: PersonHit): void { this.run(this.api.person(h.kind, h.id), p => this.setPerson(p)); }
  private setPerson(p: LibraryPerson): void {
    this.person = p; this.dueOn = p.dueOn; this.done = ''; this.keep = null;
    if (this.copy?.loan) this.copy = null;
    this.focusBook();
  }

  scan(code: string, want: 'person' | 'book'): void {
    if (this.busy) return;
    if (!code) { if (want === 'book' && this.copy) this.yes(); return; }
    this.busy = true;
    this.api.scan(code, want).subscribe({
      next: (r: ScanResult) => {
        this.busy = false;
        if (r.person) this.setPerson(r.person);
        if (r.copy) { this.copy = r.copy; this.done = ''; this.keep = null; if (this.person) this.dueOn = this.person.dueOn; this.focusBook(); }
        this.cdr.markForCheck();
      },
      error: err => { this.busy = false; (want === 'book' ? this.bookBox : this.whoBox).fail(err?.error?.message ?? 'Could not read this code.', code); this.cdr.markForCheck(); }
    });
  }
  /** Enter in the empty book box: the obvious thing to do with the book shown. */
  private yes(): void { if (this.copy!.loan) this.takeBack(this.copy!.loan); else if (this.copy!.status === 'In' && this.person) this.give(); }

  give(confirmed = false): void {
    const c = this.copy, p = this.person;
    if (!c || !p || this.busy || !this.dueOn) return;
    const due = this.dueOn;
    this.busy = true;
    this.api.give(c.id, p, due, confirmed).subscribe({
      next: after => { this.busy = false; this.setPerson(after); this.copy = null; this.done = `${c.title} is given to ${p.name}. Return by ${due.split('-').reverse().join('-')}.`; this.after(); },
      error: err => {
        this.busy = false;
        const m = err?.error?.message ?? 'Could not give the book.';
        if (err?.error?.confirm) this.ask = m; else this.toast.error('Not given', m);
        this.cdr.markForCheck();
      }
    });
  }
  takeBack(l: LibraryLoan): void {
    this.run(this.api.takeBack(l.id), r => {
      this.copy = null;
      this.done = `${r.title} is back from ${r.person}${r.daysLate ? `, ${dueWords(r)}` : ''}.`;
      this.keep = r.keepFor;
      this.refresh(); this.after(); this.focusBook();
    });
  }
  renew(l: LibraryLoan): void {
    this.run(this.api.renew(l.id), n => { this.copy = null; this.keep = null; this.done = `${n.title} is renewed. Return by ${n.dueOn.split('-').reverse().join('-')}.`; this.refresh(); this.after(); this.focusBook(); });
  }
  reserve(c: ScannedCopy): void {
    const p = this.person!;
    this.run(this.api.reserve(c.bookId, p), r => { this.copy = null; this.keep = null; this.done = `${c.title} is reserved for ${p.name} (${r.place === 1 ? 'next in line' : 'number ' + r.place + ' in line'}).`; this.refresh(); this.focusBook(); });
  }
  lostClosed(saved: boolean): void {
    const l = this.losing!;
    this.losing = null;
    if (saved) { this.copy = null; this.keep = null; this.done = `${l.title} is written off for ${l.person}.`; this.refresh(); this.after(); }
    this.focusBook();
  }

  private refresh(): void { const p = this.person; if (p) this.api.person(p.kind, p.id).subscribe({ next: n => { if (this.person?.id === n.id && this.person.kind === n.kind) this.person = n; this.cdr.markForCheck(); }, error: () => {} }); }
  private after(): void { this.changed.emit(); this.cdr.markForCheck(); }
  private run<T>(call: import('rxjs').Observable<T>, ok: (r: T) => void): void {
    if (this.busy) return;
    this.busy = true;
    call.subscribe({
      next: r => { this.busy = false; ok(r); this.cdr.markForCheck(); },
      error: err => { this.busy = false; this.toast.error('Library', err?.error?.message ?? 'Please try again.'); this.cdr.markForCheck(); }
    });
  }
}
