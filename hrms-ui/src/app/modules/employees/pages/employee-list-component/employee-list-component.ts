import { Component, OnInit, ChangeDetectorRef, inject } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { EmployeeService } from '../../../../core/services/employee.service';
import { DepartmentService } from '../../../../core/services/department.service';
import { AuthService } from '../../../../core/services/auth.service';
import { ToastService } from '../../../../core/services/toast.service';
import { Employee } from '../../../../core/models/employee.model';
import { ConfirmModalComponent } from '../../../../shared/components/confirm-modal/confirm-modal.component';
import { photoUrl } from '../../../../core/utils/photo-url';
import { defaultAvatar } from '../../../../core/avatar';
import { country } from '../../../../core/country';
import { saveBlob } from '../../../../core/file-preview';
import { SchoolService } from '../../../../core/services/school.service';

@Component({
  selector: 'app-employee-list',
  standalone: true,
  imports: [CommonModule, FormsModule, ConfirmModalComponent, RouterLink],
  templateUrl: './employee-list-component.html',
  styleUrl: './employee-list-component.scss'
})
export class EmployeeListComponent implements OnInit {
  employees: Employee[] = [];

  // Search / filters (client-side; the list is the whole company)
  search = '';
  department = '';
  status: '' | 'active' | 'inactive' = '';

  /** Department names from Master → Departments (loaded below). */
  private masterDepartments: string[] = [];

  /** Every department (from the master list) plus any an employee is still assigned to. */
  get departments(): string[] {
    const fromEmployees = this.employees.map(e => e.departmentName).filter((d): d is string => !!d);
    return [...new Set([...this.masterDepartments, ...fromEmployees])].sort((a, b) => a.localeCompare(b));
  }

  get filteredEmployees(): Employee[] {
    const q = this.search.trim().toLowerCase();
    return this.employees.filter(e =>
      (!this.department || e.departmentName === this.department) &&
      (!this.status || (this.status === 'active') === e.isActive) &&
      (!q || [e.name, e.employeeCode, e.email, e.icPassport, e.phone, e.designation]
              .some(v => (v ?? '').toString().toLowerCase().includes(q))));
  }

  // ── Staff ID cards (India): one person, the ticked ones, or everyone shown ──
  readonly isIndia = country().code === 'IN';
  get showCards(): boolean { return this.isIndia && this.isAdmin; }
  picked = new Set<number>();
  printing = false;

  /** Who the header button prints: the ticked people, else every active one shown. */
  get cardIds(): number[] {
    const shown = this.filteredEmployees;
    const ticked = shown.filter(e => this.picked.has(e.id));
    return (ticked.length ? ticked : shown.filter(e => e.isActive)).map(e => e.id);
  }
  get pickedCount(): number { return this.filteredEmployees.filter(e => this.picked.has(e.id)).length; }
  get allPicked(): boolean { return this.filteredEmployees.length > 0 && this.pickedCount === this.filteredEmployees.length; }

  pick(id: number, on: boolean): void { on ? this.picked.add(id) : this.picked.delete(id); }
  pickAll(on: boolean): void { this.filteredEmployees.forEach(e => this.pick(e.id, on)); }

  idCards(ids: number[], name = 'Staff-ID-Cards'): void {
    if (!ids.length) { this.toast.warning('ID cards', 'No active staff to print.'); return; }
    this.printing = true;
    this.employeeService.idCards(ids).subscribe({
      next: b => { this.printing = false; saveBlob(b, `${name}.pdf`); this.cdr.detectChanges(); },
      error: () => { this.printing = false; this.toast.error('ID cards', 'Could not make the ID cards.'); this.cdr.detectChanges(); }
    });
  }

  clearFilters(): void { this.search = ''; this.department = ''; this.status = ''; }
  loading = false;
  isAdmin = false;

