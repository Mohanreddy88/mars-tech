import { Component, OnInit, OnDestroy, ViewChild, ElementRef, ChangeDetectorRef } from '@angular/core';
import { CommonModule } from '@angular/common';
import { RouterModule } from '@angular/router';
import { Subscription } from 'rxjs';
import type { Chart } from 'chart.js';
import { SchoolService, SchoolDashboard } from '../../../../core/services/school.service';
import { MoneyPipe } from '../../../../shared/pipes/money.pipe';
import { money, country } from '../../../../core/country';
import { BranchService } from '../../../../core/services/branch.service';

// chart.js is loaded only when the charts are drawn (keeps it out of the start-up bundle)

/** Chart colours (checked for colour-blind separation): billed / collected. */
const BILLED = '#0d9488';
const COLLECTED = '#2563eb';

/** One "needs you" row: a count and the page that deals with it. */
interface NeedRow { label: string; count: number; icon: string; link: string; query?: Record<string, string> }

/**
 * Dashboard for schools (school features on): today at a glance, what needs the admin, fees,
 * attendance, the latest exam (India) and a side panel. Every figure links to its page.
 */
@Component({
  selector: 'app-school-dashboard',
  standalone: true,
  imports: [CommonModule, RouterModule, MoneyPipe],
  templateUrl: './school-dashboard.component.html',
  styleUrl: './school-dashboard.component.scss'
})
export class SchoolDashboardComponent implements OnInit, OnDestroy {
  @ViewChild('feeChart') feeChartRef?: ElementRef<HTMLCanvasElement>;
  @ViewChild('trendChart') trendChartRef?: ElementRef<HTMLCanvasElement>;

  data: SchoolDashboard | null = null;
  error = false;
  unreadMessages = 0;

  private charts: Chart[] = [];
  private destroyed = false;
  private subs = new Subscription();

  constructor(private school: SchoolService, private cdr: ChangeDetectorRef, private branchService: BranchService) {}

  /** Branch admins have no HR pages: their quick actions leave those out. */
  branchAdmin = false;
  /** Pages in this school's menu (school/me): optional ones (Library, Store, …) are there only when switched on. */
  private menuKeys = new Set<string>();

  ngOnInit(): void {
    this.subs.add(this.branchService.info$.subscribe(i => { this.branchAdmin = !!i?.isBranchAdmin; this.cdr.markForCheck(); }));
    this.subs.add(this.school.me$.subscribe(me => { this.menuKeys = new Set((me?.menu ?? []).map(m => m.key)); this.cdr.markForCheck(); }));
    this.subs.add(this.school.unreadMessages$.subscribe(n => { this.unreadMessages = n; this.cdr.markForCheck(); }));
    this.school.getDashboard().subscribe({
      next: d => {
        this.data = d;
        this.cdr.detectChanges();   // render the canvases, then draw on them
        void this.drawCharts();
      },
      error: () => { this.error = true; this.cdr.markForCheck(); }
    });
  }

  ngOnDestroy(): void {
    this.destroyed = true;
    this.subs.unsubscribe();
    this.charts.forEach(c => c.destroy());
  }

  // ── Figures for the template ──

  get attendancePercent(): number {
    const s = this.data?.students;
    return s && s.total > 0 ? Math.round(s.present * 100 / s.total) : 0;
  }

  get collectionPercent(): number {
    const f = this.data?.fees;
    return f && f.billedThisMonth > 0 ? Math.round(f.collectedThisMonth * 100 / f.billedThisMonth) : 0;
  }

  /** What needs the admin, biggest first; rows with nothing to do are left out. */
  get needs(): NeedRow[] {
    const n = this.data?.needs;
    if (!n) return [];
    const rows: NeedRow[] = [
      { label: 'Payments to confirm', count: n.feeClaims, icon: 'bi-cash-coin', link: '/school/fees', query: { tab: 'claims' } },
      { label: 'Unread parent messages', count: this.unreadMessages, icon: 'bi-chat-dots', link: '/school/messages' },
      { label: 'Leave requests to approve', count: n.leaveRequests, icon: 'bi-calendar-event', link: '/leave/requests' },
      { label: 'Pick-up people to approve', count: n.pickupPeople, icon: 'bi-person-check', link: '/school/pickup-people' },
      { label: 'New absence notes today', count: n.absenceNotesUnseen, icon: 'bi-envelope-paper', link: '/school/attendance' }
    ];
    return rows.filter(r => r.count > 0).sort((a, b) => b.count - a.count);
  }

