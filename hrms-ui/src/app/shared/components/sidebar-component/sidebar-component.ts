import { Component, OnInit, Input, ChangeDetectorRef, ElementRef } from '@angular/core';
import { Router, RouterModule, NavigationEnd } from '@angular/router';
import { CommonModule } from '@angular/common';
import { HttpClient } from '@angular/common/http';
import { AuthService } from '../../../core/services/auth.service';
import { filter } from 'rxjs/operators';
import { environment } from '../../../../environments/environment';
import { CompanySettingsService, CompanyBranding } from '../../../core/services/company-settings.service';
import { SchoolService, SchoolMe, SchoolMenuItem } from '../../../core/services/school.service';
import { country } from '../../../core/country';
import { BranchService } from '../../../core/services/branch.service';

type MenuGroup = 'master' | 'hr' | 'reports' | 'school' | 'comms';

@Component({
  selector: 'app-sidebar-component',
  standalone: true,
  imports: [RouterModule, CommonModule],
  templateUrl: './sidebar-component.html',
  styleUrl: './sidebar-component.scss'
})
export class SidebarComponent implements OnInit {
  /** India companies see Payroll → India Returns (PF / ESI / PT). */
  get isIndia(): boolean { return country().code === 'IN'; }

  /** Up to three initials of the school's name, when it has no logo ("Mars Demo School" → "MDS"). */
  get initials(): string {
    return (this.branding?.displayName ?? '').split(/\s+/).filter(w => /^[A-Za-z]/.test(w)).slice(0, 3).map(w => w[0].toUpperCase()).join('');
  }

  /** Current academic year ("2026-27"), from school/me; empty when the school hasn't set one. */
  get session(): string { return this.school?.school?.academicYear ?? ''; }

  isAdmin = false;
  masterMenuOpen = false;
  /** HR Management: attendance, leave, timesheets and payroll. */
  hrMenuOpen = false;
  /** Communication: messages, announcements, stories. */
  commsMenuOpen = false;
  reportsMenuOpen = false;
  selfServiceMenuOpen = false;
  schoolMenuOpen = false;
  /** The user opened/closed the School menu themselves (don't reopen it for them). */
  private schoolMenuTouched = false;

  /** Parent login (school features): gets the parent portal menu only. */
  isParent = false;
  /** School groups: a branch admin gets only the school pages and staff (no HR, payroll or settings). */
  branchAdmin = false;
  /** School features for this login (null until loaded, or when they don't apply). */
  school: SchoolMe | null = null;
  unreadMessages = 0;
  unreadAnnouncements = 0;

  @Input() isMobileMenuOpen = false;
  pendingLeaveCount = 0;
  branding: CompanyBranding | null = null;

  constructor(
    private authService: AuthService,
    private router: Router,
    private http: HttpClient,
    private companySettings: CompanySettingsService,
    private schoolService: SchoolService,
    private cdr: ChangeDetectorRef,
    private host: ElementRef<HTMLElement>,
    private branchService: BranchService
  ) {}

