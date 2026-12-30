import { Injectable, inject } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import { Observable } from 'rxjs';
import { environment } from '../../../environments/environment';
import { saveBlob } from '../file-preview';
import { blobError } from './expenses.service';
import { LibraryTable, PersonHit } from './library.service';
import { ToastService } from './toast.service';

export type VisitStatus = 'Expected' | 'Waiting' | 'Wait' | 'Approved' | 'Refused' | 'Blocked' | 'Inside' | 'Left' | 'Cancelled';
export interface GateVisit {
  id: number; passNo: string; branchId: number | null; date: string; status: VisitStatus; name: string; phone: string; from: string | null; purpose: string;
  /** No host = the office. */
  hostId: number | null; host: string; studentId: number | null; child: string | null; people: number; vehicleNo: string | null; cardNo: string | null; note: string | null;
  hasPhoto: boolean; expectedAt: string | null; asked: boolean; answer: string | null; answeredBy: string | null; noAnswer: boolean;
  arrivedAt: string | null; inAt: string | null; inBy: string | null; outAt: string | null; outBy: string | null; by: string; neverLeft: boolean;
}
export type PassStatus = 'Pending' | 'Approved' | 'Refused' | 'Out' | 'Back' | 'Cancelled';
export interface GatePass {
  id: number; passNo: string; branchId: number | null; date: string; kind: 'Child' | 'Staff'; status: PassStatus; studentId: number | null; employeeId: number | null; person: string; className: string | null; reason: string;
  collector: string | null; collectorPhone: string | null; collectorAs: string | null; collectorOther: boolean; allowedBy: string | null; decisionNote: string | null;
  willReturn: boolean; returnBy: string | null; outAt: string | null; outBy: string | null; backAt: string | null; backBy: string | null; by: string; byId: number;
}
export interface GateHost { id: number; name: string; detail: string; branchId: number | null; }
export interface GateBranch { id: number; name: string; }
export interface GateOverview {
  today: string; isAdmin: boolean; approval: boolean; photoRequired: boolean; purposes: string[]; hosts: GateHost[]; branches: GateBranch[];
  atGate: GateVisit[]; inside: GateVisit[]; expected: GateVisit[]; visitorsToday: number; passes: GatePass[]; outNow: GatePass[];
}
export interface GatePerson {
  phone: string; name: string | null; isParent: boolean; children: { id: number; name: string; className: string | null }[]; from: string | null; vehicleNo: string | null; lastVisit: string | null; photoOf: number | null;
  inside: boolean; expected: GateVisit | null; blocked: string | null;
}
export interface GateMine { today: string; linked: boolean; purposes: string[]; passes: boolean; branches: GateBranch[]; now: GateVisit[]; expected: GateVisit[]; before: GateVisit[]; }
export interface VisitSend {
  key?: string; branchId?: number | null; name: string; phone: string; from?: string | null; purpose: string; hostId?: number | null; studentId?: number | null; people?: number; vehicleNo?: string | null; cardNo?: string | null;
  note?: string | null; photo?: string | null; date?: string | null; time?: string | null;
}
export interface LetInSend { people?: number; vehicleNo?: string | null; cardNo?: string | null; photo?: string | null; }
/** Someone the school knows for a child. */
export interface Collector { key: string; name: string; as: string; phone: string | null; }
export interface ChildPassSend { key: string; studentId: number; reason: string; collector: string | null; otherName?: string; otherPhone?: string; otherAs?: string; willReturn: boolean; returnBy: string | null; }
export interface StaffPassSend { key: string; employeeId: number; branchId: number | null; reason: string; allowedBy: string; willReturn: boolean; returnBy: string | null; }
export interface GateBlock { id: number; name: string; phone: string; reason: string; by: string; date: string; branch: string | null; }
export interface GateSettings { approval: boolean; photoRequired: boolean; closeAt: string; photoDays: number; staff: { userId: number; name: string; chosen: boolean }[]; }
export interface ChildLeft { id: number; passNo: string; date: string; status: PassStatus; reason: string; collector: string; collectorAs: string; allowedBy: string | null; willReturn: boolean; returnBy: string | null; outAt: string; backAt: string | null; }
export type GateReport = 'visitors' | 'purposes' | 'hosts' | 'open' | 'children' | 'staff';

export const VISIT_WORDS: Record<VisitStatus, string> = { Expected: 'Expected', Waiting: 'Waiting for an answer', Wait: 'Please wait', Approved: 'Send in', Refused: 'Can\'t meet', Blocked: 'Blocked', Inside: 'Inside', Left: 'Left', Cancelled: 'Cancelled' };
export const VISIT_TONE: Record<VisitStatus, string> = { Expected: 'info', Waiting: 'warn', Wait: 'warn', Approved: 'ok', Refused: 'bad', Blocked: 'bad', Inside: 'ok', Left: 'muted', Cancelled: 'muted' };
export const PASS_WORDS: Record<PassStatus, string> = { Pending: 'Waiting for the office', Approved: 'Ready', Refused: 'Not allowed', Out: 'Left', Back: 'Back', Cancelled: 'Cancelled' };
export const PASS_TONE: Record<PassStatus, string> = { Pending: 'warn', Approved: 'ok', Refused: 'bad', Out: 'info', Back: 'ok', Cancelled: 'muted' };
/** The same for one form until it is saved, so pressing twice saves once. */
export const newKey = (): string => `${Date.now().toString(36)}-${Math.random().toString(36).slice(2, 12)}`;

const params = (o: object) => Object.fromEntries(Object.entries(o).filter(([, v]) => v !== null && v !== undefined && v !== '')) as Record<string, string | number>;

