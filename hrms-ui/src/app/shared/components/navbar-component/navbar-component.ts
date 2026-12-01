import { Component, OnInit, Output, EventEmitter, ChangeDetectionStrategy, ChangeDetectorRef } from '@angular/core';
import { CommonModule } from '@angular/common';
import { HttpClient } from '@angular/common/http';
import { RouterModule } from '@angular/router';
import { AuthService } from '../../../core/services/auth.service';
import { NotificationService } from '../../../core/services/notification.service';
import { NotificationCenterComponent } from '../notification-center/notification-center.component';
import { environment } from '../../../../environments/environment';
import { BranchService, BranchInfo } from '../../../core/services/branch.service';

@Component({
  selector: 'app-navbar',
  standalone: true,
  imports: [CommonModule, RouterModule, NotificationCenterComponent],
  templateUrl: './navbar-component.html',
  styleUrl: './navbar-component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class NavbarComponent implements OnInit {
  username = 'ADMIN';
  avatarChar = 'A';
  userEmail = '';
  mobileMenuOpen = false;
  /** School groups: the branch selector (head office) or the branch name (branch admin). */
  branchInfo: BranchInfo | null = null;

  @Output() mobileMenuToggle = new EventEmitter<boolean>();

  constructor(
    private authService: AuthService,
    private http: HttpClient,
    private notificationService: NotificationService,
    private cdr: ChangeDetectorRef,
    private branchService: BranchService
  ) {}

  ngOnInit(): void {
    const user = this.authService.getUser();
    if (user) {
      this.userEmail = user.username;
      const role = user.role?.toLowerCase();
      
      if (role === 'admin') {
        this.branchService.info$.subscribe(i => { this.branchInfo = i; this.cdr.markForCheck(); });
        this.branchService.load().subscribe();
        // For admin, just show "ADMIN"
        this.username = 'ADMIN';
        this.avatarChar = 'A';
      } else {
        // For employees, fetch and show their name
        const employeeId = user.employeeId;
        if (!employeeId) {
          // Parent logins (school features) and logins without an employee record
          this.username = user.username.toUpperCase();
          this.avatarChar = user.username.charAt(0).toUpperCase();
        } else {
          this.http.get<any>(`${environment.apiUrl}/employees/${employeeId}`).subscribe({
            next: (employee) => {
              this.username = employee.name.toUpperCase();
              this.avatarChar = employee.name.charAt(0).toUpperCase();
              this.cdr.markForCheck();
            },
            error: () => {
              this.username = user.username.toUpperCase();
              this.avatarChar = user.username.charAt(0).toUpperCase();
              this.cdr.markForCheck();
            }
          });
        }
      }
    }
  }

  /** Active branches for the selector. */
  get activeBranches() { return (this.branchInfo?.branches ?? []).filter(b => b.isActive); }

  /** The branch whose name a branch admin sees. */
  get ownBranchName(): string { return this.branchInfo?.branches.find(b => b.id === this.branchInfo?.currentBranchId)?.name ?? ''; }

  pickBranch(value: string): void {
    this.branchService.select(value ? Number(value) : null);
  }

  toggleMobileMenu(): void {
    this.mobileMenuOpen = !this.mobileMenuOpen;
    this.mobileMenuToggle.emit(this.mobileMenuOpen);
  }

  closeMobileMenu(): void {
    this.mobileMenuOpen = false;
    this.mobileMenuToggle.emit(false);
  }

  logout(): void {
    this.branchService.forget();
    this.authService.logout();
  }
}
