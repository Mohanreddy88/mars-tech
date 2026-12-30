import { Component, HostListener, Input, OnInit, ChangeDetectorRef, inject } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { Observable, firstValueFrom } from 'rxjs';
import { AreaGradeSave, AreaSheet, ExamItem, ExamsService, GridAttendanceSave, GridCellSave, GridSubject, MarksGrid, MyExams, PublishClass, ResultsFeeRule, ResultsSheet, StudentResult, MyExamClass, YearResults } from '../../../../core/services/exams.service';
import { ToastService } from '../../../../core/services/toast.service';
import { BranchService } from '../../../../core/services/branch.service';
import { utc } from '../../../../core/services/school.service';
import { MoneyPipe } from '../../../../shared/pipes/money.pipe';
import { saveBlob } from '../../../../core/services/admission.service';

/** One box pair of the marks sheet: what's typed ("AB" = absent) and what was saved. */
interface GridInput {
  subjectId: number;
  /** One mark per subject (no internal assessment), or the written paper; "AB" = absent. */
  main: string;
  /** Exams with internal assessment: the internal (FA) part. */
  internal: string;
  /** Pre-filled from the term's FA exams (not typed by the teacher). */
  suggested: boolean;
  saved: string;
}
interface GridRow { id: number; name: string; admissionNo: string | null; roll: number | null; gender?: string | null; photoUpdatedAt?: string | null; cells: GridInput[];
  /** Attendance for the progress card, as typed; savedDays = "present|working" as saved. */
  present: string; working: string; savedDays: string;
  /** The daily register's count, printed while nothing is typed. */
  registerPresent: number; registerWorking: number;
}
/** A row's live result while typing. */
interface RowResult { total: number; max: number; gpa: number | null; complete: boolean; failed: Set<number>; }

type MarksTab = 'enter' | 'areas' | 'results' | 'blank';

/**
 * School → Marks & Results (India): admins and class teachers (their own classes). Choose the
 * exam and class; "Enter marks" on one sheet — every child × every subject (internal + written in a
 * summative with internal assessment, "AB" = absent, live total / GPA / fails) — or see the class "Results" (totals,
 * percentage, grade, GPA, rank), write each child's remark and download progress cards, the
 * year's progress cards, the class's date sheet and the result sheet; "Empty marks list" prints a blank
 * sheet (PDF / Excel) for teachers. "Co-curricular" = letter grades (Art, Sports, Behaviour …). Subject teachers (timetable)
 * get only their own subjects, without results. Hall tickets are under Exams & Subjects → Hall tickets.
 */
import { SchoolAvatarComponent } from '../../../../shared/components/school-avatar/school-avatar.component';
import { ConfirmModalComponent } from '../../../../shared/components/confirm-modal/confirm-modal.component';

@Component({
  selector: 'app-exam-marks',
  standalone: true,
  imports: [CommonModule, FormsModule, RouterLink, SchoolAvatarComponent, ConfirmModalComponent, MoneyPipe],
  templateUrl: './exam-marks.component.html',
  styleUrls: ['../../school-shared.scss', './exam-marks.component.scss']
})
export class ExamMarksComponent implements OnInit {
  /** Shown as a tab of the Exams page (no page title of its own). */
  @Input() embedded = false;
  private api = inject(ExamsService);
  private toast = inject(ToastService);
  private cdr = inject(ChangeDetectorRef);

  mine: MyExams | null = null;
  loading = true;
  tab: MarksTab = 'enter';
  classId: number | null = null;
  examId: number | null = null;

  // Enter marks: the whole class on one sheet
  grid: MarksGrid | null = null;
  rows: GridRow[] = [];
  /** Show one subject's column only (a subject teacher), or all (null). */
  onlySubject: number | null = null;
  dirty = false;
  saving = false;
  sheetError = '';

  results: ResultsSheet | null = null;
  remarks: Record<number, string> = {};
  remarksDirty = false;
  busy = '';

