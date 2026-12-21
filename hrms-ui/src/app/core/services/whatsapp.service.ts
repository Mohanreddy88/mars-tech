import { Injectable, inject } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import { Observable } from 'rxjs';
import { environment } from '../../../environments/environment';

// ── WhatsApp messages to parents about fees (India): the school's own WhatsApp Business number ──

export type WhatsAppKind = 'Receipt' | 'Due' | 'NotConfirmed';
export type WhatsAppStatus = 'Queued' | 'Sending' | 'Sent' | 'Failed' | 'Skipped';

export interface WhatsAppTemplateHelp {
  kind: WhatsAppKind;
  /** The wording we suggest for the template in WhatsApp Manager. */
  text: string;
  /** What {{1}}, {{2}}… are. */
  values: string[];
}

export interface WhatsAppSettings {
  connected: boolean;
  tokenUnreadable: boolean;
  enabled: boolean;
  phoneNumberId: string | null;
  displayNumber: string | null;
  verifiedName: string | null;
  connectedAt: string | null;
  language: string;
  receiptTemplate: string | null;
  dueTemplate: string | null;
  notConfirmedTemplate: string | null;
  attachReceipt: boolean;
  templates: WhatsAppTemplateHelp[];
}

export interface WhatsAppMessageRow {
  id: number;
  kind: WhatsAppKind;
  status: WhatsAppStatus;
  parentName: string;
  phone: string;
  preview: string;
  reference: string | null;
  error: string | null;
  attempts: number;
  createdAt: string;
  sentAt: string | null;
  createdByName: string;
  studentId: number;
  studentName: string;
  withPdf: boolean;
}

export interface WhatsAppMessageList {
  summary: { sent: number; failed: number; waiting: number };
  messages: WhatsAppMessageRow[];
}

/** One parent's message for the office to send from its own WhatsApp (not connected). */
export interface WhatsAppManual {
  parentId: number;
  parentName: string;
  relationship: string;
  phone: string;
  text: string;
  link: string;
}

export interface WhatsAppQueued { queued: number; noPhone: number; alreadySent: number; students: number; }

export const WHATSAPP_KIND_LABELS: Record<WhatsAppKind, string> = {
  Receipt: 'Payment received',
  Due: 'Fees pending',
  NotConfirmed: 'Payment not confirmed'
};

export const WHATSAPP_STATUS_LABELS: Record<WhatsAppStatus, string> = {
  Queued: 'Waiting',
  Sending: 'Sending',
  Sent: 'Sent',
  Failed: 'Failed',
  Skipped: 'Not sent'
};

@Injectable({ providedIn: 'root' })
export class WhatsAppService {
  private api = `${environment.apiUrl}/school/whatsapp`;
  private http = inject(HttpClient);

  // Settings (head office)
  settings(): Observable<WhatsAppSettings> { return this.http.get<WhatsAppSettings>(`${this.api}/settings`); }
  connect(c: { phoneNumberId: string; accessToken: string }): Observable<WhatsAppSettings> {
    return this.http.put<WhatsAppSettings>(`${this.api}/connection`, c);
  }
  disconnect(): Observable<WhatsAppSettings> { return this.http.delete<WhatsAppSettings>(`${this.api}/connection`); }
  saveSettings(s: {
    enabled: boolean; language: string; receiptTemplate: string | null; dueTemplate: string | null;
    notConfirmedTemplate: string | null; attachReceipt: boolean;
  }): Observable<WhatsAppSettings> {
    return this.http.put<WhatsAppSettings>(`${this.api}/settings`, s);
  }
  test(kind: WhatsAppKind, phone: string): Observable<{ message: string }> {
    return this.http.post<{ message: string }>(`${this.api}/test`, { kind, phone });
  }

  // Messages
  messages(status?: string, q?: string): Observable<WhatsAppMessageList> {
    const params: Record<string, string> = {};
    if (status) params['status'] = status;
    if (q) params['q'] = q;
    return this.http.get<WhatsAppMessageList>(`${this.api}/messages`, { params });
  }
  retry(id: number): Observable<{ id: number }> { return this.http.post<{ id: number }>(`${this.api}/messages/${id}/retry`, {}); }

  // A receipt (Fee Collection)
  receipt(receiptId: number | null, familyNo: string | null): Observable<{ auto: boolean; messages: WhatsAppMessageRow[]; manual: WhatsAppManual[] }> {
    const params: Record<string, string> = {};
    if (familyNo) params['familyNo'] = familyNo; else if (receiptId) params['receiptId'] = String(receiptId);
    return this.http.get<any>(`${this.api}/receipt`, { params });
  }
  sendReceipt(receiptId: number | null, familyNo: string | null): Observable<WhatsAppQueued> {
    return this.http.post<WhatsAppQueued>(`${this.api}/receipt`, { receiptId, familyNo });
  }

  // Fees pending
  due(studentId: number, scope: 'due' | 'balance'): Observable<{ auto: boolean; manual: WhatsAppManual[] }> {
    return this.http.get<any>(`${this.api}/due/${studentId}`, { params: { scope } });
  }
  remind(body: { studentIds?: number[]; classId?: number | null; scope: 'due' | 'balance' }): Observable<WhatsAppQueued> {
    return this.http.post<WhatsAppQueued>(`${this.api}/remind`, body);
  }
}

/** "3 messages queued · 1 parent has no phone number · 2 were reminded in the last 12 hours". */
export function queuedText(r: WhatsAppQueued): string {
  const parts = [r.queued === 0 ? 'No message sent' : `${r.queued} ${r.queued === 1 ? 'message' : 'messages'} on the way`];
  if (r.noPhone > 0) parts.push(`${r.noPhone} ${r.noPhone === 1 ? 'parent has' : 'parents have'} no mobile number`);
  if (r.alreadySent > 0) parts.push(`${r.alreadySent} already reminded in the last 12 hours`);
  return parts.join(' · ');
}
