import { Component, EventEmitter, Output, ChangeDetectorRef, inject } from '@angular/core';
import { CommonModule, DatePipe } from '@angular/common';
import { AdmissionService, ImportPreview, saveBlob } from '../../../../core/services/admission.service';
import { ToastService } from '../../../../core/services/toast.service';
import { formatPhone } from '../../../../shared/phone';

/**
 * Admission → Import from Excel (India): download the template, choose the filled file, see every
 * row checked, then add the good rows (rows with problems are skipped and can be imported later).
 * Emits `closed(true)` when children were added.
 */
@Component({
  selector: 'app-admission-import',
  standalone: true,
  imports: [CommonModule, DatePipe],
  templateUrl: './admission-import.component.html',
  styleUrls: ['../../school-shared.scss', './admission-import.component.scss']
})
export class AdmissionImportComponent {
  @Output() closed = new EventEmitter<boolean>();

  private admission = inject(AdmissionService);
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

  get rows() { return (this.preview?.rows ?? []).filter(r => !this.problemsOnly || !r.ok); }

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
    this.check();
  }

  check(): void {
    if (!this.file) return;
    this.checking = true;
    this.error = '';
    this.preview = null;
    this.admission.importPreview(this.file).subscribe({
      next: p => { this.checking = false; this.preview = p; this.problemsOnly = p.withErrors > 0 && p.ok === 0; this.cdr.markForCheck(); },
      error: err => { this.checking = false; this.error = err?.error?.message ?? 'Could not read the file.'; this.cdr.markForCheck(); }
    });
  }

  import(): void {
    if (!this.file) return;
    this.importing = true;
    this.error = '';
    this.admission.importFile(this.file).subscribe({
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
