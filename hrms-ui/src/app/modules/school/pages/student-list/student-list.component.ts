import { ChangeDetectorRef, Component, OnInit, inject } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { SchoolService, SchoolClass, Student, ageText } from '../../../../core/services/school.service';
import { ToastService } from '../../../../core/services/toast.service';
import { country } from '../../../../core/country';
import { formatPhone } from '../../../../shared/phone';
import { SchoolAvatarComponent } from '../../../../shared/components/school-avatar/school-avatar.component';

/**
 * Sidebar → Students (admin): every student in one list with search, class filter and "show left".
 * Click a student for their own page (details, parents, documents) and Edit from there.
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
        <div class="header-actions">
          <a class="btn btn-primary" routerLink="/school/registrations/children" [queryParams]="{ new: 1 }">
            <i class="bi bi-person-plus"></i> {{ isIndia ? 'New admission' : 'New registration' }}
          </a>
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
        <span class="count">{{ rows.length }} {{ rows.length === 1 ? 'student' : 'students' }}</span>
      </div>

      <div class="table-card">
        @if (loading) {
          <div class="p-4 text-center text-muted"><span class="spinner-border spinner-border-sm me-1"></span> Loading…</div>
        } @else if (!rows.length) {
          <div class="p-4 text-center text-muted">{{ students.length ? 'No student matches the search.' : 'No students yet.' }}</div>
        } @else {
          <div class="table-responsive">
            <table class="table align-middle mb-0">
              <thead><tr>
                <th>Student</th><th>Class</th><th>Gender / age</th><th>Parents</th><th>Status</th><th class="text-end"></th>
              </tr></thead>
              <tbody>
                @for (s of rows; track s.id) {
                  <tr class="click-row" (click)="open(s)" (keydown.enter)="open(s)" tabindex="0" [attr.aria-label]="'Open ' + s.fullName">
                    <td>
                      <div class="who">
                        <app-school-avatar kind="students" [id]="s.id" [version]="s.photoUpdatedAt" [name]="s.fullName" [size]="36" />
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
                      @else { <span class="badge bg-secondary-subtle text-secondary">Left</span> }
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
  `]
})
export class StudentListComponent implements OnInit {
  private school = inject(SchoolService);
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

  ngOnInit(): void {
    // Back from a student's page: the same search and filters (kept in the address)
    const q = this.route.snapshot.queryParamMap;
    this.search = q.get('q') ?? '';
    this.classId = q.get('classId') ? +q.get('classId')! : null;
    this.includeInactive = q.get('left') === '1';
    this.school.getClasses().subscribe({ next: c => { this.classes = c.filter(x => x.isActive); this.cdr.markForCheck(); }, error: () => {} });
    this.load();
  }

  load(): void {
    this.loading = true;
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
      queryParams: { q: this.search.trim() || null, classId: this.classId, left: this.includeInactive ? 1 : null }
    });
  }

  get rows(): Student[] {
    const q = this.search.trim().toLowerCase();
    const digits = q.replace(/\D/g, '');
    return this.students.filter(s => !q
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
