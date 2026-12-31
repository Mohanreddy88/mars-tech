import { Injectable, inject } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import { map, Observable } from 'rxjs';
import { environment } from '../../../environments/environment';

// ── School → Certificates (India): TC, bonafide, conduct, fee paid and date of birth certificates ──

/** 'TC', 'Bonafide', 'Conduct', 'FeePaid', 'BirthDate' or one of the school's own ('Own1'…). */
export type CertificateType = string;

export interface CertificateChoice { type: CertificateType; label: string; icon: string; /** Own certificates: the boxes to fill in. */ blanks: string[]; own: boolean; }

const BUILT_IN: Record<string, [label: string, icon: string]> = {
  Bonafide: ['Bonafide & Study', 'bi-award'], TC: ['Transfer Certificate', 'bi-file-earmark-text'], Conduct: ['Conduct', 'bi-hand-thumbs-up'],
  FeePaid: ['Fee paid', 'bi-cash-coin'], BirthDate: ['Date of birth', 'bi-cake2']
};

/** The certificates to choose from: the ones of the app, then the school's own (`kinds` from the server). */
export function certificateChoices(kinds: CertificateKind[] = []): CertificateChoice[] {
  return [
    ...Object.entries(BUILT_IN).map(([type, [label, icon]]) => ({ type, label, icon, blanks: [], own: false })),
    ...kinds.filter(k => k.isOwn).map(k => ({ type: k.type, label: k.name, icon: 'bi-patch-check', blanks: k.blanks, own: true }))
  ];
}
export const certificateLabel = (r: { type: string; typeName: string }): string => BUILT_IN[r.type]?.[0] ?? r.typeName;

export interface CertificateKind {
  type: string; name: string; isOwn: boolean; isActive: boolean; title: string | null; body: string | null; landscape: boolean; signLeft: string | null;
  blanks: string[]; numberPattern: string; digits: number; nextNo: number; nextNumber: string; used: boolean;
}
export interface CertificateKindSave {
  name: string; title: string; body: string; landscape: boolean; signLeft: string; isActive: boolean;
  numberPattern: string; digits: number; nextNo: number | null;
}
export interface CertificateKinds { year: string; /** Fields filled in by themselves. */ fields: string[]; kinds: CertificateKind[]; }

export const CONDUCT_CHOICES = ['Good', 'Very good', 'Excellent', 'Satisfactory'];

export interface CertificateRow {
  type: CertificateType; typeName: string; id: number; number: string; studentId: number; studentName: string; admissionNo: string | null; className: string | null;
  issueDate: string; leavingDate: string | null; /** Reason for leaving (TC) or the purpose. */ reason: string | null;
  issuedBy: string; isCancelled: boolean; cancelReason: string | null;
}

/** yearId: null = all years, -1 = the current year (the answer says which one that is). */
export interface CertificateFilter { yearId: number | null; type: string; className: string; status: string; q: string; }

export interface CertificateList {
  yearId: number | null;
  years: { id: number; name: string; isCurrent: boolean }[];
  classes: string[];
  tcCount: number; bonafideCount: number; otherCount: number; cancelledCount: number;
  rows: CertificateRow[];
}

export interface FoundStudent { id: number; fullName: string; admissionNo: string | null; className: string | null; isActive: boolean; }

export interface CertificateStudent extends FoundStudent {
  rollNo: number | null; leftOn: string | null; leavingReason: string | null;
  feesDue: number; books: string[]; /** Already has this valid TC. */ tcNo: string | null;
  hasDob: boolean; /** School fees paid in the period asked for, and the tuition in it. */ feesPaid: number; tuitionPaid: number;
}

export interface CertificateStudents {
  nextTcNo: string; year: string;
  /** Financial and academic years for the fee paid certificate. */
  periods: { key: string; name: string }[];
  rows: CertificateStudent[];
}

/** A child's Transfer Certificates and what a new one starts with. */
export interface TcInfo {
  suggestedTcNo: string;
  classAtLeaving: string;
  /** Fees still unpaid on the child's invoices. */
  feesDue: number;
  /** Library books the child still has. */
  books?: { title: string; accessionNo: string }[];
  isActive: boolean;
  /** Already marked as left (e.g. at promotion): that day and reason. */
  leftOn: string | null; leavingReason: string | null;
  certificates: { id: number; tcNo: string; issueDate: string; leavingDate: string; reason: string; isCancelled: boolean; cancelReason: string | null }[];
}

export interface TcSave {
  tcNo: string; issueDate: string; leavingDate: string; classAtLeaving: string; promotion: string;
  feesPaid: boolean; concession: string | null; conduct: string; reason: string; remarks: string | null; markLeft: boolean;
}

export interface BulkTcSave {
  firstNo: string; issueDate: string; leavingDate: string; promotion: string; conduct: string; reason: string; markLeft: boolean;
  rows: { studentId: number; leavingDate: string | null; promotion: string | null; conduct: string | null; reason: string | null; remarks: string | null }[];
}

export interface CertificateSave {
  issueDate: string; purpose: string | null; conduct: string | null; period: string | null; values: Record<string, string>;
  rows: { studentId: number; purpose: string | null; conduct: string | null; values: Record<string, string> }[];
}