/** Visitors & Gate (India). */
@Injectable({ providedIn: 'root' })
export class GateService {
  private http = inject(HttpClient);
  private toast = inject(ToastService);
  private api = `${environment.apiUrl}/school/gate`;

  overview(): Observable<GateOverview> { return this.http.get<GateOverview>(`${this.api}/overview`); }
  person(phone: string): Observable<GatePerson> { return this.http.get<GatePerson>(`${this.api}/person`, { params: { phone } }); }
  scan(code: string): Observable<{ visit?: GateVisit; pass?: GatePass }> { return this.http.get<{ visit?: GateVisit; pass?: GatePass }>(`${this.api}/scan`, { params: { code } }); }

  arrive(v: VisitSend): Observable<GateVisit> { return this.http.post<GateVisit>(`${this.api}/visits`, v); }
  letIn(id: number, v: LetInSend): Observable<GateVisit> { return this.http.post<GateVisit>(`${this.api}/visits/${id}/let-in`, v); }
  left(id: number): Observable<GateVisit> { return this.http.post<GateVisit>(`${this.api}/visits/${id}/left`, {}); }
  close(id: number): Observable<GateVisit> { return this.http.post<GateVisit>(`${this.api}/visits/${id}/close`, {}); }
  answer(id: number, answer: 'in' | 'wait' | 'no', note: string | null): Observable<GateVisit> { return this.http.post<GateVisit>(`${this.api}/visits/${id}/answer`, { answer, note }); }
  visits(f: { from: string | null; to: string | null; q: string; purpose: string; open: boolean }): Observable<{ count: number; rows: GateVisit[] }> { return this.http.get<{ count: number; rows: GateVisit[] }>(`${this.api}/visits`, { params: params({ ...f, open: f.open ? 'true' : null }) }); }
  photo(id: number): Observable<Blob> { return this.http.get(`${this.api}/visits/${id}/photo`, { responseType: 'blob' }); }

  mine(): Observable<GateMine> { return this.http.get<GateMine>(`${this.api}/mine`); }
  announce(v: VisitSend): Observable<GateVisit> { return this.http.post<GateVisit>(`${this.api}/expected`, v); }
  cancelExpected(id: number): Observable<GateVisit> { return this.http.post<GateVisit>(`${this.api}/expected/${id}/cancel`, {}); }

  passes(f: { from: string | null; to: string | null; kind: string }): Observable<GatePass[]> { return this.http.get<GatePass[]>(`${this.api}/passes`, { params: params(f) }); }
  children = (q: string): Observable<PersonHit[]> => this.http.get<PersonHit[]>(`${this.api}/children`, { params: { q } });
  collectors(studentId: number): Observable<Collector[]> { return this.http.get<Collector[]>(`${this.api}/collectors/${studentId}`); }
  childPass(p: ChildPassSend): Observable<GatePass> { return this.http.post<GatePass>(`${this.api}/passes/child`, p); }
  staffPass(p: StaffPassSend): Observable<GatePass> { return this.http.post<GatePass>(`${this.api}/passes/staff`, p); }
  decide(id: number, allow: boolean, note: string | null): Observable<GatePass> { return this.http.post<GatePass>(`${this.api}/passes/${id}/decide`, { allow, note }); }
  out(id: number, collector: string | null): Observable<GatePass> { return this.http.post<GatePass>(`${this.api}/passes/${id}/out`, { collector }); }
  back(id: number): Observable<GatePass> { return this.http.post<GatePass>(`${this.api}/passes/${id}/back`, {}); }
  cancelPass(id: number): Observable<GatePass> { return this.http.post<GatePass>(`${this.api}/passes/${id}/cancel`, {}); }
  /** Times a parent's own child left early. */
  child(studentId: number): Observable<ChildLeft[]> { return this.http.get<ChildLeft[]>(`${this.api}/child/${studentId}`); }

  blocks(): Observable<GateBlock[]> { return this.http.get<GateBlock[]>(`${this.api}/blocks`); }
  block(b: { name: string; phone: string; reason: string }): Observable<GateBlock[]> { return this.http.post<GateBlock[]>(`${this.api}/blocks`, b); }
  lift(id: number): Observable<GateBlock[]> { return this.http.post<GateBlock[]>(`${this.api}/blocks/${id}/lift`, {}); }

  report(kind: GateReport, f: object): Observable<LibraryTable> { return this.http.get<LibraryTable>(`${this.api}/report/${kind}`, { params: params(f) }); }
  reportFile(kind: GateReport, f: object, format: string): Observable<Blob> { return this.http.get(`${this.api}/report/${kind}`, { params: params({ ...f, format }), responseType: 'blob' }); }

  getSwitch(): Observable<{ enabled: boolean }> { return this.http.get<{ enabled: boolean }>(`${this.api}/switch`); }
  saveSwitch(enabled: boolean): Observable<{ enabled: boolean }> { return this.http.put<{ enabled: boolean }>(`${this.api}/switch`, { enabled }); }
  settings(): Observable<GateSettings> { return this.http.get<GateSettings>(`${this.api}/settings`); }
  saveSettings(s: { approval: boolean; photoRequired: boolean; closeAt: string; staffUserIds: number[] }): Observable<GateSettings> { return this.http.put<GateSettings>(`${this.api}/settings`, s); }

  /** The paper pass of a visitor or a gate pass, in the preview window. */
  print(what: GateVisit | GatePass): void {
    const visit = 'phone' in what;
    this.http.get(visit ? `${this.api}/visits/${what.id}/pass` : `${this.api}/passes/${what.id}/paper`, { responseType: 'blob' }).subscribe({
      next: b => saveBlob(b, `${visit ? 'Visitor' : 'Gate-pass'}-${what.passNo}.pdf`),
      error: async err => this.toast.error('Pass', await blobError(err, 'Could not make the pass.'))
    });
  }
}
