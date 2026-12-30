import { Component, OnInit, ChangeDetectorRef } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import {
  CompanySettingsService, CompanySettings, CompanySettingsUpdate
} from '../../../../core/services/company-settings.service';
import { ToastService } from '../../../../core/services/toast.service';
import { LibraryService } from '../../../../core/services/library.service';
import { StoreService } from '../../../../core/services/store.service';
import { GateService } from '../../../../core/services/gate.service';
import { HomeworkService, HomeworkSettings } from '../../../../core/services/homework.service';
import { SchoolService, SchoolTimesSetting } from '../../../../core/services/school.service';
import { CompanyType, country } from '../../../../core/country';

import { TimeInputComponent } from '../../../../shared/components/time-input/time-input.component';
/** Company Settings: the employer's name, logo and statutory numbers used on payslips, EA forms and emails. */
@Component({
  selector: 'app-company-settings',
  standalone: true,
  imports: [TimeInputComponent, CommonModule, FormsModule],
  templateUrl: './company-settings-component.html',
  styleUrls: ['./company-settings-component.scss']
})
export class CompanySettingsComponent implements OnInit {
  loading = true;
  saving = false;
  uploading = false;
  error = '';
  isConfigured = false;
  logoUrl: string | null = null;

  form: CompanySettingsUpdate = this.empty();

  readonly maxLogoBytes = 1024 * 1024;

  /** School features (classes, children, parent logins, messages) for this company. */
  schoolEnabled = false;
  savingSchool = false;

  /** Set by Mars HRMS support (Super Admin portal); shown read-only here. */
  companyType: CompanyType = 'Both';
  countryName = 'Malaysia';
  currencyName = 'MYR (RM)';
  /** Only "Both" companies switch school features themselves; the type fixes it otherwise. */
  get schoolSwitchFixed(): boolean { return this.companyType !== 'Both'; }

  constructor(
    private settings: CompanySettingsService,
    private toast: ToastService,
    private cdr: ChangeDetectorRef,
    private school: SchoolService,
    private homeworkApi: HomeworkService,
    private libraryApi: LibraryService,
    private storeApi: StoreService,
    private gateApi: GateService
  ) {}

  ngOnInit(): void {
    this.school.loadMe(true).subscribe(me => {
      this.schoolEnabled = !!me?.enabled;
      if (this.schoolEnabled) this.loadTimes();
      this.cdr.detectChanges();
    });
    this.settings.get().subscribe({
      next: s => { this.apply(s); this.loading = false; this.cdr.detectChanges(); },
      error: err => {
        this.error = err?.error?.message || 'Could not load company settings.';
        this.loading = false;
        this.cdr.detectChanges();
      }
    });
  }

  /** Initials shown in the preview when no logo is uploaded. */
  get initials(): string {
    const name = this.form.displayName || this.form.legalName || '';
    return name.split(/\s+/).filter(Boolean).slice(0, 2).map(w => w[0].toUpperCase()).join('') || '?';
  }

  get colorValid(): boolean {
    return /^#[0-9A-Fa-f]{6}$/.test(this.form.brandColor);
  }

  /** School day timings (shown while school features are on). */
  times: SchoolTimesSetting | null = null;
  savingTimes = false;

  /** Homework on / off and the time parents are told. */
  homework: HomeworkSettings | null = null;
  savingHomework = false;

  saveHomework(): void {
    if (!this.homework) return;
    this.savingHomework = true;
    this.homeworkApi.saveSettings(this.homework).subscribe({
      next: h => {
        this.homework = h;
        this.savingHomework = false;
        this.school.loadMe(true).subscribe();   // the menu shows or hides Homework
        this.toast.success('Homework', 'Saved.');
        this.cdr.detectChanges();
      },
      error: err => {
        this.savingHomework = false;
        this.toast.error('Homework', err?.error?.message ?? 'Could not save.');
        this.cdr.detectChanges();
      }
    });
  }

