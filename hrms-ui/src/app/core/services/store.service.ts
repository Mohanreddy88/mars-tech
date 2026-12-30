import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { environment } from '../../../environments/environment';
import { NamedId } from './expenses.service';
import { LibraryTable, PersonHit, ReaderKind } from './library.service';

export interface StoreOverview {
  today: string; isAdmin: boolean; soldToday: number; salesToday: number; waiting: number; low: number;
  categories: string[]; methods: string[]; expenseMethods: string[]; classes: { id: number; name: string; branchId: number | null }[];
  /** Only when the branch of a new item has to be chosen. */
  branches: NamedId[];
}
export interface StoreSize { id: number; size: string; ownPrice: number | null; price: number; cost: number | null; stock: number; isActive: boolean; waiting: number; low: boolean; }
export interface StoreItem { id: number; branchId: number | null; name: string; category: string; price: number; lowStock: number; forSale: boolean; isActive: boolean; sizes: StoreSize[]; }
export interface StoreItemSave {
  id: number | null; branchId: number | null; name: string; category: string; price: number; lowStock: number; forSale: boolean; isActive: boolean;
  sizes: { id: number | null; size: string; price: number | null; cost: number | null; stock: number; isActive: boolean }[];
}
export interface StoreSetLine { itemId: number; sizeId: number | null; qty: number; }
export interface StoreSet { id: number; branchId: number | null; name: string; classIds: number[]; lines: StoreSetLine[]; }

export interface StoreSaleLine { id: number; sizeId: number; name: string; qty: number; price: number; fullPrice: number | null; waiting: number; returned: number; date: string; }
export interface StoreSale {
  id: number; saleNo: string; branchId: number | null; date: string; kind: ReaderKind; person: string; className: string | null; total: number; note: string | null;
  status: 'Active' | 'Cancelled'; cancelReason: string | null; cancelledByName: string | null; byName: string | null; createdAt: string;
  lines: StoreSaleLine[]; returns: { id: number; name: string; qty: number; amount: number; date: string; byName: string | null }[];
  payments: { id: number; date: string; amount: number; method: string; reference: string | null; byName: string | null }[];
  invoice: { id: number; invoiceNo: string; status: string; total: number; paid: number; balance: number } | null;
}
export interface StoreBuyer extends PersonHit { branchId: number | null; setIds: number[]; sales: StoreSale[]; }
export interface StoreLineSend { sizeId: number; qty: number; waiting: number; price: number | null; }
export interface StoreSaleSend {
  kind: ReaderKind; personId: number; lines: StoreLineSend[]; toFees: boolean; money: { method: string; amount: number; reference: string | null }[]; total: number; note: string | null; key: string;
}
export interface StoreReturnSend {
  lines: { lineId: number; qty: number; notGiven: number; damaged: boolean }[]; newLines: StoreLineSend[]; difference: number; method: string | null; reference: string | null; reason: string | null;
}
export interface StoreWaiting { id: number; saleId: number; saleNo: string; sizeId: number; item: string; person: string; className: string | null; date: string; qty: number; stock: number; }
export interface StoreMove {
  id: number; date: string; kind: 'Opening' | 'In' | 'Sold' | 'Return' | 'Used' | 'Damaged' | 'Missing' | 'Count' | 'Cancelled'; item: string; size: string; qty: number; stockAfter: number;
  party: string | null; note: string | null; byName: string | null; saleId: number | null; purchaseId: number | null;
}
export interface StorePurchase {
  id: number; branchId: number | null; date: string; supplier: string; billNo: string | null; total: number; note: string | null; voucherNo: string | null; hasFile: boolean;
  status: 'Active' | 'Cancelled'; cancelReason: string | null; cancelledByName: string | null; byName: string | null; lines: { sizeId: number; name: string; qty: number; cost: number }[];
}
export interface StorePurchaseSend {
  date: string; supplier: string; billNo: string | null; total: number | null; note: string | null; lines: { sizeId: number; qty: number; cost: number }[];
  expense: boolean; method: string | null; reference: string | null; confirm: boolean;
}
export interface StoreImportPreview {
  fields: string[]; columns: { col: number; heading: string; samples: string[]; field: string | null }[]; total: number; good: number; items: number; stock: number;
  rows: { row: number; name: string | null; category: string; size: string; price: number; cost: number | null; stock: number; problem: string | null }[];
  problems: { row: number; name: string | null; problem: string }[];
}
export type StoreReport = 'stock' | 'low' | 'waiting' | 'days' | 'items' | 'classes' | 'purchases' | 'used' | 'losses' | 'profit';
export interface StoreSettings { staff: { userId: number; name: string; chosen: boolean }[]; }

