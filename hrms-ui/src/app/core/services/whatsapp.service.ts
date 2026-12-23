import { Injectable, inject } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import { Observable } from 'rxjs';
import { environment } from '../../../environments/environment';

// ── WhatsApp messages to parents about fees and new admissions (India): the school's own WhatsApp Business number ──

export type WhatsAppKind = 'Receipt' | 'Due' | 'NotConfirmed' | 'Admission';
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
  admissionTemplate: string | null;
  attachReceipt: boolean;
  /** "Fees pending" goes with the pending invoices as a PDF. */
  attachInvoice: boolean;
  templates: WhatsAppTemplateHelp[];
}

export type MessageChannel = 'WhatsApp' | 'SMS';
/** Why a message went by SMS. */
export type SmsWhy = 'NoWhatsApp' | 'WhatsAppFailed' | 'Also';

export interface WhatsAppMessageRow {
  id: number;
  channel: MessageChannel;
  /** SMS only: why it went by SMS. */
  why: SmsWhy | null;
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

export interface WhatsAppForStudent {
  kind: 'Due' | 'Receipt';
  receiptId: number | null;
  familyNo: string | null;
  /** Sent from the school's connected number, without opening WhatsApp. */
  auto: boolean;
  /** Sent automatically with the invoice / receipt PDF. */
  withPdf: boolean;
  manual: WhatsAppManual[];
}

/**
 * The parent's own chat with the message typed. On a computer straight in WhatsApp Web, without
 * wa.me's "Continue to chat / download WhatsApp" page; on a phone wa.me opens the app itself.
 */
export function whatsAppChatUrl(m: { phone: string; text: string }): string {
  const phone = m.phone.replace(/\D/g, ''), text = encodeURIComponent(m.text);
  const onPhone = typeof navigator !== 'undefined' && /Android|iPhone|iPad|iPod/i.test(navigator.userAgent);
  return onPhone ? `https://wa.me/${phone}?text=${text}` : `https://web.whatsapp.com/send?phone=${phone}&text=${text}`;
}

/** `queued` = WhatsApp messages, `sms` = SMS (MSG91). */
export interface WhatsAppQueued { queued: number; noPhone: number; alreadySent: number; students: number; sms?: number; }

// ── SMS to parents (India, the school's own MSG91 account) ──

export type SmsMode = 'Off' | 'Fallback' | 'Both';

export interface SmsTemplateHelp {
  kind: WhatsAppKind;
  /** Our wording for the DLT portal ({#var#}). */
  dltText: string;
  /** The same for the MSG91 template (##var1##…). */
  msg91Text: string;
  values: string[];
}

export interface SmsSettings {
  connected: boolean;
  keyUnreadable: boolean;
  connectedAt: string | null;
  mode: SmsMode;
  receiptTemplateId: string | null;
  dueTemplateId: string | null;
  notConfirmedTemplateId: string | null;
  admissionTemplateId: string | null;
  templates: SmsTemplateHelp[];
}

export const SMS_WHY_LABELS: Record<SmsWhy, string> = {
  NoWhatsApp: 'WhatsApp not set up for this',
  WhatsAppFailed: 'WhatsApp failed',
  Also: 'Also by SMS'
};

export const WHATSAPP_KIND_LABELS: Record<WhatsAppKind, string> = {
  Receipt: 'Payment received',
  Due: 'Fees pending',
  NotConfirmed: 'Payment not confirmed',
  Admission: 'Admission confirmed'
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
    notConfirmedTemplate: string | null; admissionTemplate: string | null; attachReceipt: boolean; attachInvoice: boolean;
  }): Observable<WhatsAppSettings> {
    return this.http.put<WhatsAppSettings>(`${this.api}/settings`, s);
  }
  test(kind: WhatsAppKind, phone: string): Observable<{ message: string }> {
    return this.http.post<{ message: string }>(`${this.api}/test`, { kind, phone });
  }

  // Messages
  messages(status?: string, q?: string, channel?: MessageChannel): Observable<WhatsAppMessageList> {
    const params: Record<string, string> = {};
    if (status) params['status'] = status;
    if (q) params['q'] = q;
    if (channel) params['channel'] = channel;
    return this.http.get<WhatsAppMessageList>(`${this.api}/messages`, { params });
  }
  retry(id: number, channel: MessageChannel = 'WhatsApp'): Observable<{ id: number }> {
    return channel === 'SMS'
      ? this.http.post<{ id: number }>(`${this.smsApi}/messages/${id}/retry`, {})
      : this.http.post<{ id: number }>(`${this.api}/messages/${id}/retry`, {});
  }

  // SMS (MSG91) settings (head office)
  private smsApi = `${environment.apiUrl}/school/sms`;
  smsSettings(): Observable<SmsSettings> { return this.http.get<SmsSettings>(`${this.smsApi}/settings`); }
  smsConnect(authKey: string): Observable<{ settings: SmsSettings; credits: number | null }> {
    return this.http.put<{ settings: SmsSettings; credits: number | null }>(`${this.smsApi}/connection`, { authKey });
  }
  smsDisconnect(): Observable<SmsSettings> { return this.http.delete<SmsSettings>(`${this.smsApi}/connection`); }
  smsSave(s: {
    mode: SmsMode; receiptTemplateId: string | null; dueTemplateId: string | null;
    notConfirmedTemplateId: string | null; admissionTemplateId: string | null;
  }): Observable<SmsSettings> {
    return this.http.put<SmsSettings>(`${this.smsApi}/settings`, s);
  }
  smsTest(kind: WhatsAppKind, phone: string): Observable<{ message: string }> {
    return this.http.post<{ message: string }>(`${this.smsApi}/test`, { kind, phone });
  }

  // A receipt (Fee Collection)
  receipt(receiptId: number | null, familyNo: string | null): Observable<{ auto: boolean; messages: WhatsAppMessageRow[]; manual: WhatsAppManual[] }> {
    const params: Record<string, string> = {};
    if (familyNo) params['familyNo'] = familyNo; else if (receiptId) params['receiptId'] = String(receiptId);
    return this.http.get<any>(`${this.api}/receipt`, { params });
  }
  sendReceipt(receiptId: number | null, familyNo: string | null): Observable<WhatsAppQueued> {
    return this.http.post<WhatsAppQueued>(`${this.api}/receipt`, { receiptId, familyNo });
  }

  // Admission confirmed (after a new admission)
  admission(studentId: number): Observable<{ auto: boolean; reference: string; messages: WhatsAppMessageRow[]; manual: WhatsAppManual[] }> {
    return this.http.get<any>(`${this.api}/admission/${studentId}`);
  }
  sendAdmission(studentId: number): Observable<WhatsAppQueued> {
    return this.http.post<WhatsAppQueued>(`${this.api}/admission/${studentId}`, {});
  }

  // Fees pending
  /** The reminder; nothing pending → kind "Receipt": the message of the child's latest receipt (receiptId null = none). */
  due(studentId: number, scope: 'due' | 'balance'): Observable<WhatsAppForStudent> {
    return this.http.get<any>(`${this.api}/due/${studentId}`, { params: { scope } });
  }
  remind(body: { studentIds?: number[]; classId?: number | null; scope: 'due' | 'balance' }): Observable<WhatsAppQueued> {
    return this.http.post<WhatsAppQueued>(`${this.api}/remind`, body);
  }
}

/** "3 messages queued · 1 SMS · 1 parent has no phone number · 2 were reminded in the last 12 hours". */
export function queuedText(r: WhatsAppQueued): string {
  const sms = r.sms ?? 0;
  const parts = [r.queued === 0 && sms === 0 ? 'No message sent'
    : r.queued === 0 ? `${sms} SMS on the way`
    : `${r.queued} WhatsApp ${r.queued === 1 ? 'message' : 'messages'} on the way` + (sms ? ` (+ ${sms} SMS)` : '')];
  if (r.noPhone > 0) parts.push(`${r.noPhone} ${r.noPhone === 1 ? 'parent has' : 'parents have'} no mobile number`);
  if (r.alreadySent > 0) parts.push(`${r.alreadySent} already reminded in the last 12 hours`);
  return parts.join(' · ');
}