  ngOnInit(): void {
    const user = this.authService.getUser();
    this.isAdmin = user?.role === 'Admin';
    this.isParent = user?.role === 'Parent';

    // School menu items (classes, children, parents, messages) when the company uses them
    this.schoolService.me$.subscribe(me => {
      this.school = me?.enabled ? me : null;
      // India: whether Fees is its own menu is only known now — re-check the page opened before this arrived
      if (this.isOnPage('/school/fees')) this.updateMenuStateFromRoute(this.router.url);
      this.cdr.markForCheck();
    });
    this.schoolService.unreadMessages$.subscribe(n => { this.unreadMessages = n; this.cdr.markForCheck(); });
    this.schoolService.unreadAnnouncements$.subscribe(n => { this.unreadAnnouncements = n; this.cdr.markForCheck(); });
    this.schoolService.loadMe().subscribe();

    // Company name/logo for the sidebar header
    this.companySettings.branding$.subscribe(b => {
      this.branding = b;
      // A school's admin works in the School menu most: open it from the start (only on a top-level
      // page such as the Dashboard, never next to the current page's group or on India's Fees / Exams)
      if (b?.companyType === 'School' && this.isAdmin && !this.schoolMenuTouched
          && !this.groupFor(this.router.url) && !this.isOnPage('/school')) this.schoolMenuOpen = true;
      this.cdr.markForCheck();
    });
    this.companySettings.loadBranding();

    // School groups: branch admins see a shorter menu
    if (this.isAdmin) {
      this.branchService.info$.subscribe(i => {
        this.branchAdmin = !!i?.isBranchAdmin;
        if (this.branchAdmin && !this.schoolMenuTouched && !this.groupFor(this.router.url) && !this.isOnPage('/school')) this.schoolMenuOpen = true;
        this.cdr.markForCheck();
      });
      this.branchService.load().subscribe();
    }

    // Load pending leave count for admin badge
    if (this.isAdmin) {
      this.loadPendingLeaveCount();
    }

    // Auto-expand menu based on current route
    this.updateMenuStateFromRoute(this.router.url);
    this.scrollActiveIntoView();

    // Listen to route changes and keep menus open
    this.router.events
      .pipe(filter(event => event instanceof NavigationEnd))
      .subscribe((event: any) => {
        this.updateMenuStateFromRoute(event.url);
        this.scrollActiveIntoView();
      });
  }

  /**
   * School menu entries for this login. The API decides which pages and names a country gets
   * (school/me → menu); here each page key gets its address and icon. Unknown keys (a page this
   * version of the web app doesn't have yet) are skipped. Without a menu from the API (older
   * server) the Malaysian menu is used, as before.
   */
  /** India: Fees is its own top-level menu (not under School Management) — the admin's fees entry, if the menu has one. */
  get feesMenu(): { key: string; label: string; route: string; icon: string } | null {
    return this.isIndia ? this.schoolMenu('admin', true).find(i => i.key === 'fees') ?? null : null;
  }

  /** An India school's admin menu has its own order (see the template). */
  get indiaSchool(): boolean { return this.isIndia && !!this.school; }

  /** India: Academic Year, Transport and Certificates are top-level menus (not under School Management). */
  ownMenu(key: string): { label: string; route: string } | null {
    return this.isIndia ? this.schoolMenu('admin', true).find(i => i.key === key) ?? null : null;
  }

  private static readonly ownKeys = ['academic-year', 'transport', 'certificates'];

  /** India: Exams is its own top-level menu — one page with tabs Exams & Subjects and Marks & Results. */
  get examsMenu(): boolean {
    return this.isIndia && this.schoolMenu('admin', true).some(i => i.key === 'exams' || i.key === 'marks');
  }

  schoolMenu(role: 'admin' | 'teacher', withFees = false): { key: string; label: string; route: string; icon: string }[] {
    const items = this.school?.menu?.length ? this.school.menu
      : role === 'admin' ? SidebarComponent.defaultAdminMenu : SidebarComponent.defaultTeacherMenu;
    return items.flatMap(i => {
      const page = SidebarComponent.schoolPages[i.key];
      if (!page || i.key === 'banners') return [];   // Banners live under Master now
      if (i.key === 'fees' && role === 'admin' && this.isIndia && !withFees) return [];   // India: its own menu (feesMenu)
      if ((i.key === 'exams' || i.key === 'marks') && role === 'admin' && this.isIndia && !withFees) return [];   // India: the Exams menu
      if (SidebarComponent.ownKeys.includes(i.key) && role === 'admin' && this.isIndia && !withFees) return [];   // India: their own menus
      if (SidebarComponent.commsKeys.includes(i.key) && !withFees) return [];   // the Communication menu
      const icon = role === 'teacher' && i.key === 'timetable' ? 'bi-calendar3-week' : page.icon;
      return [{ key: i.key, label: i.label, route: page.route, icon }];
    });
  }

  /** Messages, announcements and stories: the Communication menu (the API's order and names). */
  commsMenu(role: 'admin' | 'teacher'): { key: string; label: string; route: string; icon: string }[] {
    return this.schoolMenu(role, true).filter(i => SidebarComponent.commsKeys.includes(i.key));
  }

