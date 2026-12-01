import { Component, OnInit, OnDestroy, ViewChild, ElementRef, ChangeDetectorRef } from '@angular/core';
import { CommonModule } from '@angular/common';
import { RouterModule } from '@angular/router';
import { Subscription } from 'rxjs';
import type { Chart } from 'chart.js';
import { SchoolService, SchoolDashboard } from '../../../../core/services/school.service';
import { MoneyPipe } from '../../../../shared/pipes/money.pipe';
import { money } from '../../../../core/country';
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

  ngOnInit(): void {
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
