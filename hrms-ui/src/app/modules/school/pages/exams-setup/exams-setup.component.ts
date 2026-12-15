import { Component, Input, OnInit, ChangeDetectorRef, inject } from '@angular/core';
import { CommonModule, DatePipe } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { ExamItem, ExamKind, ExamSetup, ExamsService, GradeRow, SubjectItem } from '../../../../core/services/exams.service';
import { ToastService } from '../../../../core/services/toast.service';
import { ConfirmModalComponent } from '../../../../shared/components/confirm-modal/confirm-modal.component';

type Tab = 'subjects' | 'exams' | 'grades';

/** The Telangana grade scale (CCE), offered as "Reset to the Telangana scale". */
const TELANGANA: GradeRow[] = [
  { grade: 'A1', minPercent: 91, gradePoint: 10, remark: 'Outstanding' }, { grade: 'A2', minPercent: 81, gradePoint: 9, remark: 'Excellent' },
  { grade: 'B1', minPercent: 71, gradePoint: 8, remark: 'Very good' }, { grade: 'B2', minPercent: 61, gradePoint: 7, remark: 'Good' },
  { grade: 'C1', minPercent: 51, gradePoint: 6, remark: 'Above average' }, { grade: 'C2', minPercent: 41, gradePoint: 5, remark: 'Average' },
  { grade: 'D', minPercent: 35, gradePoint: 4, remark: 'Pass' }, { grade: 'E', minPercent: 0, gradePoint: 3, remark: 'Needs improvement' },
];

/**
 * School → Exams & Subjects (India, admin): the subjects and which classes take them, the exams of
 * the current academic year (FA-1 … SA-2, maximum marks, classes, lock) and the grade scale.
 * Marks are entered under School → Marks & Results.
 */
@Component({
  selector: 'app-exams-setup',
  standalone: true,
  imports: [CommonModule, FormsModule, RouterLink, DatePipe, ConfirmModalComponent],
  templateUrl: './exams-setup.component.html',
  styleUrls: ['../../school-shared.scss', './exams-setup.component.scss']
})
export class ExamsSetupComponent implements OnInit {
  /** Shown as a tab of the Exams page (no page title of its own). */
  @Input() embedded = false;
  private api = inject(ExamsService);
  private toast = inject(ToastService);
  private cdr = inject(ChangeDetectorRef);

  tab: Tab = 'subjects';
  data: ExamSetup | null = null;
  loading = true;
  readonly kinds: ExamKind[] = ['Formative', 'Summative', 'Other'];

  // Subjects
  subjectForm: { id: number | null; name: string; code: string; isActive: boolean; classIds: Set<number> } | null = null;
  standardPick: Set<string> | null = null;
  confirmSubject: SubjectItem | null = null;

  // Exams
  examForm: { id: number | null; name: string; kind: ExamKind; maxMarks: number; startDate: string; endDate: string; isLocked: boolean; classIds: Set<number> } | null = null;
  confirmExam: ExamItem | null = null;

  // Grades
  grades: GradeRow[] = [];

  error = '';
  saving = false;

  ngOnInit(): void { this.load(); }

  load(): void {
    this.api.setup().subscribe({
      next: d => {
        this.data = d;
        this.grades = d.grades.map(g => ({ ...g }));
        this.loading = false;
        this.cdr.markForCheck();
      },
      error: err => { this.loading = false; this.toast.error('Exams', err?.error?.message ?? 'Could not load.'); this.cdr.markForCheck(); }
    });
  }

  className(id: number): string { return this.data?.classes.find(c => c.id === id)?.name ?? ''; }

  classesText(ids: number[]): string {
    const all = this.data?.classes.length ?? 0;
    if (ids.length === 0) return 'No class';
    if (all > 0 && ids.length >= all) return 'All classes';
    const names = ids.map(i => this.className(i)).filter(n => n);
    return names.length > 6 ? `${names.slice(0, 6).join(', ')} +${names.length - 6}` : names.join(', ');
  }

  toggleIn(set: Set<number>, id: number): void { set.has(id) ? set.delete(id) : set.add(id); }

  setAll(set: Set<number>, on: boolean): void {
    set.clear();
    if (on) this.data?.classes.forEach(c => set.add(c.id));
  }

  // ── Subjects ──

  openSubject(s?: SubjectItem): void {
    this.error = '';
    this.subjectForm = s
      ? { id: s.id, name: s.name, code: s.code ?? '', isActive: s.isActive, classIds: new Set(s.classIds) }
      : { id: null, name: '', code: '', isActive: true, classIds: new Set(this.data?.classes.map(c => c.id) ?? []) };
  }

  saveSubject(): void {
    const f = this.subjectForm;
    if (!f) return;
    this.saving = true;
    const body = { name: f.name.trim(), code: f.code.trim() || null, isActive: f.isActive, classIds: [...f.classIds] };
    (f.id ? this.api.updateSubject(f.id, body) : this.api.createSubject(body)).subscribe({
      next: () => { this.saving = false; this.subjectForm = null; this.toast.success('Subjects', `${body.name} saved.`); this.load(); },
      error: err => { this.saving = false; this.error = err?.error?.message ?? 'Could not save.'; this.cdr.markForCheck(); }
    });
  }

