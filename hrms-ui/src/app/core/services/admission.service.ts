import { Injectable, inject } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import { Observable, shareReplay } from 'rxjs';
import { environment } from '../../../environments/environment';
import { AdmissionDetails } from './school.service';

// ── Admission (India schools): form choices, documents, academic years, roll numbers, promotion ──

export interface AdmissionSettings { auto: boolean; prefix: string | null; next: number; /** The school's 11-digit UDISE+ code (certificates, UDISE+ export). */ udiseCode?: string | null; }

export interface AdmissionOptions {
  categories: string[];
  religions: string[];
  bloodGroups: string[];
  mediums: string[];
  motherTongues: string[];
  cwsnTypes: string[];
  states: string[];
  districts: string[];
  documentTypes: string[];
  standards: string[];
  sections: string[];
  currentYear: { id: number; name: string } | null;
  settings: AdmissionSettings;
}

export interface StudentDocument {
  id: number;
  docType: string;
  fileName: string;
  contentType: string;
  sizeBytes: number;
  uploadedBy: string;
  uploadedAt: string;
}

export interface AcademicYear {
  id: number;
  name: string;
  startDate: string;
  endDate: string;
  isCurrent: boolean;
  /** Children on the year; of them, how many have a year-end decision (promoted / kept back / left). */
  children: number;
  decided: number;
}

export interface AcademicYearsResponse {
  years: AcademicYear[];
  activeChildren: number;
  suggested: { name: string; startDate: string; endDate: string };
}

export type PromotionAction = 'Promote' | 'Detain' | 'Leave';

export interface PromotionView {
  currentYear: { id: number; name: string };
  nextYear: { id: number; name: string };
  suggestedClassId: number | null;
  classes: { id: number; name: string }[];
  students: {
    id: number; fullName: string; admissionNo: string | null; gender: string | null; rollNo: number | null;
    /** This year: Studying (no decision yet), Promoted, Detained. */
    status: string;
    /** Next year's class when already decided. */
    nextClassId: number | null;
  }[];
}

export type RollOrder = 'name' | 'admissionNo' | 'girlsFirst' | 'boysFirst';

/** A child's Transfer Certificates and what a new one starts with. */
export interface TcInfo {
  suggestedTcNo: string;
  classAtLeaving: string;
  /** Fees still unpaid on the child's invoices. */
  feesDue: number;
  isActive: boolean;
  certificates: { id: number; tcNo: string; issueDate: string; leavingDate: string; reason: string; isCancelled: boolean; cancelReason: string | null }[];
}

export interface TcSave {
  tcNo: string; issueDate: string; leavingDate: string; classAtLeaving: string; promotion: string;
  feesPaid: boolean; concession: string | null; conduct: string; reason: string; remarks: string | null; markLeft: boolean;
}

export interface ImportParentPreview { fullName: string; phone: string | null; linked: boolean; }

/** Every row of an admission Excel file, checked (nothing saved yet). */
export interface ImportPreview {
  total: number;
  ok: number;
  withErrors: number;
  rows: {
    rowNo: number; fullName: string; className: string | null; gender: string | null; dateOfBirth: string | null;
    admissionNo: string | null; father: ImportParentPreview | null; mother: ImportParentPreview | null;
    category: string | null; hasAadhaar: boolean; ok: boolean; errors: string[]; notes: string[];
  }[];
}

export function emptyAdmission(): AdmissionDetails {
  return {
    bloodGroup: null, religion: null, category: null, subCaste: null, isEws: false, motherTongue: null,
    nationality: 'Indian', cwsn: null, identificationMark1: null, identificationMark2: null, aadhaar: null,
    pen: null, apaarId: null, childInfoId: null, admittedClass: null, previousSchool: null, previousClass: null,
    previousTcNo: null, previousTcDate: null, addressLine: null, village: null, mandal: null, district: null,
    state: 'Telangana', pinCode: null
  };
}

@Injectable({ providedIn: 'root' })
export class AdmissionService {
  private http = inject(HttpClient);
  private api = `${environment.apiUrl}/school/admission`;
  private options$?: Observable<AdmissionOptions>;

  /** The form's lists (cached); `fresh` reloads them (e.g. after the settings changed). */
  options(fresh = false): Observable<AdmissionOptions> {
    if (fresh || !this.options$) this.options$ = this.http.get<AdmissionOptions>(`${this.api}/options`).pipe(shareReplay(1));
    return this.options$;
  }

  saveSettings(s: AdmissionSettings): Observable<AdmissionSettings> {
    this.options$ = undefined;
    return this.http.put<AdmissionSettings>(`${this.api}/settings`, s);
  }

  details(studentId: number): Observable<AdmissionDetails> {
    return this.http.get<AdmissionDetails>(`${this.api}/students/${studentId}`);
  }

