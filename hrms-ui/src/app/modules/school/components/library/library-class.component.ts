import { ChangeDetectorRef, Component, EventEmitter, Input, OnInit, Output, inject } from '@angular/core';
import { DatePipe } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { ClassReader, LibraryLoan, LibraryService } from '../../../../core/services/library.service';
import { ToastService } from '../../../../core/services/toast.service';
import { dueWords } from './reader-books.component';

/** A class with the books each child has. `readOnly` = the class teacher's view; else the library period: take back and give out for all. */
@Component({
  selector: 'app-library-class',
  standalone: true,
  imports: [DatePipe, FormsModule],
  styleUrls: ['../../school-shared.scss'],
  styles: [`.scroll { overflow-x: auto; } .bk { display: flex; align-items: center; gap: 10px; padding: 3px 0; font-size: 14px; } td input { width: 170px; padding: 8px 11px; border: 1.5px solid #d1d5db; border-radius: 8px; font-size: 14px; &.bad { border-color: #dc2626; } }
    .foot { display: flex; justify-content: flex-end; align-items: center; gap: 12px; margin-top: 14px; font-size: 13.5px; color: #475569; }`],
  template: `
    <div class="filters-row">@if (!readOnly || classes.length > 1) { <select [(ngModel)]="classId" (ngModelChange)="load()" aria-label="Class"><option [ngValue]="null">Choose the class</option>@for (c of classes; track c.id) { <option [ngValue]="c.id">{{ c.name }}</option> }</select> }
      @if (rows) { <span class="cell-sub">{{ out }} {{ out === 1 ? 'book' : 'books' }} with this class{{ late ? ', ' + late + ' late' : '' }}</span> }</div>
    @if (classId === null) { <div class="table-card empty-state"><i class="bi bi-people"></i><h5>Choose a class</h5><p>{{ readOnly ? 'You see which books the children have.' : 'For the library period: take back and give out books for the whole class on one page.' }}</p></div> }
    @else if (!rows) { <div class="text-center py-5"><div class="spinner-border text-primary"></div></div> }
    @else if (!rows.length) { <div class="table-card empty-state"><i class="bi bi-people"></i><h5>No children in this class</h5></div> }
    @else {
      <div class="table-card scroll"><table class="table align-middle mb-0"><thead><tr><th>Child</th><th>Has now</th>@if (!readOnly) { <th>New book</th> }</tr></thead><tbody>
        @for (r of rows; track r.id; let i = $index) {
          <tr><td><strong>{{ r.fullName }}</strong><div class="cell-sub">{{ r.admissionNo }}</div></td>
            <td>@for (l of r.loans; track l.id) { <div class="bk"><span>{{ l.title }} <span class="cell-sub">No. {{ l.accessionNo }} · by {{ l.dueOn | date: 'dd-MM-yyyy' }}</span> @if (l.daysLate) { <span class="tag bad">{{ words(l) }}</span> }</span>
                @if (!readOnly) { <button class="btn btn-sm btn-outline-primary" (click)="takeBack(l)" [disabled]="busy">Take back</button> }</div> } @empty { <span class="cell-sub">—</span> }</td>
            @if (!readOnly) { <td><input type="text" [id]="'c-' + i" [(ngModel)]="codes[r.id]" (ngModelChange)="problems[r.id] = ''" (keydown.enter)="next($event, i)" [class.bad]="problems[r.id]" maxlength="60" placeholder="Scan or type number" [attr.aria-label]="'New book for ' + r.fullName" autocomplete="off" />
              @if (problems[r.id]) { <div class="field-error">{{ problems[r.id] }}</div> }</td> }</tr>
        }</tbody></table></div>
      @if (!readOnly) { <div class="foot"><span>Enter goes to the next child.</span><button class="btn btn-primary" (click)="give()" [disabled]="busy || !filled">@if (busy) { <span class="spinner-border spinner-border-sm"></span> } Give {{ filled || '' }} {{ filled === 1 ? 'book' : 'books' }}</button></div> }
    }`
})
export class LibraryClassComponent implements OnInit {
  @Input({ required: true }) classes: { id: number; name: string }[] = [];
  @Input() readOnly = false;
  @Output() changed = new EventEmitter<void>();
  private api = inject(LibraryService);
  private toast = inject(ToastService);
  private cdr = inject(ChangeDetectorRef);
  readonly words = dueWords;
  classId: number | null = null;
  rows: ClassReader[] | null = null;
  codes: Record<number, string> = {};
  problems: Record<number, string> = {};
  busy = false;

  get out(): number { return this.rows!.reduce((n, r) => n + r.loans.length, 0); }
  get late(): number { return this.rows!.reduce((n, r) => n + r.loans.filter(l => l.daysLate).length, 0); }
  get filled(): number { return this.rows!.filter(r => this.codes[r.id]?.trim()).length; }

  ngOnInit(): void { if (this.classes.length === 1) { this.classId = this.classes[0].id; this.load(); } }
  load(): void { this.rows = null; this.codes = {}; this.problems = {}; if (this.classId !== null) this.fetch(); }
  private fetch(): void {
    const id = this.classId!;
    this.api.classBooks(id).subscribe({
      next: r => { if (id === this.classId) { this.rows = r; this.cdr.markForCheck(); } },
      error: err => { this.toast.error('Library', err?.error?.message ?? 'Could not load the class.'); this.cdr.markForCheck(); }
    });
  }
  next(e: Event, i: number): void { e.preventDefault(); document.getElementById(`c-${i + 1}`)?.focus(); }

  takeBack(l: LibraryLoan): void {
    this.busy = true;
    this.api.takeBack(l.id).subscribe({
      next: r => { this.busy = false; this.toast.success('Taken back', `${r.title} is back from ${r.person}.${r.keepFor ? ` Keep it aside for ${r.keepFor}, who reserved it.` : ''}`); this.fetch(); this.changed.emit(); this.cdr.markForCheck(); },
      error: err => { this.busy = false; this.toast.error('Library', err?.error?.message ?? 'Please try again.'); this.cdr.markForCheck(); }
    });
  }
  give(): void {
    this.busy = true;
    this.api.giveClass(this.rows!.filter(r => this.codes[r.id]?.trim()).map(r => ({ studentId: r.id, code: this.codes[r.id].trim() }))).subscribe({
      next: r => {
        this.busy = false;
        this.problems = Object.fromEntries(r.problems.map(p => [p.studentId, p.message]));
        for (const id of Object.keys(this.codes)) if (!this.problems[+id]) delete this.codes[+id];
        if (r.given) this.toast.success('Library', r.given === 1 ? '1 book is given out.' : `${r.given} books are given out.`);
        if (r.problems.length) this.toast.error('Not given', `${r.problems.length} ${r.problems.length === 1 ? 'book' : 'books'} could not be given. The reason is next to the child.`);
        this.fetch(); this.changed.emit(); this.cdr.markForCheck();
      },
      error: err => { this.busy = false; this.toast.error('Library', err?.error?.message ?? 'Please try again.'); this.cdr.markForCheck(); }
    });
  }
}
