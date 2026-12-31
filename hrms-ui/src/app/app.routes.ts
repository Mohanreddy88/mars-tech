import { Routes, Router, CanActivateFn } from '@angular/router';
import { inject } from '@angular/core';
import { AuthService } from './core/services/auth.service';

/** Landing page after login: admins → Dashboard, employees → their own dashboard. */
const landingPage = () => {
  const auth = inject(AuthService);
  return auth.isAdmin() ? '/dashboard' : auth.getRole() === 'Parent' ? '/parent' : '/self-service/dashboard';
};
import { authGuard } from './core/guards/auth.guard';
import { adminGuard } from './core/guards/admin.guard';
import { AdminLayoutComponent } from './layouts/admin-layout-component/admin-layout-component';
import { LoginComponent } from './modules/auth/pages/login/login.component';
import { ForgotPasswordComponent } from './modules/auth/pages/forgot-password/forgot-password.component';
import { ResetPasswordComponent } from './modules/auth/pages/reset-password/reset-password.component';
import { DashboardComponent } from './modules/dashboard/pages/dashboard-component/dashboard-component';
import { EmployeeListComponent } from './modules/employees/pages/employee-list-component/employee-list-component';
import { AttendanceListComponent } from './modules/attendance/pages/attendance-list-component/attendance-list-component';
import { AttendanceApprovalComponent } from './modules/attendance/pages/attendance-approval-component/attendance-approval-component';
import { PayrollGenerateComponent } from './modules/payroll/pages/payroll-generate-component/payroll-generate-component';
import { PayrollListComponent } from './modules/payroll/pages/payroll-list-component/payroll-list-component';
import { SalaryReleaseComponent } from './modules/payroll/pages/salary-release-component/salary-release-component';
import { YearEndReportsComponent } from './modules/payroll/pages/year-end-reports-component/year-end-reports-component';
import { IndiaReturnsComponent } from './modules/payroll/pages/india-returns-component/india-returns.component';
import { UserListComponent } from './modules/users/pages/user-list-component/user-list-component';
import { DepartmentListComponent } from './modules/master/pages/department-list-component/department-list-component';
import { BankListComponent } from './modules/master/pages/bank-list-component/bank-list-component';
import { TimesheetListComponent } from './modules/timesheets/pages/timesheet-list-component/timesheet-list-component';
import { LeaveBalanceComponent } from './modules/leave/pages/leave-balance-component/leave-balance-component';
import { LeaveRequestListComponent } from './modules/leave/pages/leave-request-list-component/leave-request-list-component';
import { ReportsDashboardComponent } from './modules/reports/pages/reports-dashboard-component/reports-dashboard-component';
import { MonthlySummaryComponent } from './modules/reports/pages/monthly-summary-component/monthly-summary.component';
import { PayrollReportComponent } from './modules/reports/pages/payroll-report-component/payroll-report-component';
import { EmployeeDirectoryComponent } from './modules/reports/pages/employee-directory-component/employee-directory-component';
import { MyProfileComponent } from './modules/self-service/pages/my-profile-component/my-profile-component';
import { MyPayslipsComponent } from './modules/self-service/pages/my-payslips-component/my-payslips-component';
import { MyAttendanceComponent } from './modules/self-service/pages/my-attendance-component/my-attendance-component';
import { MyTimesheetComponent } from './modules/self-service/pages/my-timesheet-component/my-timesheet-component';
import { ChangePasswordComponent } from './modules/self-service/pages/change-password-component/change-password-component';
import { EmployeeDashboardComponent } from './modules/dashboard/pages/employee-dashboard-component/employee-dashboard-component';
import { AdminDashboardComponent } from './modules/dashboard/pages/admin-dashboard-component/admin-dashboard-component';
import { AnalyticsComponent } from './modules/analytics/pages/analytics-component/analytics-component';
import { PrivacyPolicyComponent } from './modules/legal/privacy-policy.component';
import { TermsOfUseComponent } from './modules/legal/terms-of-use.component';
import { NotificationsPageComponent } from './modules/notifications/pages/notifications-page/notifications-page.component';
import { ChangePasswordComponent as ForceChangePasswordComponent } from './modules/auth/pages/change-password/change-password.component';
import { PlatformLoginComponent } from './modules/platform/platform-login/platform-login.component';
import { PlatformPortalComponent } from './modules/platform/platform-portal/platform-portal.component';
import { superAdminGuard } from './core/guards/super-admin.guard';
import { isPlatformHost } from './core/services/platform.service';
import { parentAreaGuard, parentOnlyGuard } from './core/guards/parent.guard';
// School pages load on demand (only schools use them)
const schoolClasses       = () => import('./modules/school/pages/school-classes/school-classes.component').then(m => m.SchoolClassesComponent);
const schoolStudents      = () => import('./modules/school/pages/school-students/school-students.component').then(m => m.SchoolStudentsComponent);
const schoolBanners       = () => import('./modules/school/pages/school-banners/school-banners.component').then(m => m.SchoolBannersComponent);
const schoolPickupPeople  =() => import('./modules/school/pages/school-pickup-people/school-pickup-people.component').then(m => m.SchoolPickupPeopleComponent);
const schoolAnnouncements = () => import('./modules/school/pages/school-announcements/school-announcements.component').then(m => m.SchoolAnnouncementsComponent);
const schoolMessages      = () => import('./modules/school/pages/school-messages/school-messages.component').then(m => m.SchoolMessagesComponent);
const schoolAttendance    = () => import('./modules/school/pages/school-attendance/school-attendance.component').then(m => m.SchoolAttendanceComponent);
const schoolFees          = () => import('./modules/school/pages/school-fees/school-fees.component').then(m => m.SchoolFeesComponent);
const studentList         = () => import('./modules/school/pages/student-list/student-list.component').then(m => m.StudentListComponent);
const studentProfile      = () => import('./modules/school/pages/student-profile/student-profile.component').then(m => m.StudentProfileComponent);
const certificatesPage    = () => import('./modules/school/pages/certificates/certificates.component').then(m => m.CertificatesComponent);
const academicYear        = () => import('./modules/school/pages/academic-year/academic-year.component').then(m => m.AcademicYearComponent);
const examsPage           = () => import('./modules/school/pages/exams/exams.component').then(m => m.ExamsComponent);
const examMarks           = () => import('./modules/school/pages/exam-marks/exam-marks.component').then(m => m.ExamMarksComponent);
const schoolTimetable     = () => import('./modules/school/pages/school-timetable/school-timetable.component').then(m => m.SchoolTimetableComponent);
const myTimetable         = () => import('./modules/school/pages/my-timetable/my-timetable.component').then(m => m.MyTimetableComponent);
const schoolHomework      = () => import('./modules/school/pages/school-homework/school-homework.component').then(m => m.SchoolHomeworkComponent);
const enquiriesPage       = () => import('./modules/school/pages/enquiries/enquiries.component').then(m => m.EnquiriesComponent);
const expensesPage        = () => import('./modules/school/pages/expenses/expenses.component').then(m => m.ExpensesComponent);
const libraryPage         = () => import('./modules/school/pages/library/library.component').then(m => m.LibraryComponent);
const storePage           = () => import('./modules/school/pages/store/store.component').then(m => m.StoreComponent);
const gatePage            = () => import('./modules/school/pages/gate/gate.component').then(m => m.GateComponent);
const myVisitorsPage      = () => import('./modules/school/pages/my-visitors/my-visitors.component').then(m => m.MyVisitorsComponent);
const libraryBooksPage    = () => import('./modules/school/pages/library-books/library-books-page.component').then(m => m.LibraryBooksPageComponent);
const transportPage       = () => import('./modules/school/pages/transport/transport.component').then(m => m.TransportComponent);
const enquiryPublic       = () => import('./modules/school/pages/enquiry-public/enquiry-public.component').then(m => m.EnquiryPublicComponent);
const schoolStories       = () => import('./modules/school/pages/school-stories/school-stories.component').then(m => m.SchoolStoriesComponent);
const schoolRegistrations = () => import('./modules/school/pages/school-registrations/school-registrations.component').then(m => m.SchoolRegistrationsComponent);

