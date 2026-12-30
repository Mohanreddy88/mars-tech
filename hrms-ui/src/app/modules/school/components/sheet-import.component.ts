import { ChangeDetectorRef, Component, EventEmitter, Input, Output, inject } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Observable } from 'rxjs';
import { saveBlob } from '../../../core/file-preview';
import { NamedId } from '../../../core/services/expenses.service';
import { ToastService } from '../../../core/services/toast.service';

export type SheetColumns = Record<number, string | null> | null;
/** What every import preview has; the rest of a row is shown by the `shown` columns. */
export interface SheetPreview {
  fields: string[]; columns: { col: number; heading: string; samples: string[]; field: string | null }[]; total: number; good: number;
  rows: { row: number; problem: string | null }[]; problems: { row: number; problem: string }[];
}
/** What is imported: its words, its three calls, and how a row is shown. */
export interface SheetKind<P extends SheetPreview = SheetPreview> {
  title: string; intro: string; templateName: string;
  /** "612 books will be added" / "Import 612 books". */
  count: (p: P) => string;
  /** The heading above the first rows. */
  first: string;
  shown: { head: string; text: (row: P['rows'][number]) => string | number | null }[];
  /** The name of a row that is left out. */
  name: (row: P['problems'][number]) => string | null;
  template: () => Observable<Blob>;
  preview: (file: File, columns: SheetColumns, branchId: number | null) => Observable<P>;
  /** Imports, and gives the sentence for the message. */
  run: (file: File, columns: SheetColumns, branchId: number | null) => Observable<string>;
  /** The branch changes what is new (the check runs again). */
  byBranch?: boolean;
}

/** A school's own list from Excel: columns are recognised, the office corrects them, then the good rows are added. */
@Component({
  selector: 'app-sheet-import',
  standalone: true,
  imports: [FormsModule],
  styleUrls: ['../school-shared.scss'],
  styles: [`.steps { display: flex; gap: 10px; align-items: center; flex-wrap: wrap; margin-bottom: 14px; font-size: 13.5px; color: #475569; } .scroll { overflow: auto; max-height: 290px; border: 1px solid #e5e7eb; border-radius: 10px; } table { font-size: 13px; }
    td select { padding: 6px 9px; border: 1.5px solid #d1d5db; border-radius: 8px; font-size: 13px; background: #fff; } .sum { display: flex; gap: 8px; align-items: center; flex-wrap: wrap; margin-bottom: 12px; } tr.no td { color: #94a3b8; } h6 { font-size: 14px; font-weight: 700; margin: 16px 0 8px; }`],
  template: `
    <div class="modal-overlay"><div class="modal-box wide" role="dialog" [attr.aria-label]="kind.title">
      <div class="modal-header-row"><h5>{{ kind.title }}</h5><button class="btn-close-modal" (click)="closed.emit(false)" [disabled]="busy" aria-label="Close"><i class="bi bi-x-lg"></i></button></div>
      <div class="modal-form">
        <div class="steps"><label class="btn btn-sm btn-primary mb-0" [class.disabled]="busy"><i class="bi bi-folder2-open"></i> Choose the file<input type="file" accept=".xlsx,.xls,.csv" hidden (change)="choose($any($event.target))" [disabled]="busy" /></label>
          <span>{{ file ? file.name : kind.intro }}</span>
          <button class="btn btn-sm btn-outline-secondary" (click)="template()" [disabled]="busy"><i class="bi bi-download"></i> Empty template</button></div>
        @if (branches.length) { <div class="form-group"><label for="i-branch">Branch *</label><select id="i-branch" [(ngModel)]="branchId" (ngModelChange)="kind.byBranch && file && check()"><option [ngValue]="null">Choose</option>@for (b of branches; track b.id) { <option [ngValue]="b.id">{{ b.name }}</option> }</select></div> }
        @if (error) { <div class="alert alert-danger py-2">{{ error }}</div> }
        @if (busy && !p) { <div class="text-center py-4"><div class="spinner-border text-primary"></div></div> }
        @if (p; as p) {
          <div class="sum"><span class="tag ok">{{ kind.count(p) }} will be added</span>@if (p.total > p.good) { <span class="tag bad">{{ p.total - p.good }} {{ p.total - p.good === 1 ? 'row' : 'rows' }} left out</span> }@if (busy) { <span class="spinner-border spinner-border-sm"></span> }</div>
          <h6>Columns</h6>
          <div class="scroll"><table class="table table-sm align-middle mb-0"><thead><tr><th>In the file</th><th>Example</th><th>Goes to</th></tr></thead><tbody>
            @for (c of p.columns; track c.col) { <tr [class.no]="!c.field"><td>{{ c.heading || '(no heading)' }}</td><td class="cell-sub">{{ c.samples.join(' · ') }}</td>
              <td><select [ngModel]="c.field" (ngModelChange)="move(c.col, $event)" [disabled]="busy" [attr.aria-label]="'Column ' + c.heading"><option [ngValue]="null">Not imported</option>@for (x of p.fields; track x) { <option [ngValue]="x">{{ x }}</option> }</select></td></tr> }
          </tbody></table></div>
          @if (p.problems.length) {
            <h6>Rows left out</h6>
            <div class="scroll"><table class="table table-sm mb-0"><tbody>@for (r of p.problems; track r.row) { <tr><td class="text-nowrap">Row {{ r.row }}</td><td>{{ kind.name(r) || '—' }}</td><td class="text-danger">{{ r.problem }}</td></tr> }</tbody></table></div>
          }
          <h6>{{ kind.first }}</h6>
          <div class="scroll"><table class="table table-sm mb-0"><thead><tr>@for (c of kind.shown; track c.head) { <th>{{ c.head }}</th> }</tr></thead><tbody>
            @for (r of good; track r.row) { <tr>@for (c of kind.shown; track c.head) { <td>{{ c.text(r) }}</td> }</tr> }</tbody></table></div>
        }
      </div>
      <div class="modal-footer-row"><button class="btn btn-secondary" (click)="closed.emit(false)" [disabled]="busy">Cancel</button>
        <button class="btn btn-primary" (click)="run()" [disabled]="busy || !p?.good || (branches.length > 0 && branchId === null)">@if (importing) { <span class="spinner-border spinner-border-sm me-1"></span> } Import {{ p ? kind.count(p) : '' }}</button></div>
    </div></div>`
})
export class SheetImportComponent {
  // Each caller types its own preview; here only the common part is used
  // eslint-disable-next-line @typescript-eslint/no-explicit-any
  @Input({ required: true }) kind!: SheetKind<any>;
  @Input() branches: NamedId[] = [];
  @Output() closed = new EventEmitter<boolean>();
  private toast = inject(ToastService);
  private cdr = inject(ChangeDetectorRef);
  file: File | null = null;
  p: SheetPreview | null = null;
  columns: SheetColumns = null;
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
  check(): void {
    this.busy = true; this.error = '';
    this.kind.preview(this.file!, this.columns, this.branchId).subscribe({ next: (p: SheetPreview) => { this.p = p; this.busy = false; this.cdr.markForCheck(); }, error: this.failed });
  }
  run(): void {
    this.busy = this.importing = true; this.error = '';
    this.kind.run(this.file!, this.columns, this.branchId).subscribe({ next: words => { this.toast.success('Imported', words); this.closed.emit(true); }, error: this.failed });
  }
  template(): void { this.kind.template().subscribe({ next: b => saveBlob(b, this.kind.templateName), error: () => this.toast.error('Template', 'Could not open the template.') }); }
}
