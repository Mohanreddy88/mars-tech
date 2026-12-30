import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { environment } from '../../../environments/environment';
import { NamedId } from './expenses.service';

export type ReaderKind = 'child' | 'staff';
export type CopyStatus = 'In' | 'Out' | 'Lost' | 'Damaged' | 'Withdrawn';

export interface LibraryRules { studentBooks: number; staffBooks: number; studentDays: number; staffDays: number; renewals: number; }
export interface LibraryCategory { id: number; name: string; isActive: boolean; }
export interface LibraryOverview {
  today: string; isAdmin: boolean; titles: number; copies: number; givenOut: number; late: number; toBill: number; rules: LibraryRules;
  categories: LibraryCategory[]; classes: { id: number; name: string; branchId: number | null }[];
  /** Only when the branch of a new book has to be chosen. */
  branches: NamedId[];
}
export interface LibraryLoan {
  id: number; copyId: number; bookId: number; accessionNo: string; title: string; author: string | null; price: number | null;
  person: string; personKind: ReaderKind | null; personId: number | null; className: string | null;
  givenOn: string; dueOn: string; daysLate: number; renewals: number; closedOn: string | null; outcome: string | null;
}
export interface PersonHit { kind: ReaderKind; id: number; name: string; detail: string; }
export interface LibraryPerson extends PersonHit { most: number; dueOn: string; loans: LibraryLoan[]; reserved: string[]; }
export interface ScannedCopy {
  id: number; bookId: number; accessionNo: string; title: string; author: string | null; shelf: string | null; price: number | null; status: CopyStatus;
  loan: LibraryLoan | null; waiting: string[];
}
export interface ScanResult { person: LibraryPerson | null; copy: ScannedCopy | null; }
export interface ClassReader { id: number; fullName: string; admissionNo: string | null; loans: LibraryLoan[]; }
export interface Returned { title: string; person: string; daysLate: number; keepFor: string | null; }
export interface Reservation { id: number; bookId: number; title: string; person: string; className: string | null; on: string; free: number; nextDue: string | null; }
export interface BookCharge {
  id: number; title: string; accessionNo: string; person: string; className: string | null; outcome: string; closedOn: string; closedBy: string | null; note: string | null;
  amount: number; price: number | null; status: 'Waiting' | 'Billed' | 'Dropped'; invoiceNo: string | null; invoiceStatus: string | null;
}
export interface ReaderBooks { now: LibraryLoan[]; before: { id: number; title: string; author: string | null; givenOn: string; returnedOn: string }[]; }

export interface BookRow {
  id: number; branchId: number | null; title: string; author: string | null; subject: string | null; language: string | null; classLevel: string | null; shelf: string | null;
  category: string | null; copies: number; free: number;
}
export interface BookPage { total: number; page: number; pageSize: number; rows: BookRow[]; }
export interface BookFields {
  title: string; author: string | null; publisher: string | null; subject: string | null; language: string | null; classLevel: string | null; isbn: string | null;
  price: number | null; shelf: string | null; categoryId: number | null;
}
export interface BookCopy { id: number; accessionNo: string; status: CopyStatus; note: string | null; addedOn: string; loan: LibraryLoan | null; }
export interface BookDetail extends BookFields {
  id: number; branchId: number | null; category: string | null; copies: BookCopy[]; history: LibraryLoan[]; waiting: { id: number; person: string }[];
}
export interface NewCopies { count: number; accessionNos: string[]; }
export interface AddedCopies { id: number; copyIds: number[]; accessionNos: string[]; }

export interface BookImportPreview {
  fields: string[]; columns: { col: number; heading: string; samples: string[]; field: string | null }[]; total: number; good: number; copies: number;
  rows: { row: number; title: string | null; author: string | null; number: string | null; copies: number; problem: string | null }[];
  problems: { row: number; title: string | null; problem: string }[];
}
export interface StockState {
  running: { id: number; branchId: number | null; startedOn: string; startedBy: string; seen: number; missing: number } | null;
  earlier: { id: number; startedOn: string; finishedOn: string; finishedBy: string | null; seen: number; missing: number }[];
}
export interface StockScan { title: string; accessionNo: string; again: boolean; note: string | null; seen: number; missing: number; }
export interface LibraryTable { heading: string; subtitle: string; columns: string[]; rows: (string | number | null)[][]; empty: string;
  /** The last row is the total. */
  total?: boolean;
}
export type LibraryReport = 'out' | 'late' | 'register' | 'popular' | 'unread' | 'lost';
export interface ReportFilter { from: string | null; to: string | null; classId: number | null; }
export interface LibrarySettings { rules: LibraryRules; staff: { userId: number; name: string; chosen: boolean }[]; categories: LibraryCategory[]; }

