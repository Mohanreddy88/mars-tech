import { Injectable, PLATFORM_ID, inject } from '@angular/core';
import { isPlatformBrowser } from '@angular/common';
import { HttpClient } from '@angular/common/http';
import { Observable } from 'rxjs';
import { environment } from '../../../environments/environment';

// ── Online fee payments (India, Razorpay) ──

/** What the parent fees page gets in `mine()` when the school takes online payments. */
export interface OnlinePayOptions {
  testMode: boolean;
  allowPart: boolean;
  minAmount: number;
}

export interface OnlinePaySettings {
  enabled: boolean;
  connected: boolean;
  keyId: string | null;
  keysUnreadable: boolean;
  mode: 'test' | 'live' | null;
  hasWebhookSecret: boolean;
  connectedAt: string | null;
  allowPart: boolean;
  minAmount: number;
  webhookUrl: string;
  webhookEvents: string[];
}

export type OnlinePaymentStatus = 'Created' | 'Failed' | 'Paid' | 'Problem' | 'Expired' | 'Refunded';

export interface OnlinePaymentRow {
  id: number;
  status: OnlinePaymentStatus;
  amount: number;
  testMode: boolean;
  orderId: string;
  paymentId: string | null;
  method: string | null;
  methodDetail: string | null;
  error: string | null;
  feeReceiptId: number | null;
  receiptNo: string | null;
  familyReceiptNo: string | null;
  createdByName: string;
  createdAt: string;
  paidAt: string | null;
  refundId: string | null;
  refundReason: string | null;
  refundedByName: string | null;
  refundedAt: string | null;
  children: string[];
  invoiceCount: number;
}

export interface OnlinePaymentList {
  summary: { paidLast30Days: number; paidCountLast30Days: number; problems: number };
  payments: OnlinePaymentRow[];
}

/** What Razorpay's checkout needs (from POST orders). */
export interface OnlineOrder {
  id: number;
  keyId: string;
  orderId: string;
  /** Paise. */
  amount: number;
  currency: string;
  testMode: boolean;
  name: string;
  description: string;
  prefill: { name: string; email: string | null; contact: string | null };
  color: string;
}

/** The parent's payment after the checkout. */
export interface OnlinePaymentResult {
  id: number;
  status: OnlinePaymentStatus | 'Processing';
  amount?: number;
  testMode?: boolean;
  paymentId?: string | null;
  methodDetail?: string | null;
  feeReceiptId?: number | null;
  receiptNo?: string | null;
  error?: string | null;
}

/** How the checkout ended. */
export type CheckoutOutcome =
  | { kind: 'paid'; orderId: string; paymentId: string; signature: string }
  | { kind: 'failed'; reason: string }
  | { kind: 'closed' };

export const ONLINE_STATUS_LABELS: Record<OnlinePaymentStatus, string> = {
  Created: 'Not paid yet',
  Failed: 'Failed',
  Paid: 'Paid',
  Problem: 'Needs checking',
  Expired: 'Not paid',
  Refunded: 'Refunded'
};

declare global {
  interface Window { Razorpay?: any; }
}

@Injectable({ providedIn: 'root' })
export class OnlinePaymentsService {
  private api = `${environment.apiUrl}/school/fees/online`;
  private http = inject(HttpClient);
  private isBrowser = isPlatformBrowser(inject(PLATFORM_ID));
  private script?: Promise<void>;

