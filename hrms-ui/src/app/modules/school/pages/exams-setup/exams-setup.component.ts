import { Component, Input, OnInit, OnDestroy, ChangeDetectorRef, inject } from '@angular/core';
import { CommonModule, DatePipe } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { ExamAreaItem, ExamItem, ExamKind, ExamSchedule, ExamSave, ExamSetup, ExamsService, GradeRow, ScheduleRow, SignatureKind, SubjectItem } from '../../../../core/services/exams.service';
import { saveBlob } from '../../../../core/services/admission.service';
import { ToastService } from '../../../../core/services/toast.service';
import { ConfirmModalComponent } from '../../../../shared/components/confirm-modal/confirm-modal.component';

import { DateInputComponent } from '../../../../shared/components/date-input/date-input.component';
import { TimeInputComponent } from '../../../../shared/components/time-input/time-input.component';
import { HallTicketsComponent } from '../../components/hall-tickets/hall-tickets.component';
type Tab = 'subjects' | 'exams' | 'grades' | 'areas' | 'signatures' | 'halls';

/** The Telangana grade scale (CCE), offered as "Reset to the Telangana scale". */
const TELANGANA: GradeRow[] = [
  { grade: 'A1', minPercent: 91, gradePoint: 10, remark: 'Outstanding' }, { grade: 'A2', minPercent: 81, gradePoint: 9, remark: 'Excellent' },
  { grade: 'B1', minPercent: 71, gradePoint: 8, remark: 'Very good' }, { grade: 'B2', minPercent: 61, gradePoint: 7, remark: 'Good' },
  { grade: 'C1', minPercent: 51, gradePoint: 6, remark: 'Above average' }, { grade: 'C2', minPercent: 41, gradePoint: 5, remark: 'Average' },
  { grade: 'D1', minPercent: 35, gradePoint: 4, remark: 'Pass' }, { grade: 'D2', minPercent: 0, gradePoint: 3, remark: 'Needs improvement' },
];

/** Usual rules for the children, offered as a start for an exam's instructions (one per line). */
const USUAL_RULES = [
  'Be at school by the reporting time. Latecomers may not be let into the hall.',
  'Bring this hall ticket to every exam and show it when asked.',
  'Bring your own pens, pencils, eraser, sharpener, scale and geometry box.',
  'Mobile phones, smart watches and calculators are not allowed.',
  'Do not leave the hall before the time is over.',
].join('\n');

/** A row of the date sheet being edited. */
interface PaperInput { subjectId: number; name: string; date: string; startTime: string; endTime: string; }

/**
 * School → Exams & Subjects (India, admin): the subjects and which classes take them, the exams of
 * the current academic year (FA-1 … SA-2, maximum marks, classes, lock, centre, reporting time, rules),
 * each exam's date sheet (per class, copied to other classes in one go), the grade scale and the
 * principal's signature / school seal printed on hall tickets, date sheets and progress cards; the co-curricular
 * areas graded with letters; each exam's share of the yearly result; copying last year's exams.
 * Marks are entered under School → Marks & Results.
 */
@Component({
  selector: 'app-exams-setup',
  standalone: true,
  imports: [HallTicketsComponent, TimeInputComponent, DateInputComponent, CommonModule, FormsModule, RouterLink, DatePipe, ConfirmModalComponent],
  templateUrl: './exams-setup.component.html',
  styleUrls: ['../../school-shared.scss', './exams-setup.component.scss']
})
export class ExamsSetupComponent implements OnInit, OnDestroy {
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
  subjectForm: { id: number | null; name: string; code: string; isActive: boolean; classIds: Set<number>; half: boolean; countsInTotal: boolean } | null = null;
  standardPick: Set<string> | null = null;
  confirmSubject: SubjectItem | null = null;

  // Exams
  examForm: { id: number | null; name: string; kind: ExamKind; maxMarks: number; startDate: string; endDate: string; isLocked: boolean; classIds: Set<number>;
    centre: string; reportingTime: string; instructions: string; internalPercent: number } | null = null;
  confirmExam: ExamItem | null = null;

  // Date sheet of one exam
  ds: { exam: ExamItem; data: ExamSchedule; classId: number; rows: PaperInput[]; also: Set<number>; dirty: boolean; error: string } | null = null;
  busy = '';