  ngOnInit(): void {
    this.api.mine().subscribe({
      next: m => {
        this.mine = m;
        this.loading = false;
        this.classId = m.classes[0]?.id ?? null;
        this.pickExam();
        this.cdr.markForCheck();
      },
      error: err => { this.loading = false; this.toast.error('Marks', err?.error?.message ?? 'Could not load.'); this.cdr.markForCheck(); }
    });
  }

  get exams(): ExamItem[] { return (this.mine?.exams ?? []).filter(e => this.classId != null && e.classIds.includes(this.classId)); }
  get cls(): MyExamClass | undefined { return this.mine?.classes.find(c => c.id === this.classId); }
  /** Every subject, results and cards (office, teachers named on the class); a subject teacher has only their subjects. */
  get full(): boolean { return !!this.cls?.full; }
  get anyFull(): boolean { return !!this.mine?.classes.some(c => c.full); }
  get hasSubjects(): boolean { return this.full || !!this.mine?.subjects.some(s => s.classId === this.classId); }
  get tabs(): MarksTab[] {
    return [...(this.hasSubjects ? ['enter' as const] : []), ...(this.cls?.areas ? ['areas' as const] : []),
            ...(this.full ? ['results' as const] : []), ...(this.hasSubjects ? ['blank' as const] : [])];
  }
  get exam(): ExamItem | undefined { return this.exams.find(e => e.id === this.examId); }

  /** Keep the exam if the class sits it, else the first one; then load. */
  pickExam(): void {
    if (!this.exams.some(e => e.id === this.examId)) this.examId = this.exams[0]?.id ?? null;
    this.onlySubject = null;
    if (!this.tabs.includes(this.tab)) this.tab = this.tabs[0] ?? 'enter';
    this.reload();
  }

  onClassChange(): void { if (this.confirmLeave()) this.pickExam(); }
  onExamChange(): void { if (this.confirmLeave()) this.reload(); }
  setTab(t: MarksTab): void { if (t !== this.tab && this.confirmLeave()) { this.tab = t; this.reload(); } }

  private confirmLeave(): boolean {
    if (!this.dirty && !this.remarksDirty && !this.areasDirty) return true;
    const ok = confirm('You have changes that are not saved. Leave them?');
    if (ok) { this.dirty = false; this.remarksDirty = false; this.areasDirty = false; }
    return ok;
  }

  @HostListener('window:beforeunload', ['$event'])
  unsaved(e: BeforeUnloadEvent): void { if (this.dirty || this.remarksDirty || this.areasDirty) e.preventDefault(); }

  reload(): void {
    switch (this.tab) {
      case 'enter': this.loadGrid(); break;
      case 'areas': this.loadAreas(); break;
      case 'results': this.loadResults(); break;
      default: this.loadBlank();
    }
  }

  // ── Co-curricular grades ──

  areaSheet: AreaSheet | null = null;
  /** Grades as chosen: "child-area" → letter ('' = not graded). */
  areaGrade: Record<string, string> = {};
  private areaSaved: Record<string, string> = {};
  areasDirty = false;

  get areasLocked(): boolean { return !!this.areaSheet?.exam.isLocked || !!this.areaSheet?.exam.isPublished; }
  areaKey(student: number, area: number): string { return `${student}-${area}`; }
  /** The letters, plus one saved before the school changed its letters. */
  areaOptions(key: string): string[] {
    const scale = this.areaSheet?.scale ?? [], old = this.areaSaved[key];
    return old && !scale.includes(old) ? [...scale, old] : scale;
  }

  loadAreas(): void {
    this.areaSheet = null; this.areasDirty = false; this.sheetError = '';
    if (!this.examId || !this.classId) return;
    this.api.areaGrades(this.examId, this.classId).subscribe({
      next: s => {
        this.areaGrade = {};
        for (const st of s.students) for (const a of s.areas)
          this.areaGrade[this.areaKey(st.id, a.id)] = st.grades.find(g => g.areaId === a.id)?.grade ?? '';
        this.areaSaved = { ...this.areaGrade };
        this.areaSheet = s;
        this.cdr.markForCheck();
      },
      error: err => { this.sheetError = err?.error?.message ?? 'Could not load the grades.'; this.cdr.markForCheck(); }
    });
  }