  // Admins
  settings(): Observable<OnlinePaySettings> { return this.http.get<OnlinePaySettings>(`${this.api}/settings`); }
  saveSettings(s: { enabled: boolean; allowPart: boolean; minAmount: number }): Observable<OnlinePaySettings> {
    return this.http.put<OnlinePaySettings>(`${this.api}/settings`, s);
  }
  connect(k: { keyId: string; keySecret: string; webhookSecret: string }): Observable<OnlinePaySettings> {
    return this.http.put<OnlinePaySettings>(`${this.api}/keys`, k);
  }
  disconnect(): Observable<OnlinePaySettings> { return this.http.delete<OnlinePaySettings>(`${this.api}/keys`); }
  payments(status?: string, q?: string): Observable<OnlinePaymentList> {
    const params: Record<string, string> = {};
    if (status) params['status'] = status;
    if (q) params['q'] = q;
    return this.http.get<OnlinePaymentList>(`${this.api}/payments`, { params });
  }
  check(id: number): Observable<{ id: number; status: OnlinePaymentStatus; error: string | null; receiptNo: string | null }> {
    return this.http.post<any>(`${this.api}/payments/${id}/check`, {});
  }
  refund(id: number, reason: string): Observable<{ id: number; status: OnlinePaymentStatus; refundId: string; warning: string | null }> {
    return this.http.post<any>(`${this.api}/payments/${id}/refund`, { reason });
  }

  // Parents
  start(invoiceIds: number[], amount: number | null): Observable<OnlineOrder> {
    return this.http.post<OnlineOrder>(`${this.api}/orders`, { invoiceIds, amount });
  }
  verify(id: number, r: { orderId: string; paymentId: string; signature: string }): Observable<OnlinePaymentResult> {
    return this.http.post<OnlinePaymentResult>(`${this.api}/orders/${id}/verify`, r);
  }
  failed(id: number, reason: string): Observable<OnlinePaymentResult> {
    return this.http.post<OnlinePaymentResult>(`${this.api}/orders/${id}/failed`, { reason });
  }
  get(id: number): Observable<OnlinePaymentResult> { return this.http.get<OnlinePaymentResult>(`${this.api}/orders/${id}`); }

  /** Loads Razorpay's checkout script once. */
  private loadScript(): Promise<void> {
    if (!this.isBrowser) return Promise.reject(new Error('Not in a browser.'));
    if (window.Razorpay) return Promise.resolve();
    this.script ??= new Promise<void>((resolve, reject) => {
      const s = document.createElement('script');
      s.src = 'https://checkout.razorpay.com/v1/checkout.js';
      s.async = true;
      s.onload = () => resolve();
      s.onerror = () => { this.script = undefined; reject(new Error('Razorpay could not be loaded. Check your internet connection.')); };
      document.body.appendChild(s);
    });
    return this.script;
  }

  /**
   * Opens Razorpay's payment window (UPI, cards, net banking, wallets) for the order and resolves
   * when it ends: paid (to verify on the server), a failed try, or closed.
   */
  async openCheckout(order: OnlineOrder): Promise<CheckoutOutcome> {
    await this.loadScript();
    return new Promise<CheckoutOutcome>(resolve => {
      let done = false;
      let lastError = '';
      const finish = (o: CheckoutOutcome) => { if (!done) { done = true; resolve(o); } };
      const rzp = new window.Razorpay({
        key: order.keyId,
        order_id: order.orderId,
        amount: order.amount,
        currency: order.currency,
        name: order.name,
        description: order.description,
        prefill: {
          name: order.prefill.name ?? undefined,
          email: order.prefill.email ?? undefined,
          contact: order.prefill.contact ?? undefined
        },
        notes: { onlinePaymentId: String(order.id) },
        theme: { color: order.color || '#1f3a68' },
        retry: { enabled: true },
        handler: (r: { razorpay_order_id: string; razorpay_payment_id: string; razorpay_signature: string }) =>
          finish({ kind: 'paid', orderId: r.razorpay_order_id, paymentId: r.razorpay_payment_id, signature: r.razorpay_signature }),
        modal: {
          // Closed by the parent; a failed try just before counts as failed
          ondismiss: () => finish(lastError ? { kind: 'failed', reason: lastError } : { kind: 'closed' })
        }
      });
      // A try failed (the window stays open so they can try again)
      rzp.on('payment.failed', (r: any) => { lastError = r?.error?.description || 'The payment failed.'; });
      rzp.open();
    });
  }
}