  /** The full Aadhaar number (the view is logged). */
  showAadhaar(studentId: number): Observable<{ aadhaar: string }> {
    return this.http.get<{ aadhaar: string }>(`${this.api}/students/${studentId}/aadhaar`);
  }

  documents(studentId: number): Observable<StudentDocument[]> {
    return this.http.get<StudentDocument[]>(`${this.api}/students/${studentId}/documents`);
  }

  uploadDocument(studentId: number, docType: string, file: File): Observable<StudentDocument> {
    const form = new FormData();
    form.append('docType', docType);
    form.append('file', file);
    return this.http.post<StudentDocument>(`${this.api}/students/${studentId}/documents`, form);
  }

  downloadDocument(id: number): Observable<Blob> {
    return this.http.get(`${this.api}/documents/${id}`, { responseType: 'blob' });
  }

  deleteDocument(id: number): Observable<void> { return this.http.delete<void>(`${this.api}/documents/${id}`); }

  register(): Observable<Blob> { return this.http.get(`${this.api}/register`, { responseType: 'blob' }); }

  // Certificates, ID cards, UDISE+
  tcInfo(studentId: number): Observable<TcInfo> { return this.http.get<TcInfo>(`${this.api}/students/${studentId}/tc`); }
  issueTc(studentId: number, tc: TcSave): Observable<{ id: number; tcNo: string }> {
    return this.http.post<{ id: number; tcNo: string }>(`${this.api}/students/${studentId}/tc`, tc);
  }
  tcPdf(tcId: number, duplicate: boolean): Observable<Blob> {
    return this.http.get(`${this.api}/tc/${tcId}/pdf`, { params: { duplicate }, responseType: 'blob' });
  }
  cancelTc(tcId: number, reason: string): Observable<{ id: number }> {
    return this.http.post<{ id: number }>(`${this.api}/tc/${tcId}/cancel`, { reason });
  }
  bonafide(studentId: number, purpose: string | null): Observable<Blob> {
    return this.http.get(`${this.api}/students/${studentId}/bonafide`, { params: purpose ? { purpose } : {}, responseType: 'blob' });
  }
  idCards(classId: number | null): Observable<Blob> {
    return this.http.get(`${this.api}/id-cards`, { params: classId ? { classId } : {}, responseType: 'blob' });
  }
  udise(fullAadhaar: boolean): Observable<Blob> {
    return this.http.get(`${this.api}/udise`, { params: { fullAadhaar }, responseType: 'blob' });
  }

  // Import from Excel
  importTemplate(): Observable<Blob> { return this.http.get(`${this.api}/import/template`, { responseType: 'blob' }); }
  importPreview(file: File): Observable<ImportPreview> {
    const form = new FormData();
    form.append('file', file);
    return this.http.post<ImportPreview>(`${this.api}/import/preview`, form);
  }
  importFile(file: File): Observable<{ added: number; skipped: number; skippedRows: number[] }> {
    const form = new FormData();
    form.append('file', file);
    return this.http.post<{ added: number; skipped: number; skippedRows: number[] }>(`${this.api}/import`, form);
  }

  // Academic years
  years(): Observable<AcademicYearsResponse> { return this.http.get<AcademicYearsResponse>(`${this.api}/years`); }
  createYear(y: { name: string; startDate: string; endDate: string }): Observable<{ id: number }> {
    return this.http.post<{ id: number }>(`${this.api}/years`, y);
  }
  updateYear(id: number, y: { name: string; startDate: string; endDate: string }): Observable<{ id: number }> {
    return this.http.put<{ id: number }>(`${this.api}/years/${id}`, y);
  }
  deleteYear(id: number): Observable<void> { return this.http.delete<void>(`${this.api}/years/${id}`); }
  makeCurrent(id: number): Observable<{ moved: number; unchanged: number }> {
    return this.http.post<{ moved: number; unchanged: number }>(`${this.api}/years/${id}/make-current`, {});
  }

  rollNumbers(classId: number, order: RollOrder): Observable<{ count: number }> {
    return this.http.post<{ count: number }>(`${this.api}/classes/${classId}/roll-numbers`, { order });
  }

  promotion(classId: number): Observable<PromotionView> {
    return this.http.get<PromotionView>(`${this.api}/promotion`, { params: { classId } });
  }
  promote(body: { classId: number; toClassId: number | null; rows: { studentId: number; action: PromotionAction; leavingReason?: string | null }[] }):
    Observable<{ promoted: number; detained: number; left: number }> {
    return this.http.post<{ promoted: number; detained: number; left: number }>(`${this.api}/promotion`, body);
  }
}

/** Saves a downloaded file in the browser. */
export function saveBlob(blob: Blob, fileName: string): void {
  const url = URL.createObjectURL(blob);
  const a = document.createElement('a');
  a.href = url;
  a.download = fileName;
  a.click();
  setTimeout(() => URL.revokeObjectURL(url), 1000);
}