  /** The same grade for every child who has none yet in this area. */
  fillArea(area: number, grade: string): void {
    if (!grade) return;
    for (const st of this.areaSheet!.students) {
      const k = this.areaKey(st.id, area);
      if (!this.areaGrade[k]) this.areaGrade[k] = grade;
    }
    this.areasDirty = true;
  }

  saveAreas(): void {
    const s = this.areaSheet;
    if (!s || !this.classId) return;
    const cells: AreaGradeSave[] = [];
    for (const st of s.students) for (const a of s.areas) {
      const k = this.areaKey(st.id, a.id);
      if (this.areaGrade[k] !== this.areaSaved[k]) cells.push({ studentId: st.id, areaId: a.id, grade: this.areaGrade[k] || null });
    }
    if (!cells.length) { this.areasDirty = false; this.toast.info('Grades', 'No changes to save.'); return; }
    this.saving = true;
    this.api.saveAreaGrades(s.exam.id, this.classId, cells).subscribe({
      next: r => { this.saving = false; this.toast.success('Grades', `Saved (${r.changed} change${r.changed === 1 ? '' : 's'}).`); this.loadAreas(); },
      error: err => { this.saving = false; this.toast.error('Grades', err?.error?.message ?? 'Could not save.'); this.cdr.markForCheck(); }
    });
  }

  // ── The year's results ──

  year: YearResults | null = null;
  get yearRows(): StudentResult[] { return [...(this.year?.results ?? [])].sort((a, b) => (a.rank ?? 1e9) - (b.rank ?? 1e9)); }
  get yearHow(): string {
    const e = this.year?.exams ?? [];
    return e.some(x => x.share != null) ? e.filter(x => x.share).map(x => `${x.name} ${x.share}%`).join(' + ')
      : `the marks of ${e.map(x => x.name).join(', ')} added up`;
  }
  openYear(): void {
    if (!this.classId) return;
    this.busy = 'year';
    this.api.annualResults(this.classId).subscribe({
      next: y => { this.busy = ''; this.year = y; this.cdr.markForCheck(); },
      error: err => { this.busy = ''; this.toast.error('Results', err?.error?.message ?? 'Could not load.'); this.cdr.markForCheck(); }
    });
  }

  // ── Empty marks list (for teachers to fill in by hand) ──

  blank: { subjects: { id: number; name: string }[]; children: number } | null = null;
  blankSubject: number | null = null;

  loadBlank(): void {
    this.blank = null;
    if (!this.examId || !this.classId) return;
    this.api.grid(this.examId, this.classId).subscribe({
      next: g => {
        this.blank = { subjects: g.subjects.map(s => ({ id: s.id, name: s.name })), children: g.students.length };
        if (this.blankSubject != null && !this.blank.subjects.some(s => s.id === this.blankSubject)) this.blankSubject = null;
        this.cdr.markForCheck();
      },
      error: err => { this.toast.error('Marks list', err?.error?.message ?? 'Could not load the class.'); this.cdr.markForCheck(); }
    });
  }

  blankList(format: 'pdf' | 'xlsx'): void {
    if (!this.examId || !this.classId) return;
    const subject = this.blank?.subjects.find(s => s.id === this.blankSubject)?.name;
    this.download('blank-' + format, this.api.blankMarks(this.examId, this.classId, this.blankSubject, format),
      `Marks-List-${this.label}${subject ? '-' + subject : ''}.${format}`);
  }

  // ── Enter marks (whole class) ──

  get split(): boolean { return (this.grid?.exam.internalPercent ?? 0) > 0; }
  get locked(): boolean { return !!this.grid?.exam.isLocked || !!this.grid?.exam.isPublished; }
  get shownSubjects(): GridSubject[] {
    const all = this.grid?.subjects ?? [];
    return this.onlySubject == null ? all : all.filter(s => s.id === this.onlySubject);
  }

