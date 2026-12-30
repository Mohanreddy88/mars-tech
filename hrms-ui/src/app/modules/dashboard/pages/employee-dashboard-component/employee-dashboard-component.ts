import { Component, OnInit } from '@angular/core';
import { SchoolService } from '../../../../core/services/school.service';
import { photoUrl } from '../../../../core/utils/photo-url';
import { defaultAvatar } from '../../../../core/avatar';
import { CommonModule } from '@angular/common';
import { Router, RouterModule } from '@angular/router';
import { HttpClient } from '@angular/common/http';
import { environment } from '../../../../../environments/environment';
import { AuthService } from '../../../../core/services/auth.service';
import { MoneyPipe } from '../../../../shared/pipes/money.pipe';

interface DashboardData {
  employee: {
    id: number;
    name: string;
    email: string;
    employeeCode: string;
    designation: string;
    departmentName: string;
    joinDate: string;
    gender?: string | null;
    profilePicture?: string | null;
  };
  stats: {
    totalLeaveBalance: number;
    totalLeaveUsed: number;
    pendingApprovals: number;
    currentMonthAttendance: number;
  };
  leaveBalances: Array<{
    leaveTypeCode: string;
    leaveTypeName: string;
    totalDays: number;
    usedDays: number;
    balanceDays: number;
    carryForwardDays: number;
  }>;
  pendingCounts: {
    leaveRequests: number;
    attendancePeriods: number;
    total: number;
  };
  recentPayslips: Array<{
    id: number;
    month: number;
    year: number;
    monthYear: string;
    netSalary: number;
    status: string;
    generatedOn: string;
  }>;
  upcomingLeaves: Array<{
    id: number;
    leaveType: string;
    leaveTypeCode: string;
    startDate: string;
    endDate: string;
    totalDays: number;
  }>;
  recentAttendance: Array<{
    id: number;
    startDate: string;
    endDate: string;
    status: string;
    periodLabel: string;
  }>;
  upcomingHolidays: Array<{
    id: number;
    name: string;
    date: string;
    dayOfWeek: string;
  }>;
}

@Component({
  selector: 'app-employee-dashboard',
  standalone: true,
  imports: [CommonModule, RouterModule, MoneyPipe],
  templateUrl: './employee-dashboard-component.html',
  styleUrls: ['./employee-dashboard-component.scss']
})
export class EmployeeDashboardComponent implements OnInit {
  dashboardData: DashboardData | null = null;
  loading = true;
  error = '';
  currentYear = new Date().getFullYear();

  readonly today = new Date();
  /** Class teacher (school): quick links to their class's pages. */
  teacherActions: { label: string; icon: string; colour: string; link: string }[] = [];

  /** The school lets this login work on admission enquiries. */
  enquiries = false;
  /** The school lets this login add expenses. */
  expenses = false;
  /** This login runs the school library. */
  library = false;
  /** This login runs the school store. */
  store = false;
  /** This login works at the gate. */
  gate = false;

  constructor(
    private http: HttpClient,
    private router: Router,
    private authService: AuthService,
    private schoolService: SchoolService
  ) {}

  ngOnInit(): void {
    this.loadDashboard();
    this.schoolService.loadMe().subscribe({
      next: me => {
        this.enquiries = !!me?.enquiries;
        this.expenses = !!me?.expenses;
        this.library = !!me?.library;
        this.store = !!me?.store;
        this.gate = !!me?.gate;
        if (!me?.enabled || !me.isTeacher) return;
        const keys = new Set((me.menu ?? []).map(m => m.key));
        const all = [
          { key: 'my-class',      label: 'My class',     icon: 'bi-easel2-fill',          colour: '#0d9488', link: '/school/my-class' },
          { key: 'attendance',    label: 'Attendance',   icon: 'bi-calendar2-check-fill', colour: '#16a34a', link: '/school/attendance' },
          ...(me.homework ? [{ key: 'homework', label: 'Homework', icon: 'bi-journal-text', colour: '#0891b2', link: '/school/homework' }] : []),
          ...(me.libraryBooks ? [{ key: 'my-class', label: 'Library books', icon: 'bi-bookmark-check', colour: '#b45309', link: '/school/library-books' }] : []),
          ...(me.gateOn ? [{ key: 'my-class', label: 'Gate passes', icon: 'bi-door-open-fill', colour: '#4d7c0f', link: '/school/my-visitors' }] : []),
          { key: 'marks',         label: 'Marks',        icon: 'bi-clipboard-data-fill',  colour: '#7c3aed', link: '/school/marks' },
          { key: 'timetable',     label: 'Timetable',    icon: 'bi-clock-history',        colour: '#0284c7', link: '/school/timetable' },
          { key: 'messages',      label: 'Messages',     icon: 'bi-chat-dots-fill',       colour: '#e11d48', link: '/school/messages' },
          { key: 'announcements', label: 'Announcements', icon: 'bi-megaphone-fill',      colour: '#db2777', link: '/school/announcements' },
          { key: 'stories',       label: 'Stories',      icon: 'bi-images',               colour: '#c026d3', link: '/school/stories' },
        ];
        // The menu from the API says which pages this teacher has (country / features); keep the order above
        this.teacherActions = all.filter(a => keys.size === 0 || keys.has(a.key)).map(({ key, ...a }) => a);
      },
      error: () => {}
    });
  }

  get greeting(): string {
    const h = new Date().getHours();
    return h < 12 ? 'Good morning' : h < 17 ? 'Good afternoon' : 'Good evening';
  }

  firstName(name: string): string { return (name ?? '').trim().split(/\s+/)[0] ?? ''; }

  /** The employee's photo, else the drawn picture for their gender. */
  avatarOf(e: { gender?: string | null; profilePicture?: string | null }): string {
    return photoUrl(e.profilePicture) ?? defaultAvatar('staff', e.gender);
  }

  loadDashboard(): void {
    this.loading = true;
    this.error = '';

    this.http.get<DashboardData>(`${environment.apiUrl}/selfservice/dashboard`).subscribe({
      next: (data) => {
        this.dashboardData = data;
        this.loading = false;
        console.log('✓ Dashboard data loaded:', data);
      },
      error: (err) => {
        console.error('✗ Failed to load dashboard:', err);
        this.error = err.error?.message || 'Failed to load dashboard data';
        this.loading = false;
      }
    });
  }

  getLeaveTypeColor(code: string): string {
    const colors: { [key: string]: string } = {
      'AL': '#3b82f6',  // Blue
      'ML': '#8b5cf6',  // Purple
      'EL': '#ef4444',  // Red
      'CL': '#10b981',  // Green
      'MTL': '#f59e0b', // Orange
      'PTL': '#ec4899', // Pink
      'UL': '#6b7280',  // Gray
      'SL': '#06b6d4',  // Cyan
      'HL': '#84cc16',  // Lime
      'RL': '#a855f7'   // Violet
    };
    return colors[code] || '#6b7280';
  }

  navigateTo(route: string): void {
    this.router.navigate([route]);
  }

  formatDate(dateStr: string): string {
    return new Date(dateStr).toLocaleDateString('en-US', { month: 'short', day: 'numeric', year: 'numeric' });
  }

  getStatusClass(status: string): string {
    const statusMap: { [key: string]: string } = {
      'Pending': 'status-pending',
      'Submitted': 'status-submitted',
      'Approved': 'status-approved',
      'Rejected': 'status-rejected',
      'Draft': 'status-draft'
    };
    return statusMap[status] || 'status-default';
  }
}
