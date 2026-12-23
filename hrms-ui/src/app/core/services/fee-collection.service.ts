import { Injectable, inject } from '@angular/core';
import { HttpClient, HttpParams } from '@angular/common/http';
import { Observable } from 'rxjs';
import { FeeCheque } from './fee-cheques.service';
import { environment } from '../../../environments/environment';

// ── Fee Collection (India schools): collect several months at once, split payments, advance ──

export interface CollectionStudentRow {
  id: number;
  fullName: string;
  admissionNo: string | null;
  className: string | null;
  parent: string | null;
  phone: string | null;
  /** "Boy" / "Girl" and the photo's version (null = no photo): the picture beside the name. */
  gender?: string | null;
  photoUpdatedAt?: string | null;
  /** Due up to this month. */
  due: number;
  advance: number;
}

export interface DueMonth {
  id: number;
  invoiceNo: string;
  year: number;
  month: number;
  label: string;
  /** Term-wise fees: "Tuition fee — Term 1 (2026-27)", Tuition / Transport / Admission, the term; null for monthly invoices. */
  title?: string | null;
  category?: string | null;
  /** "Tuition fee", "Transport fee", "Registration fee"… */
  kind?: string;
  termNo?: number | null;
  dueDate?: string;
  lines: { description: string; amount: number }[];
  total: number;
  amountPaid: number;
  balance: number;
  isFuture: boolean;
  isOverdue: boolean;
}

/** What the counter shows before money is taken; the payment boxes open by themselves only for "Due". */
export interface CounterStatus {
  state: 'Due' | 'Paid' | 'NotDueYet' | 'ChequeWaiting' | 'NoFees';
  /** "2026-27", the latest year with fees; billed and paid are of that year. */
  year: string | null;
  billed: number;
  paid: number;
  lastReceipt: { id: number; receiptNo: string; familyReceiptNo: string | null; paidOn: string } | null;
  next: { label: string; balance: number; dueDate: string } | null;
  /** All paid: the year's invoices (fees paid together are one). */
  invoices: { id: number; invoiceNo: string; label: string; total: number }[];
}

export interface CollectionStudent {
  student: {
    id: number; fullName: string; admissionNo: string | null; isActive: boolean; className: string | null; classId?: number | null;
    gender?: string | null; photoUpdatedAt?: string | null;
    parents: { fullName: string; relationship: string; phone: string | null }[];
  };
  months: DueMonth[];
  /** Term-wise fees: total / paid / balance per kind of fee ("Other" = monthly fees). */
  totals?: { category: string; kind: string; total: number; paid: number; balance: number }[];
  advance: number;
  advanceHistory: { createdAt: string; amount: number; description: string }[];
  receipts: { id: number; receiptNo: string; familyReceiptNo?: string | null; paidOn: string; amountReceived: number; advanceUsed: number; advanceAdded: number; methods: string; status: string }[];
  /** Cheques waiting for the bank; their fees are still due. */
  cheques?: FeeCheque[];
  /** India; missing from an older server = the payment boxes always show. */
  status?: CounterStatus | null;
  today: string;
  methods: string[];
}

export interface CollectPayment {
  method: string; amount: number; reference: string | null;
  /** Cheque: its bank and the date written on it (reference = its number). */
  bankName?: string | null; chequeDate?: string | null;
}

export interface CollectBody {
  studentId: number;
  invoiceIds: number[];
  payments: CollectPayment[];
  useAdvance: boolean;
  paidOn: string | null;
  note: string | null;
  /** Family payment: brothers and sisters paid together with studentId. */
  studentIds?: number[];
  /** Family payment: the child whose advance keeps money left over. */
  advanceStudentId?: number | null;
}

/** A child and their brothers and sisters (children sharing a parent), for a family payment. */
export interface FamilyMember {
  id: number;
  fullName: string;
  admissionNo: string | null;
  className: string | null;
  due: number;
  advance: number;
}

export interface FeeReceiptView {
  id: number;
  receiptNo: string;
  studentId: number;
  paidOn: string;
  amountReceived: number;
  advanceUsed: number;
  advanceAdded: number;
  methods: string;
  /** What the money was for: "Tuition fee", "Registration fee"… */
  paidFor?: string | null;
  note: string | null;
  status: 'Active' | 'Cancelled';
  cancelReason: string | null;
  recordedByName: string;
  studentName: string;
  admissionNo: string | null;
  className: string | null;
  parentName: string | null;
  advanceBalance: number;
  months: { month: string; fees: string; paid: number; balanceLeft: number }[];
  /** Cheques taken with this collection: they wait for the bank. Only cheques = no receipt yet (id 0). */
  cheques?: FeeCheque[];
  /** Family payment: the family receipt number and each child's receipt in it. */
  familyReceiptNo?: string | null;
  children?: { id: number; receiptNo: string; studentId: number; studentName: string; amountReceived: number; advanceUsed: number; advanceAdded: number; status: string }[];
}

export interface CollectionDay {
  date: string;
  count: number;
  total: number;
  receipts: { id: number; receiptNo: string; familyReceiptNo?: string | null; studentId: number; studentName: string; className: string | null;
              amountReceived: number; advanceUsed: number; advanceAdded: number; methods: string; status: string; recordedByName: string }[];
}

export type ReceiptFormat = 'a4' | 'a5' | 'thermal';

@Injectable({ providedIn: 'root' })
export class FeeCollectionService {
  private http = inject(HttpClient);
  private api = `${environment.apiUrl}/school/fee-collection`;

  search(q: string): Observable<CollectionStudentRow[]> {
    return this.http.get<CollectionStudentRow[]>(`${this.api}/search`, { params: new HttpParams().set('q', q) });
  }
  student(id: number): Observable<CollectionStudent> { return this.http.get<CollectionStudent>(`${this.api}/students/${id}`); }
  collect(body: CollectBody): Observable<FeeReceiptView> { return this.http.post<FeeReceiptView>(`${this.api}/collect`, body); }
  receipt(id: number): Observable<FeeReceiptView> { return this.http.get<FeeReceiptView>(`${this.api}/receipts/${id}`); }
  cancel(id: number, reason: string): Observable<FeeReceiptView> {
    return this.http.post<FeeReceiptView>(`${this.api}/receipts/${id}/cancel`, { reason });
  }
  day(date?: string): Observable<CollectionDay> {
    return this.http.get<CollectionDay>(`${this.api}/day`, { params: date ? new HttpParams().set('date', date) : undefined });
  }
  family(id: number): Observable<FamilyMember[]> { return this.http.get<FamilyMember[]>(`${this.api}/students/${id}/family`); }
  familyReceipt(familyNo: string): Observable<FeeReceiptView> {
    return this.http.get<FeeReceiptView>(`${this.api}/family/${encodeURIComponent(familyNo)}`);
  }
  familyPdf(familyNo: string, format: ReceiptFormat, duplicate = false): Observable<Blob> {
    return this.http.get(`${this.api}/family/${encodeURIComponent(familyNo)}/pdf`, { params: new HttpParams().set('format', format).set('duplicate', duplicate), responseType: 'blob' });
  }
  /** duplicate: a reprint, marked "DUPLICATE". */
  receiptPdf(id: number, format: ReceiptFormat, duplicate = false): Observable<Blob> {
    return this.http.get(`${this.api}/receipts/${id}/pdf`, { params: new HttpParams().set('format', format).set('duplicate', duplicate), responseType: 'blob' });
  }
}
