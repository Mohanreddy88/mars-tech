import { Component, EventEmitter, Output, ChangeDetectorRef, inject } from '@angular/core';
import { CommonModule, DatePipe } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { concat, last } from 'rxjs';
import { AdmissionService, ImportChoices, ImportClass, ImportColumn, ImportPreview, saveBlob } from '../../../../core/services/admission.service';
import { SchoolClass, SchoolService } from '../../../../core/services/school.service';
import { ToastService } from '../../../../core/services/toast.service';
import { formatPhone } from '../../../../shared/phone';

/**
 * Admission → Import from Excel (India): our template or any school's own list (.xlsx, .xls, .csv).
 * Shows how the columns and classes were understood (each can be corrected), every row checked, then
 * adds the good rows; what the file doesn't have is filled in later (Students → Details to fill in).
 * Emits `closed(true)` when children were added.
 */
@Component({
  selector: 'app-admission-import',
  standalone: true,
  imports: [CommonModule, DatePipe, FormsModule],
  templateUrl: './admission-import.component.html',
  styleUrls: ['../../school-shared.scss', './admission-import.component.scss']
})
export class AdmissionImportComponent {
  @Output() closed = new EventEmitter<boolean>();

  private admission = inject(AdmissionService);
  private school = inject(SchoolService);
  private toast = inject(ToastService);
  private cdr = inject(ChangeDetectorRef);

  readonly phone = formatPhone;

  file: File | null = null;
  preview: ImportPreview | null = null;
  checking = false;
  importing = false;
  downloading = false;
  error = '';
  /** Show only rows with problems. */
  problemsOnly = false;
  added = 0;

  /** The columns table; opened by itself when something needs a look. */
  showColumns = false;
  creating = false;
  classes: SchoolClass[] = [];
  /** Null until the office corrects something: everything matched automatically. */
  private choices: ImportChoices | null = null;

  get rows() { return (this.preview?.rows ?? []).filter(r => !this.problemsOnly || !r.ok || r.warnings.length > 0); }
  get busy(): boolean { return this.checking || this.importing || this.creating; }
  get warned(): number { return (this.preview?.rows ?? []).filter(r => r.ok && r.warnings.length).length; }
  get matched(): number { return (this.preview?.columns ?? []).filter(c => c.field).length; }
  get toCheck(): number { return (this.preview?.columns ?? []).filter(c => c.check).length; }
  get unknownClasses(): ImportClass[] { return (this.preview?.classes ?? []).filter(c => !c.classId); }
  get newClasses(): ImportClass[] { return this.unknownClasses.filter(c => c.standard); }
  /** "185 category, 429 Aadhaar" — left for the office to fill in by hand. */
  get toFill(): string {
    const f = this.preview?.toFill;
    if (!f) return '';
    return ([[f.dateOfBirth, 'date of birth'], [f.gender, 'gender'], [f.mobile, 'mobile'], [f.category, 'category'], [f.aadhaar, 'Aadhaar']] as [number, string][])
      .filter(([n]) => n > 0).map(([n, what]) => `${what} (${n})`).join(', ');
  }

  className(c: ImportClass): string { return c.section ? `${c.standard}-${c.section}` : c.standard ?? ''; }
  /** Already filled by another column. */
  taken(field: string, c: ImportColumn): boolean { return !!this.preview?.columns.some(x => x !== c && x.field === field); }

  constructor() { this.loadClasses(); }

  private loadClasses(): void {
    this.school.getClasses().subscribe({ next: c => { this.classes = c.filter(x => x.isActive); this.cdr.markForCheck(); }, error: () => {} });
  }

  private start(): ImportChoices { return this.choices ??= { sheet: null, columns: null, classes: {} }; }

  setSheet(name: string): void {
    this.choices = { sheet: name, columns: null, classes: {} };   // another sheet has its own columns
    this.check();
  }

  setColumn(c: ImportColumn, field: string | null): void {
    c.field = field;
    c.check = false;
    this.start().columns = Object.fromEntries(this.preview!.columns.filter(x => x.field).map(x => [x.col, x.field!]));
    this.check();
  }

  setClass(c: ImportClass, classId: number | null): void {
    if (!classId) return;
    this.start().classes[c.key] = classId;
    this.check();
  }

  createClasses(): void {
    const names = new Map(this.newClasses.map(c => [this.className(c), c]));
    if (!names.size) return;
    this.creating = true;
    this.error = '';
    concat(...[...names].map(([name, c]) => this.school.createClass({ name, standard: c.standard, section: c.section, isActive: true }))).pipe(last()).subscribe({
      next: () => { this.creating = false; this.toast.success('Classes', `${[...names.keys()].join(', ')} added.`); this.loadClasses(); this.check(); },
      error: err => { this.creating = false; this.error = err?.error?.message ?? 'Could not add the classes.'; this.loadClasses(); this.cdr.markForCheck(); }
    });
  }

  template(): void {
    this.downloading = true;
    this.admission.importTemplate().subscribe({
      next: b => { this.downloading = false; saveBlob(b, 'Admission-Import-Template.xlsx'); this.cdr.markForCheck(); },
      error: () => { this.downloading = false; this.toast.error('Import', 'Could not download the template.'); this.cdr.markForCheck(); }
    });
  }

  choose(input: HTMLInputElement): void {
    const f = input.files?.[0];
    input.value = '';
    if (!f) return;
    this.file = f;
    this.choices = null;
    this.preview = null;
    this.showColumns = false;
    this.problemsOnly = false;
    this.check();
  }

  check(): void {
    if (!this.file) return;
    this.checking = true;
    this.error = '';
    this.admission.importPreview(this.file, this.choices).subscribe({
      next: p => {
        this.checking = false;
        this.preview = p;
        if (p.problem || p.columns.some(c => c.check)) this.showColumns = true;
        this.cdr.markForCheck();
      },
      error: err => { this.checking = false; this.error = err?.error?.message ?? 'Could not read the file.'; this.cdr.markForCheck(); }
    });
  }

  import(): void {
    if (!this.file) return;
    this.importing = true;
    this.error = '';
    this.admission.importFile(this.file, this.choices).subscribe({
      next: r => {
        this.importing = false;
        this.added += r.added;
        this.toast.success('Import', `${r.added} child${r.added === 1 ? '' : 'ren'} added` +
          (r.skipped ? `; ${r.skipped} row${r.skipped === 1 ? '' : 's'} with problems skipped (rows ${r.skippedRows.slice(0, 15).join(', ')}).` : '.'));
        if (r.skipped) this.check();          // show what's left to correct
        else this.closed.emit(true);
        this.cdr.markForCheck();
      },
      error: err => { this.importing = false; this.error = err?.error?.message ?? 'Could not import.'; this.cdr.markForCheck(); }
    });
  }

  close(): void { this.closed.emit(this.added > 0); }
}
