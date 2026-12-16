import { Component, inject } from '@angular/core';
import { CommonModule } from '@angular/common';
import { CompanySettingsService } from '../../../core/services/company-settings.service';

/**
 * Frame for the signed-out pages (login, forgot / reset password): a navy panel with the school's
 * (or company's) crest, name and a short welcome, and the page's form on the right. On phones the
 * panel becomes a compact header above the form.
 */
@Component({
  selector: 'app-auth-shell',
  standalone: true,
  imports: [CommonModule],
  templateUrl: './auth-shell.component.html',
  styleUrl: './auth-shell.component.scss'
})
export class AuthShellComponent {
  private companySettings = inject(CompanySettingsService);
  readonly branding$ = this.companySettings.branding$;
  readonly year = new Date().getFullYear();

  constructor() { this.companySettings.loadBranding(); }

  /** Up to three initials of a name ("Mars Demo School" → "MDS"). */
  initials(name: string | null | undefined): string {
    return (name ?? '').split(/\s+/).filter(w => /^[A-Za-z]/.test(w)).slice(0, 3).map(w => w[0].toUpperCase()).join('');
  }
}
