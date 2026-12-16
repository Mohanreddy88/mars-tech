import { Component, Input, OnInit, ChangeDetectorRef, inject } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { Observable } from 'rxjs';
import { ExamItem, ExamsService, MarksSheet, MyExams, ResultsSheet, StudentResult } from '../../../../core/services/exams.service';
import { ToastService } from '../../../../core/services/toast.service';
import { saveBlob } from '../../../../core/services/admission.service';

interface MarkInput { id: number; name: string; admissionNo: string | null; roll: number | null; marks: number | null; absent: boolean; enteredBy: string | null; }

/**
 * School → Marks & Results (India): admins and class teachers (their own classes). Choose the
 * exam and class; "Enter marks" one subject at a time, or see the class "Results" (totals,
 * percentage, grade, GPA, rank), write each child's remark and download progress cards, the
 * year's progress cards, the class's date sheet, hall tickets (class or one child) and the result sheet.
 */
@Component({
  selector: 'app-exam-marks',
  standalone: true,
  imports: [CommonModule, FormsModule, RouterLink],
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
  tab: 'enter' | 'results' = 'enter';
  classId: number | null = null;
  examId: number | null = null;
  subjectId: number | null = null;

  sheet: MarksSheet | null = null;
  rows: MarkInput[] = [];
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
  get subjects() { return (this.mine?.subjects ?? []).filter(s => s.classId === this.classId); }
  get exam(): ExamItem | undefined { return this.exams.find(e => e.id === this.examId); }

  /** Keep the exam if the class sits it, else the first one; then load. */
  pickExam(): void {
    if (!this.exams.some(e => e.id === this.examId)) this.examId = this.exams[0]?.id ?? null;
    if (!this.subjects.some(s => s.subjectId === this.subjectId)) this.subjectId = this.subjects[0]?.subjectId ?? null;
    this.reload();
  }

  onClassChange(): void { if (this.confirmLeave()) this.pickExam(); }
  onExamChange(): void { if (this.confirmLeave()) this.reload(); }
  onSubjectChange(): void { if (this.confirmLeave()) this.loadSheet(); }
  setTab(t: 'enter' | 'results'): void { if (t !== this.tab && this.confirmLeave()) { this.tab = t; this.reload(); } }

  private confirmLeave(): boolean {
    if (!this.dirty && !this.remarksDirty) return true;
    const ok = confirm('You have changes that are not saved. Leave them?');
    if (ok) { this.dirty = false; this.remarksDirty = false; }
    return ok;
  }

  reload(): void { this.tab === 'enter' ? this.loadSheet() : this.loadResults(); }

  // ── Enter marks ──

  loadSheet(): void {
    this.sheet = null; this.rows = []; this.sheetError = ''; this.dirty = false;
    if (!this.examId || !this.classId || !this.subjectId) return;
    this.api.marks(this.examId, this.classId, this.subjectId).subscribe({
      next: s => { this.sheet = s; this.rows = s.students.map(x => ({ ...x })); this.cdr.markForCheck(); },
      error: err => { this.sheetError = err?.error?.message ?? 'Could not load the marks.'; this.cdr.markForCheck(); }
    });
  }

  get entered(): number { return this.rows.filter(r => r.absent || (r.marks != null && (r.marks as unknown) !== '')).length; }

  invalid(r: MarkInput): boolean {
    if (r.absent || r.marks == null || (r.marks as unknown) === '') return false;
    const m = Number(r.marks);
    return isNaN(m) || m < 0 || m > (this.sheet?.exam.maxMarks ?? 0);
  }

  changed(r: MarkInput): void { if (r.absent) r.marks = null; this.dirty = true; }

  /** Enter moves to the next child's box (fast typing down the list). */
  next(event: Event, i: number): void {
    event.preventDefault();
    (document.getElementById(`mk-${i + 1}`) as HTMLInputElement | null)?.focus();
  }

  saveMarks(): void {
    if (!this.sheet || !this.classId || !this.subjectId) return;
    if (this.rows.some(r => this.invalid(r))) { this.toast.error('Marks', `Marks must be between 0 and ${this.sheet.exam.maxMarks}.`); return; }
    this.saving = true;
    this.api.saveMarks(this.sheet.exam.id, {
      classId: this.classId, subjectId: this.subjectId,
      rows: this.rows.map(r => ({ studentId: r.id, absent: r.absent, marks: r.absent || r.marks == null || (r.marks as unknown) === '' ? null : Number(r.marks) }))
    }).subscribe({
      next: res => { this.saving = false; this.dirty = false; this.toast.success('Marks', res.changed ? `Saved (${res.changed} change${res.changed === 1 ? '' : 's'}).` : 'No changes.'); this.cdr.markForCheck(); },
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
  halls(studentId?: number, name?: string): void {
    if (this.examId && this.classId)
      this.download('halls' + (studentId ?? ''), this.api.hallTickets(this.examId, this.classId, studentId), `Hall-Ticket-${studentId ? name : this.label}.pdf`);
  }
  dateSheet(): void { if (this.examId && this.classId) this.download('ds', this.api.dateSheet(this.examId, this.classId), `Date-Sheet-${this.label}.pdf`); }
  excel(): void { if (this.examId && this.classId) this.download('excel', this.api.resultsExcel(this.examId, this.classId), `Results-${this.label}.xlsx`); }
}
