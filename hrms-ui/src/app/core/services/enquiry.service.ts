import { Injectable, inject } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import { Observable } from 'rxjs';
import { environment } from '../../../environments/environment';

export type EnquiryStatus = 'New' | 'FollowingUp' | 'Visited' | 'Admitted' | 'NotJoining';
export type EnquiryView = 'today' | 'open' | 'admitted' | 'notjoining' | 'all';

export interface Enquiry {
  id: number; branchId: number | null; branchName: string | null;
  parentName: string; relation: string; mobile: string; classWanted: string; forYear: string;
  childName: string | null; dateOfBirth: string | null; presentSchool: string | null;
  source: string | null; notes: string | null; online: boolean;
  status: EnquiryStatus; reason: string | null; nextDate: string | null; late: boolean;
  handledByUserId: number | null; handledByName: string | null; studentId: number | null;
  enquiredOn: string; createdByName: string; lastNote: string | null;
  /** Typed into the parent's chat by the WhatsApp button. */
  whatsAppText: string;
}

export interface EnquiryList {
  today: string; year: string; more: boolean; rows: Enquiry[];
  counts: { today: number; late: number; open: number; admitted: number; notJoining: number; all: number };
}

export interface EnquiryClass { branchId: number | null; name: string; }
export interface EnquiryBranch { id: number; name: string; }

export interface EnquiryOptions {
  me: number; isAdmin: boolean; today: string; nextCall: string;
  years: string[]; usualYear: string; allYears: string[];
  classes: EnquiryClass[];
  /** To choose from; empty when the school has no branches or this login works in one. */
  branches: EnquiryBranch[];
  sources: string[]; reasons: string[]; relations: string[];
  people: { userId: number; name: string; branchId: number | null }[];
}

export interface EnquirySave {
  parentName: string; relation: string; mobile: string | null; classWanted: string; forYear: string; branchId: number | null;
  childName: string | null; dateOfBirth: string | null; presentSchool: string | null; source: string | null; notes: string | null;
  handledByUserId: number | null; nextDate?: string | null;
}

export interface EnquiryChild { id: number; fullName: string; className: string | null; }
export interface EnquiryMatches {
  enquiries: { id: number; parentName: string; childName: string | null; classWanted: string; status: EnquiryStatus; enquiredOn: string }[];
  children: EnquiryChild[];
}

export interface EnquiryDetail {
  enquiry: Enquiry;
  student: { id: number; fullName: string; admissionNo: string | null } | null;
  /** Newest first; `at` is school time, "yyyy-MM-dd HH:mm". */
  history: { id: number; note: string; status: EnquiryStatus; nextDate: string | null; byName: string; at: string }[];
  children: EnquiryChild[];
}

/** Fills the New admission form. */
export interface EnquiryAdmission {
  id: number; childName: string | null; dateOfBirth: string | null; presentSchool: string | null;
  parentName: string; relation: string; mobile: string; classWanted: string; forYear: string;
  classId: number | null; sections: number; parentId: number | null;
}

export interface EnquiryReportRow { name: string; total: number; admitted: number; notJoining: number; open: number; }
export interface EnquiryReport {
  year: string; total: EnquiryReportRow; byClass: EnquiryReportRow[]; bySource: EnquiryReportRow[]; byPerson: EnquiryReportRow[];
  reasons: { name: string; count: number }[];
}

export interface EnquirySettings {
  formEnabled: boolean; formUrl: string; formQr: string;
  staff: { userId: number; name: string; chosen: boolean }[];
}

export interface EnquiryFormInfo {
  schoolName: string; phone: string | null; address: string | null; years: string[]; usualYear: string;
  branches: EnquiryBranch[]; classes: EnquiryClass[]; sources: string[]; relations: string[];
}

export const ENQUIRY_STATUS: Record<EnquiryStatus, { label: string; tag: string }> = {
  New:         { label: 'New',          tag: 'info' },
  FollowingUp: { label: 'Following up', tag: 'warn' },
  Visited:     { label: 'Visited',      tag: 'warn' },
  Admitted:    { label: 'Admitted',     tag: 'ok' },
  NotJoining:  { label: 'Not joining',  tag: 'muted' }
};

/** The standards of one branch (every branch when the school has none), each once. */
export function classesFor(all: EnquiryClass[], branchId: number | null, branched: boolean): string[] {
  return [...new Set(all.filter(c => !branched || c.branchId === branchId).map(c => c.name))];
}

/** Admission enquiries (India) and the school's public enquiry form. */
@Injectable({ providedIn: 'root' })
export class EnquiryService {
  private http = inject(HttpClient);
  private api = `${environment.apiUrl}/school/enquiries`;
  private formApi = `${environment.apiUrl}/enquiry-form`;

  list(q: { view: EnquiryView; year?: string; q?: string; handler?: string }): Observable<EnquiryList> {
    const params: Record<string, string> = {};
    for (const [k, v] of Object.entries(q)) if (v) params[k] = v;
    return this.http.get<EnquiryList>(this.api, { params });
  }
  options(): Observable<EnquiryOptions> { return this.http.get<EnquiryOptions>(`${this.api}/options`); }
  check(mobile: string, exceptId?: number): Observable<EnquiryMatches> {
    return this.http.get<EnquiryMatches>(`${this.api}/check`, { params: { mobile, ...(exceptId ? { exceptId } : {}) } });
  }
  get(id: number): Observable<EnquiryDetail> { return this.http.get<EnquiryDetail>(`${this.api}/${id}`); }
  create(e: EnquirySave): Observable<{ id: number }> { return this.http.post<{ id: number }>(this.api, e); }
  update(id: number, e: EnquirySave): Observable<{ id: number }> { return this.http.put<{ id: number }>(`${this.api}/${id}`, e); }
  followUp(id: number, f: { status: string; note: string; nextDate: string | null; reason: string | null }): Observable<unknown> {
    return this.http.post(`${this.api}/${id}/follow-ups`, f);
  }
  remove(id: number): Observable<void> { return this.http.delete<void>(`${this.api}/${id}`); }
  forAdmission(id: number): Observable<EnquiryAdmission> { return this.http.get<EnquiryAdmission>(`${this.api}/${id}/admission`); }
  linkStudent(id: number, studentId: number): Observable<unknown> { return this.http.put(`${this.api}/${id}/student`, { studentId }); }
  report(year: string): Observable<EnquiryReport> { return this.http.get<EnquiryReport>(`${this.api}/report`, { params: { year } }); }
  exportReport(year: string): Observable<Blob> { return this.http.get(`${this.api}/report/export`, { params: { year }, responseType: 'blob' }); }
  settings(): Observable<EnquirySettings> { return this.http.get<EnquirySettings>(`${this.api}/settings`); }
  saveSettings(formEnabled: boolean, staffUserIds: number[]): Observable<EnquirySettings> {
    return this.http.put<EnquirySettings>(`${this.api}/settings`, { formEnabled, staffUserIds });
  }

  // Public form (no login)
  form(): Observable<EnquiryFormInfo> { return this.http.get<EnquiryFormInfo>(this.formApi); }
  sendForm(e: Omit<EnquirySave, 'handledByUserId' | 'nextDate'> & { website: string }): Observable<unknown> { return this.http.post(this.formApi, e); }
}
