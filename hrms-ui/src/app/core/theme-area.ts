/**
 * Which part of the app a page belongs to. The layout puts it on the page as `data-area`, and
 * theme.scss gives each area its colour and header icon (Fees green, Exams purple, …), so users
 * always know where they are. The first matching prefix wins, so keep the longer ones first.
 */
const AREAS: [prefix: string, area: string][] = [
  ['/school/fees', 'fees'],
  ['/parent/fees', 'fees'],
  ['/school/expenses', 'fees'],
  ['/school/exams', 'exams'],
  ['/school/marks', 'exams'],
  ['/school/academic-year', 'exams'],
  ['/school/certificates', 'exams'],
  ['/school/attendance', 'attendance'],
  ['/school/timetable', 'timetable'],
  ['/school/my-timetable', 'timetable'],
  ['/school/homework', 'timetable'],
  ['/school/transport', 'transport'],
  ['/school/library', 'library'],
  ['/school/library-books', 'library'],
  ['/school/store', 'store'],
  ['/school/gate', 'gate'],
  ['/school/my-visitors', 'gate'],
  ['/school/messages', 'comms'],
  ['/school/announcements', 'comms'],
  ['/school/stories', 'comms'],
  ['/school/banners', 'comms'],
  ['/parent/messages', 'comms'],
  ['/parent/announcements', 'comms'],
  ['/parent/stories', 'comms'],
  ['/notifications', 'comms'],
  ['/school', 'school'],
  ['/parent', 'school'],
  ['/attendance', 'attendance'],
  ['/timesheets', 'attendance'],
  ['/self-service/my-attendance', 'attendance'],
  ['/leave', 'leave'],
  ['/self-service/my-leave', 'leave'],
  ['/payroll', 'payroll'],
  ['/self-service/my-payslips', 'payroll'],
  ['/employees', 'people'],
  ['/users', 'people'],
  ['/master/users', 'people'],
  ['/master', 'settings'],
  ['/audit', 'settings'],
  ['/reports', 'insights'],
  ['/analytics', 'insights'],
];

export function areaFor(url: string): string {
  const path = (url || '').split(/[?#]/)[0];
  const hit = AREAS.find(([prefix]) => path === prefix || path.startsWith(prefix + '/'));
  return hit ? hit[1] : 'home';
}
