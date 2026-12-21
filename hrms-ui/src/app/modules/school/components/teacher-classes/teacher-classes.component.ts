import { ChangeDetectorRef, Component, EventEmitter, Input, OnInit, Output, inject } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { SchoolExtrasService, WEEK_DAYS } from '../../../../core/services/school-extras.service';
import { ToastService } from '../../../../core/services/toast.service';
import { TimeInputComponent } from '../../../../shared/components/time-input/time-input.component';
import { ExamsService } from '../../../../core/services/exams.service';
import { country } from '../../../../core/country';

interface Row { classId: number | null; startTime: string; endTime: string; subject: string; /** Typing a subject not on the list. */ other: boolean; }

/**
 * "Teacher's classes" (admin; Classes page and Timetable → By teacher): one teacher, the weekdays, and
 * several classes each with its own time — "Nursery-A 09:00–09:40, 1st-A 09:45–10:25" — saved as
 * timetable periods in one go. The server refuses overlaps within a class or for the same teacher.
 */
@Component({
  selector: 'app-teacher-classes',
  standalone: true,
  imports: [CommonModule, FormsModule, TimeInputComponent],
  styleUrls: ['../../school-shared.scss'],
  template: `
    <div class="modal-overlay" (click)="closed.emit()">
      <div class="modal-box tc-box" (click)="$event.stopPropagation()" role="dialog" aria-modal="true" aria-labelledby="tc-title">
        <div class="modal-header-row">
          <h5 id="tc-title"><i class="bi bi-person-video3"></i> Teacher's classes</h5>
          <button type="button" class="btn-close-modal" (click)="closed.emit()" aria-label="Close"><i class="bi bi-x-lg"></i></button>
        </div>
        <p class="text-muted small mb-3">Give one teacher several classes, each with its own time. They are added to each
          class's timetable on the days you tick, and repeat every week.</p>

        <div class="mb-3">
          <label class="form-label" for="tc-teacher">Teacher</label>
          <select id="tc-teacher" class="form-select" [(ngModel)]="teacherId">
            <option [ngValue]="null" disabled>Choose the teacher</option>
            @for (t of teachers; track t.id) { <option [ngValue]="t.id">{{ t.name }}</option> }
          </select>
        </div>

        <div class="mb-3">
          <span class="form-label d-block">Days</span>
          <div class="tc-days">
            @for (d of allDays; track d.n) {
              <label [class.on]="days.has(d.n)"><input type="checkbox" class="form-check-input" [checked]="days.has(d.n)" (change)="toggleDay(d.n)" /> {{ d.short }}</label>
            }
          </div>
        </div>

        <div class="tc-rows">
          <div class="tc-row tc-head"><span>Class</span><span>Subject</span><span>From</span><span>To</span><span></span></div>
          @for (r of rows; track $index; let i = $index) {
            <div class="tc-row" [class.bad]="badRow === i">
              <select class="form-select" [(ngModel)]="r.classId" (ngModelChange)="classChanged(r)" [attr.aria-label]="'Class of row ' + (i + 1)">
                <option [ngValue]="null" disabled>Class</option>
                @for (c of classes; track c.id) { <option [ngValue]="c.id">{{ c.name }}</option> }
              </select>
              @if (subjectsFor(r.classId).length && !r.other) {
                <select class="form-select" [ngModel]="r.subject" (ngModelChange)="pickSubject(r, $event)" [attr.aria-label]="'Subject of row ' + (i + 1)">
                  <option value="" disabled>Subject</option>
                  @for (s of subjectsFor(r.classId); track s) { <option [value]="s">{{ s }}</option> }
                  <option value="__other">Other (type it)…</option>
                </select>
              } @else {
                <div class="tc-other">
                  <input type="text" class="form-control" [(ngModel)]="r.subject" maxlength="100" placeholder="e.g. English, Games, Lunch" [attr.aria-label]="'Subject of row ' + (i + 1)" />
                  @if (subjectsFor(r.classId).length) {
                    <button type="button" class="tc-list" (click)="r.other = false; r.subject = ''" title="Choose from the list" aria-label="Choose the subject from the list"><i class="bi bi-list-ul"></i></button>
                  }
                </div>
              }
              <app-time-input [(ngModel)]="r.startTime" [attr.aria-label]="'Start of row ' + (i + 1)"></app-time-input>
              <app-time-input [(ngModel)]="r.endTime" [attr.aria-label]="'End of row ' + (i + 1)"></app-time-input>
              <button type="button" class="btn btn-sm btn-outline-danger" (click)="remove(i)" [disabled]="rows.length === 1" [attr.aria-label]="'Remove row ' + (i + 1)"><i class="bi bi-x-lg"></i></button>
            </div>
          }
        </div>
        <button type="button" class="btn btn-sm btn-outline-primary mt-2" (click)="addRow()"><i class="bi bi-plus-lg"></i> Add another class</button>

        @if (error) { <div class="alert alert-danger py-2 mt-3 mb-0">{{ error }}</div> }

        <div class="modal-actions mt-3">
          <button type="button" class="btn btn-outline-secondary" (click)="closed.emit()">Cancel</button>
          <button type="button" class="btn btn-primary" (click)="save()" [disabled]="saving">
            @if (saving) { <span class="spinner-border spinner-border-sm"></span> } Save {{ periodCount }} period{{ periodCount === 1 ? '' : 's' }}
          </button>
        </div>
      </div>
    </div>
  `,
  styles: [`
    .modal-box.tc-box { max-width: 820px; width: 96vw; overflow-y: auto; }
    .modal-box.tc-box > :not(.modal-header-row) { margin-left: 24px; margin-right: 24px; }
    .modal-box.tc-box > .modal-header-row { margin-bottom: 14px; }
    .modal-box.tc-box > .modal-actions { margin-bottom: 20px; }
    .tc-days { display: flex; gap: 6px; flex-wrap: wrap; }
    .tc-days label { display: inline-flex; gap: 6px; align-items: center; border: 1px solid #d1d5db; border-radius: 16px; padding: 4px 12px;
      font-size: 13px; font-weight: 600; cursor: pointer; margin: 0; }
    .tc-days label.on { background: #eff6ff; border-color: #2563eb; color: #1d4ed8; }
    .tc-rows { display: grid; gap: 8px; }
    .tc-row { display: grid; grid-template-columns: 1.3fr 1.5fr 135px 135px 38px; gap: 8px; align-items: center; }
    .tc-other { display: flex; gap: 4px; }
    .tc-list { border: 1px solid #d5dce8; background: #fff; border-radius: 8px; width: 38px; flex: none; color: #475569; }
    .tc-row.bad { outline: 2px solid #dc2626; outline-offset: 3px; border-radius: 6px; }
    .tc-head span { font-size: 12px; font-weight: 700; color: #6b7280; text-transform: uppercase; }
    @media (max-width: 640px) { .tc-row { grid-template-columns: 1fr 1fr; } .tc-head { display: none; } }
    .modal-actions { display: flex; justify-content: flex-end; gap: 8px; }
  `]
})
export class TeacherClassesComponent implements OnInit {
  @Input() classes: { id: number; name: string }[] = [];
  /** Start with this teacher chosen (Timetable → By teacher). */
  @Input() teacherIdStart: number | null = null;
  @Output() closed = new EventEmitter<void>();
  @Output() saved = new EventEmitter<number>();