  private static readonly commsKeys = ['messages', 'announcements', 'stories'];

  private static readonly schoolPages: Record<string, { route: string; icon: string }> = {
    'classes':       { route: '/school/classes',       icon: 'bi-easel2' },
    'my-class':      { route: '/school/my-class',      icon: 'bi-easel2' },
    'timetable':     { route: '/school/timetable',     icon: 'bi-clock-history' },
    'registrations': { route: '/school/registrations', icon: 'bi-person-vcard' },
    'enquiries':     { route: '/school/enquiries',     icon: 'bi-telephone-inbound' },
    'transport':     { route: '/school/transport',     icon: 'bi-bus-front' },
    'library':       { route: '/school/library',       icon: 'bi-book' },
    'store':         { route: '/school/store',         icon: 'bi-bag' },
    'gate':          { route: '/school/gate',          icon: 'bi-person-badge' },
    'pickup-people': { route: '/school/pickup-people', icon: 'bi-person-check' },
    'attendance':    { route: '/school/attendance',    icon: 'bi-calendar2-check' },
    'homework':      { route: '/school/homework',      icon: 'bi-journal-text' },
    'announcements': { route: '/school/announcements', icon: 'bi-megaphone' },
    'stories':       { route: '/school/stories',       icon: 'bi-images' },
    'banners':       { route: '/school/banners',       icon: 'bi-images' },
    'messages':      { route: '/school/messages',      icon: 'bi-chat-dots' },
    'fees':          { route: '/school/fees',          icon: 'bi-cash-coin' },
    'expenses':      { route: '/school/expenses',      icon: 'bi-wallet2' },
    'fees-master':   { route: '/school/fees',          icon: 'bi-journal-text' },
    'fee-collection': { route: '/school/fees',          icon: 'bi-cash-stack' },
    'academic-year': { route: '/school/academic-year', icon: 'bi-calendar-range' },
    'certificates':  { route: '/school/certificates',  icon: 'bi-award' },
    'exams':         { route: '/school/exams',         icon: 'bi-journal-bookmark' },
    'marks':         { route: '/school/marks',         icon: 'bi-clipboard-data' }
  };

  private static readonly defaultAdminMenu: SchoolMenuItem[] = [
    { key: 'classes', label: 'Classes' }, { key: 'timetable', label: 'Timetable' },
    { key: 'registrations', label: 'Registrations' }, { key: 'pickup-people', label: 'Pick-up People' },
    { key: 'attendance', label: 'Attendance & Reports' }, { key: 'announcements', label: 'Announcements' },
    { key: 'stories', label: 'Stories' },
    { key: 'messages', label: 'Messages' }, { key: 'fees', label: 'Fees' }
  ];

  private static readonly defaultTeacherMenu: SchoolMenuItem[] = [
    { key: 'my-class', label: 'My Class' }, { key: 'attendance', label: 'Attendance & Reports' },
    { key: 'timetable', label: 'Class Timetable' }, { key: 'messages', label: 'Messages' },
    { key: 'announcements', label: 'Announcements' }, { key: 'stories', label: 'Stories' }
  ];

  /**
   * After a page change: show the open group whole (its title and every item), or the top-level
   * item for the current page. Waits for the submenu to render and routerLinkActive to mark it.
   */
  private scrollActiveIntoView(): void {
    setTimeout(() => {
      const host = this.host.nativeElement;
      const header = host.querySelector<HTMLElement>('.menu-parent.open');
      if (header) this.showWholeGroup(header);
      else host.querySelector<HTMLElement>('.active-menu')?.scrollIntoView({ block: 'nearest' });
    }, 50);
  }

  /** After opening a group by hand, scroll so the whole group is visible. */
  private revealSubmenu(event?: Event, opened?: boolean): void {
    const header = event?.currentTarget as HTMLElement | null;
    if (!opened || !header) return;
    setTimeout(() => this.showWholeGroup(header), 0);
  }

