import { Injectable, inject } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import { Observable } from 'rxjs';
import { environment } from '../../../environments/environment';

// ── Fees Master (India schools): fee heads generated into the monthly fee invoices ──

export type FeeFrequency = 'Monthly' | 'Yearly' | 'OneTime';

export interface FeeHead {
  id: number;
  name: string;
  frequency: FeeFrequency;
  /** Yearly / one-time: "yyyy-MM-dd". */
  dueDate: string | null;
  allClasses: boolean;
  /** When allClasses. */
  amount: number;
  autoGenerate: boolean;
  isActive: boolean;
  sortOrder: number;
  /** When not allClasses: the classes it applies to, each with its amount. */
  classes: { classId: number; amount: number }[];
  /** School groups: the branch this fee is for (null = every branch). */
  branchId?: number | null;
}

export type FeeHeadSave = Omit<FeeHead, 'id' | 'sortOrder'>;

export interface FeeSessionMonth {
  year: number;
  month: number;
  label: string;
  isCurrent: boolean;
  isFuture: boolean;
  /** Fees Master lines already on invoices this month. */
  lines: number;
  children: number;
  amount: number;
}

export interface FeesMasterData {
  heads: FeeHead[];
  classes: { id: number; name: string; children: number; branchId?: number | null; branchName?: string | null }[];
  today: string;
  session: string;
  months: FeeSessionMonth[];
}

export interface GenerateResult {
  linesAdded: number;
  invoicesCreated: number;
  amountAdded: number;
}

@Injectable({ providedIn: 'root' })
export class FeeHeadsService {
  private http = inject(HttpClient);
  private api = `${environment.apiUrl}/school/fee-heads`;

  get(): Observable<FeesMasterData> { return this.http.get<FeesMasterData>(this.api); }

  save(id: number | null, head: FeeHeadSave): Observable<FeeHead> {
    return id ? this.http.put<FeeHead>(`${this.api}/${id}`, head) : this.http.post<FeeHead>(this.api, head);
  }

  delete(id: number): Observable<{ deleted: boolean; message: string }> {
    return this.http.delete<{ deleted: boolean; message: string }>(`${this.api}/${id}`);
  }

  /** Add the fees due in these months to the children's invoices (only one head with headId). */
  generate(months: { year: number; month: number }[], headId?: number): Observable<GenerateResult> {
    return this.http.post<GenerateResult>(`${this.api}/generate`, { months, headId: headId ?? null });
  }
}