  // Principal's signature / school seal
  sig: { signature: boolean; seal: boolean } | null = null;
  sigUrl: Partial<Record<SignatureKind, string>> = {};
  readonly sigKinds: { kind: SignatureKind; label: string }[] = [{ kind: 'signature', label: "Principal's signature" }, { kind: 'seal', label: 'School seal (stamp)' }];

  // Grades
  grades: GradeRow[] = [];
  passPercent = 35;

  // Co-curricular areas (Art, Sports, Behaviour …) and their letters
  areas: ExamAreaItem[] = [];
  areaScale = '';

  /** Yearly result window: each exam's % as typed. */
  weights: { exam: ExamItem; percent: string }[] | null = null;
  confirmCopy = false;

  error = '';
  saving = false;

  ngOnInit(): void { this.load(); }

  ngOnDestroy(): void { Object.values(this.sigUrl).forEach(u => u && URL.revokeObjectURL(u)); }

  setTab(t: Tab): void {
    this.tab = t;
    this.error = '';
    if (t === 'signatures' && !this.sig) this.loadSignatures();
  }

  load(): void {
    this.api.setup().subscribe({
      next: d => {
        this.data = d;
        this.grades = d.grades.map(g => ({ ...g }));
        this.passPercent = d.passPercent;
        this.areas = d.areas.map(a => ({ ...a }));
        this.areaScale = d.areaScale.join(', ');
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
      ? { id: s.id, name: s.name, code: s.code ?? '', isActive: s.isActive, classIds: new Set(s.classIds), half: s.maxPercent === 50, countsInTotal: s.countsInTotal }
      : { id: null, name: '', code: '', isActive: true, classIds: new Set(this.data?.classes.map(c => c.id) ?? []), half: false, countsInTotal: true };
  }

  saveSubject(): void {
    const f = this.subjectForm;
    if (!f) return;
    this.saving = true;
    const body = { name: f.name.trim(), code: f.code.trim() || null, isActive: f.isActive, classIds: [...f.classIds],
      maxPercent: f.half ? 50 : 100, countsInTotal: f.countsInTotal };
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
          isLocked: e.isLocked, classIds: new Set(e.classIds), centre: e.centre ?? '', reportingTime: e.reportingTime ?? '', instructions: e.instructions ?? '',
          internalPercent: e.internalPercent }
      : { id: null, name: '', kind: 'Formative', maxMarks: 50, startDate: '', endDate: '', isLocked: false,
          classIds: new Set(this.classesWithSubjects()), centre: '', reportingTime: '', instructions: '', internalPercent: 0 };
  }

  /** Classes that have subjects: the usual choice for a new exam. */
  private classesWithSubjects(): number[] {
    return [...new Set((this.data?.subjects ?? []).filter(s => s.isActive).flatMap(s => s.classIds))];
  }

  saveExam(): void {
    const f = this.examForm;
    if (!f) return;
    this.saving = true;
    const body: ExamSave = { name: f.name.trim(), kind: f.kind, maxMarks: Number(f.maxMarks), startDate: f.startDate || null, endDate: f.endDate || null,
      classIds: [...f.classIds], isLocked: f.isLocked,
      centre: f.centre.trim() || null, reportingTime: f.reportingTime || null, instructions: f.instructions.trim() || null,
      internalPercent: f.kind === 'Summative' ? Number(f.internalPercent) || 0 : 0 };
    (f.id ? this.api.updateExam(f.id, body) : this.api.createExam(body)).subscribe({
      next: () => { this.saving = false; this.examForm = null; this.toast.success('Exams', `${body.name} saved.`); this.load(); },
      error: err => { this.saving = false; this.error = err?.error?.message ?? 'Could not save.'; this.cdr.markForCheck(); }
    });
  }

  toggleLock(e: ExamItem): void {
    this.api.updateExam(e.id, { name: e.name, kind: e.kind, maxMarks: e.maxMarks, startDate: e.startDate, endDate: e.endDate, classIds: e.classIds, isLocked: !e.isLocked,
      centre: e.centre, reportingTime: e.reportingTime, instructions: e.instructions, internalPercent: e.internalPercent }).subscribe({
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

  useUsualRules(): void {
    if (this.examForm) this.examForm.instructions = this.examForm.instructions.trim() ? `${this.examForm.instructions.trim()}\n${USUAL_RULES}` : USUAL_RULES;
  }

  copyExams(): void {
    this.confirmCopy = false;
    this.api.copyPreviousExams().subscribe({
      next: r => { this.toast.success('Exams', `${r.added} exam(s) copied from ${r.year}. Set this year's days next.`); this.load(); },
      error: err => this.toast.error('Exams', err?.error?.message ?? 'Could not copy the exams.')
    });
  }

  // ── Yearly result (weights) ──

  /** The exams' weights together; null = none set. */
  get weightTotal(): number | null {
    const set = (this.data?.exams ?? []).filter(e => e.weightPercent != null);
    return set.length ? this.round(set.reduce((t, e) => t + e.weightPercent!, 0)) : null;
  }
  /** An exam was added or deleted after the weights were set. */
  get weightsIncomplete(): boolean { return this.weightTotal != null && (Math.abs(this.weightTotal - 100) > 0.1 || !!this.data?.exams.some(e => e.weightPercent == null)); }
  private round(n: number): number { return Math.round(n * 100) / 100; }

  openWeights(): void {
    this.error = '';
    this.weights = (this.data?.exams ?? []).map(exam => ({ exam, percent: exam.weightPercent == null ? '' : String(exam.weightPercent) }));
  }
  get typedTotal(): number { return this.round((this.weights ?? []).reduce((t, w) => t + (Number(w.percent) || 0), 0)); }
  get noneTyped(): boolean { return !(this.weights ?? []).some(w => Number(w.percent) > 0); }
  get weightsOk(): boolean {
    return (this.weights ?? []).every(w => !w.percent.trim() || (Number(w.percent) >= 0 && Number(w.percent) <= 100)) && (this.noneTyped || Math.abs(this.typedTotal - 100) <= 0.1);
  }
  /** Summatives that already contain marks from the FA exams: FA would count twice. */
  get fedByFa(): string {
    const list = this.weights ?? [];
    if (!list.some(w => w.exam.kind === 'Formative' && Number(w.percent) > 0)) return '';
    return list.filter(w => w.exam.internalPercent > 0 && Number(w.percent) > 0).map(w => w.exam.name).join(', ');
  }
  get hasBothKinds(): boolean { return !!this.weights?.some(w => w.exam.kind === 'Formative') && !!this.weights?.some(w => w.exam.kind === 'Summative'); }

  /** e.g. 20 / 80: shared equally between the FA exams and between the SA exams; the last one takes the rounding. */
  splitWeights(fa: number, sa: number): void {
    for (const w of this.weights!) w.percent = '';
    for (const [kind, share] of [['Formative', fa], ['Summative', sa]] as const) {
      const list = this.weights!.filter(w => w.exam.kind === kind);
      const each = this.round(share / list.length);
      list.forEach((w, i) => w.percent = String(i < list.length - 1 ? each : this.round(share - each * (list.length - 1))));
    }
  }
  clearWeights(): void { this.weights!.forEach(w => w.percent = ''); }

  saveWeights(): void {
    if (!this.weights || !this.weightsOk) return;
    this.saving = true;
    const none = this.noneTyped;
    this.api.saveWeights(this.weights.map(w => ({ examId: w.exam.id, percent: none ? null : Number(w.percent) || 0 }))).subscribe({
      next: () => { this.saving = false; this.weights = null; this.toast.success('Yearly result', none ? 'Marks of all exams are added up.' : 'Saved.'); this.load(); },
      error: err => { this.saving = false; this.error = err?.error?.message ?? 'Could not save.'; this.cdr.markForCheck(); }
    });
  }

  // ── Co-curricular areas ──

  get missingAreas(): string[] {
    const have = new Set(this.areas.map(a => a.name.trim().toLowerCase()));
    return (this.data?.standardAreas ?? []).filter(n => !have.has(n.toLowerCase()));
  }
  addArea(name = ''): void { this.areas.push({ id: 0, name, isActive: true }); }
  addStandardAreas(): void { this.missingAreas.forEach(n => this.addArea(n)); }
  removeArea(i: number): void { this.areas.splice(i, 1); }
  moveArea(i: number, by: number): void {
    const to = i + by;
    if (to < 0 || to >= this.areas.length) return;
    [this.areas[i], this.areas[to]] = [this.areas[to], this.areas[i]];
  }
  saveAreas(): void {
    this.saving = true;
    this.error = '';
    this.api.saveAreas(this.areas.map(a => ({ ...a, name: a.name.trim() })), this.areaScale.split(',').map(g => g.trim()).filter(g => g)).subscribe({
      next: () => { this.saving = false; this.toast.success('Co-curricular', 'Saved.'); this.load(); },
      error: err => { this.saving = false; this.error = err?.error?.message ?? 'Could not save.'; this.cdr.markForCheck(); }
    });
  }

  // ── Date sheet ──

  openDateSheet(e: ExamItem): void {
    this.api.schedule(e.id).subscribe({
      next: d => {
        if (d.classes.length === 0) { this.toast.error('Date sheet', `No class sits ${e.name}. Edit the exam to choose its classes.`); return; }
        // Start with the first class that has no dates yet, else the first class
        const first = d.classes.find(c => c.subjects.length > 0 && c.subjects.every(s => !s.date)) ?? d.classes[0];
        this.ds = { exam: e, data: d, classId: first.id, rows: [], also: new Set(), dirty: false, error: '' };
        this.fillRows();
        this.cdr.markForCheck();
      },
      error: err => this.toast.error('Date sheet', err?.error?.message ?? 'Could not load.')
    });
  }

  private fillRows(): void {
    const ds = this.ds!;
    const cls = ds.data.classes.find(c => c.id === ds.classId);
    ds.rows = (cls?.subjects ?? []).map(s => ({ subjectId: s.subjectId, name: s.name, date: s.date?.substring(0, 10) ?? '', startTime: s.startTime ?? '', endTime: s.endTime ?? '' }));
    ds.also = new Set();
    ds.dirty = false;
    ds.error = '';
  }

  pickDsClass(id: number): void {
    const ds = this.ds!;
    if (id === ds.classId) return;
    if (ds.dirty && !confirm('The date sheet of this class is not saved. Leave it?')) return;
    ds.classId = id;
    this.fillRows();
  }

  /** "4/6" — papers dated out of the class's subjects (with the edits on screen for the open class). */
  dsFilled(c: { id: number; subjects: { date: string | null }[] }): string {
    const ds = this.ds!;
    const dated = c.id === ds.classId ? ds.rows.filter(r => r.date).length : c.subjects.filter(s => s.date).length;
    return `${dated}/${c.subjects.length}`;
  }

  /** Times of the row above (most papers start at the same time): fills the empty times of this row. */
  sameTimes(i: number): void {
    const ds = this.ds!;
    const prev = ds.rows.slice(0, i).reverse().find(r => r.startTime);
    if (!prev) return;
    ds.rows[i].startTime = prev.startTime;
    ds.rows[i].endTime = prev.endTime;
    ds.dirty = true;
  }

  /** "2027-03-07" → a Sunday? (read as a calendar date, not shifted by the time zone) */
  isSunday(date: string): boolean {
    const [y, m, d] = date.split('-').map(Number);
    return new Date(y, m - 1, d).getDay() === 0;
  }

  clearRow(i: number): void {
    const r = this.ds!.rows[i];
    r.date = ''; r.startTime = ''; r.endTime = '';
    this.ds!.dirty = true;
  }

  saveDateSheet(): void {
    const ds = this.ds!;
    const rows: ScheduleRow[] = ds.rows.map(r => ({ subjectId: r.subjectId, date: r.date || null, startTime: r.date ? r.startTime || null : null, endTime: r.date ? r.endTime || null : null }));
    const classIds = [ds.classId, ...[...ds.also].filter(id => id !== ds.classId)];
    this.saving = true;
    ds.error = '';
    this.api.saveSchedule(ds.exam.id, classIds, rows).subscribe({
      next: r => {
        this.saving = false;
        const names = classIds.map(id => this.className(id)).join(', ');
        this.toast.success('Date sheet', `Saved for ${names}.` + (r.skipped ? ` ${r.skipped} paper(s) skipped: subjects a class doesn't take.` : ''));
        // Reload to show what was saved (also for the copied classes), staying on this class
        const keep = ds.classId;
        this.api.schedule(ds.exam.id).subscribe(d => {
          if (!this.ds) return;
          this.ds.data = d;
          this.ds.classId = keep;
          this.fillRows();
          this.cdr.markForCheck();
        });
        this.load();
      },
      error: err => { this.saving = false; ds.error = err?.error?.message ?? 'Could not save.'; this.cdr.markForCheck(); }
    });
  }

  closeDateSheet(): void {
    if (this.ds?.dirty && !confirm('The date sheet is not saved. Close it anyway?')) return;
    this.ds = null;
  }

  downloadDateSheet(e: ExamItem): void {
    this.busy = 'ds' + e.id;
    this.api.dateSheet(e.id).subscribe({
      next: b => { this.busy = ''; saveBlob(b, `Date-Sheet-${e.name}.pdf`); this.cdr.markForCheck(); },
      error: async err => {
        this.busy = '';
        // The error body of a blob request is a Blob: read the message from it
        let msg = 'Could not make the date sheet.';
        try { msg = JSON.parse(await (err?.error as Blob).text())?.message ?? msg; } catch { /* keep the default */ }
        this.toast.error('Date sheet', msg);
        this.cdr.markForCheck();
      }
    });
  }

  // ── Principal's signature and school seal ──

  loadSignatures(): void {
    this.api.signatures().subscribe({
      next: s => {
        this.sig = { signature: s.signature, seal: s.seal };
        (['signature', 'seal'] as SignatureKind[]).forEach(k => this.loadSigImage(k, s[k]));
        this.cdr.markForCheck();
      },
      error: err => this.toast.error('Signature', err?.error?.message ?? 'Could not load.')
    });
  }

  private loadSigImage(kind: SignatureKind, has: boolean): void {
    if (this.sigUrl[kind]) { URL.revokeObjectURL(this.sigUrl[kind]!); delete this.sigUrl[kind]; }
    if (!has) return;
    this.api.signatureImage(kind).subscribe(b => { this.sigUrl[kind] = URL.createObjectURL(b); this.cdr.markForCheck(); });
  }

  uploadSig(kind: SignatureKind, event: Event): void {
    const input = event.target as HTMLInputElement;
    const file = input.files?.[0];
    input.value = '';
    if (!file) return;
    if (file.size > 300 * 1024) { this.toast.error('Signature', 'The image must be 300 KB or smaller.'); return; }
    this.busy = kind;
    this.api.uploadSignature(kind, file).subscribe({
      next: () => { this.busy = ''; this.toast.success(kind === 'signature' ? 'Signature' : 'Seal', 'Saved. It prints on hall tickets, date sheets and progress cards.'); this.loadSignatures(); },
      error: err => { this.busy = ''; this.toast.error('Upload', err?.error?.message ?? 'Could not upload.'); this.cdr.markForCheck(); }
    });
  }

  removeSig(kind: SignatureKind): void {
    this.api.deleteSignature(kind).subscribe({
      next: () => { this.toast.success('Removed', kind === 'signature' ? "The principal's signature is removed." : 'The school seal is removed.'); this.loadSignatures(); },
      error: err => this.toast.error('Remove', err?.error?.message ?? 'Could not remove.')
    });
  }

  // ── Grades ──

  addGrade(): void { this.grades.push({ grade: '', minPercent: 0, gradePoint: 0, remark: null }); }
  removeGrade(i: number): void { this.grades.splice(i, 1); }
  resetGrades(): void { this.grades = TELANGANA.map(g => ({ ...g })); }

  /** Kind changed in the exam form: a summative usually has 20% internal assessment. */
  kindChanged(): void {
    const f = this.examForm;
    if (f && !f.id) f.internalPercent = f.kind === 'Summative' ? 20 : 0;
  }

  savePassMark(): void {
    const p = Number(this.passPercent);
    if (!(p >= 0 && p <= 100)) { this.toast.error('Pass mark', 'The pass mark is 0% to 100%.'); return; }
    this.api.savePassMark(p).subscribe({
      next: r => { this.passPercent = r.passPercent; this.toast.success('Pass mark', `Below ${r.passPercent}% is a fail (*).`); },
      error: err => this.toast.error('Pass mark', err?.error?.message ?? 'Could not save.')
    });
  }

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
