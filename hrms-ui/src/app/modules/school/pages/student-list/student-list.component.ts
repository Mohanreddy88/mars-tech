import { ChangeDetectorRef, Component, OnInit, inject } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { SchoolService, SchoolClass, Student, ageText, sameStandard } from '../../../../core/services/school.service';
import { AdmissionService } from '../../../../core/services/admission.service';
import { CertificatesService } from '../../../../core/services/certificates.service';
import { ToastService } from '../../../../core/services/toast.service';
import { country } from '../../../../core/country';
import { formatPhone } from '../../../../shared/phone';
import { SchoolAvatarComponent } from '../../../../shared/components/school-avatar/school-avatar.component';

/**
 * Sidebar → Students (admin): every student in one list with search, class filter and "show left".
 * Click a student for their own page (details, parents, documents) and Edit from there.
 * India: tick students to give them certificates together, or (a class picked) "Change section" moves them; "Details to fill in"
 * lists the students with something missing (e.g. after an import).
 */
@Component({
  selector: 'app-student-list',
  standalone: true,
  imports: [CommonModule, FormsModule, RouterLink, SchoolAvatarComponent],
  template: `
    <div class="school-page">
      <div class="page-header">
        <div>
          <h3>{{ isIndia ? 'Students' : 'Children' }}</h3>
          <p>All {{ isIndia ? 'students' : 'children' }} of the school. Click a name to see the full details and edit.</p>
        </div>
      </div>

      <div class="stat-tiles">
        <div class="stat-tile"><i class="bi bi-people-fill"></i><div><div class="label">Studying</div><div class="value">{{ activeCount }}</div></div></div>
        <div class="stat-tile tone-green"><i class="bi bi-gender-male"></i><div><div class="label">Boys</div><div class="value">{{ boys }}</div></div></div>
        <div class="stat-tile tone-amber"><i class="bi bi-gender-female"></i><div><div class="label">Girls</div><div class="value">{{ girls }}</div></div></div>
        <div class="stat-tile"><i class="bi bi-easel2"></i><div><div class="label">Classes</div><div class="value">{{ classCount }}</div></div></div>
      </div>

      <div class="filters-row">
        <input type="search" class="form-control search" [(ngModel)]="search" (ngModelChange)="saveQuery()"
               [placeholder]="'Search name, admission no., parent or phone'" aria-label="Search students" />
        <select class="form-select" [(ngModel)]="classId" (ngModelChange)="saveQuery(); load()" aria-label="Class">
          <option [ngValue]="null">All classes</option>
          @for (c of classes; track c.id) { <option [ngValue]="c.id">{{ c.name }}</option> }
        </select>
        <label class="check"><input type="checkbox" class="form-check-input" [(ngModel)]="includeInactive" (ngModelChange)="saveQuery(); load()" />
          Show students who left</label>
        @if (isIndia) {
          <label class="check"><input type="checkbox" class="form-check-input" [(ngModel)]="incompleteOnly" (ngModelChange)="saveQuery(); loadMissing()" />
            Details to fill in</label>
        }
        <span class="count">{{ rows.length }} {{ rows.length === 1 ? 'student' : 'students' }}</span>
      </div>

      @if (canPick) {
        <div class="move-bar">
          @if (!picked.size) {
            <span class="cell-sub">Tick students to give them certificates{{ sections.length ? ' or move them to another section' : '' }}.
              @if (classId && !sections.length) { To change sections, this class needs another section (School → Classes). }</span>
          } @else {
            <strong>{{ picked.size }} selected</strong>
            <button type="button" class="btn btn-sm btn-primary" (click)="certificates()"><i class="bi bi-award"></i> Issue certificate</button>
            @if (sections.length) { <button type="button" class="btn btn-sm btn-outline-primary" (click)="openMove()"><i class="bi bi-arrow-left-right"></i> Change section</button> }
            <button type="button" class="btn btn-sm btn-outline-secondary" (click)="picked.clear()">Clear</button>
          }
        </div>
      }

      <div class="table-card">
        @if (loading) {
          <div class="p-4 text-center text-muted"><span class="spinner-border spinner-border-sm me-1"></span> Loading…</div>
        } @else if (!rows.length) {
          <div class="p-4 text-center text-muted">{{ students.length ? 'No student matches the search.' : 'No students yet.' }}</div>
        } @else {
          <div class="table-responsive">
            <table class="table align-middle mb-0">
              <thead><tr>
                @if (canPick) {
                  <th class="pick"><input type="checkbox" class="form-check-input" [checked]="allPicked" (change)="pickAll()" aria-label="Select all students shown" /></th>
                }
                <th>Student</th><th>Class</th><th>Gender / age</th><th>Parents</th><th>Status</th><th class="text-end"></th>
              </tr></thead>
              <tbody>
                @for (s of rows; track s.id) {
                  <tr class="click-row" (click)="open(s)" (keydown.enter)="open(s)" tabindex="0" [attr.aria-label]="'Open ' + s.fullName">
                    @if (canPick) {
                      <td class="pick" (click)="$event.stopPropagation()" (keydown.enter)="$event.stopPropagation()">
                        @if (s.isActive) { <input type="checkbox" class="form-check-input" [checked]="picked.has(s.id)" (change)="pick(s)" [attr.aria-label]="'Select ' + s.fullName" /> }
                      </td>
                    }
                    <td>
                      <div class="who">
                        <app-school-avatar kind="students" [id]="s.id" [version]="s.photoUpdatedAt" [name]="s.fullName" [gender]="s.gender" [size]="36" />
                        <div>
                          <a class="name" [routerLink]="['/school/student', s.id]" (click)="$event.stopPropagation()">{{ s.fullName }}</a>
                          <div class="cell-sub">{{ s.admissionNo ? 'Adm. no. ' + s.admissionNo : 'No admission no.' }}</div>
                        </div>
                      </div>
                    </td>
                    <td>{{ s.className || '—' }}@if (s.rollNo) { <div class="cell-sub">Roll no. {{ s.rollNo }}</div> }</td>
                    <td>{{ s.gender || '—' }}@if (s.dateOfBirth) { <div class="cell-sub">{{ age(s.dateOfBirth) }}</div> }</td>
                    <td>
                      @for (p of s.parents; track p.id) {
                        <div class="parent">{{ p.fullName }} <span class="cell-sub">({{ p.relationship }}{{ p.phone ? ' · ' + phone(p.phone) : '' }})</span></div>
                      } @empty { <span class="text-muted">—</span> }
                    </td>
                    <td>
                      @if (s.isActive) { <span class="badge bg-success-subtle text-success">Studying</span> }
                      @else { <span class="badge bg-secondary-subtle text-secondary">Left</span>
                        @if (tcs.get(s.id); as no) { <div class="cell-sub">TC {{ no }} issued</div> } }
                      @if (incompleteOnly && missing.get(s.id); as m) { <div class="cell-sub">Missing: {{ m.join(', ') }}</div> }
                    </td>
                    <td class="text-end"><i class="bi bi-chevron-right text-muted"></i></td>
                  </tr>
                }
              </tbody>
            </table>
          </div>
        }
      </div>
    </div>

    @if (moving) {
      <div class="modal-overlay" (click)="closeMove()">
        <div class="modal-box" (click)="$event.stopPropagation()" role="dialog" aria-label="Change section">
          <div class="modal-header-row">
            <h5><i class="bi bi-arrow-left-right"></i> Change section</h5>
            <button class="btn-close-modal" (click)="closeMove()" aria-label="Close"><i class="bi bi-x-lg"></i></button>
          </div>
          <div class="modal-form">
            <p class="mb-2">Move <strong>{{ picked.size }} {{ picked.size === 1 ? 'student' : 'students' }}</strong> from {{ current?.name }} to:</p>
            @for (c of sections; track c.id) {
              <label class="section-choice" [class.on]="target === c.id">
                <input type="radio" name="section" [value]="c.id" [(ngModel)]="target" /> <strong>{{ c.name }}</strong>
                <span class="cell-sub">{{ c.studentCount }} {{ c.studentCount === 1 ? 'student' : 'students' }} now</span>
              </label>
            }
            <p class="cell-sub mt-2 mb-0">Fees, attendance and marks stay with the student. Their roll numbers are cleared: give new ones in the new section.</p>
            @if (moveError) { <div class="alert alert-danger py-2 mt-2 mb-0">{{ moveError }}</div> }
          </div>
          <div class="modal-footer-row">
            <button class="btn btn-secondary" (click)="closeMove()" [disabled]="saving">Cancel</button>
            <button class="btn btn-primary" (click)="move()" [disabled]="!target || saving">
              @if (saving) { <span class="spinner-border spinner-border-sm me-1"></span> } Move
            </button>
          </div>
        </div>
      </div>
    }
  `,
  styleUrls: ['../../school-shared.scss'],
  styles: [`
    .filters-row { display: flex; flex-wrap: wrap; align-items: center; gap: 12px; margin-bottom: 14px; }
    .filters-row .search { max-width: 340px; }
    .filters-row select { max-width: 200px; }
    .check { display: inline-flex; align-items: center; gap: 6px; font-size: 13px; margin: 0; }
    .count { margin-left: auto; font-size: 13px; color: #64748b; }
    .click-row { cursor: pointer; }
    .click-row:hover td { background: var(--area-tint, #f8fafc); }
    .who { display: flex; align-items: center; gap: 10px; }
    .name { font-weight: 600; color: #0f172a; text-decoration: none; }
    .name:hover { text-decoration: underline; }
    .cell-sub { font-size: 12px; color: #64748b; }
    .parent { font-size: 13px; }
    .move-bar { display: flex; align-items: center; gap: 10px; min-height: 34px; margin-bottom: 10px; }
    .pick { width: 38px; }
    .section-choice { display: flex; align-items: center; gap: 10px; padding: 10px 12px; margin-bottom: 8px; border: 1px solid #e2e8f0; border-radius: 8px; cursor: pointer; }
    .section-choice.on { border-color: var(--area, #2563eb); background: var(--area-tint, #f8fafc); }
  `]
})
export class StudentListComponent implements OnInit {
  private school = inject(SchoolService);
  private admission = inject(AdmissionService);
  private certificatesApi = inject(CertificatesService);
  private toast = inject(ToastService);
  private router = inject(Router);
  private route = inject(ActivatedRoute);
  private cdr = inject(ChangeDetectorRef);

