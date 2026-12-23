import { Component, OnInit, ChangeDetectorRef, inject } from '@angular/core';
import { CommonModule, DatePipe } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { RouterModule } from '@angular/router';
import { AcademicYear, AcademicYearsResponse, AdmissionService, PromotionAction, PromotionOverview, PromotionView } from '../../../../core/services/admission.service';
import { SchoolService, SchoolClass } from '../../../../core/services/school.service';
import { ToastService } from '../../../../core/services/toast.service';
import { ConfirmModalComponent } from '../../../../shared/components/confirm-modal/confirm-modal.component';

import { DateInputComponent } from '../../../../shared/components/date-input/date-input.component';
interface PromotionRowForm {
  id: number; fullName: string; admissionNo: string | null; rollNo: number | null;
  status: string; nextClassId: number | null;
  action: PromotionAction | null;
  leavingReason: string;
}

/**
 * School → Academic Year & Promotion (India): the school years (2026-27 …), which one is current,
 * and the year-end promotion — class by class, each child is promoted, kept back or marked as
 * left. Children move to their new class when the next year is made current.
 */
@Component({
  selector: 'app-academic-year',
  standalone: true,
  imports: [DateInputComponent, CommonModule, FormsModule, RouterModule, DatePipe, ConfirmModalComponent],
  templateUrl: './academic-year.component.html',
  styleUrls: ['../../school-shared.scss', './academic-year.component.scss']
})
export class AcademicYearComponent implements OnInit {
  private admission = inject(AdmissionService);
  private school = inject(SchoolService);
  private toast = inject(ToastService);
  private cdr = inject(ChangeDetectorRef);

  data: AcademicYearsResponse | null = null;
  loading = true;
  classes: SchoolClass[] = [];

  // Add / edit a year
  yearForm: { id: number | null; name: string; startDate: string; endDate: string } | null = null;
  yearError = '';
  savingYear = false;

  confirmCurrent: AcademicYear | null = null;
  confirmDelete: AcademicYear | null = null;

  // Promotion
  classId: number | null = null;
  view: PromotionView | null = null;
  rows: PromotionRowForm[] = [];

  // ── Search and filters ──
  yearSearch = '';
  yearFilter: 'all' | 'current' | 'upcoming' | 'past' = 'all';
  childSearch = '';
  decisionFilter: 'all' | 'none' | PromotionAction = 'all';

  /** Years matching the search and Current / Upcoming / Past (compared with the current year). */
  get shownYears(): AcademicYear[] {
    const q = this.yearSearch.trim().toLowerCase();
    const cur = this.current;
    return (this.data?.years ?? []).filter(y =>
      (!q || y.name.toLowerCase().includes(q))
      && (this.yearFilter === 'all'
        || (this.yearFilter === 'current' && y.isCurrent)
        || (this.yearFilter === 'upcoming' && !y.isCurrent && (!cur || y.startDate > cur.startDate))
        || (this.yearFilter === 'past' && !y.isCurrent && !!cur && y.startDate < cur.startDate)));
  }

  /** Children of the promotion list matching the search (name, admission no., roll no.) and the decision filter. */
  get shownRows(): PromotionRowForm[] {
    const q = this.childSearch.trim().toLowerCase();
    return this.rows.filter(r =>
      (!q || r.fullName.toLowerCase().includes(q) || (r.admissionNo ?? '').toLowerCase().includes(q) || String(r.rollNo ?? '') === q)
      && (this.decisionFilter === 'all' || (this.decisionFilter === 'none' ? !r.action : r.action === this.decisionFilter)));
  }

  countOf(action: PromotionAction | null): number { return this.rows.filter(r => (r.action ?? null) === action).length; }
  toClassId: number | null = null;
  loadingView = false;
  promoting = false;
  promotionError = '';

  get current(): AcademicYear | undefined { return this.data?.years.find(y => y.isCurrent); }

  /** The year after the current one (where promoted children go). */
  get next(): AcademicYear | undefined {
    const c = this.current;
    if (!c) return undefined;
    return [...(this.data?.years ?? [])].filter(y => y.startDate > c.startDate).sort((a, b) => a.startDate.localeCompare(b.startDate))[0];
  }

  ngOnInit(): void {
    this.load();
    this.school.getClasses().subscribe({ next: c => { this.classes = c.filter(x => x.isActive); this.cdr.markForCheck(); }, error: () => {} });
  }

  // ── Promote whole school ──
  overview: PromotionOverview | null = null;
  confirmAll = false;
  overviewError = '';
  promotingAll = false;

  get undecidedTotal(): number {
    return (this.overview?.classes ?? []).filter(c => c.toClassId).reduce((n, c) => n + Math.max(0, c.children - c.decided), 0);
  }
  get stuckClasses(): string[] {
    return (this.overview?.classes ?? []).filter(c => !c.toClassId && c.children > c.decided).map(c => c.name);
  }

  loadOverview(): void {
    if (!this.current || !this.next) { this.overview = null; return; }
    this.overviewError = '';
    this.admission.promotionOverview().subscribe({
      next: o => { this.overview = o; this.cdr.markForCheck(); },
      error: err => { this.overview = null; this.overviewError = err?.error?.message ?? 'Could not load the classes.'; this.cdr.markForCheck(); }
    });
  }