  private extras = inject(SchoolExtrasService);
  private toast = inject(ToastService);
  private cdr = inject(ChangeDetectorRef);
  private exams = inject(ExamsService);

  readonly allDays = WEEK_DAYS;
  teachers: { id: number; name: string }[] = [];
  teacherId: number | null = null;
  days = new Set<number>([1, 2, 3, 4, 5]);
  rows: Row[] = [{ classId: null, startTime: '09:00', endTime: '09:40', subject: '', other: false }];
  /** India: each class's subjects (Exams & Subjects); empty elsewhere, so the subject is typed. */
  private subjects: { name: string; classIds: number[] }[] = [];

  subjectsFor(classId: number | null): string[] {
    const all = this.subjects.filter(s => classId != null && s.classIds.includes(classId)).map(s => s.name);
    return all.length ? all : this.subjects.map(s => s.name);
  }

  pickSubject(r: Row, value: string): void {
    if (value === '__other') { r.other = true; r.subject = ''; } else r.subject = value;
  }

  /** A new class: keep the subject only if that class takes it too. */
  classChanged(r: Row): void {
    if (!r.other && r.subject && !this.subjectsFor(r.classId).includes(r.subject)) r.subject = '';
  }
  error = '';
  badRow: number | null = null;
  saving = false;