const params = (o: object) => Object.fromEntries(Object.entries(o).filter(([, v]) => v !== null && v !== undefined && v !== '')) as Record<string, string | number>;

/** The school library (India). */
@Injectable({ providedIn: 'root' })
export class LibraryService {
  private http = inject(HttpClient);
  private api = `${environment.apiUrl}/school/library`;

  overview(): Observable<LibraryOverview> { return this.http.get<LibraryOverview>(`${this.api}/overview`); }
  people(q: string): Observable<PersonHit[]> { return this.http.get<PersonHit[]>(`${this.api}/people`, { params: { q } }); }
  person(kind: ReaderKind, id: number): Observable<LibraryPerson> { return this.http.get<LibraryPerson>(`${this.api}/person`, { params: { kind, id } }); }
  /** What a scanned or typed code is; `want` says what a plain number means first. */
  scan(code: string, want: 'book' | 'person'): Observable<ScanResult> { return this.http.get<ScanResult>(`${this.api}/scan`, { params: { code, want } }); }
  give(copyId: number, p: PersonHit, dueOn: string | null, confirm = false): Observable<LibraryPerson> {
    return this.http.post<LibraryPerson>(`${this.api}/give`, { copyId, kind: p.kind, personId: p.id, dueOn, confirm });
  }
  classBooks(classId: number): Observable<ClassReader[]> { return this.http.get<ClassReader[]>(`${this.api}/class/${classId}`); }
  giveClass(rows: { studentId: number; code: string }[]): Observable<{ given: number; problems: { studentId: number; message: string }[] }> {
    return this.http.post<{ given: number; problems: { studentId: number; message: string }[] }>(`${this.api}/give-class`, rows);
  }
  takeBack(loanId: number): Observable<Returned> { return this.http.post<Returned>(`${this.api}/loans/${loanId}/return`, {}); }
  renew(loanId: number): Observable<LibraryLoan> { return this.http.post<LibraryLoan>(`${this.api}/loans/${loanId}/renew`, {}); }
  lost(loanId: number, outcome: 'Lost' | 'Damaged', amount: number | null, note: string | null): Observable<LibraryLoan> {
    return this.http.post<LibraryLoan>(`${this.api}/loans/${loanId}/lost`, { outcome, amount, note });
  }

  reservations(): Observable<Reservation[]> { return this.http.get<Reservation[]>(`${this.api}/reservations`); }
  reserve(bookId: number, p: PersonHit): Observable<{ place: number }> { return this.http.post<{ place: number }>(`${this.api}/reservations`, { bookId, kind: p.kind, personId: p.id }); }
  cancelReservation(id: number): Observable<void> { return this.http.delete<void>(`${this.api}/reservations/${id}`); }

  charges(): Observable<BookCharge[]> { return this.http.get<BookCharge[]>(`${this.api}/charges`); }
  bill(id: number, amount: number): Observable<{ id: number; invoiceNo: string }> { return this.http.post<{ id: number; invoiceNo: string }>(`${this.api}/charges/${id}/bill`, { amount }); }
  drop(id: number): Observable<void> { return this.http.post<void>(`${this.api}/charges/${id}/drop`, {}); }