  promoteAll(): void {
    this.confirmAll = false;
    this.promotingAll = true;
    this.admission.promoteAll().subscribe({
      next: r => {
        this.promotingAll = false;
        this.toast.success('Promotion', `${r.promoted} child(ren) in ${r.classes} class(es) promoted to the next class.` +
          (r.skipped.length ? ` Not done: ${r.skipped.join(', ')} — decide by hand.` : ''));
        this.load();
        if (this.classId) this.loadPromotion();
      },
      error: err => { this.promotingAll = false; this.toast.error('Promotion', err?.error?.message ?? 'Could not promote.'); this.cdr.markForCheck(); }
    });
  }

  load(): void {
    this.admission.years().subscribe({
      next: d => { this.data = d; this.loading = false; this.loadOverview(); this.cdr.markForCheck(); },
      error: err => { this.loading = false; this.toast.error('Academic Year', err?.error?.message ?? 'Could not load the years.'); this.cdr.markForCheck(); }
    });
  }

  // ── Years ──

  openAdd(): void {
    const s = this.data!.suggested;
    this.yearForm = { id: null, name: s.name, startDate: s.startDate.substring(0, 10), endDate: s.endDate.substring(0, 10) };
    this.yearError = '';
  }

  openEdit(y: AcademicYear): void {
    this.yearForm = { id: y.id, name: y.name, startDate: y.startDate.substring(0, 10), endDate: y.endDate.substring(0, 10) };
    this.yearError = '';
  }

  saveYear(): void {
    const f = this.yearForm;
    if (!f) return;
    this.savingYear = true;
    const body = { name: f.name.trim(), startDate: f.startDate, endDate: f.endDate };
    const req = f.id ? this.admission.updateYear(f.id, body) : this.admission.createYear(body);
    const first = !f.id && !this.data?.years.length;
    req.subscribe({
      next: () => {
        this.savingYear = false;
        this.yearForm = null;
        this.toast.success('Academic Year', first
          ? `${body.name} added as the current year, with every child in their present class.`
          : `${body.name} saved.`);
        this.load();
      },
      error: err => { this.savingYear = false; this.yearError = err?.error?.message ?? 'Could not save.'; this.cdr.markForCheck(); }
    });
  }

  makeCurrent(): void {
    const y = this.confirmCurrent;
    this.confirmCurrent = null;
    if (!y) return;
    this.admission.makeCurrent(y.id).subscribe({
      next: r => {
        this.toast.success('Academic Year', `${y.name} is now the current year. ${r.moved} child(ren) moved to their new class` +
          (r.unchanged ? `; ${r.unchanged} without a decision stayed in their class.` : '.'));
        this.view = null; this.classId = null;
        this.load();
      },
      error: err => this.toast.error('Academic Year', err?.error?.message ?? 'Could not change the current year.')
    });
  }

  currentMessage(y: AcademicYear | null): string {
    if (!y) return '';
    const cur = this.current;
    const undecided = cur ? Math.max(0, cur.children - cur.decided) : 0;
    return `Make ${y.name} the current year? Children promoted or kept back into ${y.name} move to that class now.` +
      (undecided ? ` ${undecided} child(ren) of ${cur!.name} have no decision yet and will stay in their present class.` : '');
  }

  deleteYear(): void {
    const y = this.confirmDelete;
    this.confirmDelete = null;
    if (!y) return;
    this.admission.deleteYear(y.id).subscribe({
      next: () => { this.toast.success('Academic Year', `${y.name} deleted.`); this.view = null; this.classId = null; this.load(); },
      error: err => this.toast.error('Academic Year', err?.error?.message ?? 'Could not delete.')
    });
  }

  canDelete(y: AcademicYear): boolean {
    const c = this.current;
    return !y.isCurrent && !!c && y.startDate > c.startDate;
  }

  // ── Promotion ──

  loadPromotion(): void {
    this.view = null;
    this.rows = [];
    this.childSearch = '';   // a new class: start with all its children
    this.promotionError = '';
    if (!this.classId) return;
    this.loadingView = true;
    this.admission.promotion(this.classId).subscribe({
      next: v => {
        this.loadingView = false;
        this.view = v;
        this.toClassId = v.students.find(s => s.status === 'Promoted')?.nextClassId ?? v.suggestedClassId;
        this.rows = v.students.map(s => ({
          ...s, leavingReason: '',
          action: s.status === 'Promoted' ? 'Promote' : s.status === 'Detained' ? 'Detain' : null
        }));
        this.cdr.markForCheck();
      },
      error: err => { this.loadingView = false; this.promotionError = err?.error?.message ?? 'Could not load the class.'; this.cdr.markForCheck(); }
    });
  }

  setAll(action: PromotionAction): void { this.rows.forEach(r => r.action = action); }

  get chosen(): number { return this.rows.filter(r => r.action).length; }

  className(id: number | null): string { return this.view?.classes.find(c => c.id === id)?.name ?? '—'; }

  promote(): void {
    const v = this.view;
    if (!v || !this.classId) return;
    const rows = this.rows.filter(r => r.action);
    if (rows.some(r => r.action === 'Promote') && !this.toClassId) { this.promotionError = 'Choose the class they are promoted to.'; return; }
    this.promotionError = '';
    this.promoting = true;
    this.admission.promote({
      classId: this.classId, toClassId: this.toClassId,
      rows: rows.map(r => ({ studentId: r.id, action: r.action!, leavingReason: r.action === 'Leave' ? (r.leavingReason.trim() || null) : null }))
    }).subscribe({
      next: res => {
        this.promoting = false;
        this.toast.success('Promotion', `${res.promoted} promoted, ${res.detained} kept back, ${res.left} left.`);
        this.load();
        this.loadPromotion();
      },
      error: err => { this.promoting = false; this.promotionError = err?.error?.message ?? 'Could not save.'; this.cdr.markForCheck(); }
    });
  }
}