  /** The library on / off (India only; null = not offered). */
  library: { enabled: boolean } | null = null;
  savingLibrary = false;

  saveLibrary(): void {
    if (!this.library) return;
    this.savingLibrary = true;
    this.libraryApi.saveSwitch(this.library.enabled).subscribe({
      next: l => {
        this.library = l;
        this.savingLibrary = false;
        this.school.loadMe(true).subscribe();   // the menu shows or hides Library
        this.toast.success('Library', 'Saved.');
        this.cdr.detectChanges();
      },
      error: err => {
        this.savingLibrary = false;
        this.toast.error('Library', err?.error?.message ?? 'Could not save.');
        this.cdr.detectChanges();
      }
    });
  }

  /** The school store on / off (India only; null = not offered). */
  store: { enabled: boolean } | null = null;
  savingStore = false;

  saveStore(): void {
    if (!this.store) return;
    this.savingStore = true;
    this.storeApi.saveSwitch(this.store.enabled).subscribe({
      next: l => {
        this.store = l;
        this.savingStore = false;
        this.school.loadMe(true).subscribe();   // the menu shows or hides School Store
        this.toast.success('School store', 'Saved.');
        this.cdr.detectChanges();
      },
      error: err => {
        this.savingStore = false;
        this.toast.error('School store', err?.error?.message ?? 'Could not save.');
        this.cdr.detectChanges();
      }
    });
  }

  /** Visitors & Gate on / off (India only; null = not offered). */
  gate: { enabled: boolean } | null = null;
  savingGate = false;

  saveGate(): void {
    if (!this.gate) return;
    this.savingGate = true;
    this.gateApi.saveSwitch(this.gate.enabled).subscribe({
      next: l => {
        this.gate = l;
        this.savingGate = false;
        this.school.loadMe(true).subscribe();   // the menu shows or hides Visitors & Gate
        this.toast.success('Visitors & Gate', 'Saved.');
        this.cdr.detectChanges();
      },
      error: err => {
        this.savingGate = false;
        this.toast.error('Visitors & Gate', err?.error?.message ?? 'Could not save.');
        this.cdr.detectChanges();
      }
    });
  }

  loadTimes(): void {
    if (country().code === 'IN') this.gateApi.getSwitch().subscribe({ next: l => { this.gate = l; this.cdr.detectChanges(); }, error: () => {} });
    if (country().code === 'IN') this.libraryApi.getSwitch().subscribe({ next: l => { this.library = l; this.cdr.detectChanges(); }, error: () => {} });
    if (country().code === 'IN') this.storeApi.getSwitch().subscribe({ next: l => { this.store = l; this.cdr.detectChanges(); }, error: () => {} });
    this.homeworkApi.settings().subscribe({ next: h => { this.homework = h; this.cdr.detectChanges(); }, error: () => {} });
    this.school.times().subscribe({ next: t => { this.times = t; this.cdr.detectChanges(); }, error: () => {} });
  }

  saveTimes(): void {
    if (!this.times) return;
    this.savingTimes = true;
    this.school.saveTimes(this.times).subscribe({
      next: t => {
        this.times = t;
        this.savingTimes = false;
        this.toast.success('School day timings', 'Saved.');
        this.cdr.detectChanges();
      },
      error: err => {
        this.savingTimes = false;
        this.toast.error('School day timings', err?.error?.message ?? 'Could not save the timings.');
        this.cdr.detectChanges();
      }
    });
  }

  /** Switch the school features on or off (the menu updates straight away). */
  setSchool(enabled: boolean): void {
    this.savingSchool = true;
    this.school.setEnabled(enabled).subscribe({
      next: r => {
        this.schoolEnabled = r.enabled;
        if (r.enabled && !this.times) this.loadTimes();
        this.savingSchool = false;
        this.toast.success('School Features', r.enabled
          ? 'Turned on. Find Classes, Children, Parents and Messages under School in the menu.'
          : 'Turned off. School data is kept and comes back when you turn it on again.');
        this.cdr.detectChanges();
      },
      error: err => {
        this.savingSchool = false;
        this.toast.error('School Features', err?.error?.message ?? 'Could not change the setting.');
        this.cdr.detectChanges();
      }
    });
  }

