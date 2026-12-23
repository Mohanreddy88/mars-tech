import { Injectable, inject } from '@angular/core';
import { HttpClient, HttpParams } from '@angular/common/http';
import { Observable } from 'rxjs';
import { environment } from '../../../environments/environment';

// ── Term-wise fees (India): the year's fee structure and each child's fee plan ──

export type FeeCategory = 'Tuition' | 'Transport' | 'Admission';
export type StructureItemKind = 'Transport' | 'OneTime' | 'Deposit';

export interface StructureClass { classId: number; className?: string | null; amount: number; }
export interface StructureItem { id?: number | null; kind: StructureItemKind; name: string; amount: number; }
export interface StructureTerm { id?: number; category: 'Tuition' | 'Transport'; termNo?: number; name: string; dueDate: string; percent: number; }

export interface FeeStructure {
  id: number;
  academicYearId: number;
  yearName: string | null;
  branchId: number | null;
  name: string;
  notes: string | null;
  /** Children's fee plans made from it. */
  plans: number;
  classes: StructureClass[];
  items: StructureItem[];
  terms: StructureTerm[];
}

export interface FeeStructureSave {
  academicYearId: number;
  branchId?: number | null;
  name: string;
  notes: string | null;
  classes: { classId: number; amount: number }[];
  items: StructureItem[];
  terms: StructureTerm[];
}

export interface YearOption { id: number; name: string; isCurrent: boolean; startDate?: string; endDate?: string; }

export interface FeeStructuresData {
  years: YearOption[];
  yearId: number | null;
  classes: { id: number; name: string; branchId: number | null; branchName: string | null; /** "Nursery-A" → "Nursery": sections of one class share a fee. */ standard: string | null }[];
  /** School groups: set when the page is limited to one branch. */
  branchId: number | null;
  structures: FeeStructure[];
  childrenWithoutFees: number;
}

export interface FeeQuote {
  years: YearOption[];
  yearId: number | null;
  structure: FeeStructure | null;
  tuition: number | null;
}

export interface PlanInvoice {
  id: number; invoiceNo: string; title: string | null; category: FeeCategory | null; termNo: number | null;
  dueDate: string; total: number; amountPaid: number; balance: number; status: string; sentAt: string | null;
}

export interface FeePlan {
  id: number;
  studentId: number;
  academicYearId: number;
  yearName: string;
  classId: number | null;
  className: string | null;
  tuitionFee: number;
  discount: number;
  discountReason: string | null;
  /** Fee concession: who gave it and when (given once, then read-only). */
  discountByName: string | null;
  discountAt: string | null;
  netTuition: number;
  transportItemId: number | null;
  transportName: string | null;
  transportFee: number;
  notes: string | null;
  createdByName: string;
  createdAt: string;
  invoices: PlanInvoice[];
  total: number;
  paid: number;
  balance: number;
}

export interface FeePlanSave {
  studentId: number;
  academicYearId: number;
  classId: number | null;
  /** Null = the class's fee from the structure. */
  tuitionFee: number | null;
  discount: number;
  discountReason: string | null;
  transportItemId: number | null;
  /** Null = the slab's fee. */
  transportFee: number | null;
  notes: string | null;
  /** Admission only: one-time fees and the deposit to bill now. */
  admissionItemIds?: number[] | null;
}

export interface Money3 { total: number; paid: number; balance: number; }

export interface StudentBalance {
  id: number;
  fullName: string;
  admissionNo: string | null;
  className: string | null;
  parent: string | null;
  phone: string | null;
  /** "Boy" / "Girl" and the photo's version: the picture beside the name. */
  gender?: string | null;
  photoUpdatedAt?: string | null;
  tuition: Money3;
  transport: Money3;
  other: Money3;
  total: number;
  paid: number;
  balance: number;
  dueNow: number;
  advance: number;
  /** A cheque from this student waits for the bank. */
  chequeWaiting?: boolean;
}

export interface BalancesData {
  students: StudentBalance[];
  count: number;
  summary: { total: number; paid: number; balance: number; dueNow: number; withBalance: number };
}

/** The fee each term pays, in whole rupees, the last term taking what rounding leaves (as the API does). */
export function splitByPercent(total: number, percents: number[]): number[] {
  const n = percents.length;
  if (n === 0) return [];
  const sum = percents.reduce((a, b) => a + b, 0);
  const out = new Array<number>(n).fill(0);
  if (sum <= 0) { out[n - 1] = total; return out; }
  let given = 0;
  for (let i = 0; i < n - 1; i++) { out[i] = Math.round(total * percents[i] / sum); given += out[i]; }
  out[n - 1] = Math.round((total - given) * 100) / 100;
  return out;
}