  // Confirmation modal state
  showConfirmModal = false;
  confirmModalTitle = '';
  confirmModalMessage = '';
  confirmModalVariant: 'danger' | 'warning' | 'info' = 'danger';
  pendingDeleteId: number | null = null;
  pendingDeleteName = '';
  sendingId: number | null = null;   // employee whose login email is being sent
  readonly photoUrl = photoUrl;   // uploaded photo → browser address
  readonly defaultAvatar = defaultAvatar;   // drawn picture when there is no photo
  /** School features on: the page is called "Staff". */
  isSchool = false;
  /** One person: "Teacher/Staff" in a school, "Employee" elsewhere. */
  get noun(): string { return this.isSchool ? 'Teacher/Staff' : 'Employee'; }

  constructor(
    private employeeService: EmployeeService,
    private authService: AuthService,
    private router: Router,
    private toast: ToastService,
    private cdr: ChangeDetectorRef,
    private departmentService: DepartmentService,
    private schoolService: SchoolService
  ) {}

  private route = inject(ActivatedRoute);

  ngOnInit(): void {
    this.isAdmin = this.authService.isAdmin();
    // Top bar search: /employees?q=…
    this.route.queryParamMap.subscribe(q => { const term = q.get('q'); if (term != null) { this.search = term; this.cdr.markForCheck(); } });
    this.schoolService.me$.subscribe(me => { this.isSchool = !!me?.enabled; this.cdr.markForCheck(); });
    this.schoolService.loadMe().subscribe();
    this.loadEmployees();
    this.departmentService.getActive().subscribe({
      next: (list) => { this.masterDepartments = list.map(d => d.name); this.cdr.detectChanges(); },
      error: () => { /* the filter still lists the employees' own departments */ }
    });
  }

  loadEmployees(): void {
    this.loading = true;
    // Admin sees all records (active + inactive), User sees only their own
    this.employeeService.getAll(this.isAdmin).subscribe({
      next: (data) => {
        this.employees = data;
        this.loading = false;
        this.cdr.detectChanges();
      },
      error: (err) => {
        // Only show error toast for actual server errors
        // 404 = Not Found (empty data) - don't show error
        // 200 with empty array = Success with no data - don't show error
        if (err.status && err.status !== 404 && err.status !== 204) {
          const errorMsg = err?.error?.message || err?.message || 'Could not load employees.';
          this.toast.error('Load Failed', errorMsg);
        }
        // Always set loading to false and show empty state
        this.employees = [];
        this.loading = false;
        this.cdr.detectChanges();
      }
    });
  }

  addEmployee(): void { this.router.navigate(['/employees/add']); }
  editEmployee(id: number): void { this.router.navigate(['/employees/edit', id]); }

  /** Email the employee a "Set my password" link (new login if they have none). */
  sendLoginEmail(emp: Employee): void {
    if (!emp.email) { this.toast.warning('No email', `${emp.name} has no email address.`); return; }
    this.sendingId = emp.id;
    this.employeeService.sendWelcome(emp.id).subscribe({
      next: res => {
        this.sendingId = null;
        this.toast.success('Login email sent', `Username ${res.username}. A "Set my password" link was emailed to ${res.email}.`);
        this.cdr.detectChanges();
      },
      error: err => {
        this.sendingId = null;
        this.toast.error('Login email not sent', err?.error?.message ?? 'Please try again.');
        this.cdr.detectChanges();
      }
    });
  }

  deleteEmployee(id: number, name: string): void {
    this.pendingDeleteId = id;
    this.pendingDeleteName = name;
    this.confirmModalTitle = `Delete ${this.noun}`;
    this.confirmModalMessage = `Are you sure you want to delete "${name}"? This action cannot be undone.`;
    this.confirmModalVariant = 'danger';
    this.showConfirmModal = true;
  }

  onConfirmDelete(): void {
    if (!this.pendingDeleteId) return;
    this.employeeService.delete(this.pendingDeleteId).subscribe({
      next: () => {
        this.toast.success(`${this.noun} Deleted`, `${this.pendingDeleteName} has been removed.`);
        this.pendingDeleteId = null;
        this.pendingDeleteName = '';
        this.loadEmployees();
      },
      error: (err: any) => {
        this.toast.error('Delete Failed', err?.error?.message ?? 'Failed to delete.');
        this.pendingDeleteId = null;
        this.pendingDeleteName = '';
      }
    });
  }

  onCancelDelete(): void {
    this.pendingDeleteId = null;
    this.pendingDeleteName = '';
  }
}
