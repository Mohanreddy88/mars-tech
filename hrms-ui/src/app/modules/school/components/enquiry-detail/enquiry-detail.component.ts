import { ChangeDetectorRef, Component, EventEmitter, Input, OnInit, Output, inject } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { Router, RouterModule } from '@angular/router';
import { ENQUIRY_STATUS, Enquiry, EnquiryChild, EnquiryDetail, EnquiryOptions, EnquiryService } from '../../../../core/services/enquiry.service';
import { dayLabel } from '../../../../core/services/school-day.service';
import { ToastService } from '../../../../core/services/toast.service';
import { whatsAppChatUrl } from '../../../../core/services/whatsapp.service';
import { ConfirmModalComponent } from '../../../../shared/components/confirm-modal/confirm-modal.component';
import { DateInputComponent } from '../../../../shared/components/date-input/date-input.component';
import { formatPhone } from '../../../../shared/phone';

/** One enquiry: details, the line to write after a call or visit, its history, and (admins) Admit. */
@Component({
  selector: 'app-enquiry-detail',
  standalone: true,
  imports: [CommonModule, FormsModule, RouterModule, ConfirmModalComponent, DateInputComponent],
  templateUrl: './enquiry-detail.component.html',
  styleUrls: ['../../school-shared.scss', './enquiry-detail.component.scss']
})
export class EnquiryDetailComponent implements OnInit {
  @Input({ required: true }) id!: number;
  @Input({ required: true }) options!: EnquiryOptions;
  /** True when something changed. */
  @Output() closed = new EventEmitter<boolean>();
  @Output() edit = new EventEmitter<Enquiry>();

  private api = inject(EnquiryService);
  private toast = inject(ToastService);
  private router = inject(Router);
  private cdr = inject(ChangeDetectorRef);

  readonly status = ENQUIRY_STATUS;
  readonly dayLabel = dayLabel;
  readonly phone = formatPhone;
  readonly outcomes = [{ key: 'FollowingUp', label: 'Still talking' }, { key: 'Visited', label: 'Visited the school' }, { key: 'NotJoining', label: 'Not joining' }];
  d: EnquiryDetail | null = null;
  error = '';
  formError = '';
  saving = false;
  f = { status: 'FollowingUp', note: '', nextDate: null as string | null, reason: null as string | null };
  confirmDelete = false;
  confirmLink: EnquiryChild | null = null;

  ngOnInit(): void { this.load(); }

  private load(): void {
    this.api.get(this.id).subscribe({
      next: d => {
        this.d = d;
        this.f = { status: d.enquiry.status === 'Visited' ? 'Visited' : 'FollowingUp', note: '', nextDate: this.options.nextCall, reason: null };
        this.cdr.markForCheck();
      },
      error: err => { this.error = err?.error?.message ?? 'Could not load the enquiry.'; this.cdr.markForCheck(); }
    });
  }

  chat(e: Enquiry): string { return whatsAppChatUrl({ phone: e.mobile, text: e.whatsAppText }); }
  /** "2026-12-29 10:15" → "Tue 29 Dec, 10:15" */
  when(at: string): string { return `${dayLabel(at.substring(0, 10))}, ${at.substring(11)}`; }

  save(): void {
    const f = this.f, note = f.note.trim();
    this.formError = f.status === 'NotJoining'
      ? (!f.reason ? 'Choose why they are not joining.' : f.reason === 'Other' && !note ? 'Write the reason.' : '')
      : !note ? 'Write what was said, in one line.' : !f.nextDate ? 'Choose when to call next.' : '';
    if (this.formError) return;
    this.run(this.api.followUp(this.id, { status: f.status, note, nextDate: f.status === 'NotJoining' ? null : f.nextDate, reason: f.status === 'NotJoining' ? f.reason : null }), 'Saved.');
  }

  /** Opens the New admission form with these details. */
  admit(): void { this.router.navigate(['/school/registrations/children'], { queryParams: { new: 1, enquiry: this.id } }); }

  link(c: EnquiryChild): void { this.confirmLink = null; this.run(this.api.linkStudent(this.id, c.id), 'Marked as admitted.'); }
  remove(): void { this.confirmDelete = false; this.run(this.api.remove(this.id), 'Deleted.'); }

  private run(action: ReturnType<EnquiryService['followUp']>, done: string): void {
    this.saving = true;
    action.subscribe({
      next: () => { this.toast.success('Enquiry', done); this.closed.emit(true); },
      error: err => { this.saving = false; this.formError = err?.error?.message ?? 'Could not save.'; this.cdr.markForCheck(); }
    });
  }
}