export const ITEM_KIND_LABEL: Record<StructureItemKind, string> = {
  Transport: 'Transport slab', OneTime: 'One-time fee (at admission)', Deposit: 'Refundable deposit'
};

@Injectable({ providedIn: 'root' })
export class FeeStructureService {
  private http = inject(HttpClient);
  private api = `${environment.apiUrl}/school/fee-structures`;
  private collection = `${environment.apiUrl}/school/fee-collection`;

  get(yearId?: number | null): Observable<FeeStructuresData> {
    return this.http.get<FeeStructuresData>(this.api, { params: yearId ? new HttpParams().set('yearId', yearId) : undefined });
  }

  quote(yearId: number | null, classId: number | null, branchId?: number | null): Observable<FeeQuote> {
    let p = new HttpParams();
    if (yearId) p = p.set('yearId', yearId);
    if (classId) p = p.set('classId', classId);
    if (branchId) p = p.set('branchId', branchId);
    return this.http.get<FeeQuote>(`${this.api}/quote`, { params: p });
  }

  create(body: FeeStructureSave): Observable<FeeStructure> { return this.http.post<FeeStructure>(this.api, body); }
  update(id: number, body: FeeStructureSave): Observable<FeeStructure> { return this.http.put<FeeStructure>(`${this.api}/${id}`, body); }
  delete(id: number): Observable<void> { return this.http.delete<void>(`${this.api}/${id}`); }
  copy(id: number, toYearId: number, increasePercent: number): Observable<FeeStructure> {
    return this.http.post<FeeStructure>(`${this.api}/${id}/copy`, { toYearId, increasePercent });
  }

  plans(studentId: number): Observable<FeePlan[]> { return this.http.get<FeePlan[]>(`${this.api}/plans/${studentId}`); }
  createPlan(body: FeePlanSave): Observable<{ plan: FeePlan; invoiceIds: number[] }> {
    return this.http.post<{ plan: FeePlan; invoiceIds: number[] }>(`${this.api}/plans`, body);
  }
  updatePlan(id: number, body: FeePlanSave): Observable<{ plan: FeePlan; invoiceIds: number[] }> {
    return this.http.put<{ plan: FeePlan; invoiceIds: number[] }>(`${this.api}/plans/${id}`, body);
  }
  /** Fee concession on the tuition, given once. */
  concession(planId: number, amount: number, reason: string | null): Observable<{ plan: FeePlan; invoiceIds: number[] }> {
    return this.http.post<{ plan: FeePlan; invoiceIds: number[] }>(`${this.api}/plans/${planId}/concession`, { amount, reason });
  }
  nextYear(academicYearId: number, keepDiscount: boolean): Observable<{ created: number; skipped: string[] }> {
    return this.http.post<{ created: number; skipped: string[] }>(`${this.api}/plans/next-year`, { academicYearId, keepDiscount });
  }

  /** Tell the parents about invoices (notification, push, email with the PDF). */
  sendInvoices(invoiceIds: number[]): Observable<{ sent: number; emailed: number }> {
    return this.http.post<{ sent: number; emailed: number }>(`${environment.apiUrl}/school/fees/invoices/send`,
      { year: 0, month: 0, invoiceIds, resend: false });
  }

  /** pending: 'due' = fees due by today, 'balance' = any balance left, null = everyone. */
  balances(q: string | null, classId: number | null, pending: 'due' | 'balance' | null = null): Observable<BalancesData> {
    let p = new HttpParams();
    if (q?.trim()) p = p.set('q', q.trim());
    if (classId) p = p.set('classId', classId);
    if (pending) p = p.set('pending', pending);
    return this.http.get<BalancesData>(`${this.collection}/balances`, { params: p });
  }

  /** The fees the call list can be limited to (tuition, transport, each admission fee…), with their terms. */
  callListOptions(): Observable<CallListOptions> { return this.http.get<CallListOptions>(`${this.collection}/call-list/options`); }

  /**
   * Excel: the students with the chosen fees pending and both parents' phone numbers.
   * kinds: "Tuition", "Tuition:2", "item:Caution deposit"… (empty = every fee); dueBy: "yyyy-MM-dd" (null = whole year).
   */
  callList(kinds: string[], dueBy: string | null, classId: number | null): Observable<Blob> {
    let p = new HttpParams();
    kinds.forEach(k => p = p.append('kinds', k));
    if (dueBy) p = p.set('dueBy', dueBy);
    if (classId) p = p.set('classId', classId);
    return this.http.get(`${this.collection}/call-list`, { params: p, responseType: 'blob' });
  }
}

export interface CallListOptions {
  today: string;
  kinds: { key: string; label: string; terms: { no: number; name: string }[] }[];
}