const params = (o: object) => Object.fromEntries(Object.entries(o).filter(([, v]) => v !== null && v !== undefined && v !== '')) as Record<string, string | number>;

/** "Shirt (32)", as the server writes it. */
export function sizeName(item: StoreItem, size: StoreSize): string { return size.size ? `${item.name} (${size.size})` : item.name; }
/** Rupees and paise without the small errors of adding decimals. */
export function round2(n: number): number { return Math.round((n + Number.EPSILON) * 100) / 100; }

/** The school store (India). */
@Injectable({ providedIn: 'root' })
export class StoreService {
  private http = inject(HttpClient);
  private api = `${environment.apiUrl}/school/store`;

  overview(): Observable<StoreOverview> { return this.http.get<StoreOverview>(`${this.api}/overview`); }
  people = (q: string): Observable<PersonHit[]> => this.http.get<PersonHit[]>(`${this.api}/people`, { params: { q } });
  buyer(p: { kind: ReaderKind; id: number } | { code: string }): Observable<StoreBuyer> { return this.http.get<StoreBuyer>(`${this.api}/buyer`, { params: params(p) }); }

  sell(s: StoreSaleSend): Observable<StoreSale> { return this.http.post<StoreSale>(`${this.api}/sales`, s); }
  sales(f: { from: string | null; to: string | null; q: string; show: string }): Observable<{ count: number; total: number; rows: StoreSale[] }> {
    return this.http.get<{ count: number; total: number; rows: StoreSale[] }>(`${this.api}/sales`, { params: params(f) });
  }
  sale(id: number): Observable<StoreSale> { return this.http.get<StoreSale>(`${this.api}/sales/${id}`); }
  takeBack(id: number, r: StoreReturnSend): Observable<{ sale: StoreSale; money: number }> { return this.http.post<{ sale: StoreSale; money: number }>(`${this.api}/sales/${id}/return`, r); }
  cancelSale(id: number, reason: string): Observable<StoreSale> { return this.http.post<StoreSale>(`${this.api}/sales/${id}/cancel`, { reason }); }
  receipt(id: number, format: 'a5' | 'thermal' = 'a5'): Observable<Blob> { return this.http.get(`${this.api}/sales/${id}/receipt`, { params: { format }, responseType: 'blob' }); }

  waiting(): Observable<StoreWaiting[]> { return this.http.get<StoreWaiting[]>(`${this.api}/waiting`); }
  give(lineId: number, qty: number): Observable<StoreSale> { return this.http.post<StoreSale>(`${this.api}/waiting/${lineId}/give`, { qty }); }

  items(): Observable<StoreItem[]> { return this.http.get<StoreItem[]>(`${this.api}/items`); }
  saveItem(i: StoreItemSave): Observable<StoreItem> { return this.http.post<StoreItem>(`${this.api}/items`, i); }
  deleteItem(id: number): Observable<void> { return this.http.delete<void>(`${this.api}/items/${id}`); }
  history(id: number): Observable<StoreMove[]> { return this.http.get<StoreMove[]>(`${this.api}/items/${id}/history`); }

  sets(): Observable<StoreSet[]> { return this.http.get<StoreSet[]>(`${this.api}/sets`); }
  saveSet(s: Omit<StoreSet, 'id'> & { id: number | null }): Observable<{ id: number }> { return this.http.post<{ id: number }>(`${this.api}/sets`, s); }
  deleteSet(id: number): Observable<void> { return this.http.delete<void>(`${this.api}/sets/${id}`); }

