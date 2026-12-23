import { Injectable, inject } from '@angular/core';
import { HttpClient, HttpParams } from '@angular/common/http';
import { Observable } from 'rxjs';
import { environment } from '../../../environments/environment';

// ── Cheques for fees (India): waiting for the bank → cleared (receipt made then) / bounced ──

export type ChequeStatus = 'Pending' | 'Cleared' | 'Bounced' | 'Removed';
export const CHEQUE_STATUS_LABELS: Record<ChequeStatus, string> = {
  Pending: 'Waiting for the bank', Cleared: 'Cleared', Bounced: 'Bounced', Removed: 'Removed'
};

export interface FeeCheque {
  id: number;
  /** The acknowledgement slip: "CHQ-202612-0001". */
  slipNo: string;
  studentId: number;
  studentName: string;
  className: string;
  parentName: string | null;
  phone: string | null;
  paidFor: string;
  amount: number;
  chequeNo: string;
  bankName: string | null;
  chequeDate: string;
  receivedOn: string;
  daysWaiting: number;
  note: string | null;
  status: ChequeStatus;
  decidedOn: string | null;
  reason: string | null;
  receiptId: number | null;
  receiptNo: string | null;
  createdByName: string;
  decidedByName: string | null;
}

export interface ChequeList { today: string; pending: number; pendingAmount: number; cheques: FeeCheque[]; }

@Injectable({ providedIn: 'root' })
export class FeeChequesService {
  private http = inject(HttpClient);
  private api = `${environment.apiUrl}/school/fee-cheques`;

  list(status: ChequeStatus | ''): Observable<ChequeList> {
    return this.http.get<ChequeList>(this.api, { params: new HttpParams().set('status', status || 'All') });
  }
  slip(id: number, format: 'a4' | 'a5' | 'thermal'): Observable<Blob> {
    return this.http.get(`${this.api}/${id}/slip`, { params: { format }, responseType: 'blob' });
  }
  clear(id: number, date: string): Observable<{ cheque: FeeCheque; familyReceiptNo: string | null }> {
    return this.http.post<{ cheque: FeeCheque; familyReceiptNo: string | null }>(`${this.api}/${id}/clear`, { date });
  }
  bounce(id: number, reason: string, tellParents: boolean): Observable<{ cheque: FeeCheque }> {
    return this.http.post<{ cheque: FeeCheque }>(`${this.api}/${id}/bounce`, { reason, tellParents });
  }
  remove(id: number, reason: string): Observable<{ cheque: FeeCheque }> {
    return this.http.post<{ cheque: FeeCheque }>(`${this.api}/${id}/remove`, { reason });
  }
}