  ngOnInit(): void {
    this.teacherId = this.teacherIdStart;
    this.extras.timetableTeachers().subscribe({ next: t => { this.teachers = t; this.cdr.markForCheck(); }, error: () => {} });
    if (country().code === 'IN')
      this.exams.setup().subscribe({
        next: d => { this.subjects = d.subjects.filter(s => s.isActive).map(s => ({ name: s.name, classIds: s.classIds })); this.cdr.markForCheck(); },
        error: () => {}   // no subjects yet: the subject is typed
      });
  }

  get periodCount(): number { return this.rows.length * this.days.size; }

  toggleDay(n: number): void { this.days.has(n) ? this.days.delete(n) : this.days.add(n); }

  /** The next row starts 5 minutes after the last one ends, as long as the last one. */
  addRow(): void {
    const last = this.rows[this.rows.length - 1];
    const toMin = (t: string) => { const [h, m] = (t || '09:00').split(':').map(Number); return h * 60 + m; };
    const fromMin = (n: number) => `${String(Math.min(23, Math.floor(n / 60))).padStart(2, '0')}:${String(n % 60).padStart(2, '0')}`;
    const len = Math.max(5, toMin(last.endTime) - toMin(last.startTime));
    const start = toMin(last.endTime) + 5;
    this.rows.push({ classId: null, startTime: fromMin(start), endTime: fromMin(start + len), subject: last.subject, other: last.other });
  }

  remove(i: number): void { this.rows.splice(i, 1); this.badRow = null; }

  save(): void {
    this.error = ''; this.badRow = null;
    if (!this.teacherId) { this.error = 'Choose the teacher.'; return; }
    if (!this.days.size) { this.error = 'Tick at least one day.'; return; }
    for (const [i, r] of this.rows.entries()) {
      if (!r.classId) { this.badRow = i; this.error = `Row ${i + 1}: choose the class.`; return; }
      if (!r.startTime || !r.endTime || r.endTime <= r.startTime) { this.badRow = i; this.error = `Row ${i + 1}: the end time must be after the start time.`; return; }
      if (!r.subject.trim()) { this.badRow = i; this.error = `Row ${i + 1}: choose the subject.`; return; }
    }
    this.saving = true;
    this.extras.assignTeacher({
      teacherEmployeeId: this.teacherId,
      days: [...this.days].sort(),
      rows: this.rows.map(r => ({ classId: r.classId!, startTime: r.startTime, endTime: r.endTime, subject: r.subject.trim() }))
    }).subscribe({
      next: r => {
        this.saving = false;
        const name = this.teachers.find(t => t.id === this.teacherId)?.name ?? 'The teacher';
        this.toast.success("Teacher's classes", `${name}: ${r.added} period(s) added to the timetable.`);
        this.saved.emit(this.teacherId!);
      },
      error: err => {
        this.saving = false;
        const e = err?.error;
        this.badRow = typeof e?.row === 'number' ? e.row : null;
        const msg = e?.error?.message ?? e?.message ?? 'Could not save.';
        this.error = this.badRow != null ? `Row ${this.badRow + 1}: ${msg}` : msg;
        this.cdr.markForCheck();
      }
    });
  }
}
