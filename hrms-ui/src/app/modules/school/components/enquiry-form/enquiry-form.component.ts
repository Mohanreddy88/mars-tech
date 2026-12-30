import { ChangeDetectorRef, Component, EventEmitter, Input, OnInit, Output, inject } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { ENQUIRY_STATUS, Enquiry, EnquiryMatches, EnquiryOptions, EnquirySave, EnquiryService, classesFor } from '../../../../core/services/enquiry.service';
import { dayLabel, schoolToday } from '../../../../core/services/school-day.service';
import { ToastService } from '../../../../core/services/toast.service';
import { DateInputComponent } from '../../../../shared/components/date-input/date-input.component';
import { PhoneInputComponent } from '../../../../shared/components/phone-input/phone-input.component';
import { phoneValueProblem } from '../../../../shared/phone';

/** New enquiry (name, mobile and class are enough) or its details corrected. Says at once when the mobile is known. */
@Component({
  selector: 'app-enquiry-form',
  standalone: true,
  imports: [CommonModule, FormsModule, DateInputComponent, PhoneInputComponent],
  templateUrl: './enquiry-form.component.html',
  styleUrls: ['../../school-shared.scss']
})
export class EnquiryFormComponent implements OnInit {
  @Input({ required: true }) options!: EnquiryOptions;
  @Input() enquiry: Enquiry | null = null;
  /** The saved enquiry's id, or null when closed without saving. */
  @Output() closed = new EventEmitter<number | null>();
  /** "Open" pressed on an earlier enquiry with the same mobile. */
  @Output() openOther = new EventEmitter<number>();

  private api = inject(EnquiryService);
  private toast = inject(ToastService);
  private cdr = inject(ChangeDetectorRef);

  readonly status = ENQUIRY_STATUS;
  readonly dayLabel = dayLabel;
  readonly today = schoolToday();
  f!: EnquirySave;
  more = false;
  matches: EnquiryMatches | null = null;
  error = '';
  saving = false;
  private checked = '';

  ngOnInit(): void {
    const e = this.enquiry, o = this.options;
    this.f = e
      ? { parentName: e.parentName, relation: e.relation, mobile: e.mobile, classWanted: e.classWanted, forYear: e.forYear, branchId: e.branchId,
          childName: e.childName, dateOfBirth: e.dateOfBirth, presentSchool: e.presentSchool, source: e.source, notes: e.notes, handledByUserId: e.handledByUserId }
      : { parentName: '', relation: 'Father', mobile: null, classWanted: '', forYear: o.usualYear, branchId: null, childName: null, dateOfBirth: null,
          presentSchool: null, source: null, notes: null, handledByUserId: o.people.some(p => p.userId === o.me) ? o.me : null, nextDate: o.nextCall };
    this.checked = e?.mobile ?? '';
    this.more = !!e;
  }

  get branched(): boolean { return this.options.branches.length > 0; }
  get classes(): string[] {
    const list = classesFor(this.options.classes, this.f.branchId, this.branched);
    return this.f.classWanted && !list.includes(this.f.classWanted) && this.f.classWanted === this.enquiry?.classWanted ? [this.f.classWanted, ...list] : list;
  }
  get years(): string[] { return [...new Set([...(this.enquiry ? [this.enquiry.forYear] : []), ...this.options.years])]; }
  get people() { return this.options.people.filter(p => !this.branched || p.branchId == null || p.branchId === this.f.branchId); }
  /** Handled by someone who can't use enquiries any more: still shown until changed. */
  get formerPerson(): string | null {
    return this.f.handledByUserId != null && !this.people.some(p => p.userId === this.f.handledByUserId) ? this.enquiry?.handledByName ?? 'Someone else' : null;
  }

  branchChanged(): void {
    if (!this.classes.includes(this.f.classWanted)) this.f.classWanted = '';
    if (this.formerPerson) this.f.handledByUserId = null;
  }

  mobileChanged(value: string | null): void {
    this.f.mobile = value;
    if (!value || phoneValueProblem(value)) { this.matches = null; this.checked = ''; return; }
    if (value === this.checked) return;
    this.checked = value;
    this.api.check(value, this.enquiry?.id).subscribe({
      next: m => { if (this.checked === value) { this.matches = m.enquiries.length || m.children.length ? m : null; this.cdr.markForCheck(); } },
      error: () => {}
    });
  }

  save(): void {
    this.error = !this.f.parentName.trim() ? "Enter the parent's name."
      : !this.f.mobile ? 'Enter the mobile number.'
      : phoneValueProblem(this.f.mobile) ?? (this.branched && !this.f.branchId ? 'Choose the branch.' : !this.f.classWanted ? 'Choose the class.' : '');
    if (this.error) return;
    this.saving = true;
    (this.enquiry ? this.api.update(this.enquiry.id, this.f) : this.api.create({ ...this.f, nextDate: this.f.nextDate || null })).subscribe({
      next: r => { this.toast.success('Enquiry', 'Saved.'); this.closed.emit(r.id); },
      error: err => { this.saving = false; this.error = err?.error?.message ?? 'Could not save.'; this.cdr.markForCheck(); }
    });
  }
}