/** Admins: School → Children lives under Registrations now (teachers keep this page as "My Class"). */
const childrenForAdmins: CanActivateFn = route =>
  inject(AuthService).isAdmin()
    ? inject(Router).createUrlTree(['/school/registrations/children'], { queryParams: route.queryParams })
    : true;

const parentChild         = () => import('./modules/school/pages/parent-child/parent-child.component').then(m => m.ParentChildComponent);
const parentFees          = () => import('./modules/school/pages/parent-fees/parent-fees.component').then(m => m.ParentFeesComponent);
const parentHome          = () => import('./modules/school/pages/parent-home/parent-home.component').then(m => m.ParentHomeComponent);
const parentAccount       = () => import('./modules/school/pages/parent-account/parent-account.component').then(m => m.ParentAccountComponent);

/** A company's own site (esync.marshrms.com …). */
const companyRoutes: Routes = [
  {
    path: 'login',
    component: LoginComponent
  },
  {
    path: 'change-password',
    component: ForceChangePasswordComponent
  },
  {
    path: 'forgot-password',
    component: ForgotPasswordComponent
  },
  {
    path: 'reset-password',
    component: ResetPasswordComponent
  },
  // The school's admission enquiry form for parents (link / QR code, no login)
  { path: 'enquiry', loadComponent: enquiryPublic, title: 'Admission enquiry' },
  // Public legal pages (no login), linked from the footer
  { path: 'privacy', component: PrivacyPolicyComponent, title: 'Privacy Policy · MarsHRMS' },
  { path: 'terms',   component: TermsOfUseComponent,    title: 'Terms of Use · MarsHRMS' },
  {
    path: '',
    component: AdminLayoutComponent,
    canActivate: [authGuard],
    canActivateChild: [parentAreaGuard],   // parent logins stay in the parent portal
    children: [
      { path: '',                   pathMatch: 'full', redirectTo: landingPage },
      { path: 'dashboard',          component: AdminDashboardComponent, canActivate: [adminGuard] },
      // Home was merged into the Dashboard; old links and the pages' Home buttons land there
      { path: 'home',               pathMatch: 'full', redirectTo: landingPage },
      { path: 'analytics',          component: AnalyticsComponent, canActivate: [adminGuard] },
      { path: 'employees',          component: EmployeeListComponent },
      { path: 'employees/add',      loadComponent: () => import('./modules/employees/pages/employee-form-component/employee-form-component').then(m => m.EmployeeFormComponent) },
      { path: 'employees/edit/:id', loadComponent: () => import('./modules/employees/pages/employee-form-component/employee-form-component').then(m => m.EmployeeFormComponent) },
      { path: 'attendance',         component: AttendanceListComponent },
      { path: 'attendance/approval', component: AttendanceApprovalComponent, canActivate: [adminGuard] },
      
      // Payroll submenu
      { path: 'payroll/generate',       component: PayrollGenerateComponent },
      { path: 'payroll/list',           component: PayrollListComponent },
      { path: 'payroll/salary-release',   component: SalaryReleaseComponent },
      { path: 'payroll/year-end-reports',  component: YearEndReportsComponent },
      { path: 'payroll/india-returns',     component: IndiaReturnsComponent, canActivate: [adminGuard] },
      { path: 'payroll',                   redirectTo: 'payroll/generate', pathMatch: 'full' },
      
      // Timesheets
      { path: 'timesheets',         component: TimesheetListComponent },
      
      // Leave submenu
      { path: 'leave/balance',      component: LeaveBalanceComponent },
      { path: 'leave/request',      loadComponent: () => import('./modules/leave/pages/leave-request-form-component/leave-request-form-component').then(m => m.LeaveRequestFormComponent) },
      { path: 'leave/requests',     component: LeaveRequestListComponent },
      { path: 'leave',              redirectTo: 'leave/balance', pathMatch: 'full' },
      
      // Reports submenu
      { path: 'reports',            component: ReportsDashboardComponent },
      { path: 'reports/payroll',    component: PayrollReportComponent },
      { path: 'reports/attendance', loadComponent: () => import('./modules/reports/pages/attendance-report-component/attendance-report-component').then(m => m.AttendanceReportComponent) },
      { path: 'reports/directory',  component: EmployeeDirectoryComponent },
      { path: 'reports/monthly-summary', component: MonthlySummaryComponent, canActivate: [adminGuard] },
      
      // Self-Service (Employee Portal)
      { path: 'self-service/dashboard',        component: EmployeeDashboardComponent },
      { path: 'self-service/my-profile',       component: MyProfileComponent },
      { path: 'self-service/my-payslips',      component: MyPayslipsComponent },
      { path: 'self-service/my-attendance',    component: MyAttendanceComponent },
      { path: 'self-service/my-leave',         loadComponent: () => import('./modules/self-service/pages/my-leave-component/my-leave-component').then(m => m.MyLeaveComponent) },
      { path: 'self-service/my-timesheet',     component: MyTimesheetComponent },
      { path: 'self-service/change-password',  component: ChangePasswordComponent },
      { path: 'self-service',                  redirectTo: 'self-service/dashboard', pathMatch: 'full' },
      
      // Master submenu (Admin only)
      { path: 'master/departments',      component: DepartmentListComponent,   canActivate: [adminGuard] },
      { path: 'master/users',            component: UserListComponent,         canActivate: [adminGuard] },
      { path: 'master/banks',            component: BankListComponent,         canActivate: [adminGuard] },
      { path: 'master/public-holidays',  loadComponent: () => import('./modules/master/pages/public-holidays-component/public-holidays-component').then(m => m.PublicHolidaysComponent),   canActivate: [adminGuard] },
      { path: 'master/company-settings', loadComponent: () => import('./modules/master/pages/company-settings-component/company-settings-component').then(m => m.CompanySettingsComponent),  canActivate: [adminGuard] },
      { path: 'master/statutory-rates',  loadComponent: () => import('./modules/master/pages/statutory-rates-component/statutory-rates-component').then(m => m.StatutoryRatesComponent),   canActivate: [adminGuard] },
      { path: 'master/branches',         loadComponent: () => import('./modules/master/pages/branches-component/branches.component').then(m => m.BranchesComponent), canActivate: [adminGuard] },
      // India: the set-up screens; what was paid / sent is under Fees (same components, route data picks the screen)
      { path: 'master/online-payments',  loadComponent: () => import('./modules/school/components/online-payments/online-payments.component').then(m => m.OnlinePaymentsComponent), canActivate: [adminGuard], data: { settings: true }, title: 'Online Payments' },
      { path: 'master/whatsapp',         loadComponent: () => import('./modules/school/components/whatsapp/whatsapp.component').then(m => m.WhatsAppComponent), canActivate: [adminGuard], data: { settings: true }, title: 'WhatsApp & SMS' },
      { path: 'master/chatbot',          loadComponent: () => import('./modules/master/pages/chatbot-component/chatbot-component').then(m => m.ChatbotComponent),
                                         canActivate: [adminGuard], title: 'Chatbot' },
      
      // School (only when the company has school features on; the API enforces access)
      { path: 'school/classes',       loadComponent: schoolClasses,       canActivate: [adminGuard], title: 'Classes' },
      { path: 'school/registrations', redirectTo: 'school/registrations/children', pathMatch: 'full' },
      { path: 'school/registrations/:tab', loadComponent: schoolRegistrations, canActivate: [adminGuard], title: 'Registrations' },
      { path: 'school/students',      loadComponent: schoolStudents,      canActivate: [childrenForAdmins], title: 'Children' },
      // Sidebar → Students: every student, and one student's page (view, then Edit)
      { path: 'school/student-list',  loadComponent: studentList,         canActivate: [adminGuard], title: 'Students' },
      { path: 'school/student/:id',   loadComponent: studentProfile,      canActivate: [adminGuard], title: 'Student' },
      { path: 'school/my-class',      loadComponent: schoolStudents,      title: 'My Class' },
      { path: 'school/parents',       redirectTo: 'school/registrations/parents' },
      { path: 'school/families',      redirectTo: 'school/registrations/families' },
      { path: 'school/pickup-people', loadComponent: schoolPickupPeople,  canActivate: [adminGuard], title: 'Pick-up People' },
      { path: 'school/banners',       loadComponent: schoolBanners,       canActivate: [adminGuard], title: 'Banners' },
      { path: 'school/announcements', loadComponent: schoolAnnouncements, title: 'Announcements' },
      { path: 'school/messages',      loadComponent: schoolMessages,      title: 'Messages' },
      { path: 'school/attendance',    loadComponent: schoolAttendance,    title: 'Attendance & Daily Reports' },
      { path: 'school/fees',          loadComponent: schoolFees,          canActivate: [adminGuard], title: 'Fees' },
      // Fees Master and Fee Collection are tabs of the Fees page now; old addresses open those tabs
      { path: 'school/fees-master',   redirectTo: () => '/school/fees?tab=master' },
      { path: 'school/fee-collection', redirectTo: () => '/school/fees?tab=collection' },
      { path: 'school/academic-year', loadComponent: academicYear,       canActivate: [adminGuard], title: 'Academic Year & Promotion' },
      { path: 'school/certificates',  loadComponent: certificatesPage,   canActivate: [adminGuard], title: 'Certificates' },
      { path: 'school/exams',         loadComponent: examsPage,          canActivate: [adminGuard], title: 'Exams' },   // tabs: Exams & Subjects, Marks & Results
      { path: 'school/marks',         loadComponent: examMarks,          title: 'Marks & Results' },
      { path: 'school/timetable',     loadComponent: schoolTimetable,     title: 'Timetable' },
      { path: 'school/my-timetable',  loadComponent: myTimetable,         title: 'My Timetable' },
      { path: 'school/homework',      loadComponent: schoolHomework,      title: 'Homework' },
      { path: 'school/transport',     loadComponent: transportPage,       canActivate: [adminGuard], title: 'Transport' },
      { path: 'school/library',       loadComponent: libraryPage,         title: 'Library' },   // admins and chosen librarians (the API decides)
      { path: 'school/store',         loadComponent: storePage,           title: 'School store' },   // admins and chosen store staff (the API decides)
      { path: 'school/gate',          loadComponent: gatePage,            title: 'Visitors & Gate' },   // admins and chosen gate staff (the API decides)
      { path: 'school/my-visitors',   loadComponent: myVisitorsPage,      title: 'My visitors' },   // every staff member
      { path: 'school/library-books', loadComponent: libraryBooksPage,    title: 'Library books' },   // staff: their own and their class's books
      { path: 'school/expenses',      loadComponent: expensesPage,        title: 'Expenses & Day Book' },   // admins and chosen staff (the API decides)
      { path: 'school/enquiries',     loadComponent: enquiriesPage,       title: 'Enquiries' },   // admins and chosen staff (the API decides)
      { path: 'school/stories',       loadComponent: schoolStories,       title: 'Stories' },

      // Parent portal (parent logins)
      { path: 'parent',               loadComponent: parentHome,          canActivate: [parentOnlyGuard], title: 'Parent Portal' },
      { path: 'parent/stories',       loadComponent: schoolStories,       canActivate: [parentOnlyGuard], title: 'Stories' },
      { path: 'parent/announcements', loadComponent: schoolAnnouncements, canActivate: [parentOnlyGuard], title: 'Announcements' },
      { path: 'parent/messages',      loadComponent: schoolMessages,      canActivate: [parentOnlyGuard], title: 'Messages' },
      { path: 'parent/child/:id',     loadComponent: parentChild,         canActivate: [parentOnlyGuard], title: 'My Child' },
      { path: 'parent/fees',          loadComponent: parentFees,          canActivate: [parentOnlyGuard], title: 'Fees' },
      { path: 'parent/account',       loadComponent: parentAccount,       canActivate: [parentOnlyGuard], title: 'My Account' },

      // Notifications
      { path: 'notifications', component: NotificationsPageComponent },

      // Audit Log (Admin only)
      { path: 'audit', loadComponent: () => import('./modules/audit/pages/audit-log-component/audit-log-component').then(m => m.AuditLogComponent), canActivate: [adminGuard] },

      // Legacy route redirect
      { path: 'users',              redirectTo: 'master/users', pathMatch: 'full' },
    ]
  },
  {
    path: '**',
    redirectTo: ''
  }
];

/** Super Admin portal (admin.marshrms.com): only these pages exist on that address. */
const platformRoutes: Routes = [
  { path: 'login', component: PlatformLoginComponent },
  { path: '',      component: PlatformPortalComponent, canActivate: [superAdminGuard] },
  { path: '**',    redirectTo: '' }
];

export const routes: Routes = isPlatformHost() ? platformRoutes : companyRoutes;