  loadGrid(): void {
    this.grid = null; this.rows = []; this.sheetError = ''; this.dirty = false; this.classDays = '';
    if (!this.examId || !this.classId) return;
    this.api.grid(this.examId, this.classId).subscribe({
      next: g => {
        this.grid = g;
        const split = g.exam.internalPercent > 0;
        this.rows = g.students.map(st => ({
          id: st.id, name: st.name, admissionNo: st.admissionNo, roll: st.roll, gender: st.gender, photoUpdatedAt: st.photoUpdatedAt,
          present: this.text(st.presentDays), working: this.text(st.workingDays), savedDays: this.text(st.presentDays) + '|' + this.text(st.workingDays),
          registerPresent: st.registerPresentDays, registerWorking: st.registerWorkingDays,
          cells: g.subjects.map(sub => {
            const c = st.cells.find(x => x.subjectId === sub.id);
            const main = c?.absent ? 'AB' : this.text(split ? c?.written : c?.marks);
            const savedInternal = this.text(c?.internal);
            // Internal not entered yet: pre-fill from the term's FA exams
            const fill = split && !c?.absent && savedInternal === '' && c?.suggestedInternal != null;
            const internal = fill ? this.text(c!.suggestedInternal) : savedInternal;
            return { subjectId: sub.id, main, internal, suggested: fill, saved: main + '|' + savedInternal };
          })
        }));
        if (this.onlySubject != null && !g.subjects.some(s => s.id === this.onlySubject)) this.onlySubject = null;
        this.cdr.markForCheck();
      },
      error: err => { this.sheetError = err?.error?.message ?? 'Could not load the marks.'; this.cdr.markForCheck(); }
    });
  }

  // ── Attendance (present / working days) ──

  /** "Working days" of the whole class, filled into every child's box. */
  classDays = '';
  /** Keyboard column of the "present" box, after the subjects. */
  get dayCol(): number { return this.shownSubjects.length * (this.split ? 2 : 1); }

  fillWorkingDays(): void {
    const d = this.classDays.trim();
    if (!/^\d+$/.test(d) || +d < 1 || +d > 366) { this.toast.error('Attendance', 'Working days is a number from 1 to 366.'); return; }
    this.rows.forEach(r => r.working = String(+d));
    this.dirty = true;
  }

  /** Not a whole number, more days present than working days, or working days over a year. Half-filled is only checked on Save. */
  badDays(r: GridRow): boolean {
    const p = r.present.trim(), w = r.working.trim();
    if ((p && !/^\d+$/.test(p)) || (w && (!/^\d+$/.test(w) || +w < 1 || +w > 366))) return true;
    return !!p && !!w && +p > +w;
  }

  private text(v: number | null | undefined): string { return v == null ? '' : String(v); }

  cell(r: GridRow, sub: GridSubject): GridInput { return r.cells.find(c => c.subjectId === sub.id)!; }

  isAbsent(c: GridInput): boolean { return c.main.trim().toUpperCase() === 'AB'; }

  /** A box's number, null when empty, NaN when it's not a number. */
  private num(v: string): number | null {
    const t = v.trim();
    if (t === '') return null;
    return /^\d+(\.\d{1,2})?$/.test(t) ? Number(t) : NaN;
  }

  /** The main box is wrong (not a number / AB, or above the maximum). */
  badMain(c: GridInput, sub: GridSubject): boolean {
    if (this.isAbsent(c)) return false;
    const n = this.num(c.main);
    return n != null && (isNaN(n) || n > (this.split ? sub.writtenMax : sub.maxMarks));
  }
  badInternal(c: GridInput, sub: GridSubject): boolean {
    if (this.isAbsent(c)) return false;
    const n = this.num(c.internal);
    return n != null && (isNaN(n) || n > sub.internalMax);
  }

