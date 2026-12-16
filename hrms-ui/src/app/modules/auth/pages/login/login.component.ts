import { Component, OnInit } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormBuilder, FormGroup, ReactiveFormsModule, Validators } from '@angular/forms';
import { Router, ActivatedRoute, RouterModule } from '@angular/router';
import { AuthService } from '../../../../core/services/auth.service';
import { CompanySettingsService } from '../../../../core/services/company-settings.service';
import { AuthShellComponent } from '../../../../shared/components/auth-shell/auth-shell.component';

@Component({
  selector: 'app-login',
  standalone: true,
  imports: [CommonModule, ReactiveFormsModule, RouterModule, AuthShellComponent],
  templateUrl: './login.component.html',
  styleUrl: './login.component.scss'
})
export class LoginComponent implements OnInit {
  loginForm: FormGroup;
  loading = false;
  errorMessage = '';
  sessionExpiredMessage = '';

  /** Company name and logo for this site (each client's site shows its own). */
  get branding$() { return this.companySettings.branding$; }

  constructor(
    private fb: FormBuilder,
    private authService: AuthService,
    private router: Router,
    private route: ActivatedRoute,
    private companySettings: CompanySettingsService
  ) {
    this.loginForm = this.fb.group({
      username: ['', [Validators.required]],
      password: ['', [Validators.required, Validators.minLength(6)]]
    });
  }

  ngOnInit(): void {
    this.companySettings.loadBranding();
    // Check if redirected due to session expiry (from localStorage)
    const sessionExpired = localStorage.getItem('session_expired');
    if (sessionExpired === 'true') {
      this.sessionExpiredMessage = 'Your session has expired due to timeout. Please login again.';
      localStorage.removeItem('session_expired');
    }
    // One login at a time: this browser was signed out because the account signed in elsewhere
    if (localStorage.getItem('session_replaced') === 'true') {
      this.sessionExpiredMessage = 'You were signed out because your account signed in on another device or browser.';
      localStorage.removeItem('session_replaced');
    }
  }

  get f() { return this.loginForm.controls; }

  onSubmit(): void {
    if (this.loginForm.invalid) {
      return;
    }

    this.loading = true;
    this.errorMessage = '';
    this.sessionExpiredMessage = '';

    this.authService.login(this.loginForm.value).subscribe({
      next: (response) => {
        this.loading = false;
        // Force password change for new employees on first login
        if (response.mustChangePassword) {
          this.router.navigate(['/change-password']);
        } else {
          this.router.navigate(['/']);
        }
      },
      error: (err) => {
        this.loading = false;
        this.errorMessage = err?.error?.message ?? 'Invalid username or password.';
      }
    });
  }
}
