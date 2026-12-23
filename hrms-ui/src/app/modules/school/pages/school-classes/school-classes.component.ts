import { Component, OnInit, ChangeDetectorRef, inject } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { Router, RouterModule } from '@angular/router';
import { Observable } from 'rxjs';
import { SchoolService, SchoolClass } from '../../../../core/services/school.service';
import { EmployeeService } from '../../../../core/services/employee.service';
import { ToastService } from '../../../../core/services/toast.service';
import { ConfirmModalComponent } from '../../../../shared/components/confirm-modal/confirm-modal.component';
import { BranchService, Branch } from '../../../../core/services/branch.service';
import { country } from '../../../../core/country';
import { AdmissionService, RollOrder, saveBlob } from '../../../../core/services/admission.service';
import { TeacherClassesComponent } from '../../components/teacher-classes/teacher-classes.component';

/** School → Classes (admin): PG, N1, N2, K1, K2 … and each class's teacher. */
@Component({
  selector: 'app-school-classes',
  standalone: true,
  imports: [CommonModule, FormsModule, RouterModule, ConfirmModalComponent, TeacherClassesComponent],
  templateUrl: './school-classes.component.html',
  styleUrls: ['../../school-shared.scss'],
  styles: [`
    .order-col { width: 64px; white-space: nowrap; }
    .btn-order { width: 24px; height: 24px; padding: 0; border: 1px solid #e2e8f0; border-radius: 6px; background: #fff; color: var(--area, #1e3a8a); font-size: 12px;
      &:hover:not(:disabled) { background: var(--area-tint, #eef2ff); } &:disabled { opacity: .35; } }
  `]
})
export class SchoolClassesComponent implements OnInit {
  private school = inject(SchoolService);
  private router = inject(Router);
  private employees = inject(EmployeeService);
  private admission = inject(AdmissionService);
  private toast = inject(ToastService);
  private cdr = inject(ChangeDetectorRef);
  private branchService = inject(BranchService);

  /** School groups: the head office on "All branches" picks each class's branch (otherwise it is the branch shown). */
  branches: Branch[] = [];
  get pickBranch(): boolean { return this.branches.length > 0 && !this.branchService.isBranchAdmin && this.branchService.currentBranchId == null; }
  /** Teachers of the class's branch (or not tied to a branch). */
  get branchTeachers(): { id: number; name: string }[] {
    const b = this.form.branchId;
    return this.teachers.filter(t => !this.pickBranch || b == null || t.branchId == null || t.branchId === b);
  }

  classes: SchoolClass[] = [];
  /** "Teacher's classes": one teacher, several classes each with its own time (timetable periods). */
  showAssign = false;
  get activeClasses(): { id: number; name: string }[] { return this.classes.filter(c => c.isActive).map(c => ({ id: c.id, name: c.name })); }
  /** Saved: open that teacher's week on the Timetable page. */
  assigned(teacherId: number): void {
    this.showAssign = false;
    this.router.navigate(['/school/timetable'], { queryParams: { teacherId } });
  }

  // ── Search and filters ──
  search = '';
  /** One class ("c:12"), or every section of a standard ("s:Nursery"). */
  filterClass: string | null = null;
  filterMedium: string | null = null;
  filterBranchId: number | null = null;
  filterStatus: 'all' | 'active' | 'inactive' = 'all';
  onlyNoTeacher = false;

  /** The classes matching the search box (class, section, teacher, note) and the filters. */
  get shownClasses(): SchoolClass[] {
    const q = this.search.trim().toLowerCase();
    return this.classes.filter(c =>
      (!q || c.name.toLowerCase().includes(q) || (c.description ?? '').toLowerCase().includes(q)
        || (c.classTeacherName ?? '').toLowerCase().includes(q) || (c.teacherNames ?? []).some(n => n.toLowerCase().includes(q)))
      && (this.filterClass == null || this.filterClass === `c:${c.id}` || this.filterClass === `s:${this.standardOf(c)}`)
      && (this.filterMedium == null || c.medium === this.filterMedium)
      && (this.filterBranchId == null || c.branchId === this.filterBranchId)
      && (this.filterStatus === 'all' || c.isActive === (this.filterStatus === 'active'))
      && (!this.onlyNoTeacher || !c.classTeacherName));
  }