  /** The subject's marks as typed (internal + written), or null while not complete. */
  private marksOf(c: GridInput): number | null {
    if (this.isAbsent(c)) return 0;
    const main = this.num(c.main);
    if (main == null || isNaN(main)) return null;
    if (!this.split) return main;
    const i = this.num(c.internal);
    return (i == null || isNaN(i) ? 0 : i) + main;
  }

  /** Live result of a row: total and GPA of the counted subjects, and which subjects fail. */
  rowResult(r: GridRow): RowResult {
    const g = this.grid!;
    const bands = [...g.grades].sort((a, b) => b.minPercent - a.minPercent);
    let total = 0, max = 0, points = 0, counted = 0, complete = true;
    const failed = new Set<number>();
    for (const sub of g.subjects) {
      const c = this.cell(r, sub);
      const m = this.marksOf(c);
      if (m == null) { if (sub.countsInTotal) complete = false; continue; }
      const pct = sub.maxMarks > 0 ? m * 100 / sub.maxMarks : 0;
      if (this.isAbsent(c) || pct < g.passPercent) failed.add(sub.id);
      if (!sub.countsInTotal) continue;
      total += m; max += sub.maxMarks; counted++;
      points += this.isAbsent(c) ? 0 : (bands.find(b => pct >= b.minPercent) ?? bands[bands.length - 1])?.gradePoint ?? 0;
    }
    return { total: Math.round(total * 100) / 100, max, complete: complete && counted > 0,
             gpa: complete && counted > 0 ? Math.round(points / counted * 10) / 10 : null, failed };
  }

  /** Children with every counted subject entered. */
  get completeRows(): number { return this.grid ? this.rows.filter(r => this.rowResult(r).complete).length : 0; }

  changed(c: GridInput, part: 'main' | 'internal'): void {
    if (part === 'internal') c.suggested = false;
    if (part === 'main' && this.isAbsent(c)) c.internal = '';
    this.dirty = true;
  }

  /**
   * Keyboard: Enter / ↓ = the same box of the next child, ↑ = previous child (Tab moves across subjects).
   * Box ids: g-{row}-{column}.
   */
  move(event: KeyboardEvent, row: number, col: number): void {
    const down = event.key === 'Enter' || event.key === 'ArrowDown';
    const up = event.key === 'ArrowUp';
    if (!down && !up) return;
    event.preventDefault();
    const el = document.getElementById(`g-${row + (down ? 1 : -1)}-${col}`) as HTMLInputElement | null;
    el?.focus();
    el?.select();
  }

  /** Column number of a box (for keyboard moves): internal and written of a subject are two columns. */
  col(subIndex: number, part: 'main' | 'internal'): number { return this.split ? subIndex * 2 + (part === 'internal' ? 0 : 1) : subIndex; }

  /** "Save marks": check the boxes, then ask in the app's own pop-up before saving. */
  confirmSave = false;
  pendingCells: GridCellSave[] = [];
  pendingDays: GridAttendanceSave[] = [];
  /** Only the working days are filled, and nothing was saved before. */
  private noPresent(r: GridRow): boolean { return r.savedDays === '|' && !r.present.trim() && !!r.working.trim(); }
  private days(r: GridRow): string { return r.present.trim() + '|' + r.working.trim(); }
  get saveMessage(): string {
    const d = this.pendingDays.length;
    const without = this.rows.filter(r => this.noPresent(r)).length;
    const attendance = (d ? ` The attendance of ${d} child${d === 1 ? '' : 'ren'} will be saved for the progress cards.` : '')
      + (without ? ` ${without} child${without === 1 ? ' has' : 'ren have'} no days present entered, so their attendance is not saved.` : '');
    if (!this.pendingCells.length) return `Are you sure you want to save?${attendance}`;
    const n = this.pendingCells.length, kids = new Set(this.pendingCells.map(c => c.studentId)).size;
    return `Are you sure you want to save the marks? ${n} mark${n === 1 ? '' : 's'} for ${kids} child${kids === 1 ? '' : 'ren'} `
      + `in ${this.exam?.name ?? 'this exam'} will be saved, and results and progress cards will use them.${attendance}`;
  }