  readonly isIndia = country().code === 'IN';
  readonly age = ageText;
  readonly phone = formatPhone;

  classes: SchoolClass[] = [];
  students: Student[] = [];
  classId: number | null = null;
  includeInactive = false;
  search = '';
  loading = true;

  // ── India: details still to fill in ──
  incompleteOnly = false;
  missing = new Map<number, string[]>();

  /** India: the TC number of students who have one. */
  tcs = new Map<number, string>();

  // ── India: several students together: certificates, or another section of their class ──
  readonly picked = new Set<number>();
  moving = false;
  saving = false;
  target: number | null = null;
  moveError = '';

  get current(): SchoolClass | undefined { return this.classes.find(c => c.id === this.classId); }
  get canPick(): boolean { return this.isIndia && this.students.length > 0; }
  get sections(): SchoolClass[] {
    const now = this.current;
    return now ? this.classes.filter(c => c.id !== now.id && sameStandard(c, now)) : [];
  }
  private get pickable(): Student[] { return this.rows.filter(s => s.isActive); }
  get allPicked(): boolean { const p = this.pickable; return p.length > 0 && p.every(s => this.picked.has(s.id)); }

  pick(s: Student): void { if (!this.picked.delete(s.id)) this.picked.add(s.id); }
  pickAll(): void {
    const all = this.allPicked;
    for (const s of this.pickable) { if (all) this.picked.delete(s.id); else this.picked.add(s.id); }
  }

