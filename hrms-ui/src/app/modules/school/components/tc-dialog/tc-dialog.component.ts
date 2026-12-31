import { schoolToday } from '../../../../core/services/school-day.service';
import { Component, EventEmitter, Input, OnInit, Output, ChangeDetectorRef, inject } from '@angular/core';
import { CommonModule, DatePipe } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { CertificatesService, IssuedNumbers, LEAVING_REASONS, PROMOTION_CHOICES, ReviewJob, TcInfo, TcSave } from '../../../../core/services/certificates.service';
import { saveBlob } from '../../../../core/file-preview';
import { ToastService } from '../../../../core/services/toast.service';
import { MoneyPipe } from '../../../../shared/pipes/money.pipe';

import { CertificateReviewComponent } from '../certificates/certificate-review.component';
import { DateInputComponent } from '../../../../shared/components/date-input/date-input.component';
/**
 * Transfer Certificate of one child (India, Telangana format): the TCs issued before (print,
 * duplicate, cancel) and the form for a new one, which by default marks the child as left.
 * Emits `closed(true)` when a TC was issued (the child list should reload).
 */
@Component({
  selector: 'app-tc-dialog',
  standalone: true,
  imports: [CertificateReviewComponent, DateInputComponent, CommonModule, FormsModule, DatePipe, MoneyPipe],
  templateUrl: './tc-dialog.component.html',
  styleUrls: ['../../school-shared.scss']
})
export class TcDialogComponent implements OnInit {
  @Input({ required: true }) studentId!: number;
  @Input() studentName = '';
  @Output() closed = new EventEmitter<boolean>();

  private api = inject(CertificatesService);
  private toast = inject(ToastService);
  private cdr = inject(ChangeDetectorRef);

  info: TcInfo | null = null;
  form: TcSave | null = null;
  error = '';
  job: ReviewJob | null = null;
  issued = false;
  cancelling: { id: number; tcNo: string; reason: string } | null = null;

  readonly promotionChoices = PROMOTION_CHOICES;
  readonly reasonChoices = LEAVING_REASONS;

  get hasValidTc(): boolean { return !!this.info?.certificates.some(c => !c.isCancelled); }

  ngOnInit(): void { this.load(); }

  load(): void {
    this.api.tcInfo(this.studentId).subscribe({
      next: i => {
        this.info = i;
        const today = schoolToday();
        this.form = this.hasValidTc ? null : {
          tcNo: i.suggestedTcNo, issueDate: today, leavingDate: i.leftOn?.slice(0, 10) ?? today, classAtLeaving: i.classAtLeaving,
          promotion: 'Yes', feesPaid: i.feesDue <= 0, concession: null, conduct: 'Good', reason: i.leavingReason ?? '', remarks: null, markLeft: true
        };
        this.cdr.markForCheck();
      },
      error: err => { this.error = err?.error?.message ?? 'Could not load.'; this.cdr.markForCheck(); }
    });
  }

  check(): void {
    const f = this.form;
    if (!f) return;
    if (!f.reason.trim()) { this.error = 'Enter the reason for leaving.'; return; }
    this.error = '';
    this.job = {
      type: 'TC', label: 'Transfer Certificate', url: `students/${this.studentId}/tc`, note: f.markLeft ? `${this.studentName} is marked as left the school.` : '',
      body: { ...f, reason: f.reason.trim(), concession: f.concession?.trim() || null, remarks: f.remarks?.trim() || null }
    };
  }

  given(n: IssuedNumbers): void {
    this.job = null;
    this.issued = true;
    this.toast.success('Transfer Certificate', `TC ${n.first} issued.`);
    this.print(n.ids[0], false, n.first);
    this.load();
  }

  print(id: number, duplicate: boolean, tcNo = this.info?.certificates.find(x => x.id === id)?.tcNo): void {
    this.api.pdf('TC', [id], duplicate).subscribe({
      next: b => saveBlob(b, `TC-${tcNo ?? id}${duplicate ? '-duplicate' : ''}.pdf`),
      error: () => this.toast.error('Transfer Certificate', 'Could not make the PDF.')
    });
  }

  confirmCancel(): void {
    const c = this.cancelling;
    if (!c || !c.reason.trim()) return;
    this.api.cancel('TC', c.id, c.reason.trim()).subscribe({
      next: () => { this.cancelling = null; this.toast.success('Transfer Certificate', `TC ${c.tcNo} cancelled.`); this.load(); },
      error: err => this.toast.error('Transfer Certificate', err?.error?.message ?? 'Could not cancel.')
    });
  }

  close(): void { this.closed.emit(this.issued); }
}