  cancelSave(): void { this.confirmSave = false; this.pendingCells = []; this.pendingDays = []; }

  confirmSaveGrid(): void {
    const cells = this.pendingCells, days = this.pendingDays;
    this.cancelSave();
    if (cells.length || days.length) this.sendGrid(cells, days);
  }

  askSave(): void {
    const g = this.grid;
    if (!g || !this.classId) return;
    const bad = this.rows.some(r => g.subjects.some(sub => this.badMain(this.cell(r, sub), sub) || this.badInternal(this.cell(r, sub), sub)));
    if (this.rows.some(r => this.badDays(r))) {
      this.toast.error('Attendance', 'Some attendance boxes (in red) are not right: days present can\'t be more than the working days (up to 366).'); return;
    }
    // Working days filled for the class, present not known yet for a child: that child is just not saved (see noPresent)
    const half = this.rows.find(r => this.days(r) !== r.savedDays && !this.noPresent(r) && !r.present.trim() !== !r.working.trim());
    if (half) { this.toast.error('Attendance', `${half.name}: enter both the days present and the working days, or leave both empty.`); return; }
    if (bad) { this.toast.error('Marks', 'Some boxes (in red) are not right: a number up to the maximum, or AB for absent.'); return; }
    const cells: GridCellSave[] = [];
    for (const r of this.rows)
      for (const c of r.cells) {
        const absent = this.isAbsent(c);
        // A pre-filled (suggested) internal is only saved together with the written marks
        const keepInternal = this.split && !absent && !(c.suggested && c.main.trim() === '');
        const internal = keepInternal ? this.num(c.internal) : null;
        const now = (absent ? 'AB' : c.main.trim()) + '|' + (internal == null ? '' : String(internal));
        if (now === c.saved) continue;
        const main = absent ? null : this.num(c.main);
        cells.push({ studentId: r.id, subjectId: c.subjectId, absent,
          marks: this.split ? null : main, written: this.split ? main : null, internal });
      }
    this.pendingDays = this.rows.filter(r => this.days(r) !== r.savedDays && !this.noPresent(r)).map(r => ({
      studentId: r.id, presentDays: r.present.trim() ? +r.present : null, workingDays: r.working.trim() ? +r.working : null }));
    if (cells.length === 0 && this.pendingDays.length === 0) { this.dirty = false; this.toast.info('Marks', this.rows.some(r => this.noPresent(r)) ? 'Enter the days present too — only the working days are filled.' : 'No changes to save — type or change some marks first.'); return; }
    this.pendingCells = cells;
    this.confirmSave = true;
  }

  private sendGrid(cells: GridCellSave[], days: GridAttendanceSave[]): void {
    const g = this.grid;
    if (!g || !this.classId) return;
    this.saving = true;
    this.api.saveGrid(g.exam.id, this.classId, cells, days).subscribe({
      next: res => {
        this.saving = false;
        this.dirty = false;
        this.toast.success('Marks', `Saved (${res.changed} change${res.changed === 1 ? '' : 's'}).`);
        this.loadGrid();
      },
      error: err => { this.saving = false; this.toast.error('Marks', err?.error?.message ?? 'Could not save.'); this.cdr.markForCheck(); }
    });
  }

  // ── Results ──

  loadResults(): void {
    this.results = null; this.remarksDirty = false;
    if (!this.examId || !this.classId) return;
    this.api.results(this.examId, this.classId).subscribe({
      next: r => {
        this.results = r;
        this.remarks = Object.fromEntries(r.results.map(x => [x.studentId, x.remark ?? '']));
        this.cdr.markForCheck();
      },
      error: err => this.toast.error('Results', err?.error?.message ?? 'Could not load the results.')
    });
  }

  get complete(): number { return this.results?.results.filter(r => r.complete).length ?? 0; }