  /** The standard a class belongs to; "Nursery B" typed by name counts as Nursery too. */
  private standardOf(c: SchoolClass): string | null {
    const first = c.name.trim().split(/[ -]/)[0].toLowerCase();
    return c.standard || (this.standardLevels.find(s => s.toLowerCase() === first) ?? null);
  }

  /** The class filter: every class in the school's order; a standard with several sections also gets an "all sections" line before them. */
  get classChoices(): { value: string; label: string }[] {
    const list = this.classes.filter(c => this.filterBranchId == null || c.branchId === this.filterBranchId);
    const count = new Map<string, number>();
    for (const c of list) { const s = this.standardOf(c); if (s) count.set(s, (count.get(s) ?? 0) + 1); }
    const seen = new Set<string>();
    const out: { value: string; label: string }[] = [];
    for (const c of list) {
      const s = this.standardOf(c);
      if (s && !seen.has(s) && count.get(s)! > 1) out.push({ value: `s:${s}`, label: `${s} (all sections)` });
      if (s) seen.add(s);
      const branch = this.pickBranch && this.filterBranchId == null && c.branchName ? ` · ${c.branchName}` : '';
      out.push({ value: `c:${c.id}`, label: `${c.name}${branch}${c.isActive ? '' : ' (inactive)'}` });
    }
    return out;
  }
  /** Drops the class filter when its class is gone (deleted, or not in the branch picked). */
  checkClassFilter(): void {
    if (this.filterClass != null && !this.classChoices.some(o => o.value === this.filterClass)) this.filterClass = null;
  }

  get mediumsInUse(): string[] { return [...new Set(this.classes.map(c => c.medium).filter((m): m is string => !!m))].sort(); }
  get noTeacherCount(): number { return this.classes.filter(c => c.isActive && !c.classTeacherName).length; }

  // ── Order ──
  ordering = false;
  /** The arrows show while every class is listed (no search or filter on). */
  get canOrder(): boolean { return this.classes.length > 1 && this.shownClasses.length === this.classes.length; }
  /** "After …" choices of the form: the other classes (of the class's branch). */
  get placeChoices(): SchoolClass[] {
    return this.classes.filter(c => c.id !== this.editId && (!this.pickBranch || this.form.branchId == null || c.branchId === this.form.branchId));
  }

  move(index: number, by: 1 | -1): void {
    const list = [...this.classes];
    const to = index + by;
    if (to < 0 || to >= list.length) return;
    [list[index], list[to]] = [list[to], list[index]];
    this.classes = list;
    this.saveOrder(this.school.orderClasses(list.map(c => c.id)));
  }

  autoOrder(): void { this.saveOrder(this.school.autoOrderClasses(), true); }

  private saveOrder(req: Observable<void>, reload = false): void {
    this.ordering = true;
    req.subscribe({
      next: () => {
        this.ordering = false;
        if (reload) { this.toast.success('Classes', 'The classes are in automatic order again.'); this.load(); }
        this.cdr.markForCheck();
      },
      error: err => { this.ordering = false; this.toast.error('Classes', err?.error?.message ?? 'Could not save the order.'); this.load(); }
    });
  }

  clearFilters(): void {
    this.search = '';
    this.filterClass = this.filterMedium = null;
    this.filterBranchId = null;
    this.filterStatus = 'all';
    this.onlyNoTeacher = false;
  }
  teachers: { id: number; name: string; branchId?: number | null }[] = [];
  loading = true;

  showModal = false;
  editId: number | null = null;
  saving = false;
  modalError = '';
  form = this.blank();

