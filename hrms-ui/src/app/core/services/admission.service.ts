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

/** What the AI read from a previous school's TC (null = not on it / unreadable). Dates yyyy-MM-dd. */
export interface TcReadResult {
  studentName: string | null; fatherName: string | null; motherName: string | null;
  dateOfBirth: string | null; gender: 'Boy' | 'Girl' | null;
  religion: string | null; category: string | null; subCaste: string | null; nationality: string | null; motherTongue: string | null;
  identificationMark1: string | null; identificationMark2: string | null; pen: string | null; apaarId: string | null;
  previousSchool: string | null; previousClass: string | null; previousTcNo: string | null; previousTcDate: string | null;
  oldAdmissionNo: string | null; leavingDate: string | null;
  found: number;
}

/**
 * A phone photo can be 5–10 MB: shrink it to at most 2200 px (JPEG) before sending, which keeps the
 * writing readable. PDFs and small pictures go as they are.
 */
export async function shrinkPhoto(file: File): Promise<Blob> {
  if (!file.type.startsWith('image/') || file.size < 1_500_000) return file;
  try {
    const bitmap = await createImageBitmap(file);
    const scale = Math.min(1, 2200 / Math.max(bitmap.width, bitmap.height));
    const canvas = document.createElement('canvas');
    canvas.width = Math.round(bitmap.width * scale);
    canvas.height = Math.round(bitmap.height * scale);
    canvas.getContext('2d')!.drawImage(bitmap, 0, 0, canvas.width, canvas.height);
    return await new Promise<Blob>((ok, fail) => canvas.toBlob(b => b ? ok(b) : fail(new Error('toBlob')), 'image/jpeg', 0.85));
  } catch {
    return file;
  }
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
  /** Library books the child still has. */
  books?: { title: string; accessionNo: string }[];
  isActive: boolean;
  certificates: { id: number; tcNo: string; issueDate: string; leavingDate: string; reason: string; isCancelled: boolean; cancelReason: string | null }[];
}

export interface TcSave {
  tcNo: string; issueDate: string; leavingDate: string; classAtLeaving: string; promotion: string;
  feesPaid: boolean; concession: string | null; conduct: string; reason: string; remarks: string | null; markLeft: boolean;
}

export interface ImportParentPreview { fullName: string; phone: string | null; linked: boolean; }

/** One column of the uploaded file: the field it fills (null = not imported); check = matched by a guess. */
export interface ImportColumn { col: number; letter: string; heading: string; samples: string[]; field: string | null; check: boolean; }

/** A class as written in the file; standard / section = what it could be created with when the school has none. */
export interface ImportClass { key: string; label: string; count: number; classId: number | null; standard: string | null; section: string | null; }

/** What the office chose on the import screen (nothing = matched automatically). */
export interface ImportChoices { sheet: string | null; columns: Record<number, string> | null; classes: Record<string, number>; }

/** Any school's list, understood and checked (nothing saved yet). */
export interface ImportPreview {
  /** The columns must be corrected first, e.g. no student name found. */
  problem: string | null;
  sheets: string[];
  sheet: string;
  headingRow: number;
  columns: ImportColumn[];
  classes: ImportClass[];
  fields: string[];
  /** How many of the good rows still need these filled in by hand. */
  toFill: { dateOfBirth: number; gender: number; mobile: number; category: number; aadhaar: number };
  total: number;
  ok: number;
  withErrors: number;
  rows: {
    rowNo: number; fullName: string; className: string | null; gender: string | null; dateOfBirth: string | null;
    admissionNo: string | null; father: ImportParentPreview | null; mother: ImportParentPreview | null;
    category: string | null; hasAadhaar: boolean; ok: boolean; errors: string[]; warnings: string[]; notes: string[];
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
  /** The admission number the next child would get (preview only — the server gives it on save). */
  nextNumber(classId: number | null): Observable<{ auto: boolean; number: string | null }> {
    return this.http.get<{ auto: boolean; number: string | null }>(`${this.api}/next-number`, { params: classId ? { classId } : {} });
  }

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

  /** New admission: the AI reads the previous school's TC (photo or PDF) and returns the fields it found. */
  readTc(file: Blob, fileName: string): Observable<TcReadResult> {
    const form = new FormData();
    form.append('file', file, fileName);
    return this.http.post<TcReadResult>(`${this.api}/read-tc`, form);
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

  /** Moves students to another section of their own class (all or none). */
  changeSection(studentIds: number[], classId: number): Observable<{ moved: number }> {
    return this.http.post<{ moved: number }>(`${this.api}/change-section`, { studentIds, classId });
  }
  /** Studying students with details still to fill in, and which. */
  incomplete(): Observable<{ id: number; missing: string[] }[]> {
    return this.http.get<{ id: number; missing: string[] }[]>(`${this.api}/incomplete`);
  }

  // Import from Excel
  importTemplate(): Observable<Blob> { return this.http.get(`${this.api}/import/template`, { responseType: 'blob' }); }
  importPreview(file: File, choices: ImportChoices | null = null): Observable<ImportPreview> {
    const form = new FormData();
    form.append('file', file);
    if (choices) form.append('choices', JSON.stringify(choices));
    return this.http.post<ImportPreview>(`${this.api}/import/preview`, form);
  }
  importFile(file: File, choices: ImportChoices | null = null): Observable<{ added: number; skipped: number; skippedRows: number[] }> {
    const form = new FormData();
    form.append('file', file);
    if (choices) form.append('choices', JSON.stringify(choices));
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
  promotionOverview(): Observable<PromotionOverview> {
    return this.http.get<PromotionOverview>(`${this.api}/promotion/overview`);
  }
  /** "Promote whole school": every child with no decision yet goes to the next class. */
  promoteAll(): Observable<{ promoted: number; classes: number; skipped: string[] }> {
    return this.http.post<{ promoted: number; classes: number; skipped: string[] }>(`${this.api}/promotion/all`, {});
  }
  promote(body: { classId: number; toClassId: number | null; rows: { studentId: number; action: PromotionAction; leavingReason?: string | null }[] }):
    Observable<{ promoted: number; detained: number; left: number }> {
    return this.http.post<{ promoted: number; detained: number; left: number }>(`${this.api}/promotion`, body);
  }
}

/** Promotion overview: each class, where it goes next year, how many children have a decision. */
export interface PromotionOverview {
  currentYear: { id: number; name: string };
  nextYear: { id: number; name: string };
  classes: { id: number; name: string; children: number; decided: number; toClassId: number | null; toClassName: string | null }[];
}

/** Opens a downloaded file in the preview window (saved from there). Lives in core/file-preview.ts. */
export { saveBlob } from '../file-preview';