  /** The tiles above the results: class average, topper, and children in the two lowest grades. */
  get summary(): { average: number | null; averageGrade: string | null; topper: StudentResult | null; needHelp: number; lowGrades: string } | null {
    const rs = this.results;
    if (!rs) return null;
    const done = rs.results.filter(r => r.percent != null);
    const average = done.length ? Math.round(done.reduce((t, r) => t + r.percent!, 0) / done.length * 100) / 100 : null;
    const bands = [...rs.grades].sort((a, b) => b.minPercent - a.minPercent);
    const gradeOf = (p: number) => (bands.find(b => p >= b.minPercent) ?? bands[bands.length - 1])?.grade ?? null;
    const low = bands.slice(-2).map(b => b.grade);
    const topper = done.reduce<StudentResult | null>((best, r) => !best || r.percent! > best.percent! ? r : best, null);
    return { average, averageGrade: average == null ? null : gradeOf(average), topper,
             needHelp: done.filter(r => r.grade != null && low.includes(r.grade)).length, lowGrades: low.join(' or ') };
  }

  /** CSS class for a grade chip (theme.scss: .grade-chip.g-A1 …). */
  gradeClass(g: string | null): string { return 'grade-chip g-' + (g ?? '').replace(/[^A-Za-z0-9]/g, ''); }

  saveRemarks(): void {
    if (!this.results || !this.classId) return;
    this.saving = true;
    this.api.saveRemarks(this.results.exam.id, this.classId, Object.entries(this.remarks).map(([id, remark]) => ({ studentId: +id, remark }))).subscribe({
      next: () => { this.saving = false; this.remarksDirty = false; this.toast.success('Remarks', 'Saved.'); this.loadResults(); },
      error: err => { this.saving = false; this.toast.error('Remarks', err?.error?.message ?? 'Could not save.'); this.cdr.markForCheck(); }
    });
  }

  // ── Publish to parents (office) ──

  private branches = inject(BranchService);
  readonly utc = utc;
  /** The publish window: this class, or every class whose results are complete. */
  publishDlg: { classes: PublishClass[]; all: boolean; notify: boolean; done: number; total: number } | null = null;
  confirmUnpublish = false;
  settingsDlg: { feeRule: ResultsFeeRule; showRank: boolean } | null = null;

  get published(): boolean { return !!this.results?.publishing.publishedAt; }
  /** The rules are shared by every branch: the head office sets them. */
  get canSetRules(): boolean { return !!this.mine?.isAdmin && !this.branches.isBranchAdmin; }
  get heldCount(): number { return this.results?.publishing.held.filter(h => !h.allowed).length ?? 0; }
  held(studentId: number): { due: number; allowed: boolean } | undefined { return this.results?.publishing.held.find(h => h.studentId === studentId); }
  get thisClass(): PublishClass | undefined { return this.publishDlg?.classes.find(c => c.classId === this.classId); }
  /** Not published yet and no child has missing marks. */
  get readyClasses(): PublishClass[] { return (this.publishDlg?.classes ?? []).filter(c => !c.publishedAt && c.children > 0 && c.complete === c.children); }

  classNames(list: PublishClass[]): string { return list.map(c => c.name).join(', '); }

  openPublish(): void {
    if (this.remarksDirty) { this.toast.error('Publish', 'Save the remarks first: they are printed on the progress cards.'); return; }
    if (!this.examId) return;
    this.busy = 'publish';
    this.api.publishClasses(this.examId).subscribe({
      next: classes => { this.busy = ''; this.publishDlg = { classes, all: false, notify: true, done: 0, total: 0 }; this.cdr.markForCheck(); },
      error: err => { this.busy = ''; this.toast.error('Publish', err?.error?.message ?? 'Could not load the classes.'); this.cdr.markForCheck(); }
    });
  }

