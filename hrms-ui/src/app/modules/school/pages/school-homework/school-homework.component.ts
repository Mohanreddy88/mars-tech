import { ChangeDetectorRef, Component, OnInit, inject } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { RouterModule } from '@angular/router';
import { toSignal } from '@angular/core/rxjs-interop';
import { lastValueFrom } from 'rxjs';
import { BranchService } from '../../../../core/services/branch.service';
import { HomeworkClass, HomeworkDay, HomeworkFile, HomeworkRow, HomeworkService, clock12 } from '../../../../core/services/homework.service';
import { addDays, dayLabel } from '../../../../core/services/school-day.service';
import { ToastService } from '../../../../core/services/toast.service';
import { ConfirmModalComponent } from '../../../../shared/components/confirm-modal/confirm-modal.component';
import { DateInputComponent } from '../../../../shared/components/date-input/date-input.component';

const MAX_FILES = 5;
const MAX_BYTES = 10 * 1024 * 1024;
const OTHER = '__other';

/**
 * Homework (staff): one day's homework per class, and which classes have none. Teachers give the same homework to
 * several sections at once, with photos or PDFs; the parents get one notice per class at the school's time.
 */
@Component({
  selector: 'app-school-homework',
  standalone: true,
  imports: [CommonModule, FormsModule, RouterModule, ConfirmModalComponent, DateInputComponent],
  templateUrl: './school-homework.component.html',
  styleUrls: ['../../school-shared.scss', './school-homework.component.scss']
})
export class SchoolHomeworkComponent implements OnInit {
  private api = inject(HomeworkService);
  private toast = inject(ToastService);
  private cdr = inject(ChangeDetectorRef);

  readonly dayLabel = dayLabel;
  readonly clock12 = clock12;
  readonly OTHER = OTHER;
  readonly MAX_FILES = MAX_FILES;

  date = '';
  data: HomeworkDay | null = null;
  loading = true;
  error = '';
  classFilter: number | null = null;
  confirmDelete: { row: HomeworkRow; className: string } | null = null;

  /** Branch admins don't have Company Settings (the head office's). */
  readonly branch = toSignal(inject(BranchService).info$);

  ngOnInit(): void { this.load(); }

  load(quiet = false): void {
    if (!quiet) this.loading = true;
    const asked = this.date;
    this.api.day(asked || undefined).subscribe({
      next: d => {
        if (asked !== this.date) return;   // another day was picked meanwhile
        this.data = d; this.date = d.date; this.loading = false; this.error = '';
        this.cdr.markForCheck();
      },
      error: err => {
        if (asked !== this.date) return;
        this.loading = false; this.data = null; this.error = err?.error?.message ?? 'Could not load the homework.';
        this.cdr.markForCheck();
      }
    });
  }

  go(date: string): void { if (date && date !== this.date) { this.date = date; this.load(); } }
  shift(n: number): void { this.go(addDays(this.date, n)); }

  get isToday(): boolean { return this.date === this.data?.today; }
  get canAdd(): boolean { return !!this.data && this.date >= this.data.today && this.date <= this.data.maxDate; }
  private get shown(): HomeworkClass[] { return (this.data?.classes ?? []).filter(c => this.classFilter == null || c.id === this.classFilter); }
  get withHomework(): HomeworkClass[] { return this.shown.filter(c => c.rows.length); }
  /** Classes this user looks after with nothing on that day (a subject teacher isn't answerable for the whole class). */
  get without(): HomeworkClass[] { return this.data?.isSchoolDay ? this.shown.filter(c => c.anySubject && !c.rows.length) : []; }

  /** "Parents are told at 4:30 pm" — what happens with the homework of the day shown. */
  get noticeText(): string {
    const at = clock12(this.data!.noticeAt);
    if (this.date < this.data!.today) return '';
    return this.isToday
      ? `Parents get one notice per class at ${at}. Homework added after that is sent within a few minutes.`
      : `Parents see this homework from ${dayLabel(this.date)} and are told at ${at} that day.`;
  }

  openFile(f: HomeworkFile): void { this.api.openFile(f, () => this.toast.error('Homework', 'Could not open the file.')); }

  // ── Add / edit ──

  form: {
    id: number | null; classIds: number[]; subject: string; other: string; text: string; dueDate: string;
    kept: HomeworkFile[]; removed: number[]; files: { file: File; error: string | null; done: boolean; progress: number }[];
    /** Saved already (an upload failed and is tried again). */
    savedIds: number[] | null;
  } | null = null;
  saving = false;
  formError = '';

  openNew(classId?: number): void {
    const d = this.data!;
    const only = d.classes.length === 1 ? d.classes[0].id : null;
    const first = classId ?? this.classFilter ?? only;
    this.formError = '';
    this.form = {
      id: null, classIds: first ? [first] : [], subject: '', other: '', text: '', dueDate: d.nextSchoolDay,
      kept: [], removed: [], files: [], savedIds: null
    };
    this.fixSubject();
  }