  importTemplate(): Observable<Blob> { return this.http.get(`${this.api}/import/template`, { responseType: 'blob' }); }
  importPreview(file: File, columns: Record<number, string | null> | null, branchId: number | null): Observable<StoreImportPreview> { return this.http.post<StoreImportPreview>(`${this.api}/import/preview`, this.form(file, columns, branchId)); }
  import(file: File, columns: Record<number, string | null> | null, branchId: number | null): Observable<{ items: number; sizes: number; leftOut: number }> {
    return this.http.post<{ items: number; sizes: number; leftOut: number }>(`${this.api}/import`, this.form(file, columns, branchId));
  }
  private form(file: File, columns: Record<number, string | null> | null, branchId: number | null): FormData {
    const f = new FormData();
    f.append('file', file);
    if (columns) f.append('columns', JSON.stringify(columns));
    if (branchId != null) f.append('branchId', String(branchId));
    return f;
  }

  purchases(f: { from: string | null; to: string | null; q: string }): Observable<{ total: number; suppliers: string[]; rows: StorePurchase[] }> {
    return this.http.get<{ total: number; suppliers: string[]; rows: StorePurchase[] }>(`${this.api}/purchases`, { params: params(f) });
  }
  addPurchase(p: StorePurchaseSend): Observable<StorePurchase> { return this.http.post<StorePurchase>(`${this.api}/purchases`, p); }
  cancelPurchase(id: number, reason: string): Observable<StorePurchase> { return this.http.post<StorePurchase>(`${this.api}/purchases/${id}/cancel`, { reason }); }
  attachBill(id: number, file: File): Observable<StorePurchase> { const f = new FormData(); f.append('file', file); return this.http.post<StorePurchase>(`${this.api}/purchases/${id}/file`, f); }
  bill(id: number): Observable<Blob> { return this.http.get(`${this.api}/purchases/${id}/file`, { responseType: 'blob' }); }

  out(f: { from: string | null; to: string | null }): Observable<StoreMove[]> { return this.http.get<StoreMove[]>(`${this.api}/out`, { params: params(f) }); }
  takeOut(o: { kind: 'Used' | 'Damaged' | 'Missing'; party: string | null; note: string | null; lines: { sizeId: number; qty: number }[] }): Observable<void> { return this.http.post<void>(`${this.api}/out`, o); }
  count(lines: { sizeId: number; counted: number; expected: number }[], note: string | null): Observable<{ counted: number; differences: number }> {
    return this.http.post<{ counted: number; differences: number }>(`${this.api}/count`, { lines, note });
  }

  report(kind: StoreReport, f: { from: string | null; to: string | null }): Observable<LibraryTable> { return this.http.get<LibraryTable>(`${this.api}/report/${kind}`, { params: params(f) }); }
  reportFile(kind: StoreReport, f: { from: string | null; to: string | null }, format: string): Observable<Blob> { return this.http.get(`${this.api}/report/${kind}`, { params: params({ ...f, format }), responseType: 'blob' }); }

  /** A child's purchases (the parent's own child). */
  child(studentId: number): Observable<StoreSale[]> { return this.http.get<StoreSale[]>(`${this.api}/child/${studentId}`); }

  getSwitch(): Observable<{ enabled: boolean }> { return this.http.get<{ enabled: boolean }>(`${this.api}/switch`); }
  saveSwitch(enabled: boolean): Observable<{ enabled: boolean }> { return this.http.put<{ enabled: boolean }>(`${this.api}/switch`, { enabled }); }
  settings(): Observable<StoreSettings> { return this.http.get<StoreSettings>(`${this.api}/settings`); }
  saveSettings(staffUserIds: number[]): Observable<StoreSettings> { return this.http.put<StoreSettings>(`${this.api}/settings`, { staffUserIds }); }
}
