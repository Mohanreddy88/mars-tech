import { ChangeDetectorRef, Component, EventEmitter, Input, Output, inject } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { saveBlob } from '../../../../core/file-preview';
import { BookImportPreview, LibraryOverview, LibraryService } from '../../../../core/services/library.service';
import { ToastService } from '../../../../core/services/toast.service';

/** The school's old register from Excel: columns are recognised, the office corrects them, then the good rows are added. */
@Component({
  selector: 'app-book-import',
  standalone: true,
  imports: [FormsModule],
  styleUrls: ['../../school-shared.scss'],
  styles: [`.steps { display: flex; gap: 10px; align-items: center; flex-wrap: wrap; margin-bottom: 14px; font-size: 13.5px; color: #475569; } .scroll { overflow: auto; max-height: 290px; border: 1px solid #e5e7eb; border-radius: 10px; } table { font-size: 13px; }
    td select { padding: 6px 9px; border: 1.5px solid #d1d5db; border-radius: 8px; font-size: 13px; background: #fff; } .sum { display: flex; gap: 8px; align-items: center; flex-wrap: wrap; margin-bottom: 12px; } tr.no td { color: #94a3b8; } h6 { font-size: 14px; font-weight: 700; margin: 16px 0 8px; }`],
  template: `
    <div class="modal-overlay"><div class="modal-box wide" role="dialog" aria-label="Import books">
      <div class="modal-header-row"><h5>Import books from Excel</h5><button class="btn-close-modal" (click)="closed.emit(false)" [disabled]="busy" aria-label="Close"><i class="bi bi-x-lg"></i></button></div>
      <div class="modal-form">
        <div class="steps"><label class="btn btn-sm btn-primary mb-0" [class.disabled]="busy"><i class="bi bi-folder2-open"></i> Choose the file<input type="file" accept=".xlsx,.xls,.csv" hidden (change)="choose($any($event.target))" [disabled]="busy" /></label>
          <span>{{ file ? file.name : 'Your own register can be used as it is, with any headings.' }}</span>
          <button class="btn btn-sm btn-outline-secondary" (click)="template()" [disabled]="busy"><i class="bi bi-download"></i> Empty template</button></div>
        @if (o.branches.length) { <div class="form-group"><label for="i-branch">Branch *</label><select id="i-branch" [(ngModel)]="branchId"><option [ngValue]="null">Choose</option>@for (b of o.branches; track b.id) { <option [ngValue]="b.id">{{ b.name }}</option> }</select></div> }
        @if (error) { <div class="alert alert-danger py-2">{{ error }}</div> }
        @if (busy && !p) { <div class="text-center py-4"><div class="spinner-border text-primary"></div></div> }
        @if (p; as p) {
          <div class="sum"><span class="tag ok">{{ p.copies }} books will be added</span>@if (p.total > p.good) { <span class="tag bad">{{ p.total - p.good }} {{ p.total - p.good === 1 ? 'row' : 'rows' }} left out</span> }@if (busy) { <span class="spinner-border spinner-border-sm"></span> }</div>
          <h6>Columns</h6>
          <div class="scroll"><table class="table table-sm align-middle mb-0"><thead><tr><th>In the file</th><th>Example</th><th>Goes to</th></tr></thead><tbody>
            @for (c of p.columns; track c.col) { <tr [class.no]="!c.field"><td>{{ c.heading || '(no heading)' }}</td><td class="cell-sub">{{ c.samples.join(' · ') }}</td>
              <td><select [ngModel]="c.field" (ngModelChange)="move(c.col, $event)" [disabled]="busy" [attr.aria-label]="'Column ' + c.heading"><option [ngValue]="null">Not imported</option>@for (x of p.fields; track x) { <option [ngValue]="x">{{ x }}</option> }</select></td></tr> }
          </tbody></table></div>
          @if (p.problems.length) {
            <h6>Rows left out</h6>
            <div class="scroll"><table class="table table-sm mb-0"><tbody>@for (r of p.problems; track r.row) { <tr><td class="text-nowrap">Row {{ r.row }}</td><td>{{ r.title || '—' }}</td><td class="text-danger">{{ r.problem }}</td></tr> }</tbody></table></div>
          }
          <h6>First books</h6>
          <div class="scroll"><table class="table table-sm mb-0"><thead><tr><th>Number</th><th>Title</th><th>Author</th><th>Copies</th></tr></thead><tbody>
            @for (r of good; track r.row) { <tr><td>{{ r.number || 'next free' }}</td><td>{{ r.title }}</td><td>{{ r.author }}</td><td>{{ r.copies }}</td></tr> }</tbody></table></div>
        }
      </div>
      <div class="modal-footer-row"><button class="btn btn-secondary" (click)="closed.emit(false)" [disabled]="busy">Cancel</button>
        <button class="btn btn-primary" (click)="run()" [disabled]="busy || !p?.good || (o.branches.length > 0 && branchId === null)">@if (importing) { <span class="spinner-border spinner-border-sm me-1"></span> } Import {{ p?.copies || '' }} books</button></div>
    </div></div>`
})
export class BookImportComponent {
  @Input({ required: true }) o!: LibraryOverview;
  @Output() closed = new EventEmitter<boolean>();
  private api = inject(LibraryService);
  private toast = inject(ToastService);
  private cdr = inject(ChangeDetectorRef);
  file: File | null = null;
  p: BookImportPreview | null = null;
  columns: Record<number, string | null> | null = null;
  branchId: number | null = null;
  busy = false;
  importing = false;
  error = '';

  get good() { return this.p?.rows.filter(r => !r.problem).slice(0, 20) ?? []; }
  choose(input: HTMLInputElement): void {
    const f = input.files?.[0];
    input.value = '';
    if (!f) return;
    this.file = f; this.p = null; this.columns = null;
    this.check();
  }
  move(col: number, field: string | null): void {
    // A field is filled from one column only
    this.columns = Object.fromEntries(this.p!.columns.map(c => [c.col, c.col === col ? field : c.field === field ? null : c.field]));
    this.check();
  }
  private failed = (err: { error?: { message?: string } }) => { this.busy = this.importing = false; this.error = err?.error?.message ?? 'Could not read the file.'; this.cdr.markForCheck(); };
  private check(): void {
    this.busy = true; this.error = '';
    this.api.importPreview(this.file!, this.columns).subscribe({ next: p => { this.p = p; this.busy = false; this.cdr.markForCheck(); }, error: this.failed });
  }
  run(): void {
    this.busy = this.importing = true; this.error = '';
    this.api.import(this.file!, this.columns, this.branchId).subscribe({
      next: r => { this.toast.success('Books imported', `${r.copies} books (${r.titles} titles) are added${r.leftOut ? `, ${r.leftOut} rows left out` : ''}.`); this.closed.emit(true); }, error: this.failed
    });
  }
  template(): void { this.api.importTemplate().subscribe({ next: b => saveBlob(b, 'Library-books.xlsx'), error: () => this.toast.error('Template', 'Could not open the template.') }); }
}