  openEdit(r: HomeworkRow): void {
    this.formError = '';
    this.form = {
      id: r.id, classIds: [r.classId], subject: r.subject, other: '', text: r.text, dueDate: r.dueDate,
      kept: [...r.files], removed: [], files: [], savedIds: null
    };
    if (!this.subjects.includes(r.subject)) { this.form.subject = this.canType ? OTHER : ''; this.form.other = r.subject; }
  }

  private get chosen(): HomeworkClass[] { return (this.data?.classes ?? []).filter(c => this.form?.classIds.includes(c.id)); }
  /** Another name can be typed only where the user may give any subject. */
  get canType(): boolean { return this.chosen.every(c => c.anySubject); }
  /** Subjects to choose from: allowed in every chosen class, suggestions from any of them. */
  get subjects(): string[] {
    const own = this.chosen.filter(c => !c.anySubject);
    const all = own.length ? own[0].subjects : this.chosen.flatMap(c => c.subjects);
    const has = (c: HomeworkClass, s: string) => c.subjects.some(x => x.toLowerCase() === s.toLowerCase());
    const seen = new Set<string>();
    return all.filter(s => own.every(c => has(c, s)) && !seen.has(s.toLowerCase()) && !!seen.add(s.toLowerCase()));
  }

  toggleClass(id: number): void {
    const f = this.form!;
    f.classIds = f.classIds.includes(id) ? f.classIds.filter(x => x !== id) : [...f.classIds, id];
    this.fixSubject();
  }

  /** Keeps the subject valid for the classes chosen; types it straight away when there is no list. */
  private fixSubject(): void {
    const f = this.form!;
    const list = this.subjects;
    if (f.subject !== OTHER && !list.includes(f.subject)) f.subject = '';
    if (f.subject === OTHER && !this.canType) f.subject = '';
    if (!f.subject && f.classIds.length) f.subject = !list.length && this.canType ? OTHER : list.length === 1 && !this.canType ? list[0] : '';
  }

  get fileCount(): number { return (this.form?.kept.length ?? 0) + (this.form?.files.length ?? 0); }

  pick(input: HTMLInputElement): void {
    const f = this.form!;
    this.formError = '';
    for (const file of Array.from(input.files ?? [])) {
      if (this.fileCount >= MAX_FILES) { this.formError = `At most ${MAX_FILES} files.`; break; }
      if (!['image/jpeg', 'image/png', 'application/pdf'].includes(file.type)) { this.formError = `${file.name}: attach a photo (JPG, PNG) or a PDF.`; continue; }
      if (file.size > MAX_BYTES) { this.formError = `${file.name} is over 10 MB.`; continue; }
      f.files.push({ file, error: null, done: false, progress: 0 });
    }
    input.value = '';
  }

  dropKept(k: HomeworkFile): void { this.form!.kept = this.form!.kept.filter(x => x !== k); this.form!.removed.push(k.id); }

  close(): void {
    if (this.saving) return;
    const saved = this.form?.savedIds;
    this.form = null;
    if (saved) this.load(true);
  }

  async save(): Promise<void> {
    const f = this.form!;
    const subject = (f.subject === OTHER ? f.other : f.subject).trim();
    this.formError = !f.classIds.length ? 'Choose a class.' : !subject ? 'Choose the subject.' : !f.text.trim() ? 'Write the homework.'
      : !f.dueDate ? 'Choose the due date.' : f.dueDate < this.date ? 'The due date can\'t be before the homework\'s date.' : '';
    if (this.formError) return;
    this.saving = true;
    try {
      const body = { subject, text: f.text.trim(), dueDate: f.dueDate };
      if (!f.savedIds) {
        if (f.id) {
          await lastValueFrom(this.api.update(f.id, body));
          f.savedIds = [f.id];
        } else {
          f.savedIds = (await lastValueFrom(this.api.create({ ...body, classIds: f.classIds, date: this.date }))).ids;
        }
      } else {
        for (const id of f.savedIds) await lastValueFrom(this.api.update(id, body));   // corrected while trying a file again
      }
      while (f.removed.length) { await lastValueFrom(this.api.removeFile(f.removed[0])); f.removed.shift(); }
      for (const u of f.files.filter(x => !x.done)) {
        u.error = null;
        try { await lastValueFrom(this.api.addFile(f.savedIds, u.file)); u.done = true; }
        catch (err: any) { u.error = err?.error?.message ?? 'Upload failed'; }
        this.cdr.markForCheck();
      }
      if (f.files.some(u => u.error)) {
        this.formError = 'The homework is saved, but a file could not be uploaded. Remove it, or press Save to try again.';
        return;
      }
      this.toast.success('Homework', f.id ? 'Saved.' : f.classIds.length > 1 ? `Given to ${f.classIds.length} classes.` : 'Homework added.');
      this.form = null;
      this.load(true);
    } catch (err: any) {
      this.formError = err?.error?.message ?? 'Could not save the homework.';
    } finally {
      this.saving = false;
      this.cdr.markForCheck();
    }
  }

  remove(): void {
    const c = this.confirmDelete!;
    this.confirmDelete = null;
    this.api.remove(c.row.id).subscribe({
      next: () => { this.toast.success('Homework', 'Deleted.'); this.load(true); },
      error: err => this.toast.error('Homework', err?.error?.message ?? 'Could not delete.')
    });
  }
}