  confirmDelete: SchoolClass | null = null;

  /** India schools: "Set up standard classes" (Play … 12th with sections, as Indian schools name them). */
  readonly isIndia = country().code === 'IN';
  readonly standardLevels = ['Play', 'Nursery', 'LKG', 'UKG', '1st', '2nd', '3rd', '4th', '5th', '6th', '7th', '8th', '9th', '10th', '11th', '12th'];
  readonly standardSections = ['A', 'B', 'C', 'D', 'E'];
  readonly mediums = ['English', 'Telugu', 'Urdu', 'Hindi'];
  standard: { from: string; to: string; sections: Set<string>; medium: string; busy: boolean; branchId: number | null } | null = null;

  openStandard(): void { this.standard = { from: 'Play', to: '12th', sections: new Set(['A']), medium: 'English', busy: false, branchId: null }; }

  toggleSection(s: string): void {
    const set = this.standard!.sections;
    set.has(s) ? set.delete(s) : set.add(s);
  }

  /** How many classes the choice makes (shown on the button). */
  standardCount(): number {
    const st = this.standard;
    if (!st) return 0;
    const a = this.standardLevels.indexOf(st.from), b = this.standardLevels.indexOf(st.to);
    return b < a ? 0 : (b - a + 1) * Math.max(1, st.sections.size);
  }

  createStandard(): void {
    const st = this.standard;
    if (!st || this.standardCount() === 0) return;
    st.busy = true;
    this.school.createStandardClasses(st.from, st.to, [...st.sections], st.medium, st.branchId).subscribe({
      next: r => {
        this.standard = null;
        this.toast.success('Classes', r.added
          ? `${r.added} class${r.added === 1 ? '' : 'es'} added${r.skipped ? `, ${r.skipped} already there` : ''}.`
          : 'Those classes are already there.');
        this.load();
      },
      error: err => { st.busy = false; this.toast.error('Classes', err?.error?.message ?? 'Could not add the classes.'); this.cdr.markForCheck(); }
    });
  }

  ngOnInit(): void {
    this.branchService.load().subscribe(i => { this.branches = (i?.branches ?? []).filter(b => b.isActive); this.cdr.markForCheck(); });
    this.load();
    this.employees.getAll().subscribe({
      next: (list: any) => {
        const items: any[] = Array.isArray(list) ? list : (list?.items ?? list?.data ?? []);
        this.teachers = items.filter(e => e.isActive !== false)
          .map(e => ({ id: e.id, name: e.name, branchId: e.branchId ?? null }))
          .sort((a, b) => a.name.localeCompare(b.name));
        this.cdr.markForCheck();
      },
      error: () => {}
    });
  }

  load(): void {
    this.loading = true;
    this.school.getClasses().subscribe({
      next: c => { this.classes = c; this.checkClassFilter(); this.loading = false; this.cdr.markForCheck(); },
      error: err => {
        this.loading = false;
        this.toast.error('Load Failed', err?.error?.message ?? 'Could not load classes.');
        this.cdr.markForCheck();
      }
    });
  }

  blank() {
    return {
      name: '', description: '', classTeacherId: null as number | null, teacherIds: [] as number[], sortOrder: 0, isActive: true,
      // India: standard + section + medium ("6th-B")
      standard: null as string | null, section: null as string | null, medium: null as string | null,
      // School groups: the class's branch (head office on "All branches")
      branchId: null as number | null,
      // Place in the lists: null = automatic / unchanged, 0 = first, else after that class
      placeAfterId: null as number | null
    };
  }

  /** India: the name follows the standard and section until the office types its own. */
  private nameFollows = true;

  onStandardChange(): void {
    if (this.nameFollows && this.form.standard)
      this.form.name = this.form.section ? `${this.form.standard}-${this.form.section}` : this.form.standard;
  }

  onNameTyped(): void {
    const auto = this.form.standard ? (this.form.section ? `${this.form.standard}-${this.form.section}` : this.form.standard) : '';
    this.nameFollows = this.form.name === auto;
  }

