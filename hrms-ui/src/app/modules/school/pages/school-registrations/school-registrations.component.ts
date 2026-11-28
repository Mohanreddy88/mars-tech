import { Component, OnInit, ChangeDetectorRef, inject } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { country } from '../../../../core/country';
import { AdmissionService, AdmissionSettings, saveBlob } from '../../../../core/services/admission.service';
import { ToastService } from '../../../../core/services/toast.service';
import { ActivatedRoute, Router } from '@angular/router';
import { SchoolStudentsComponent } from '../school-students/school-students.component';
import { SchoolParentsComponent } from '../school-parents/school-parents.component';
import { SchoolFamiliesComponent } from '../school-families/school-families.component';
import { RegistrationWizardComponent } from '../../components/registration-wizard/registration-wizard.component';
import { AdmissionImportComponent } from '../../components/admission-import/admission-import.component';

export type RegistrationTab = 'children' | 'parents' | 'families';

/**
 * School → Registrations (admin): children, parents and families on one page as tabs, plus
 * "New registration" (child + mother + father in one go). The old /school/students, /parents and
 * /families addresses redirect here (Children stays reachable for teachers as "My Class").
 */
@Component({
  selector: 'app-school-registrations',
  standalone: true,
  imports: [CommonModule, FormsModule, SchoolStudentsComponent, SchoolParentsComponent, SchoolFamiliesComponent, RegistrationWizardComponent, AdmissionImportComponent],
  templateUrl: './school-registrations.component.html',
  styleUrls: ['../../school-shared.scss', './school-registrations.component.scss']
})
export class SchoolRegistrationsComponent implements OnInit {
  private route = inject(ActivatedRoute);
  private router = inject(Router);
  private cdr = inject(ChangeDetectorRef);
  private admission = inject(AdmissionService);
  private toast = inject(ToastService);

  readonly tabs: { key: RegistrationTab; label: string; icon: string }[] = [
    { key: 'children', label: 'Children', icon: 'bi-emoji-smile' },
    { key: 'parents', label: 'Parents', icon: 'bi-people' },
    { key: 'families', label: 'Families', icon: 'bi-diagram-3' },
  ];

  tab: RegistrationTab = 'children';
  wizard = false;
  /** Bumped after a registration so the open tab reloads its list. */
  version = 0;

  ngOnInit(): void {
    this.route.paramMap.subscribe(p => {
      const t = p.get('tab') as RegistrationTab | null;
      this.tab = t && this.tabs.some(x => x.key === t) ? t : 'children';
      this.cdr.markForCheck();
    });
  }

  setTab(t: RegistrationTab): void {
    if (t !== this.tab) this.router.navigate(['/school/registrations', t]);
  }

  wizardClosed(saved: boolean): void {
    this.wizard = false;
    if (saved) this.version++;
  }

  // ── India: Admission Register and admission-number settings ──

  readonly isIndia = country().code === 'IN';
  importing = false;

  importClosed(added: boolean): void {
    this.importing = false;
    if (added) this.version++;
  }
  downloading = false;
  settings: AdmissionSettings | null = null;
  settingsError = '';
  savingSettings = false;

  downloadRegister(): void {
    this.downloading = true;
    this.admission.register().subscribe({
      next: blob => {
        this.downloading = false;
        saveBlob(blob, `Admission-Register-${new Date().toISOString().substring(0, 10)}.xlsx`);
        this.cdr.markForCheck();
      },
      error: () => { this.downloading = false; this.toast.error('Admission Register', 'Could not download the register.'); this.cdr.markForCheck(); }
    });
  }

  openSettings(): void {
    this.settingsError = '';
    this.admission.options(true).subscribe({
      next: o => { this.settings = { ...o.settings }; this.cdr.markForCheck(); },
      error: err => this.toast.error('Settings', err?.error?.message ?? 'Could not load the settings.')
    });
  }

  saveSettings(): void {
    const s = this.settings;
    if (!s) return;
    this.savingSettings = true;
    this.admission.saveSettings({ auto: s.auto, prefix: s.prefix?.trim() || null, next: Number(s.next) || 1 }).subscribe({
      next: () => {
        this.savingSettings = false;
        this.settings = null;
        this.toast.success('Admission numbers', 'Saved.');
        this.version++;   // the child form shows the next number
        this.cdr.markForCheck();
      },
      error: err => { this.savingSettings = false; this.settingsError = err?.error?.message ?? 'Could not save.'; this.cdr.markForCheck(); }
    });
  }
}
