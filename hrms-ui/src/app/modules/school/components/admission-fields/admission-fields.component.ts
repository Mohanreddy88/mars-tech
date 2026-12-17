import { Component, EventEmitter, Input, OnChanges, Output, ChangeDetectorRef, inject } from '@angular/core';
import { CommonModule, DatePipe } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { AdmissionDetails } from '../../../../core/services/school.service';
import { AdmissionOptions, AdmissionService, StudentDocument, saveBlob } from '../../../../core/services/admission.service';
import { ToastService } from '../../../../core/services/toast.service';
import { TcDialogComponent } from '../tc-dialog/tc-dialog.component';

import { DateInputComponent } from '../../../../shared/components/date-input/date-input.component';
/**
 * The India admission form's extra sections inside the child form (School → Admission): personal
 * details and category, identity numbers (Aadhaar kept masked; "Show" is logged), previous school,
 * address, and — for a saved child — the uploaded documents. Edits `details` in place; the child
 * form sends it with the child. `details.aadhaar`: null = unchanged, '' = remove, digits = new.
 */
@Component({
  selector: 'app-admission-fields',
  standalone: true,
  imports: [DateInputComponent, CommonModule, FormsModule, DatePipe, TcDialogComponent],
  templateUrl: './admission-fields.component.html',
  styleUrls: ['../../school-shared.scss', './admission-fields.component.scss']
})
export class AdmissionFieldsComponent implements OnChanges {
  @Input({ required: true }) details!: AdmissionDetails;
  @Input({ required: true }) options!: AdmissionOptions;
  /** The saved child (documents and "Show Aadhaar"); null while adding. */
  @Input() studentId: number | null = null;
  @Input() studentName = '';
  /** A Transfer Certificate was issued (the child is now marked as left): the child form should close. */
  @Output() tcIssued = new EventEmitter<void>();

  showTc = false;
  purpose = '';
  printing = false;

  tcClosed(issued: boolean): void {
    this.showTc = false;
    if (issued) this.tcIssued.emit();
  }

  bonafide(): void {
    if (!this.studentId) return;
    this.printing = true;
    this.admission.bonafide(this.studentId, this.purpose.trim() || null).subscribe({
      next: b => { this.printing = false; saveBlob(b, `Bonafide-${this.studentName || this.studentId}.pdf`); this.cdr.markForCheck(); },
      error: () => { this.printing = false; this.toast.error('Certificate', 'Could not make the certificate.'); this.cdr.markForCheck(); }
    });
  }

  private admission = inject(AdmissionService);
  private toast = inject(ToastService);
  private cdr = inject(ChangeDetectorRef);

  /** Typing a new Aadhaar number (or there is none yet). */
  editingAadhaar = false;
  aadhaarText = '';
  revealed: string | null = null;

  documents: StudentDocument[] = [];
  docType = '';
  uploading = false;

  ngOnChanges(): void {
    this.editingAadhaar = !this.details.hasAadhaar;
    this.removed = false;
    this.aadhaarText = '';
    this.revealed = null;
    this.docType = this.options.documentTypes[0] ?? '';
    if (this.studentId) this.loadDocuments(); else this.documents = [];
  }

  get telangana(): boolean { return !this.details.state || this.details.state === 'Telangana'; }

  /** "1234 5678 9012" while typing; the form gets the digits. */
  onAadhaar(value: string): void {
    const digits = value.replace(/\D/g, '').substring(0, 12);
    this.aadhaarText = digits.replace(/(\d{4})(?=\d)/g, '$1 ');
    // Empty box: keep the saved number, unless "Remove" was pressed
    this.details.aadhaar = digits.length ? digits : (this.removed ? '' : null);
  }

  /** "Remove" pressed: the saved number is deleted on save. */
  private removed = false;

  get aadhaarProblem(): string | null {
    const d = (this.details.aadhaar ?? '').replace(/\D/g, '');
    if (!this.editingAadhaar || d.length === 0) return null;
    if (d.length !== 12) return 'Aadhaar has 12 digits.';
    if (d[0] === '0' || d[0] === '1') return 'An Aadhaar number never starts with 0 or 1.';
    return null;
  }

  changeAadhaar(): void { this.editingAadhaar = true; this.revealed = null; this.aadhaarText = ''; this.details.aadhaar = null; }

  cancelAadhaar(): void { this.editingAadhaar = false; this.aadhaarText = ''; this.details.aadhaar = null; }

  removeAadhaar(): void {
    this.details.aadhaar = '';
    this.removed = true;
    this.details.hasAadhaar = false;
    this.details.aadhaarMasked = null;
    this.editingAadhaar = true;
    this.aadhaarText = '';
    this.revealed = null;
  }

  showAadhaar(): void {
    if (!this.studentId) return;
    this.admission.showAadhaar(this.studentId).subscribe({
      next: r => { this.revealed = r.aadhaar; this.cdr.markForCheck(); },
      error: err => this.toast.error('Aadhaar', err?.error?.message ?? 'Could not show the number.')
    });
  }

  // ── Documents ──

  loadDocuments(): void {
    this.admission.documents(this.studentId!).subscribe({
      next: d => { this.documents = d; this.cdr.markForCheck(); },
      error: () => {}
    });
  }

  upload(input: HTMLInputElement): void {
    const file = input.files?.[0];
    input.value = '';
    if (!file || !this.studentId) return;
    if (file.size > 5 * 1024 * 1024) { this.toast.error('Document', 'The file is larger than 5 MB.'); return; }
    this.uploading = true;
    this.admission.uploadDocument(this.studentId, this.docType, file).subscribe({
      next: d => { this.uploading = false; this.documents = [...this.documents, d]; this.cdr.markForCheck(); },
      error: err => { this.uploading = false; this.toast.error('Document', err?.error?.message ?? 'Could not upload.'); this.cdr.markForCheck(); }
    });
  }

  open(d: StudentDocument): void {
    this.admission.downloadDocument(d.id).subscribe({
      next: blob => saveBlob(blob, d.fileName),
      error: () => this.toast.error('Document', 'Could not download the file.')
    });
  }

  removeDocument(d: StudentDocument): void {
    if (!confirm(`Delete "${d.docType}" (${d.fileName})?`)) return;
    this.admission.deleteDocument(d.id).subscribe({
      next: () => { this.documents = this.documents.filter(x => x.id !== d.id); this.cdr.markForCheck(); },
      error: err => this.toast.error('Document', err?.error?.message ?? 'Could not delete.')
    });
  }

  size(bytes: number): string {
    return bytes >= 1024 * 1024 ? (bytes / 1024 / 1024).toFixed(1) + ' MB' : Math.max(1, Math.round(bytes / 1024)) + ' KB';
  }
}