  /** India: the class's ID cards (10 per A4 page). */
  idCards(c: SchoolClass): void {
    this.admission.idCards(c.id).subscribe({
      next: b => saveBlob(b, `ID-Cards-${c.name}.pdf`),
      error: err => this.toast.error('ID cards', err?.error?.message ?? 'Could not make the ID cards.')
    });
  }

  // ── Roll numbers (India, current academic year) ──
  roll: { cls: SchoolClass; order: RollOrder; busy: boolean } | null = null;
  readonly rollOrders: { key: RollOrder; label: string }[] = [
    { key: 'name', label: 'By name (A–Z)' },
    { key: 'admissionNo', label: 'By admission number' },
    { key: 'girlsFirst', label: 'Girls first, then boys (each by name)' },
    { key: 'boysFirst', label: 'Boys first, then girls (each by name)' },
  ];

  assignRolls(): void {
    const r = this.roll;
    if (!r) return;
    r.busy = true;
    this.admission.rollNumbers(r.cls.id, r.order).subscribe({
      next: res => {
        this.roll = null;
        this.toast.success('Roll Numbers', res.count ? `${r.cls.name}: roll numbers 1 to ${res.count} given.` : `${r.cls.name} has no children.`);
        this.cdr.markForCheck();
      },
      error: err => { r.busy = false; this.toast.error('Roll Numbers', err?.error?.message ?? 'Could not give roll numbers.'); this.cdr.markForCheck(); }
    });
  }

  toggleTeacher(id: number, on: boolean): void {
    this.form.teacherIds = on ? [...this.form.teacherIds, id] : this.form.teacherIds.filter(x => x !== id);
  }

  openCreate(): void {
    this.editId = null;
    this.form = this.blank();
    if (this.isIndia) this.form.medium = 'English';
    this.nameFollows = true;
    this.modalError = '';
    this.showModal = true;
  }

  openEdit(c: SchoolClass): void {
    this.editId = c.id;
    this.form = { name: c.name, description: c.description ?? '', classTeacherId: c.classTeacherId, teacherIds: [...(c.teacherIds ?? [])], sortOrder: c.sortOrder, isActive: c.isActive,
      standard: c.standard ?? null, section: c.section ?? null, medium: c.medium ?? null, branchId: c.branchId ?? null, placeAfterId: null };
    this.nameFollows = false;
    this.onNameTyped();
    this.modalError = '';
    this.showModal = true;
  }

  save(): void {
    if (!this.form.name.trim()) { this.modalError = 'Enter the class name.'; return; }
    this.saving = true;
    const body = { ...this.form, name: this.form.name.trim(), classTeacherId: this.form.classTeacherId || null,
      teacherIds: this.form.teacherIds.filter(t => t !== this.form.classTeacherId),
      // India: no standard = a free-named class (clears a standard saved before)
      section: this.form.standard ? this.form.section : null,
      clearStandard: this.isIndia && !this.form.standard };
    const req = this.editId ? this.school.updateClass(this.editId, body) : this.school.createClass(body);
    req.subscribe({
      next: () => {
        this.saving = false;
        this.showModal = false;
        this.toast.success(this.editId ? 'Class Updated' : 'Class Added', body.name);
        this.load();
        this.school.loadMe(true).subscribe();   // the class teacher's menu may change
      },
      error: err => {
        this.saving = false;
        this.modalError = err?.error?.message ?? 'Could not save the class.';
        this.cdr.markForCheck();
      }
    });
  }

  remove(): void {
    const c = this.confirmDelete;
    this.confirmDelete = null;
    if (!c) return;
    this.school.deleteClass(c.id).subscribe({
      next: () => { this.toast.success('Deleted', `${c.name} was removed.`); this.load(); },
      error: err => this.toast.error('Delete Failed', err?.error?.message ?? 'Could not delete the class.')
    });
  }
}
