import { Injectable, inject } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import { Observable } from 'rxjs';
import { environment } from '../../../environments/environment';

export interface PfReturnRow {
  employeeId: number; employeeCode: string; name: string; uan: string | null; status: string;
  grossWages: number; epfWages: number; epsWages: number; edliWages: number;
  epfEmployee: number; epsEmployer: number; epfEmployerDiff: number; ncpDays: number;
}
export interface EsiReturnRow {
  employeeId: number; employeeCode: string; name: string; ipNumber: string | null; status: string;
  daysPaid: number; wages: number; employeeShare: number; employerShare: number; reasonCode: number; reason: string | null;
}
export interface PtReturnRow { employeeId: number; employeeCode: string; name: string; status: string; gross: number; pt: number; }
export interface PtSlabSummary { range: string; rate: number; employees: number; gross: number; total: number; }

export interface IndiaReturns {
  month: number; year: number; state: string; payrollCount: number; notApprovedCount: number; warnings: string[];
  pf: { rows: PfReturnRow[]; totals: { grossWages: number; epfWages: number; epsWages: number; edliWages: number; epfEmployee: number; epsEmployer: number; epfEmployerDiff: number } };
  esi: { rows: EsiReturnRow[]; totals: { wages: number; employeeShare: number; employerShare: number } };
  pt: { rows: PtReturnRow[]; slabs: PtSlabSummary[]; total: number };
}

/** Payroll → India Returns: PF ECR, ESI contribution sheet, professional tax summary. */
@Injectable({ providedIn: 'root' })
export class IndiaReturnsService {
  private http = inject(HttpClient);
  private api = `${environment.apiUrl}/india-returns`;

  get(year: number, month: number): Observable<IndiaReturns> {
    return this.http.get<IndiaReturns>(`${this.api}/${year}/${month}`);
  }
  pfEcr(year: number, month: number): Observable<Blob> {
    return this.http.get(`${this.api}/${year}/${month}/pf-ecr`, { responseType: 'blob' });
  }
  esi(year: number, month: number): Observable<Blob> {
    return this.http.get(`${this.api}/${year}/${month}/esi`, { responseType: 'blob' });
  }
  pt(year: number, month: number, format: 'pdf' | 'xlsx'): Observable<Blob> {
    return this.http.get(`${this.api}/${year}/${month}/pt`, { params: { format }, responseType: 'blob' });
  }
}