  books(f: { q: string; categoryId: number | null; show: string; page: number }): Observable<BookPage> { return this.http.get<BookPage>(`${this.api}/books`, { params: params(f) }); }
  book(id: number): Observable<BookDetail> { return this.http.get<BookDetail>(`${this.api}/books/${id}`); }
  addBook(b: BookFields & NewCopies & { branchId: number | null }): Observable<AddedCopies> { return this.http.post<AddedCopies>(`${this.api}/books`, b); }
  updateBook(id: number, b: BookFields): Observable<{ id: number }> { return this.http.put<{ id: number }>(`${this.api}/books/${id}`, b); }
  addCopies(id: number, c: NewCopies): Observable<AddedCopies> { return this.http.post<AddedCopies>(`${this.api}/books/${id}/copies`, c); }
  updateCopy(c: { id: number; accessionNo: string; status: CopyStatus; note: string | null }): Observable<{ id: number }> { return this.http.put<{ id: number }>(`${this.api}/copies/${c.id}`, c); }
  labels(what: { copyIds?: number[]; addedFrom?: string }, skip: number): Observable<Blob> { return this.http.post(`${this.api}/labels`, { ...what, skip }, { responseType: 'blob' }); }

  importTemplate(): Observable<Blob> { return this.http.get(`${this.api}/import/template`, { responseType: 'blob' }); }
  importPreview(file: File, columns: Record<number, string | null> | null): Observable<BookImportPreview> { return this.http.post<BookImportPreview>(`${this.api}/import/preview`, this.form(file, columns, null)); }
  import(file: File, columns: Record<number, string | null> | null, branchId: number | null): Observable<{ titles: number; copies: number; leftOut: number }> {
    return this.http.post<{ titles: number; copies: number; leftOut: number }>(`${this.api}/import`, this.form(file, columns, branchId));
  }
  private form(file: File, columns: Record<number, string | null> | null, branchId: number | null): FormData {
    const f = new FormData();
    f.append('file', file);
    if (columns) f.append('columns', JSON.stringify(columns));
    if (branchId != null) f.append('branchId', String(branchId));
    return f;
  }

  stock(branchId: number | null): Observable<StockState> { return this.http.get<StockState>(`${this.api}/stock`, { params: params({ branchId }) }); }
  startStock(branchId: number | null): Observable<{ id: number }> { return this.http.post<{ id: number }>(`${this.api}/stock`, { branchId }); }
  scanStock(id: number, code: string): Observable<StockScan> { return this.http.post<StockScan>(`${this.api}/stock/${id}/scan`, { code }); }
  missing(id: number): Observable<LibraryTable> { return this.http.get<LibraryTable>(`${this.api}/stock/${id}/missing`); }
  missingFile(id: number, format: string): Observable<Blob> { return this.http.get(`${this.api}/stock/${id}/missing`, { params: { format }, responseType: 'blob' }); }
  finishStock(id: number, markLost: boolean): Observable<{ missing: number }> { return this.http.post<{ missing: number }>(`${this.api}/stock/${id}/finish`, { markLost }); }

  report(kind: LibraryReport, f: ReportFilter): Observable<LibraryTable> { return this.http.get<LibraryTable>(`${this.api}/report/${kind}`, { params: params(f) }); }
  reportFile(kind: LibraryReport, f: ReportFilter, format: string): Observable<Blob> { return this.http.get(`${this.api}/report/${kind}`, { params: params({ ...f, format }), responseType: 'blob' }); }

  child(studentId: number): Observable<ReaderBooks> { return this.http.get<ReaderBooks>(`${this.api}/child/${studentId}`); }
  mine(): Observable<ReaderBooks> { return this.http.get<ReaderBooks>(`${this.api}/mine`); }

  getSwitch(): Observable<{ enabled: boolean }> { return this.http.get<{ enabled: boolean }>(`${this.api}/switch`); }
  saveSwitch(enabled: boolean): Observable<{ enabled: boolean }> { return this.http.put<{ enabled: boolean }>(`${this.api}/switch`, { enabled }); }
  settings(): Observable<LibrarySettings> { return this.http.get<LibrarySettings>(`${this.api}/settings`); }
  saveSettings(rules: LibraryRules, staffUserIds: number[]): Observable<LibrarySettings> { return this.http.put<LibrarySettings>(`${this.api}/settings`, { ...rules, staffUserIds }); }
  saveCategory(c: { id: number | null; name: string; isActive: boolean }): Observable<LibraryCategory> { return this.http.post<LibraryCategory>(`${this.api}/categories`, c); }
}
