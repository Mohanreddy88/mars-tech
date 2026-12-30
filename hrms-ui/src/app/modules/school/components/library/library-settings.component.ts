import { ChangeDetectorRef, Component, EventEmitter, OnInit, Output, inject } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { LibraryCategory, LibraryService, LibrarySettings } from '../../../../core/services/library.service';
import { ToastService } from '../../../../core/services/toast.service';

/** Library settings (head office): the rules, who the librarians are, and the categories. */
@Component({
  selector: 'app-library-settings',
  standalone: true,
  imports: [FormsModule],
  styleUrls: ['../../school-shared.scss'],
  styles: [`.hint { font-size: 12.5px; color: #6b7280; margin: 4px 0 10px; } .rules { width: 100%; font-size: 14px; margin-bottom: 12px; th, td { padding: 6px 8px 6px 0; font-weight: 500; } thead th { font-size: 12.5px; color: #64748b; } input { width: 90px; padding: 8px 10px; border: 1.5px solid #d1d5db; border-radius: 8px; } }
    .cats { border: 1px solid #e5e7eb; border-radius: 10px; max-height: 240px; overflow-y: auto; } .cat { display: flex; align-items: center; gap: 12px; padding: 7px 12px; font-size: 14px; border-bottom: 1px solid #f1f5f9; &:last-child { border: 0; } input[type="text"] { flex: 1; min-width: 0; border: 1px solid transparent; border-radius: 7px; padding: 5px 8px; background: none; &:hover, &:focus { border-color: #d1d5db; background: #fff; } } label { display: flex; gap: 6px; align-items: center; font-size: 12.5px; color: #475569; margin: 0; } }
    .new { display: flex; gap: 8px; margin-top: 10px; input { flex: 1; padding: 8px 12px; border: 1.5px solid #d1d5db; border-radius: 8px; font-size: 14px; } }`],
  template: `
    <div class="modal-overlay"><div class="modal-box" role="dialog" aria-label="Library settings">
      <div class="modal-header-row"><h5>Library settings</h5><button class="btn-close-modal" (click)="closed.emit(changed)" [disabled]="busy" aria-label="Close"><i class="bi bi-x-lg"></i></button></div>
      <div class="modal-form">
        @if (error) { <div class="alert alert-danger py-2">{{ error }}</div> }
        @if (s; as s) {
          <div class="section-title mt-0">Rules</div>
          <table class="rules"><thead><tr><th></th><th>Books at a time</th><th>Days to keep</th></tr></thead><tbody>
            <tr><th>Children</th><td><input type="number" min="1" max="50" [(ngModel)]="s.rules.studentBooks" aria-label="Books at a time, children" /></td><td><input type="number" min="1" max="365" [(ngModel)]="s.rules.studentDays" aria-label="Days to keep, children" /></td></tr>
            <tr><th>Staff</th><td><input type="number" min="1" max="50" [(ngModel)]="s.rules.staffBooks" aria-label="Books at a time, staff" /></td><td><input type="number" min="1" max="365" [(ngModel)]="s.rules.staffDays" aria-label="Days to keep, staff" /></td></tr>
            <tr><th>Can be renewed</th><td colspan="2"><input type="number" min="0" max="20" [(ngModel)]="s.rules.renewals" aria-label="Renewals" /> times</td></tr></tbody></table>
          <div class="hint">A return date on a holiday moves to the next school day. Books given out already keep their date.</div>
          <div class="section-title">Librarians</div>
          <div class="hint">Admins always can. Staff you tick run the library: books, giving out, stock check and reports. They don't see fees.</div>
          <div class="pick-list">@for (p of s.staff; track p.userId) { <label><input type="checkbox" [(ngModel)]="p.chosen" /> {{ p.name }}</label> } @empty { <div class="hint p-2">No staff logins found.</div> }</div>
          <div class="section-title">Categories</div>
          <div class="cats">@for (c of s.categories; track c.id) { <div class="cat"><input type="text" maxlength="60" [value]="c.name" (change)="rename(c, $any($event.target))" [disabled]="busy" [attr.aria-label]="'Category ' + c.name" /><label><input type="checkbox" [checked]="c.isActive" [disabled]="busy" (change)="send({ id: c.id, name: c.name, isActive: !c.isActive })" /> In use</label></div> }</div>
          <form class="new" (ngSubmit)="send({ id: null, name: newName.trim(), isActive: true })"><input type="text" name="newName" maxlength="60" [(ngModel)]="newName" placeholder="New category" aria-label="New category" autocomplete="off" /><button class="btn btn-outline-primary" [disabled]="busy || !newName.trim()">Add</button></form>
        } @else if (!error) { <div class="text-center py-4"><div class="spinner-border text-primary"></div></div> }
      </div>
      <div class="modal-footer-row"><button class="btn btn-secondary" (click)="closed.emit(changed)" [disabled]="busy">Close</button>
        <button class="btn btn-primary" (click)="save()" [disabled]="!s || busy">@if (busy) { <span class="spinner-border spinner-border-sm me-1"></span> } Save</button></div>
    </div></div>`
})
export class LibrarySettingsComponent implements OnInit {
  @Output() closed = new EventEmitter<boolean>();
  private api = inject(LibraryService);
  private toast = inject(ToastService);
  private cdr = inject(ChangeDetectorRef);
  s: LibrarySettings | null = null;
  newName = '';
  busy = false;
  changed = false;
  error = '';
  private failed = (err: { error?: { message?: string } }) => { this.busy = false; this.error = err?.error?.message ?? 'Could not save. Check the numbers.'; this.cdr.markForCheck(); };

  ngOnInit(): void { this.api.settings().subscribe({ next: s => { this.s = s; this.cdr.markForCheck(); }, error: this.failed }); }

  /** Categories are saved at once; the rest with Save. */
  rename(c: LibraryCategory, box: HTMLInputElement): void {
    const name = box.value.trim();
    if (!name) box.value = c.name; else if (name !== c.name) this.send({ id: c.id, name, isActive: c.isActive });
  }
  send(c: { id: number | null; name: string; isActive: boolean }): void {
    if (!c.name) return;
    this.busy = true; this.error = '';
    this.api.saveCategory(c).subscribe({
      next: saved => {
        const list = this.s!.categories, i = list.findIndex(x => x.id === saved.id);
        if (i < 0) { list.push(saved); this.newName = ''; } else list[i] = saved;
        this.busy = false; this.changed = true; this.cdr.markForCheck();
      }, error: this.failed
    });
  }
  save(): void {
    this.busy = true; this.error = '';
    this.api.saveSettings(this.s!.rules, this.s!.staff.filter(p => p.chosen).map(p => p.userId)).subscribe({ next: () => { this.toast.success('Library', 'Settings saved.'); this.closed.emit(true); }, error: this.failed });
  }
}
