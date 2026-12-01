import { Injectable, inject } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import { Observable } from 'rxjs';
import { environment } from '../../../environments/environment';

// ── India statutory rates: PF, ESI, Professional Tax, TDS (new regime) ──

export interface PtSlab { upTo: number | null; amount: number; }
export interface TdsBand { upTo: number | null; rate: number; }

export interface IndiaRateSet {
  id?: number;
  name: string;
  effectiveFrom: string;
  notes: string | null;
  pfEmployeeRate: number;
  pfEmployerRate: number;
  epsRate: number;
  pfWageCeiling: number;
  pfOnActualWages: boolean;
  epsAgeLimit: number;
  esiEmployeeRate: number;
  esiEmployerRate: number;
  esiWageLimit: number;
  ptState: string;
  ptSlabs: PtSlab[];
  tdsStandardDeduction: number;
  tdsBands: TdsBand[];
  tdsRebateLimit: number;
  tdsRebateMax: number;
  tdsCessRate: number;
  payrollsUsing?: number;
  isCurrent?: boolean;
}

export interface IndiaPreview {
  pfWages: number; pfEmployee: number; pfEmployer: number; epsEmployer: number; epfEmployer: number;
  esiWages: number | null; esiEmployee: number; esiEmployer: number;
  professionalTax: number; annualTax: number; tds: number; net: number;
}

@Injectable({ providedIn: 'root' })
export class IndiaStatutoryService {
  private http = inject(HttpClient);
  private api = `${environment.apiUrl}/statutoryrates/india`;

  list(): Observable<IndiaRateSet[]> { return this.http.get<IndiaRateSet[]>(this.api); }
  create(r: IndiaRateSet): Observable<IndiaRateSet> { return this.http.post<IndiaRateSet>(this.api, r); }
  update(id: number, r: IndiaRateSet): Observable<IndiaRateSet> { return this.http.put<IndiaRateSet>(`${this.api}/${id}`, r); }
  delete(id: number): Observable<void> { return this.http.delete<void>(`${this.api}/${id}`); }
  preview(rates: IndiaRateSet, gross: number, basicDa: number, age: number | null): Observable<IndiaPreview> {
    return this.http.post<IndiaPreview>(`${this.api}/preview`, { rates, gross, basicDa, age });
  }
}
