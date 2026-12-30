import { ChangeDetectorRef, Component, OnInit, inject } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { RouterModule } from '@angular/router';
import { CompanySettingsService } from '../../../../core/services/company-settings.service';
import { EnquiryFormInfo, EnquiryService, classesFor } from '../../../../core/services/enquiry.service';
import { schoolToday } from '../../../../core/services/school-day.service';
import { DateInputComponent } from '../../../../shared/components/date-input/date-input.component';
import { PhoneInputComponent } from '../../../../shared/components/phone-input/phone-input.component';
import { formatPhone, phoneValueProblem } from '../../../../shared/phone';

/** …/enquiry: the school's own admission enquiry form for parents (link or QR code, no login). */
@Component({
  selector: 'app-enquiry-public',
  standalone: true,
  imports: [CommonModule, FormsModule, RouterModule, DateInputComponent, PhoneInputComponent],
  templateUrl: './enquiry-public.component.html',
  styleUrl: './enquiry-public.component.scss'
})
export class EnquiryPublicComponent implements OnInit {
  private api = inject(EnquiryService);
  private cdr = inject(ChangeDetectorRef);
  private company = inject(CompanySettingsService);

  readonly branding$ = this.company.branding$;
  readonly phone = formatPhone;
  readonly today = schoolToday();
  info: EnquiryFormInfo | null = null;
  loading = true;
  closed = '';
  closedPhone: string | null = null;
  error = '';
  sending = false;
  sent = false;
  f = {
    parentName: '', relation: 'Father', mobile: null as string | null, classWanted: '', forYear: '', branchId: null as number | null,
    childName: null as string | null, dateOfBirth: null as string | null, presentSchool: null as string | null, source: null as string | null,
    notes: null as string | null, website: ''
  };

  ngOnInit(): void {
    this.company.loadBranding();
    this.api.form().subscribe({
      next: i => { this.info = i; this.f.forYear = i.usualYear; if (i.branches.length === 1) this.f.branchId = i.branches[0].id; this.loading = false; this.cdr.markForCheck(); },
      error: err => {
        this.loading = false; this.closed = err?.error?.message ?? 'The form could not be opened. Please try again.'; this.closedPhone = err?.error?.phone ?? null;
        this.cdr.markForCheck();
      }
    });
  }

  get branched(): boolean { return !!this.info?.branches.length; }
  get classes(): string[] { return classesFor(this.info!.classes, this.f.branchId, this.branched); }
  branchChanged(): void { if (!this.classes.includes(this.f.classWanted)) this.f.classWanted = ''; }

  send(): void {
    this.error = this.f.parentName.trim().length < 2 ? 'Enter your name.'
      : !this.f.mobile ? 'Enter your mobile number.'
      : phoneValueProblem(this.f.mobile) ?? (this.branched && !this.f.branchId ? 'Choose the branch.' : !this.f.classWanted ? 'Choose the class.' : '');
    if (this.error) return;
    this.sending = true;
    this.api.sendForm(this.f).subscribe({
      next: () => { this.sent = true; this.sending = false; window.scrollTo(0, 0); this.cdr.markForCheck(); },
      error: err => {
        this.sending = false;
        this.error = err?.error?.message ?? (err?.status === 429 ? 'Too many enquiries were sent from here. Please try again later, or call the school.' : 'Could not send. Please check your internet and try again.');
        this.cdr.markForCheck();
      }
    });
  }
}