  save(): void {
    this.error = '';
    if (!this.form.legalName.trim()) { this.error = 'Enter the company legal name.'; return; }
    if (!this.colorValid) { this.error = 'Brand colour must look like #C62828.'; return; }

    this.saving = true;
    this.settings.update(this.form).subscribe({
      next: s => {
        this.apply(s);
        this.saving = false;
        this.toast.success('Company settings saved', 'Payslips, EA forms and emails now use these details.');
        this.cdr.detectChanges();
      },
      error: err => {
        this.saving = false;
        this.error = this.messageFrom(err, 'Could not save company settings.');
        this.cdr.detectChanges();
      }
    });
  }

  onLogoSelected(event: Event): void {
    const input = event.target as HTMLInputElement;
    const file = input.files?.[0];
    input.value = '';               // allow choosing the same file again
    if (!file) return;

    if (!['image/png', 'image/jpeg'].includes(file.type)) {
      this.toast.error('Logo not uploaded', 'Choose a PNG or JPEG image.');
      return;
    }
    if (file.size > this.maxLogoBytes) {
      this.toast.error('Logo not uploaded', 'The logo must be 1 MB or smaller.');
      return;
    }

    this.uploading = true;
    this.settings.uploadLogo(file).subscribe({
      next: s => {
        this.logoUrl = this.settings.absolute(s.logoUrl);
        this.uploading = false;
        this.toast.success('Logo uploaded', 'It now appears on payslips and the login page.');
        this.cdr.detectChanges();
      },
      error: err => {
        this.uploading = false;
        this.toast.error('Logo not uploaded', this.messageFrom(err, 'Upload failed.'));
        this.cdr.detectChanges();
      }
    });
  }

  removeLogo(): void {
    this.uploading = true;
    this.settings.deleteLogo().subscribe({
      next: () => {
        this.logoUrl = null;
        this.uploading = false;
        this.toast.success('Logo removed');
        this.cdr.detectChanges();
      },
      error: err => {
        this.uploading = false;
        this.toast.error('Logo not removed', this.messageFrom(err, 'Please try again.'));
        this.cdr.detectChanges();
      }
    });
  }

  private apply(s: CompanySettings): void {
    this.companyType = s.companyType ?? 'Both';
    this.countryName = s.country?.name ?? 'Malaysia';
    this.currencyName = s.country ? `${s.country.currencyCode} (${s.country.currencySymbol})` : 'MYR (RM)';
    this.form = {
      legalName: s.legalName ?? '',
      displayName: s.displayName ?? '',
      registrationNo: s.registrationNo,
      employerTaxNo: s.employerTaxNo,
      taxBranch: s.taxBranch,
      address: s.address,
      phone: s.phone,
      website: s.website,
      hrOfficerName: s.hrOfficerName,
      hrOfficerPosition: s.hrOfficerPosition,
      brandColor: s.brandColor || '#C62828',
      workWeek: s.workWeek ?? 'MonFri'
    };
    this.isConfigured = s.isConfigured;
    this.logoUrl = this.settings.absolute(s.logoUrl);
  }

  private empty(): CompanySettingsUpdate {
    return {
      legalName: '', displayName: '', registrationNo: null, employerTaxNo: null, taxBranch: null,
      address: null, phone: null, website: null, hrOfficerName: null, hrOfficerPosition: null,
      brandColor: '#C62828', workWeek: 'MonFri'
    };
  }

  /** First validation message from an ASP.NET error response, else the fallback. */
  private messageFrom(err: any, fallback: string): string {
    const e = err?.error;
    if (e?.errors) {
      const first = Object.values(e.errors as Record<string, string[]>)[0];
      if (first?.length) return first[0];
    }
    return e?.message || fallback;
  }
}
