import { Injectable } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import { BehaviorSubject, Observable, of } from 'rxjs';
import { catchError, tap } from 'rxjs/operators';
import { environment } from '../../../environments/environment';

/** A branch of a school group (Master → Branches). */
export interface Branch {
  id: number;
  name: string;
  code: string | null;
  address: string | null;
  phone: string | null;
  isActive: boolean;
  sortOrder: number;
  classes: number;
  students: number;
  staff: number;
}

/** GET /api/branches: the branches this admin may pick, and whether they are a branch admin. */
export interface BranchInfo {
  isBranchAdmin: boolean;
  /** The branch the server limited this request to (a branch admin's own, or the one picked). */
  currentBranchId: number | null;
  branches: Branch[];
}

export interface BranchRequest {
  name: string;
  code?: string | null;
  address?: string | null;
  phone?: string | null;
  isActive?: boolean;
}

/** The branch picked at the top (head office). Each company has its own web address, so its own storage. */
const KEY = 'hrms.branchId';

/** The picked branch, sent with every request as X-Branch-Id (null = all branches). */
export function selectedBranchId(): number | null {
  try {
    const v = Number(localStorage.getItem(KEY));
    return Number.isInteger(v) && v > 0 ? v : null;
  } catch { return null; }
}

/**
 * School groups with several branches at one web address. The head office picks a branch in the
 * header (or "All branches"); a branch admin always works in their own. The server decides what
 * each request may see — the choice here only narrows it.
 */
@Injectable({ providedIn: 'root' })
export class BranchService {
  private api = `${environment.apiUrl}/branches`;
  private infoSubject = new BehaviorSubject<BranchInfo | null>(null);
  readonly info$ = this.infoSubject.asObservable();
  private loaded = false;

  constructor(private http: HttpClient) {}

  get info(): BranchInfo | null { return this.infoSubject.value; }

  /** The company has branches (the selector and branch fields show). */
  get hasBranches(): boolean { return (this.infoSubject.value?.branches.length ?? 0) > 0; }

  /** This login is a branch admin (no HR / payroll / settings pages). */
  get isBranchAdmin(): boolean { return !!this.infoSubject.value?.isBranchAdmin; }

  /** The branch the pages are showing (a branch admin's own, or the one picked); null = all branches. */
  get currentBranchId(): number | null { return this.infoSubject.value?.currentBranchId ?? null; }

  get currentBranch(): Branch | null {
    const id = this.currentBranchId;
    return id == null ? null : this.infoSubject.value?.branches.find(b => b.id === id) ?? null;
  }

  /** Admins only (others get a 403, which leaves "no branches"). */
  load(force = false): Observable<BranchInfo | null> {
    if (this.loaded && !force) return of(this.infoSubject.value);
    this.loaded = true;
    return this.http.get<BranchInfo>(this.api).pipe(
      tap(info => {
        // A picked branch that was deleted or switched off: back to all branches
        const picked = selectedBranchId();
        if (picked != null && !info.isBranchAdmin && !info.branches.some(b => b.id === picked && b.isActive)) {
          this.forget();
          info = { ...info, currentBranchId: null };
        }
        this.infoSubject.next(info);
      }),
      catchError(() => { this.loaded = false; return of(null); })
    );
  }

  /** Pick a branch (null = all branches) and reload, so every page shows that branch. */
  select(branchId: number | null): void {
    try {
      if (branchId == null) localStorage.removeItem(KEY); else localStorage.setItem(KEY, String(branchId));
    } catch { /* storage unavailable: stays on all branches */ }
    window.location.reload();
  }

  /** On logout: the next login starts on all branches. */
  forget(): void {
    try { localStorage.removeItem(KEY); } catch { /* ignore */ }
    this.loaded = false;
    this.infoSubject.next(null);
  }

  create(req: BranchRequest): Observable<{ id: number; movedClasses: number }> {
    return this.http.post<{ id: number; movedClasses: number }>(this.api, req).pipe(tap(() => this.load(true).subscribe()));
  }

  update(id: number, req: BranchRequest): Observable<{ id: number }> {
    return this.http.put<{ id: number }>(`${this.api}/${id}`, req).pipe(tap(() => this.load(true).subscribe()));
  }

  delete(id: number): Observable<void> {
    return this.http.delete<void>(`${this.api}/${id}`).pipe(tap(() => this.load(true).subscribe()));
  }
}