/** What a certificate will say, to check and change before it is final. */
export interface DraftRow {
  studentId: number; name: string; className: string | null; number: string; active: boolean;
  /** TC: its numbered lines. */
  lines?: { label: string; value: string; date: boolean }[];
  /** The others: *stars* = bold. */
  text?: { title: string | null; text: string | null; after: string | null; showTable: boolean; showReceipts: boolean };
  hasTable?: boolean;
  /** Details asked for in the text with nothing on record. */
  missing?: string[];
  fees?: { key: string; name: string; amount: number }[] | null;
  /** Fees left out, by key. */
  removed?: string[];
}
export interface Drafts { first: string; template?: string; templateLeft?: string | null; fields?: string[]; rows: DraftRow[]; }

/** What the "Check and edit" window works on: the request that would give the certificates, and where it goes. */
export interface ReviewJob {
  type: CertificateType; label: string; url: string; body: Record<string, unknown>;
  /** The number of the certificate being corrected. */
  correcting?: string;
  note?: string;
}

export interface IssuedNumbers { ids: number[]; first: string; last: string; }

export const PROMOTION_CHOICES = ['Yes', 'No', 'Appeared for the annual examination', 'Not applicable (left during the year)'];
export const LEAVING_REASONS = ['Parents transferred / moved', 'Joining another school', 'Completed the course', 'Parents\' request', 'Long absence'];

@Injectable({ providedIn: 'root' })
export class CertificatesService {
  private http = inject(HttpClient);
  private api = `${environment.apiUrl}/school/certificates`;

  list(f: CertificateFilter): Observable<CertificateList> { return this.http.get<CertificateList>(this.api, { params: this.params(f) }); }
  register(f: CertificateFilter, format: 'pdf' | 'xlsx'): Observable<Blob> {
    return this.http.get(`${this.api}/register`, { params: { ...this.params(f), format }, responseType: 'blob' });
  }
  of(studentId: number): Observable<CertificateRow[]> { return this.http.get<CertificateRow[]>(`${this.api}/of/${studentId}`); }
  tcGiven(): Observable<{ studentId: number; tcNo: string }[]> { return this.http.get<{ studentId: number; tcNo: string }[]>(`${this.api}/tc-given`); }

  find(q: string): Observable<FoundStudent[]> { return this.http.get<FoundStudent[]>(`${this.api}/find`, { params: { q } }); }
  students(from: { classId: number; left: boolean } | { ids: number[] }, period: string | null = null): Observable<CertificateStudents> {
    const params: Record<string, string | number | boolean> = { ...('ids' in from ? { ids: from.ids.join(',') } : from), ...(period ? { period } : {}) };
    return this.http.get<CertificateStudents>(`${this.api}/students`, { params });
  }

  kinds(): Observable<CertificateKinds> { return this.http.get<CertificateKinds>(`${this.api}/kinds`); }
  addKind(k: CertificateKindSave): Observable<unknown> { return this.http.post(`${this.api}/kinds`, k); }
  saveKind(type: string, k: CertificateKindSave): Observable<unknown> { return this.http.put(`${this.api}/kinds/${type}`, k); }
  deleteKind(type: string): Observable<unknown> { return this.http.delete(`${this.api}/kinds/${type}`); }
  previewKind(k: CertificateKindSave): Observable<Blob> { return this.http.post(`${this.api}/kinds/preview`, k, { responseType: 'blob' }); }

  tcInfo(studentId: number): Observable<TcInfo> { return this.http.get<TcInfo>(`${this.api}/students/${studentId}/tc`); }
  draft(url: string, body: object): Observable<Drafts> { return this.http.post<Drafts>(`${this.api}/${url}`, { ...body, mode: 'draft' }); }
  /** The page as it will print, marked DRAFT. */
  draftPage(url: string, body: object): Observable<Blob> { return this.http.post(`${this.api}/${url}`, { ...body, mode: 'preview' }, { responseType: 'blob' }); }
  /** Gives the certificates. One student's TC answers with its id and number only. */
  finalize(url: string, body: object): Observable<IssuedNumbers> {
    return this.http.post<IssuedNumbers | { id: number; tcNo: string }>(`${this.api}/${url}`, body)
      .pipe(map(r => 'ids' in r ? r : { ids: [r.id], first: r.tcNo, last: r.tcNo }));
  }

  pdf(type: CertificateType, ids: number[], duplicate = false): Observable<Blob> {
    return this.http.get(`${this.api}/pdf`, { params: { type, ids: ids.join(','), duplicate }, responseType: 'blob' });
  }
  cancel(type: CertificateType, id: number, reason: string): Observable<{ id: number }> {
    return this.http.post<{ id: number }>(`${this.api}/${type}/${id}/cancel`, { reason });
  }

  private params(f: CertificateFilter): Record<string, string | number> {
    return Object.fromEntries(Object.entries({ ...f, q: f.q.trim() }).filter(([, v]) => v !== null && v !== '')) as Record<string, string | number>;
  }
}