  get isIndia(): boolean { return country().code === 'IN'; }

  /** "Good morning" by the school's own clock hour isn't known here: use the browser's. */
  get greeting(): string {
    const h = new Date().getHours();
    return h < 12 ? 'Good morning' : h < 17 ? 'Good afternoon' : 'Good evening';
  }
  get greetingIcon(): string {
    const h = new Date().getHours();
    return h < 17 ? 'bi-brightness-high-fill' : 'bi-moon-stars-fill';
  }

  get needsTotal(): number { return this.needs.reduce((s, n) => s + n.count, 0); }

  get staffPercent(): number { return this.pct(this.data?.staff.present ?? 0, this.data?.staff.total ?? 0); }
  get notMarked(): number { const s = this.data?.students; return s ? Math.max(0, s.total - s.marked) : 0; }
  get staffNotIn(): number { const s = this.data?.staff; return s ? Math.max(0, s.total - s.present - s.onLeave) : 0; }

  /** Ring (conic gradient) for today's children: present, late, absent, not marked. */
  get studentRing(): string {
    const s = this.data?.students;
    if (!s || s.total === 0) return 'conic-gradient(#e2e8f0 0 100%)';
    return this.ring([[s.present - s.late, '#16a34a'], [s.late, '#f59e0b'], [s.absent, '#dc2626']], s.total);
  }
  get staffRing(): string {
    const s = this.data?.staff;
    if (!s || s.total === 0) return 'conic-gradient(#e2e8f0 0 100%)';
    return this.ring([[s.present, '#0891b2'], [s.onLeave, '#f59e0b']], s.total);
  }
  private ring(parts: [number, string][], total: number): string {
    let at = 0;
    const stops = parts.filter(p => p[0] > 0).map(([n, c]) => {
      const from = at; at += n * 100 / total;
      return `${c} ${from}% ${at}%`;
    });
    stops.push(`#e2e8f0 ${at}% 100%`);
    return `conic-gradient(${stops.join(', ')})`;
  }

  /** Last 7 school days, bars scaled so small differences still show. */
  get week(): { date: string; label: string; percent: number; present: number; height: number }[] {
    const days = (this.data?.attendance.trend ?? []).slice(-7);
    if (!days.length) return [];
    const low = Math.max(0, Math.floor(Math.min(...days.map(d => d.percent)) / 10) * 10 - 10);
    const todayIso = this.data!.today;
    return days.map(d => ({
      date: d.date, percent: d.percent, present: d.present,
      label: d.date === todayIso ? 'Today' : new Date(d.date + 'T00:00:00').toLocaleDateString(undefined, { day: 'numeric', month: 'short' }),
      height: Math.max(6, Math.round((d.percent - low) * 100 / Math.max(1, 100 - low)))
    }));
  }

  /** Mini bars: last 5 school days' attendance and the last 6 months' fee collection. */
  get attSpark(): number[] { return this.spark((this.data?.attendance.trend ?? []).slice(-5).map(d => d.percent)); }
  get feeSpark(): number[] { return this.spark((this.data?.fees.months ?? []).slice(-6).map(m => m.collected)); }
  private spark(values: number[]): number[] {
    if (values.length < 2) return [];
    const max = Math.max(...values, 1);
    return values.map(v => Math.max(12, Math.round(v * 100 / max)));
  }

  /** This month's collection against last month's (null when there is no last month to compare). */
  get feeChange(): number | null {
    const m = this.data?.fees.months ?? [];
    if (m.length < 2 || m[m.length - 2].collected <= 0) return null;
    return Math.round((m[m.length - 1].collected - m[m.length - 2].collected) * 100 / m[m.length - 2].collected);
  }

