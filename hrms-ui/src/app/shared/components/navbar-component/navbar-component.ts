import { Component, OnInit, Output, EventEmitter, ChangeDetectionStrategy, ChangeDetectorRef } from '@angular/core';
import { CommonModule } from '@angular/common';
import { HttpClient } from '@angular/common/http';
import { Router, RouterModule } from '@angular/router';
import { CompanySettingsService, CompanyBranding } from '../../../core/services/company-settings.service';
import { SchoolService } from '../../../core/services/school.service';
import { AuthService } from '../../../core/services/auth.service';
import { defaultAvatar } from '../../../core/avatar';
import { photoUrl } from '../../../core/utils/photo-url';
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
  /** The signed-in person's picture: their photo, else the drawn one (admin / man / woman / person). */
  avatarUrl = defaultAvatar('admin');
  userEmail = '';
  mobileMenuOpen = false;
  /** School groups: the branch selector (head office) or the branch name (branch admin). */
  branchInfo: BranchInfo | null = null;

  @Output() mobileMenuToggle = new EventEmitter<boolean>();

  /** The school or company shown at the top (name, crest) and its address. */
  branding: CompanyBranding | null = null;
  address = '';
  isSchool = false;
  isAdmin = false;
  roleLabel = '';
  /** Top bar search. */
  term = '';
  searchOpen = false;

  constructor(
    private authService: AuthService,
    private http: HttpClient,
    private notificationService: NotificationService,
    private cdr: ChangeDetectorRef,
    private branchService: BranchService,
    private companySettings: CompanySettingsService,
    private schoolService: SchoolService,
    private router: Router
  ) {}

  ngOnInit(): void {
    this.companySettings.branding$.subscribe(b => { this.branding = b; this.cdr.markForCheck(); });
    this.companySettings.loadBranding();
    const user = this.authService.getUser();
    const role = user?.role?.toLowerCase();
    this.isAdmin = role === 'admin';
    this.roleLabel = this.isAdmin ? 'Administrator' : role === 'parent' ? 'Parent' : 'Employee';
    this.schoolService.me$.subscribe(me => {
      this.isSchool = !!me?.enabled;
      if (me?.school?.address) this.address = this.oneLine(me.school.address);
      if (me?.enabled) this.roleLabel = me.isAdmin ? 'School Admin' : me.isParent ? 'Parent' : me.isTeacher ? 'Class Teacher' : 'Staff';
      this.cdr.markForCheck();
    });
    this.schoolService.loadMe().subscribe({
      next: me => {
        // A company without school features: the address from Company Settings (admins can read it)
        if (!me?.enabled && this.isAdmin)
          this.companySettings.get().subscribe({ next: c => { this.address = this.oneLine(c.address ?? ''); this.cdr.markForCheck(); }, error: () => {} });
      },
      error: () => {}
    });
    if (user) {
      this.userEmail = user.username;
      const role = user.role?.toLowerCase();
      
      if (role === 'admin') {
        this.branchService.info$.subscribe(i => { this.branchInfo = i; this.cdr.markForCheck(); });
        this.branchService.load().subscribe();
        this.username = 'Admin';
        this.avatarUrl = defaultAvatar('admin');
      } else {
        // For employees, fetch and show their name
        const employeeId = user.employeeId;
        if (!employeeId) {
          // Parent logins (school features) and logins without an employee record
          this.username = user.username.toUpperCase();
          this.avatarUrl = defaultAvatar('parent');
        } else {
          this.http.get<any>(`${environment.apiUrl}/employees/${employeeId}`).subscribe({
            next: (employee) => {
              this.username = employee.name.toUpperCase();
              this.avatarUrl = photoUrl(employee.profilePicture) ?? defaultAvatar('staff', employee.gender);
              this.cdr.markForCheck();
            },
            error: () => {
              this.username = user.username.toUpperCase();
              this.avatarUrl = defaultAvatar('staff');
              this.cdr.markForCheck();
            }
          });
        }
      }
    }
  }

  /** Admins search children (schools) and staff from the top bar. */
  get canSearch(): boolean { return this.isAdmin; }

  /** "ADMIN" → "Admin"; employees' names in normal case. */
  get displayUser(): string {
    return this.username.toLowerCase().replace(/(^|[\s.'-])\p{L}/gu, m => m.toUpperCase());
  }

  /** Up to three initials of the school's name, for a crest when there is no logo. */
  get orgInitials(): string {
    return (this.branding?.displayName ?? '').split(/\s+/).filter(w => /^[A-Za-z]/.test(w)).slice(0, 3).map(w => w[0].toUpperCase()).join('');
  }

  private oneLine(text: string): string { return text.split(/\r?\n/).map(l => l.trim()).filter(Boolean).join(', '); }

  /** Open the children or staff list with the word filled in. */
  search(where: 'children' | 'staff'): void {
    const q = this.term.trim();
    if (!q) return;
    this.searchOpen = false;
    this.router.navigate(where === 'children' ? ['/school/registrations/children'] : ['/employees'], { queryParams: { q } });
    this.cdr.markForCheck();
  }

  /** Let a click on a search choice land before the menu closes. */
  closeSearchSoon(): void { setTimeout(() => { this.searchOpen = false; this.cdr.markForCheck(); }, 150); }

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