  /** One class per request, so a big school doesn't wait on a single long one. */
  async publish(): Promise<void> {
    const d = this.publishDlg, examId = this.examId;
    if (!d || !examId || !this.thisClass) return;
    const classes = d.all ? this.readyClasses : [this.thisClass];
    if (!classes.length) return;
    this.saving = true; d.total = classes.length; d.done = 0;
    let ok = 0, problem = '';
    for (const c of classes) {
      try { await firstValueFrom(this.api.publish(examId, c.classId, d.notify)); ok++; }
      catch (err: any) { problem = `${c.name}: ${err?.error?.message ?? 'could not be published.'}`; }
      d.done++;
      this.cdr.markForCheck();
    }
    this.saving = false; this.publishDlg = null;
    if (ok) this.toast.success('Results', ok === 1 ? 'Published. Parents can see the results now.' : `Published for ${ok} classes. Parents can see the results now.`);
    if (problem) this.toast.error('Publish', problem);
    this.loadResults();
    this.cdr.markForCheck();
  }

  unpublish(): void {
    this.confirmUnpublish = false;
    if (!this.examId || !this.classId) return;
    this.api.unpublish(this.examId, this.classId).subscribe({
      next: () => { this.toast.success('Results', 'Hidden from parents. Marks can be changed again.'); this.loadResults(); },
      error: err => this.toast.error('Results', err?.error?.message ?? 'Could not unpublish.')
    });
  }

  toggleWaiver(studentId: number, allow: boolean): void {
    if (!this.examId) return;
    this.api.setFeeWaiver(this.examId, studentId, allow).subscribe({
      next: () => { const h = this.results?.publishing.held.find(x => x.studentId === studentId); if (h) h.allowed = allow; this.cdr.markForCheck(); },
      error: err => this.toast.error('Results', err?.error?.message ?? 'Could not save.')
    });
  }

  openSettings(): void {
    const p = this.results?.publishing;
    if (p) this.settingsDlg = { feeRule: p.feeRule, showRank: p.showRank };
  }
  saveSettings(): void {
    const s = this.settingsDlg;
    if (!s) return;
    this.saving = true;
    this.api.saveResultsSettings(s.feeRule, s.showRank).subscribe({
      next: () => { this.saving = false; this.settingsDlg = null; this.toast.success('Results', 'Saved.'); if (!this.remarksDirty) this.loadResults(); this.cdr.markForCheck(); },
      error: err => { this.saving = false; this.toast.error('Results', err?.error?.message ?? 'Could not save.'); this.cdr.markForCheck(); }
    });
  }

  private download(key: string, req: Observable<Blob>, name: string): void {
    this.busy = key;
    req.subscribe({
      next: b => { this.busy = ''; saveBlob(b, name); this.cdr.markForCheck(); },
      error: async err => {
        this.busy = '';
        // The error body of a file request is a Blob: show the API's own message (e.g. "No dates are set yet")
        let msg = 'Could not make the file.';
        try { msg = JSON.parse(await (err?.error as Blob).text())?.message ?? msg; } catch { /* keep the default */ }
        this.toast.error('Download', msg);
        this.cdr.markForCheck();
      }
    });
  }

  private get label(): string {
    const c = this.mine?.classes.find(x => x.id === this.classId)?.name ?? 'Class';
    return `${this.exam?.name ?? 'Exam'}-${c}`;
  }

  cards(studentId?: number, name?: string): void {
    if (this.examId && this.classId)
      this.download('cards' + (studentId ?? ''), this.api.progressCards(this.examId, this.classId, studentId), `Progress-${studentId ? name : this.label}.pdf`);
  }
  annual(): void { if (this.classId) this.download('annual', this.api.annualCards(this.classId), `Annual-Progress-${this.label}.pdf`); }
  dateSheet(): void { if (this.examId && this.classId) this.download('ds', this.api.dateSheet(this.examId, this.classId), `Date-Sheet-${this.label}.pdf`); }
  excel(): void { if (this.examId && this.classId) this.download('excel', this.api.resultsExcel(this.examId, this.classId), `Results-${this.label}.xlsx`); }
}