  /** Quick actions: the pages used every day. HR ones only for the head office (branch admins have none). */
  get quickActions(): { label: string; icon: string; colour: string; link: string; query?: Record<string, string> }[] {
    const india = this.isIndia;
    const list: { label: string; icon: string; colour: string; link: string; query?: Record<string, string>; hr?: boolean; india?: boolean; key?: string }[] = [
      { label: 'Enquiries', icon: 'bi-telephone-inbound-fill', colour: '#0f766e', link: '/school/enquiries', key: 'enquiries' },
      { label: india ? 'New admission' : 'New registration', icon: 'bi-person-plus-fill', colour: '#2563eb', link: '/school/registrations/children', query: { new: '1' } },
      { label: 'Classes', icon: 'bi-easel2-fill', colour: '#0d9488', link: '/school/classes' },
      { label: 'Attendance', icon: 'bi-calendar2-check-fill', colour: '#16a34a', link: '/school/attendance' },
      { label: 'Homework', icon: 'bi-journal-text', colour: '#65a30d', link: '/school/homework', key: 'homework' },
      { label: 'Transport', icon: 'bi-bus-front-fill', colour: '#b45309', link: '/school/transport', key: 'transport' },
      { label: 'Certificates', icon: 'bi-award-fill', colour: '#9333ea', link: '/school/certificates', key: 'certificates' },
      { label: india ? 'Fee collection' : 'Fees', icon: 'bi-cash-coin', colour: '#ea580c', link: '/school/fees', query: india ? { tab: 'collection' } : undefined },
      { label: 'Expenses', icon: 'bi-wallet-fill', colour: '#be123c', link: '/school/expenses', key: 'expenses' },
      { label: 'Exams', icon: 'bi-journal-bookmark-fill', colour: '#7c3aed', link: '/school/exams', india: true },
      { label: 'Marks & results', icon: 'bi-clipboard-data-fill', colour: '#4f46e5', link: '/school/exams', query: { tab: 'marks' }, india: true },
      { label: 'Timetable', icon: 'bi-clock-history', colour: '#0284c7', link: '/school/timetable' },
      { label: 'Library', icon: 'bi-book-fill', colour: '#0e7490', link: '/school/library', key: 'library' },
      { label: 'School store', icon: 'bi-bag-fill', colour: '#c2410c', link: '/school/store', key: 'store' },
      { label: 'Visitors & gate', icon: 'bi-person-badge-fill', colour: '#15803d', link: '/school/gate', key: 'gate' },
      { label: 'Messages', icon: 'bi-chat-dots-fill', colour: '#e11d48', link: '/school/messages' },
      { label: 'Announcements', icon: 'bi-megaphone-fill', colour: '#db2777', link: '/school/announcements' },
      { label: 'Stories', icon: 'bi-images', colour: '#c026d3', link: '/school/stories' },
      { label: 'Staff', icon: 'bi-people-fill', colour: '#0891b2', link: '/employees' },
      { label: 'Leave', icon: 'bi-calendar-event-fill', colour: '#d97706', link: '/leave/requests', hr: true },
      { label: 'Payroll', icon: 'bi-wallet2', colour: '#4338ca', link: '/payroll/list', hr: true },
      { label: 'Reports', icon: 'bi-bar-chart-fill', colour: '#1d4ed8', link: '/reports', hr: true },
      { label: 'Settings', icon: 'bi-gear-fill', colour: '#475569', link: '/master/company-settings', hr: true },
    ];
    return list.filter(q => (!q.india || india) && (!q.key || (india && this.menuKeys.has(q.key))) && (!q.hr || !this.branchAdmin));
  }

  /** Bar width for a percentage (0–100). */
  width(pct: number): string { return `${Math.max(0, Math.min(100, pct))}%`; }

  /** Whole-number percentage (0 when there is nothing to divide by). */
  pct(part: number, whole: number): number { return whole > 0 ? Math.round(part * 100 / whole) : 0; }

