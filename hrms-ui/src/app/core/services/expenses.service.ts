import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { environment } from '../../../environments/environment';

export type MoneyKind = 'Expense' | 'Income' | 'ToBank' | 'FromBank';
/** What a list shows; Transfer = cash to and from the bank. */
export type MoneyList = 'Expense' | 'Income' | 'Transfer';

export interface MoneyType { id: number; kind: 'Expense' | 'Income'; name: string; monthly: boolean; isActive: boolean; }
export interface NamedId { id: number; name: string; }
export interface ExpenseOptions {
  today: string; isAdmin: boolean; methods: string[]; types: MoneyType[]; branches: NamedId[];
  buses: { id: number; name: string; number: string; branchId: number | null; isActive: boolean }[];
}
export interface MoneyEntry {
  id: number; branchId: number | null; kind: MoneyKind; voucherNo: string; date: string; typeId: number | null; type: string; amount: number; party: string | null;
  method: string; reference: string | null; note: string | null; busId: number | null; busName: string | null; hasFile: boolean; status: 'Active' | 'Cancelled';
  cancelReason: string | null; cancelledByName: string | null; createdByName: string; dayClosed: boolean;
}
export interface MoneyListData { total: number; count: number; shown: number; byType: { typeId: number; total: number }[]; rows: MoneyEntry[]; }
export interface MoneyFilter { kind: MoneyList; from: string | null; to: string | null; typeId: number | null; method: string | null; busId: number | null; branchId: number | null; q: string | null; }
export interface NewMoney {
  kind: MoneyKind; branchId: number | null; date: string; typeId: number | null; amount: number; party: string | null; method: string; reference: string | null; note: string | null; busId: number | null;
}
export interface RepeatBill { id: number; branchId: number | null; typeId: number; type: string; party: string | null; amount: number; method: string; note: string | null; busId: number | null; date: string; }
export interface ExpenseSettings { notifyFrom: number; staff: { userId: number; name: string; chosen: boolean }[]; types: MoneyType[]; }

export interface DayLine {
  id: number; kind: 'Fees' | 'Online' | 'Income' | 'Expense' | 'Refund' | 'Transfer' | 'Store'; title: string; refNo: string | null; method: string; amount: number; isIn: boolean;
  entryId: number | null; forDate: string | null; byName: string;
}
export interface DayBook {
  today: string; branchId: number | null; branches: NamedId[]; started: boolean;
  date: string; latest: string; startDate: string; startCash: number; canChangeStart: boolean; closedUntil: string | null;
  opening: number; cashIn: number; cashOut: number; cash: number; moneyIn: number; moneyOut: number;
  methods: { method: string; moneyIn: number; moneyOut: number }[]; linesIn: DayLine[]; linesOut: DayLine[]; moves: DayLine[];
  closing: { expected: number; counted: number; difference: number; reason: string | null; byName: string; at: string; isLast: boolean } | null;
  chequesWaiting: { count: number; total: number }; refundsWithoutMethod: number; withoutBranch: number;
}
export interface MoneyRow { name: string; fees: number; other: number; expenses: number; refunds: number; left: number; }
export interface MoneySum { name: string; amount: number; }
export interface MoneyReport {
  months: MoneyRow[]; total: MoneyRow; expenseTypes: MoneySum[]; incomeTypes: MoneySum[]; buses: MoneySum[]; branches: MoneyRow[]; cashDifference: number; startDate: string | null;
}

/** Leaves out empty values, so they aren't sent as "null". */
const params = (o: object) => Object.fromEntries(Object.entries(o).filter(([, v]) => v !== null && v !== undefined && v !== '')) as Record<string, string | number>;

/** The message of a failed file request (the answer is a blob). */
export async function blobError(err: HttpErrorResponse, fallback: string): Promise<string> {
  try { return JSON.parse(await (err?.error as Blob).text())?.message ?? fallback; } catch { return fallback; }
}

/** Expenses, other money in, and the day book (India). */
@Injectable({ providedIn: 'root' })
export class ExpensesService {
  private http = inject(HttpClient);
  private api = `${environment.apiUrl}/school/expenses`;
  private book = `${environment.apiUrl}/school/day-book`;

  options(): Observable<ExpenseOptions> { return this.http.get<ExpenseOptions>(`${this.api}/options`); }
  list(f: MoneyFilter): Observable<MoneyListData> { return this.http.get<MoneyListData>(this.api, { params: params(f) }); }
  exportList(f: MoneyFilter, format: string): Observable<Blob> { return this.http.get(`${this.api}/export`, { params: params({ ...f, format }), responseType: 'blob' }); }
  add(e: NewMoney): Observable<MoneyEntry> { return this.http.post<MoneyEntry>(this.api, e); }
  update(id: number, e: { typeId: number | null; party: string | null; note: string | null; busId: number | null }): Observable<MoneyEntry> { return this.http.put<MoneyEntry>(`${this.api}/${id}`, e); }
  cancel(id: number, reason: string): Observable<MoneyEntry> { return this.http.post<MoneyEntry>(`${this.api}/${id}/cancel`, { reason }); }
  addFile(id: number, file: File): Observable<MoneyEntry> { const f = new FormData(); f.append('file', file); return this.http.post<MoneyEntry>(`${this.api}/${id}/file`, f); }
  file(id: number, what: 'file' | 'voucher'): Observable<Blob> { return this.http.get(`${this.api}/${id}/${what}`, { responseType: 'blob' }); }
  repeat(branchId: number | null): Observable<RepeatBill[]> { return this.http.get<RepeatBill[]>(`${this.api}/repeat`, { params: params({ branchId }) }); }
  addMany(list: NewMoney[]): Observable<{ added: number; total: number }> { return this.http.post<{ added: number; total: number }>(`${this.api}/many`, list); }
  settings(): Observable<ExpenseSettings> { return this.http.get<ExpenseSettings>(`${this.api}/settings`); }
  saveSettings(notifyFrom: number, staffUserIds: number[]): Observable<ExpenseSettings> { return this.http.put<ExpenseSettings>(`${this.api}/settings`, { notifyFrom, staffUserIds }); }
  saveType(t: { id: number | null; kind: string; name: string; monthly: boolean; isActive: boolean }): Observable<MoneyType> { return this.http.post<MoneyType>(`${this.api}/types`, t); }

  day(date: string | null, branchId: number | null): Observable<DayBook> { return this.http.get<DayBook>(this.book, { params: params({ date, branchId }) }); }
  start(branchId: number | null, startDate: string, openingCash: number): Observable<DayBook> { return this.http.put<DayBook>(`${this.book}/start`, { branchId, startDate, openingCash }); }
  close(branchId: number | null, date: string, countedCash: number, expectedCash: number, reason: string | null): Observable<DayBook> {
    return this.http.post<DayBook>(`${this.book}/close`, { branchId, date, countedCash, expectedCash, reason });
  }
  reopen(branchId: number | null, date: string, reason: string): Observable<DayBook> { return this.http.post<DayBook>(`${this.book}/reopen`, { branchId, date, reason }); }
  exportDay(date: string, branchId: number | null, format: string): Observable<Blob> { return this.http.get(`${this.book}/export`, { params: params({ date, branchId, format }), responseType: 'blob' }); }
  report(from: string, to: string, branchId: number | null): Observable<MoneyReport> { return this.http.get<MoneyReport>(`${this.book}/report`, { params: params({ from, to, branchId }) }); }
  exportReport(from: string, to: string, branchId: number | null, format: string): Observable<Blob> {
    return this.http.get(`${this.book}/report/export`, { params: params({ from, to, branchId, format }), responseType: 'blob' });
  }
}