  /** School → Certificates with the ticked students. */
  certificates(): void {
    if (this.picked.size > 200) { this.toast.error('Certificates', 'Choose at most 200 students at once.'); return; }
    this.router.navigate(['/school/certificates'], { queryParams: { tab: 'issue', ids: [...this.picked].join(',') } });
  }

  openMove(): void {
    this.target = this.sections.length === 1 ? this.sections[0].id : null;
    this.moveError = '';
    this.moving = true;
  }
  closeMove(): void { if (!this.saving) this.moving = false; }

  move(): void {
    if (!this.target) return;
    const to = this.sections.find(c => c.id === this.target)?.name;
    this.saving = true;
    this.moveError = '';
    this.admission.changeSection([...this.picked], this.target).subscribe({
      next: r => {
        this.saving = false;
        this.moving = false;
        this.toast.success('Section changed', `${r.moved} ${r.moved === 1 ? 'student' : 'students'} moved to ${to}.`);
        this.loadClasses();
        this.load();
      },
      error: err => { this.saving = false; this.moveError = err?.error?.message ?? 'Could not change the section.'; this.cdr.markForCheck(); }
    });
  }

  loadMissing(): void {
    if (!this.incompleteOnly) return;
    this.admission.incomplete().subscribe({
      next: list => { this.missing = new Map(list.map(x => [x.id, x.missing])); this.cdr.markForCheck(); },
      error: err => { this.toast.error('Students', err?.error?.message ?? 'Could not load the missing details.'); this.cdr.markForCheck(); }
    });
  }