  /** School groups: open one branch's dashboard (switches the branch at the top). */
  openBranch(id: number): void { this.branchService.select(id); }

  /** Attendance % of one class today. */
  classPct(c: { total: number; present: number }): number { return c.total ? Math.round(c.present * 100 / c.total) : 0; }

  /** Largest grade count, for the grade bars. */
  get maxGrade(): number { return Math.max(1, ...(this.data?.exams?.grades ?? []).map(g => g.count)); }

  // ── Charts ──

  private async drawCharts(): Promise<void> {
    const { Chart, registerables } = await import('chart.js');
    if (this.destroyed) return;   // the page was left while chart.js was loading
    Chart.register(...registerables);
    this.charts.forEach(c => c.destroy());
    this.charts = [];
    const d = this.data;
    if (!d) return;
    const axis = { color: '#6b7280', font: { size: 11 } };
    const grid = { color: '#eef1f5' };

    // Fees: billed vs collected per month (grouped bars, one money axis)
    const feeCtx = this.feeChartRef?.nativeElement.getContext('2d');
    if (feeCtx && d.fees.months.length) {
      const labels = d.fees.months.map(m => new Date(m.month + '-01T00:00:00').toLocaleDateString(undefined, { month: 'short', year: '2-digit' }));
      this.charts.push(new Chart(feeCtx, {
        type: 'bar',
        data: {
          labels,
          datasets: [
            { label: 'Billed', data: d.fees.months.map(m => m.billed), backgroundColor: BILLED, borderRadius: 4, borderSkipped: 'bottom', maxBarThickness: 18, categoryPercentage: 0.7, barPercentage: 0.9 },
            { label: 'Collected', data: d.fees.months.map(m => m.collected), backgroundColor: COLLECTED, borderRadius: 4, borderSkipped: 'bottom', maxBarThickness: 18, categoryPercentage: 0.7, barPercentage: 0.9 }
          ]
        },
        options: {
          responsive: true, maintainAspectRatio: false,
          interaction: { mode: 'index', intersect: false },
          plugins: {
            legend: { position: 'top', align: 'end', labels: { boxWidth: 10, boxHeight: 10, usePointStyle: true, color: '#374151' } },
            tooltip: { callbacks: { label: c => `${c.dataset.label}: ${money(c.parsed.y ?? 0)}` } }
          },
          scales: {
            x: { grid: { display: false }, ticks: axis },
            y: { beginAtZero: true, grid, border: { display: false }, ticks: { ...axis, maxTicksLimit: 5, callback: v => money(+v) } }
          }
        }
      }));
    }

    // Attendance: % present per school day, last 30 days (one series, no legend: the title names it)
    const trendCtx = this.trendChartRef?.nativeElement.getContext('2d');
    if (trendCtx && d.attendance.trend.length) {
      this.charts.push(new Chart(trendCtx, {
        type: 'line',
        data: {
          labels: d.attendance.trend.map(t => new Date(t.date + 'T00:00:00').toLocaleDateString(undefined, { day: 'numeric', month: 'short' })),
          datasets: [{
            label: 'Present', data: d.attendance.trend.map(t => t.percent),
            borderColor: COLLECTED, backgroundColor: 'rgba(37, 99, 235, 0.08)', fill: true,
            borderWidth: 2, tension: 0.3, pointRadius: 0, pointHoverRadius: 5, pointHitRadius: 12
          }]
        },
        options: {
          responsive: true, maintainAspectRatio: false,
          interaction: { mode: 'index', intersect: false },
          plugins: {
            legend: { display: false },
            tooltip: { callbacks: { label: c => {
              const t = d.attendance.trend[c.dataIndex];
              return `${t.percent}% present (${t.present} children)`;
            } } }
          },
          scales: {
            x: { grid: { display: false }, ticks: { ...axis, maxTicksLimit: 8 } },
            y: { min: 0, max: 100, grid, border: { display: false }, ticks: { ...axis, stepSize: 25, callback: v => `${v}%` } }
          }
        }
      }));
    }
  }
}