  /**
   * Scrolls the menu so a group's last item and then its title are in view: the whole group when it
   * fits, otherwise the title stays at the top (never just the selected item with the title cut off).
   */
  private showWholeGroup(header: HTMLElement): void {
    const submenu = header.nextElementSibling as HTMLElement | null;
    if (submenu?.classList.contains('submenu')) submenu.lastElementChild?.scrollIntoView({ block: 'nearest' });
    header.scrollIntoView({ block: 'nearest' });
  }

  /** Is the current page this address or one below it? */
  private isOnPage(prefix: string): boolean {
    const path = this.router.url.split(/[?#]/)[0];
    return path === prefix || path.startsWith(prefix + '/');
  }

  /** A student's own page (Students → a student): keeps the Students item lit. */
  get isOnStudentPage(): boolean { return this.isOnPage('/school/student'); }

  /** The menu group a page belongs to (null: a top-level item such as Dashboard or Employees). */
  private groupFor(url: string): MenuGroup | null {
    const path = url.split(/[?#]/)[0];
    const under = (p: string) => path === p || path.startsWith(p + '/');
    if (under('/school/banners') || under('/master')) return 'master';   // Master → Banners
    if (under('/school/exams')) return null;   // India: Exams is a top-level menu
    if (under('/school/expenses') && !this.isAdmin) return null;   // chosen staff: a top-level item (admins: under School)
    if (SidebarComponent.ownKeys.some(k => under('/school/' + k))) return null;   // India: top-level menus
    if (under('/school/fees') && this.feesMenu) return null;   // India: Fees is a top-level menu (elsewhere it's under School)
    if (under('/school/messages') || under('/school/announcements') || under('/school/stories')) return 'comms';
    if (under('/school/student-list') || under('/school/student')) return null;   // Students: a top-level item
    if (under('/school')) return 'school';
    if (under('/payroll') || under('/attendance') || under('/leave') || under('/timesheets')) return 'hr';
    if (under('/reports') || under('/analytics') || under('/audit')) return 'reports';   // Insights
    return null;
  }

  /** Only one group open at a time. */
  private openOnly(group: MenuGroup | null): void {
    this.masterMenuOpen = group === 'master';
    this.hrMenuOpen = group === 'hr';
    this.commsMenuOpen = group === 'comms';
    this.reportsMenuOpen = group === 'reports';
    this.schoolMenuOpen = group === 'school';
  }

  private loadPendingLeaveCount(): void {
    this.http.get<any[]>(`${environment.apiUrl}/leavemanagement/requests`).subscribe({
      next: (data) => {
        this.pendingLeaveCount = data.filter(r => r.status === 'Pending').length;
      },
      error: () => { this.pendingLeaveCount = 0; }
    });
  }

  /**
   * On every page change only the current page's group stays open (others close) — also after
   * jumping there from a dashboard link. Top-level pages close every group.
   */
  private updateMenuStateFromRoute(url: string): void {
    let group = this.groupFor(url);
    if (group === 'master' && this.branchAdmin) group = 'school';   // a branch admin's Banners is under School
    this.openOnly(group);
    if (group === 'school') this.schoolMenuTouched = true;
  }

  /** Opening a group by hand closes the others (one group at a time). */
  private toggle(group: MenuGroup, isOpen: boolean, event?: Event): void {
    this.openOnly(isOpen ? null : group);
    this.revealSubmenu(event, !isOpen);
  }

  toggleMasterMenu(event?: Event): void { this.toggle('master', this.masterMenuOpen, event); }
  toggleHrMenu(event?: Event): void { this.toggle('hr', this.hrMenuOpen, event); }
  toggleCommsMenu(event?: Event): void { this.toggle('comms', this.commsMenuOpen, event); }
  toggleReportsMenu(event?: Event): void { this.toggle('reports', this.reportsMenuOpen, event); }

  toggleSchoolMenu(event?: Event): void {
    this.schoolMenuTouched = true;
    this.toggle('school', this.schoolMenuOpen, event);
  }

  toggleSelfServiceMenu(): void {
    this.selfServiceMenuOpen = !this.selfServiceMenuOpen;
  }
}