  deleteSubject(): void {
    const s = this.confirmSubject;
    this.confirmSubject = null;
    if (!s) return;
    this.api.deleteSubject(s.id).subscribe({
      next: () => { this.toast.success('Subjects', `${s.name} deleted.`); this.load(); },
      error: err => this.toast.error('Subjects', err?.error?.message ?? 'Could not delete.')
    });
  }

  openStandard(): void {
    const have = new Set(this.data?.subjects.map(s => s.name.toLowerCase()));
    this.standardPick = new Set((this.data?.standardSubjects ?? []).filter(n => !have.has(n.toLowerCase()) && n !== 'EVS' && n !== 'Computers'));
  }

  togglePick(n: string): void { this.standardPick!.has(n) ? this.standardPick!.delete(n) : this.standardPick!.add(n); }

  addStandard(): void {
    const names = [...(this.standardPick ?? [])];
    if (names.length === 0) return;
    this.api.standardSubjects(names).subscribe({
      next: r => { this.standardPick = null; this.toast.success('Subjects', `${r.added} subject(s) added for every class.`); this.load(); },
      error: err => this.toast.error('Subjects', err?.error?.message ?? 'Could not add.')
    });
  }

  // ── Exams ──

  openExam(e?: ExamItem): void {
    this.error = '';
    this.examForm = e
      ? { id: e.id, name: e.name, kind: e.kind, maxMarks: e.maxMarks, startDate: e.startDate?.substring(0, 10) ?? '', endDate: e.endDate?.substring(0, 10) ?? '',
          isLocked: e.isLocked, classIds: new Set(e.classIds) }
      : { id: null, name: '', kind: 'Formative', maxMarks: 50, startDate: '', endDate: '', isLocked: false,
          classIds: new Set(this.classesWithSubjects()) };
  }

  /** Classes that have subjects: the usual choice for a new exam. */
  private classesWithSubjects(): number[] {
    return [...new Set((this.data?.subjects ?? []).filter(s => s.isActive).flatMap(s => s.classIds))];
  }

  saveExam(): void {
    const f = this.examForm;
    if (!f) return;
    this.saving = true;
    const body = { name: f.name.trim(), kind: f.kind, maxMarks: Number(f.maxMarks), startDate: f.startDate || null, endDate: f.endDate || null,
      classIds: [...f.classIds], isLocked: f.isLocked };
    (f.id ? this.api.updateExam(f.id, body) : this.api.createExam(body)).subscribe({
      next: () => { this.saving = false; this.examForm = null; this.toast.success('Exams', `${body.name} saved.`); this.load(); },
      error: err => { this.saving = false; this.error = err?.error?.message ?? 'Could not save.'; this.cdr.markForCheck(); }
    });
  }

  toggleLock(e: ExamItem): void {
    this.api.updateExam(e.id, { name: e.name, kind: e.kind, maxMarks: e.maxMarks, startDate: e.startDate, endDate: e.endDate, classIds: e.classIds, isLocked: !e.isLocked }).subscribe({
      next: () => { this.toast.success('Exams', `${e.name} ${e.isLocked ? 'unlocked: marks can be changed' : 'locked: results are final'}.`); this.load(); },
      error: err => this.toast.error('Exams', err?.error?.message ?? 'Could not change it.')
    });
  }

  deleteExam(): void {
    const e = this.confirmExam;
    this.confirmExam = null;
    if (!e) return;
    this.api.deleteExam(e.id).subscribe({
      next: () => { this.toast.success('Exams', `${e.name} deleted.`); this.load(); },
      error: err => this.toast.error('Exams', err?.error?.message ?? 'Could not delete.')
    });
  }

  addStandardExams(): void {
    this.api.standardExams().subscribe({
      next: r => { this.toast.success('Exams', r.added ? `${r.added} exam(s) added.` : 'FA-1 … SA-2 are already there.'); this.load(); },
      error: err => this.toast.error('Exams', err?.error?.message ?? 'Could not add the exams.')
    });
  }

  // ── Grades ──

  addGrade(): void { this.grades.push({ grade: '', minPercent: 0, gradePoint: 0, remark: null }); }
  removeGrade(i: number): void { this.grades.splice(i, 1); }
  resetGrades(): void { this.grades = TELANGANA.map(g => ({ ...g })); }

  saveGrades(): void {
    this.saving = true;
    this.error = '';
    const rows = this.grades.map(g => ({ grade: g.grade.trim(), minPercent: Number(g.minPercent), gradePoint: Number(g.gradePoint), remark: g.remark?.trim() || null }));
    this.api.saveGrades(rows).subscribe({
      next: () => { this.saving = false; this.toast.success('Grades', 'Grade scale saved.'); this.load(); },
      error: err => { this.saving = false; this.error = err?.error?.message ?? 'Could not save.'; this.cdr.markForCheck(); }
    });
  }

}
