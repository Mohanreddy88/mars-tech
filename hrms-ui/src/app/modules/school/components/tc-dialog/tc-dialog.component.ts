import { schoolToday } from '../../../../core/services/school-day.service';
import { Component, EventEmitter, Input, OnInit, Output, ChangeDetectorRef, inject } from '@angular/core';
import { CommonModule, DatePipe } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { AdmissionService, TcInfo, TcSave, saveBlob } from '../../../../core/services/admission.service';
import { ToastService } from '../../../../core/services/toast.service';
import { MoneyPipe } from '../../../../shared/pipes/money.pipe';

import { DateInputComponent } from '../../../../shared/components/date-input/date-input.component';
/**
 * Transfer Certificate of one child (India, Telangana format): the TCs issued before (print,
 * duplicate, cancel) and the form for a new one, which by default marks the child as left.
 * Emits `closed(true)` when a TC was issued (the child list should reload).
 */
@Component({
  selector: 'app-tc-dialog',
  standalone: true,
  imports: [DateInputComponent, CommonModule, FormsModule, DatePipe, MoneyPipe],
  templateUrl: './tc-dialog.component.html',
  styleUrls: ['../../school-shared.scss']
})
export class TcDialogComponent implements OnInit {
  @Input({ required: true }) studentId!: number;
  @Input() studentName = '';
  @Output() closed = new EventEmitter<boolean>();

  private admission = inject(AdmissionService);
  private toast = inject(ToastService);
  private cdr = inject(ChangeDetectorRef);

  info: TcInfo | null = null;
  form: TcSave | null = null;
  error = '';
  saving = false;
  issued = false;
  cancelling: { id: number; tcNo: string; reason: string } | null = null;

  readonly promotionChoices = ['Yes', 'No', 'Appeared for the annual examination', 'Not applicable (left during the year)'];
  readonly reasonChoices = ['Parents transferred / moved', 'Joining another school', 'Completed the course', 'Parents\' request', 'Long absence'];

  get hasValidTc(): boolean { return !!this.info?.certificates.some(c => !c.isCancelled); }

  ngOnInit(): void { this.load(); }

  load(): void {
    this.admission.tcInfo(this.studentId).subscribe({
      next: i => {
        this.info = i;
        const today = schoolToday();
        this.form = this.hasValidTc ? null : {
          tcNo: i.suggestedTcNo, issueDate: today, leavingDate: today, classAtLeaving: i.classAtLeaving,
          promotion: 'Yes', feesPaid: i.feesDue <= 0, concession: null, conduct: 'Good', reason: '', remarks: null, markLeft: true
        };
        this.cdr.markForCheck();
      },
      error: err => { this.error = err?.error?.message ?? 'Could not load.'; this.cdr.markForCheck(); }
    });
  }

  issue(): void {
    const f = this.form;
    if (!f) return;
    if (!f.reason.trim()) { this.error = 'Enter the reason for leaving.'; return; }
    this.saving = true;
    this.error = '';
    this.admission.issueTc(this.studentId, { ...f, reason: f.reason.trim(), concession: f.concession?.trim() || null, remarks: f.remarks?.trim() || null }).subscribe({
      next: r => {
        this.saving = false;
        this.issued = true;
        this.toast.success('Transfer Certificate', `TC ${r.tcNo} issued.`);
        this.print(r.id, false);
        this.load();
      },
      error: err => { this.saving = false; this.error = err?.error?.message ?? 'Could not issue the TC.'; this.cdr.markForCheck(); }
    });
  }

  print(id: number, duplicate: boolean): void {
    const c = this.info?.certificates.find(x => x.id === id);
    this.admission.tcPdf(id, duplicate).subscribe({
      next: b => saveBlob(b, `TC-${c?.tcNo ?? id}${duplicate ? '-duplicate' : ''}.pdf`),
      error: () => this.toast.error('Transfer Certificate', 'Could not make the PDF.')
    });
  }

  confirmCancel(): void {
    const c = this.cancelling;
    if (!c || !c.reason.trim()) return;
    this.admission.cancelTc(c.id, c.reason.trim()).subscribe({
      next: () => { this.cancelling = null; this.toast.success('Transfer Certificate', `TC ${c.tcNo} cancelled.`); this.load(); },
      error: err => this.toast.error('Transfer Certificate', err?.error?.message ?? 'Could not cancel.')
    });
  }

  close(): void { this.closed.emit(this.issued); }
}