  private loadClasses(): void {
    this.school.getClasses().subscribe({ next: c => { this.classes = c.filter(x => x.isActive); this.cdr.markForCheck(); }, error: () => {} });
  }

  ngOnInit(): void {
    // Back from a student's page: the same search and filters (kept in the address)
    const q = this.route.snapshot.queryParamMap;
    this.search = q.get('q') ?? '';
    this.classId = q.get('classId') ? +q.get('classId')! : null;
    this.includeInactive = q.get('left') === '1';
    this.incompleteOnly = this.isIndia && q.get('missing') === '1';
    this.loadClasses();
    this.loadMissing();
    if (this.isIndia) this.certificatesApi.tcGiven().subscribe({ next: l => { this.tcs = new Map(l.map(t => [t.studentId, t.tcNo])); this.cdr.markForCheck(); }, error: () => {} });
    this.load();
  }

  load(): void {
    this.loading = true;
    this.picked.clear();   // only students shown can be ticked
    this.school.getStudents(this.classId, this.includeInactive).subscribe({
      next: s => { this.students = s; this.loading = false; this.cdr.markForCheck(); },
      error: err => {
        this.loading = false;
        this.toast.error('Students', err?.error?.message ?? 'Could not load the students.');
        this.cdr.markForCheck();
      }
    });
  }

  /** Filters in the address bar (replaceUrl), so Back from a student returns to the same list. */
  saveQuery(): void {
    this.router.navigate([], {
      relativeTo: this.route, replaceUrl: true,
      queryParams: { q: this.search.trim() || null, classId: this.classId, left: this.includeInactive ? 1 : null, missing: this.incompleteOnly ? 1 : null }
    });
  }

  get rows(): Student[] {
    const q = this.search.trim().toLowerCase();
    const digits = q.replace(/\D/g, '');
    return this.students.filter(s => !this.incompleteOnly || this.missing.has(s.id)).filter(s => !q
      || s.fullName.toLowerCase().includes(q)
      || (s.admissionNo ?? '').toLowerCase().includes(q)
      || s.parents.some(p => p.fullName.toLowerCase().includes(q) || (digits.length >= 4 && (p.phone ?? '').includes(digits))));
  }

  get activeCount(): number { return this.students.filter(s => s.isActive).length; }
  get boys(): number { return this.students.filter(s => s.isActive && s.gender === 'Boy').length; }
  get girls(): number { return this.students.filter(s => s.isActive && s.gender === 'Girl').length; }
  get classCount(): number { return new Set(this.students.filter(s => s.isActive && s.classId).map(s => s.classId)).size; }

  open(s: Student): void { this.router.navigate(['/school/student', s.id]); }
}
