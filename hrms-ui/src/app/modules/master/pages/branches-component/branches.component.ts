import { Component, OnInit, ChangeDetectorRef } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { RouterModule } from '@angular/router';
import { BranchService, Branch, BranchRequest } from '../../../../core/services/branch.service';
import { ToastService } from '../../../../core/services/toast.service';

/**
 * Master → Branches: a school group's branches at one web address. The head office adds them; then
 * picks a branch at the top of every page (or "All branches"). Branch admins are set under Master → Users.
 */
@Component({
  selector: 'app-branches',
  standalone: true,
  imports: [CommonModule, FormsModule, RouterModule],
  templateUrl: './branches.component.html',
  styleUrl: './branches.component.scss'
})
export class BranchesComponent implements OnInit {
  branches: Branch[] = [];
  loading = true;
  saving = false;
  /** The branch being edited (id 0 = new), or null when the form is closed. */
  editing: (BranchRequest & { id: number }) | null = null;
  error = '';

  constructor(private branchService: BranchService, private toast: ToastService, private cdr: ChangeDetectorRef) {}

  ngOnInit(): void { this.load(); }

  load(): void {
    this.loading = true;
    this.branchService.load(true).subscribe(info => {
      this.branches = info?.branches ?? [];
      this.loading = false;
      this.cdr.markForCheck();
    });
  }

  add(): void {
    this.error = '';
    this.editing = { id: 0, name: '', code: '', address: '', phone: '', isActive: true };
  }

  edit(b: Branch): void {
    this.error = '';
    this.editing = { id: b.id, name: b.name, code: b.code ?? '', address: b.address ?? '', phone: b.phone ?? '', isActive: b.isActive };
  }

  cancel(): void { this.editing = null; }

  save(): void {
    const e = this.editing;
    if (!e) return;
    if (!e.name?.trim()) { this.error = 'Enter the branch name.'; return; }
    this.saving = true;
    this.error = '';
    const first = this.branches.length === 0 && e.id === 0;
    const done = (msg: string) => {
      this.saving = false;
      this.editing = null;
      this.toast.success('Branches', msg);
      this.load();
    };
    const fail = (err: any) => {
      this.saving = false;
      this.error = err?.error?.message ?? 'Could not save the branch.';
      this.cdr.markForCheck();
    };
    if (e.id === 0) {
      this.branchService.create(e).subscribe({
        next: () => done(first
          ? `${e.name} added. Your existing classes, children and staff are now in this branch.`
          : `${e.name} added.`),
        error: fail
      });
    } else {
      this.branchService.update(e.id, e).subscribe({ next: () => done(`${e.name} saved.`), error: fail });
    }
  }

  remove(b: Branch): void {
    if (!confirm(`Delete the branch ${b.name}? This only works for a branch with no classes, children, staff or branch admins.`)) return;
    this.branchService.delete(b.id).subscribe({
      next: () => { this.toast.success('Branches', `${b.name} deleted.`); this.load(); },
      error: err => this.toast.error('Branches', err?.error?.message ?? 'Could not delete the branch.')
    });
  }
}
