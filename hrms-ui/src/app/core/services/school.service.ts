import { Injectable, PLATFORM_ID, inject } from '@angular/core';
import { isPlatformBrowser } from '@angular/common';
import { HttpClient } from '@angular/common/http';
import { BehaviorSubject, Observable, Subject, of, catchError, map, tap, finalize, shareReplay } from 'rxjs';
import type { HubConnection } from '@microsoft/signalr';
import { environment } from '../../../environments/environment';
import { AuthService } from './auth.service';
import { saveBlob } from '../file-preview';

/** School day timings (Company Settings → School features). */
export interface SchoolTimesSetting {
  start: string; lateAfter: string; absentAfter: string;
  halfDayEnd: string; fullDayEnd: string; daycareEnd: string;
  autoCheckOutAt: string;
  /** 9:00 reminder to parents, 9:30 automatic absent, evening automatic check-out. */
  auto: boolean;
  /** Session hours come from this price list (School → Fees → Price lists), when there is one. */
  priceList?: string | null;
  sessions?: { sessionType: string; start: string; end: string }[];
}

// ── Models ────────────────────────────────────────────────────────────────

/** The signed-in user's place in the school features (from GET /school/me). */
export interface SchoolMe {
  enabled: boolean;
  /** Homework is switched on, and this login may give it (staff) or see it (parents). */
  homework?: boolean;
  /** India: this login may enter exam marks (office, class teachers, subject teachers for their own subjects). */
  marks?: boolean;
  /** India: this login may use admission enquiries (admins, and staff the school chose). */
  enquiries?: boolean;
  /** India: this login may add expenses (admins, and staff the school chose). */
  expenses?: boolean;
  /** India: this login runs the library (admins, and librarians the school chose). */
  library?: boolean;
  /** India: the library is switched on; everyone sees their own (children's) books. */
  libraryBooks?: boolean;
  /** India: this login runs the school store (admins, and staff the school chose). */
  store?: boolean;
  /** India: the school store is switched on; parents see what was bought for their child. */
  storeBought?: boolean;
  /** India: this login works at the gate (admins, and staff the school chose). */
  gate?: boolean;
  /** India: Visitors & Gate is switched on; staff answer for their own visitors. */
  gateOn?: boolean;
  /** India: this login is a driver or attendant who marks bus trips (in the phone app). */
  busTrips?: boolean;
  /** India: the parent's children who take the school bus. */
  busChildIds?: number[];
  userId: number;
  name: string;
  isAdmin: boolean;
  isTeacher: boolean;
  isParent: boolean;
  classes: { id: number; name: string }[];
  children: ChildSummary[] | null;
  /** School menu for this company's country and this login (admin / class teacher); empty otherwise. */
  menu?: SchoolMenuItem[];
  /** The school's contact details and current academic year (sidebar and top bar). */
  school?: { name: string; logoUrl: string | null; phone: string | null; address: string | null; website: string | null; academicYear?: string | null };
}

/** A School menu entry: page key (mapped to a page by the client) and its name in this country. */
export interface SchoolMenuItem {
  key: string;
  label: string;
}

export interface ChildSummary {
  id: number;
  fullName: string;
  dateOfBirth: string | null;
  /** "Boy" / "Girl": picks the default picture when there is no photo. */
  gender?: string | null;
  sessionType: string;
  classId: number | null;
  className: string | null;
  classTeacherName: string | null;
  photoUpdatedAt?: string | null;
}

export interface SchoolClass {
  id: number;
  name: string;
  description: string | null;
  sortOrder: number;
  isActive: boolean;
  classTeacherId: number | null;
  classTeacherName: string | null;
  /** Other teachers of the class (they see its children and answer its parents too). */
  teacherIds?: number[];
  teacherNames?: string[];
  studentCount: number;
  /** India: standard ("6th"), section ("B"), medium ("English"). */
  standard?: string | null;
  section?: string | null;
  medium?: string | null;
  /** School groups: the class's branch. */
  branchId?: number | null;
  branchName?: string | null;
  /** India form: the standard was emptied (clear standard, section and medium). */
  clearStandard?: boolean;
  /** Saving: list it right after this class (0 = first); omitted = its automatic / present place. */
  placeAfterId?: number | null;
}

export interface StudentParentInfo {
  id: number;
  fullName: string;
  relationship: string;
  phone: string | null;
  email: string | null;
  hasLogin: boolean;
  isActive: boolean;
  photoUpdatedAt?: string | null;
}

export interface Student {
  id: number;
  fullName: string;
  admissionNo: string | null;
  dateOfBirth: string | null;
  gender: string | null;
  classId: number | null;
  className: string | null;
  classTeacherName: string | null;
  sessionType: string;
  joinedOn: string | null;
  medicalNotes: string | null;
  emergencyContactName: string | null;
  emergencyContactPhone: string | null;
  notes: string | null;
  isActive: boolean;
  parents: StudentParentInfo[];
  /** Single parent confirmed by the office: no mother / father to record. */
  noMotherOnRecord?: boolean;
  noFatherOnRecord?: boolean;
  /** Profile photo version (null = none). */
  photoUpdatedAt?: string | null;
  /** Children sharing a parent (admins only). */
  siblings?: { id: number; fullName: string; className: string | null; isActive: boolean; via: string }[];
  /** India: roll number in the current academic year. */
  rollNo?: number | null;
}

/** India admission form details (sent with the child; GET /school/admission/students/{id}). */
export interface AdmissionDetails {
  bloodGroup: string | null;
  religion: string | null;
  category: string | null;
  subCaste: string | null;
  isEws: boolean;
  motherTongue: string | null;
  nationality: string | null;
  cwsn: string | null;
  identificationMark1: string | null;
  identificationMark2: string | null;
  /** Saving: null = keep the stored number, '' = remove it. Loading: always null (see aadhaarMasked). */
  aadhaar?: string | null;
  aadhaarMasked?: string | null;
  hasAadhaar?: boolean;
  pen: string | null;
  apaarId: string | null;
  childInfoId: string | null;
  admittedClass: string | null;
  previousSchool: string | null;
  previousClass: string | null;
  previousTcNo: string | null;
  previousTcDate: string | null;
  addressLine: string | null;
  village: string | null;
  mandal: string | null;
  district: string | null;
  state: string | null;
  pinCode: string | null;
  leftOn?: string | null;
  leavingReason?: string | null;
}

/** Two sections of one class ("6th-A" and "6th-B", same branch): students may move between them during the year. */
export function sameStandard(a: SchoolClass, b: SchoolClass): boolean {
  const of = (c: SchoolClass) => (c.standard ?? (c.name.lastIndexOf('-') > 0 ? c.name.slice(0, c.name.lastIndexOf('-')) : c.name)).trim().toLowerCase();
  return (a.branchId ?? null) === (b.branchId ?? null) && of(a) === of(b);
}

export type StudentSave = Omit<Student, 'id' | 'className' | 'classTeacherName' | 'parents' | 'siblings' | 'rollNo'> & {
  /** India, Edit: why the child goes to a different class (not just another section). */
  classChangeReason?: string;
  /** Parents to link; null/undefined leaves the links unchanged. */
  parentIds?: number[] | null;
  /** Save even if a child with the same name and date of birth exists. */
  allowDuplicate?: boolean;
  /** India admission form details; omitted = unchanged. */
  admission?: AdmissionDetails | null;
  /** New child (India): send "admission confirmed" on WhatsApp to the parents (omitted = yes). */
  notifyParents?: boolean;
  /** New child (India): the enquiry it comes from, which becomes Admitted. */
  enquiryId?: number | null;
};

export interface ParentRecord {
  id: number;
  fullName: string;
  email: string | null;
  phone: string | null;
  relationship: string;
  isActive: boolean;
  createdAt: string;
  photoUpdatedAt?: string | null;
  hasLogin: boolean;
  username: string | null;
  loginActive: boolean;
  loginPending: boolean;
  /** India admission form. */
  occupation?: string | null;
  qualification?: string | null;
  annualIncome?: number | null;
  children: {
    id: number; fullName: string; isActive: boolean; className: string | null;
    /** The child's other parents ("Rudvik, with Mohan"). */
    otherParents?: { id: number; fullName: string; relationship: string }[];
  }[];
}

export interface ParentSave {
  fullName: string;
  email: string | null;
  phone: string | null;
  relationship: string;
  isActive: boolean;
  /** Children to link; null = leave unchanged (children are set on the child or under Families). */
  studentIds: number[] | null;
  createLogin: boolean;
  /** Optional new password for an existing login (changed by the parent at next sign-in). */
  password?: string | null;
  /** India: occupation, qualification, annual income; omitted = unchanged. */
  details?: { occupation: string | null; qualification: string | null; annualIncome: number | null } | null;
}


/** A mother and/or father and the children they share (School → Families). */
export interface FamilyParent { id: number; fullName: string; phone: string | null; hasLogin: boolean; }
export interface Family {
  mother: FamilyParent | null;
  father: FamilyParent | null;
  /** Single parent confirmed: no mother / father on record (not a gap to fill). */
  noMother: boolean;
  noFather: boolean;
  children: { id: number; fullName: string; className: string | null; isActive: boolean; guardians: { id: number; fullName: string }[] }[];
}

export interface FamilySave {
  motherId: number | null;
  fatherId: number | null;
  studentIds: number[];
  removeStudentIds: number[];
  noMother: boolean;
  noFather: boolean;
}

/** Someone besides the parents who may collect a child; counts once the office approves. */
export interface PickupPerson {
  id: number;
  studentId: number;
  fullName: string;
  relationship: string;
  phone: string | null;
  note: string | null;
  status: 'Pending' | 'Approved' | 'Rejected';
  addedByName: string | null;
  createdAt: string;
  decidedAt: string | null;
  decidedByName: string | null;
  rejectReason: string | null;
  /** Office list only. */
  childName?: string;
  className?: string | null;
}

/** The parent's Account page (GET school/account). */
export interface ParentAccount {
  parent: { id: number; fullName: string; email: string | null; phone: string | null; relationship: string; username: string | null; photoUpdatedAt?: string | null };
  children: {
    id: number; fullName: string; dateOfBirth: string | null; gender: string | null; sessionType: string;
    joinedOn: string | null; admissionNo: string | null; medicalNotes: string | null;
    emergencyContactName: string | null; emergencyContactPhone: string | null; photoUpdatedAt?: string | null;
    className: string | null; classTeacher: string | null;
    contacts: { id: number; fullName: string; relationship: string; phone: string | null; isMe: boolean }[];
    pickupPeople: PickupPerson[];
  }[];
}
export interface Announcement {
  id: number;
  title: string;
  body: string;
  classId: number | null;
  className: string | null;
  createdByName: string;
  createdAt: string;
  attachment: { name: string; contentType: string; size: number } | null;
  isRead: boolean;
  canDelete: boolean;
  readCount: number | null;
  audienceCount: number | null;
}

export interface ConversationSummary {
  id: number;
  kind: 'Teacher' | 'Office';
  studentId: number;
  studentName: string;
  className: string | null;
  lastMessageAt: string | null;
  subject: string;
  status: ConversationStatus;
  startedByMe: boolean;
  title: string;
  teacherName: string | null;
  parentNames: string[];
  lastMessage: { text: string; senderName: string; mine: boolean } | null;
  unread: number;
}

export interface ChatMessage {
  id: number;
  conversationId: number;
  senderUserId: number;
  senderName: string;
  senderRole: 'Parent' | 'Teacher' | 'Office';
  body: string;
  sentAt: string;
  attachment: { name: string; contentType: string; size: number } | null;
}

export type ConversationStatus = 'Open' | 'Closed';

export interface ConversationHeader {
  id: number;
  kind: 'Teacher' | 'Office';
  studentId: number;
  subject: string;
  status: ConversationStatus;
  closedAt: string | null;
  closedByName: string | null;
  studentName: string;
  className: string | null;
  teacherName: string | null;
  title: string;
  parents: { fullName: string; relationship: string; hasLogin: boolean }[];
}

export interface MessagePage {
  conversation: ConversationHeader;
  messages: ChatMessage[];
  hasMore: boolean;
  seenUpTo: number;
}

/** Live events from /api/hubs/chat. */
export interface LiveMessage { conversationId: number; message: ChatMessage; }
export interface LiveConversation { conversationId: number; status: ConversationStatus; closedByName: string | null; }
export interface LiveRead { conversationId: number; userId: number; lastReadMessageId: number; byParent: boolean; }

export const SESSION_TYPES = ['Half day', 'Full day', 'Daycare'];
export const RELATIONSHIPS = ['Mother', 'Father', 'Guardian'];

/**
 * School features: classes, children, parents, announcements and parent messages.
 * Also keeps the live connection (SignalR) and the unread counts for the menu badges.
 */
@Injectable({ providedIn: 'root' })
export class SchoolService {
  private api = `${environment.apiUrl}/school`;
  private http = inject(HttpClient);
  private auth = inject(AuthService);
  private isBrowser = isPlatformBrowser(inject(PLATFORM_ID));

  private meSubject = new BehaviorSubject<SchoolMe | null>(null);
  /** Null until loaded (or when school features don't apply to this login). */
  readonly me$ = this.meSubject.asObservable();
  private meFor: string | null = null;

  private unreadMessagesSubject = new BehaviorSubject<number>(0);
  readonly unreadMessages$ = this.unreadMessagesSubject.asObservable();
  private unreadAnnouncementsSubject = new BehaviorSubject<number>(0);
  readonly unreadAnnouncements$ = this.unreadAnnouncementsSubject.asObservable();

  /** New message in any thread this user sees. */
  readonly liveMessage$ = new Subject<LiveMessage>();
  /** Someone read a thread up to a message ("Seen" ticks). */
  readonly liveRead$ = new Subject<LiveRead>();
  /** A conversation was closed or reopened. */
  readonly liveConversation$ = new Subject<LiveConversation>();
  /** A new announcement for this parent. */
  readonly liveAnnouncement$ = new Subject<{ id: number; title: string; className: string | null }>();
  /** A child's day changed: check-in / check-out, daily report published (parents). */
  readonly liveDay$ = new Subject<{ studentId: number; date: string }>();
  /** A parent's absence / pickup note was sent or seen. */
  /** Something changed at the gate: a visitor came, was answered or left, or a gate pass. */
  readonly liveGate$ = new Subject<void>();
  readonly liveNote$ = new Subject<{ id: number; studentId: number }>();
  /** An invoice was sent, paid or a reminder came (parents). */
  readonly liveFees$ = new Subject<{ studentId: number }>();

  private hub: HubConnection | null = null;

  constructor() {
    // Signing out stops the live connection and forgets this user's school details.
    this.auth.isLoggedIn().subscribe(loggedIn => {
      if (!loggedIn) this.reset();
    });
  }

  // ── Me, badges, live connection ──

  /** Loads /school/me once per login (force = reload) and starts live updates when it applies. */
  loadMe(force = false): Observable<SchoolMe | null> {
    const token = this.auth.getToken();
    if (!token) return of(null);
    if (!force && this.meFor === token && this.meSubject.value) return of(this.meSubject.value);
    // The sidebar, the top bar and the page all ask at once when a page opens: share one request
    if (!force && this.meRequest && this.meRequestFor === token) return this.meRequest;
    this.meRequestFor = token;
    this.meRequest = this.http.get<SchoolMe>(`${this.api}/me`).pipe(
      tap(me => {
        this.meFor = token;
        this.meSubject.next(me);
        if (me.enabled && (me.isAdmin || me.isTeacher || me.isParent)) {
          this.refreshUnread();
          this.connect();
        } else {
          this.disconnect();
        }
      }),
      catchError(() => of(null)),
      finalize(() => { this.meRequest = null; }),
      shareReplay(1)
    );
    return this.meRequest;
  }
  private meRequest: Observable<SchoolMe | null> | null = null;
  private meRequestFor: string | null = null;

  get me(): SchoolMe | null { return this.meSubject.value; }

  refreshUnread(): void {
    const me = this.meSubject.value;
    if (!me?.enabled) return;
    this.http.get<{ count: number }>(`${this.api}/messages/unread-count`)
      .subscribe({ next: r => this.unreadMessagesSubject.next(r.count), error: () => {} });
    if (me.isParent)
      this.http.get<{ count: number }>(`${this.api}/announcements/unread-count`)
        .subscribe({ next: r => this.unreadAnnouncementsSubject.next(r.count), error: () => {} });
  }

  private connecting = false;

  private async connect(): Promise<void> {
    if (!this.isBrowser || this.hub || this.connecting) return;
    this.connecting = true;
    // The SignalR client is only downloaded by logins that use the school features
    const { HubConnectionBuilder, LogLevel } = await import('@microsoft/signalr').finally(() => this.connecting = false);
    if (this.hub || !this.auth.getToken() || !this.meSubject.value?.enabled) return;   // signed out meanwhile
    const hubUrl = environment.apiUrl.replace(/\/$/, '') + '/hubs/chat';
    this.hub = new HubConnectionBuilder()
      .withUrl(hubUrl, { accessTokenFactory: () => this.auth.getToken() ?? '', withCredentials: false })
      .withAutomaticReconnect()
      .configureLogging(LogLevel.Warning)
      .build();

    this.hub.on('message', (e: LiveMessage) => {
      this.liveMessage$.next(e);
      if (e.message.senderUserId !== this.meSubject.value?.userId) this.refreshUnread();
    });
    this.hub.on('read', (e: LiveRead) => {
      this.liveRead$.next(e);
      if (e.userId === this.meSubject.value?.userId) this.refreshUnread();
    });
    this.hub.on('conversation', (e: LiveConversation) => this.liveConversation$.next(e));
    this.hub.on('announcement',(e: { id: number; title: string; className: string | null }) => {
      this.liveAnnouncement$.next(e);
      this.refreshUnread();
    });
    this.hub.on('day', (e: { studentId: number; date: string }) => this.liveDay$.next(e));
    this.hub.on('note', (e: { id: number; studentId: number }) => this.liveNote$.next(e));
    this.hub.on('gate', () => this.liveGate$.next());
    this.hub.on('fees', (e: { studentId: number }) => this.liveFees$.next(e));
    // After a dropped connection, catch up on anything missed
    this.hub.onreconnected(() => this.refreshUnread());

    this.hub.start().catch(err => console.warn('Live updates unavailable; messages still load on refresh.', err));
  }

  private disconnect(): void {
    const hub = this.hub;
    this.hub = null;
    if (hub && hub.state !== 'Disconnected') hub.stop().catch(() => {});
  }

  private reset(): void {
    this.disconnect();
    this.meFor = null;
    this.meSubject.next(null);
    this.unreadMessagesSubject.next(0);
    this.unreadAnnouncementsSubject.next(0);
  }

  // ── Settings ──

  /** School day timings ("HH:mm"): start, late after, absent after, session ends, automatic check-out. */
  times(): Observable<SchoolTimesSetting> { return this.http.get<SchoolTimesSetting>(`${this.api}/times`); }

  saveTimes(t: SchoolTimesSetting): Observable<SchoolTimesSetting> {
    return this.http.put<SchoolTimesSetting>(`${this.api}/times`, t);
  }

  setEnabled(enabled: boolean): Observable<{ enabled: boolean }> {
    return this.http.put<{ enabled: boolean }>(`${this.api}/settings`, { enabled })
      .pipe(tap(() => this.loadMe(true).subscribe()));
  }

  // ── Classes ──

  getClasses(): Observable<SchoolClass[]> { return this.http.get<SchoolClass[]>(`${this.api}/classes`); }

  /** The school admin's dashboard (Dashboard page when school features are on). */
  getDashboard(): Observable<SchoolDashboard> { return this.http.get<SchoolDashboard>(`${this.api}/dashboard`); }
  createClass(c: Partial<SchoolClass>): Observable<{ id: number }> { return this.http.post<{ id: number }>(`${this.api}/classes`, c); }
  /** India: add the usual classes (Play … 12th) from one to another, with sections ("1st-A"); existing names are skipped. */
  createStandardClasses(from: string, to: string, sections: string[], medium?: string | null, branchId?: number | null): Observable<{ added: number; skipped: number }> {
    return this.http.post<{ added: number; skipped: number }>(`${this.api}/classes/standard`, { from, to, sections, medium: medium || null, branchId: branchId ?? null });
  }
  updateClass(id: number, c: Partial<SchoolClass>): Observable<{ id: number }> { return this.http.put<{ id: number }>(`${this.api}/classes/${id}`, c); }
  /** The order classes are listed in everywhere: every class shown, in the wanted order. */
  orderClasses(ids: number[]): Observable<void> { return this.http.put<void>(`${this.api}/classes/order`, { ids }); }
  /** Back to the automatic order (India: Play, Nursery, LKG … 12th; else by name). */
  autoOrderClasses(): Observable<void> { return this.http.put<void>(`${this.api}/classes/order`, { automatic: true }); }
  deleteClass(id: number): Observable<void> { return this.http.delete<void>(`${this.api}/classes/${id}`); }

  // ── Children ──

  getStudents(classId?: number | null, includeInactive = false): Observable<Student[]> {
    const params: Record<string, string> = {};
    if (classId) params['classId'] = String(classId);
    if (includeInactive) params['includeInactive'] = 'true';
    return this.http.get<Student[]>(`${this.api}/students`, { params });
  }
  /** One child (admin, their class teacher or their parent). */
  getStudent(id: number): Observable<Student> { return this.http.get<Student>(`${this.api}/students/${id}`); }
  /** `whatsAppQueued` / `smsQueued`: India — "admission confirmed" messages on the way to the parents. */
  createStudent(s: StudentSave): Observable<{ id: number; admissionNo?: string | null; whatsAppQueued?: number; smsQueued?: number }> {
    return this.http.post<{ id: number; admissionNo?: string | null; whatsAppQueued?: number; smsQueued?: number }>(`${this.api}/students`, s);
  }
  updateStudent(id: number, s: StudentSave): Observable<{ id: number; admissionNo?: string | null }> { return this.http.put<{ id: number; admissionNo?: string | null }>(`${this.api}/students/${id}`, s); }
  deleteStudent(id: number): Observable<void> { return this.http.delete<void>(`${this.api}/students/${id}`); }

  // ── Parents ──

  getParents(): Observable<ParentRecord[]> { return this.http.get<ParentRecord[]>(`${this.api}/parents`); }
  createParent(p: ParentSave): Observable<{ id: number; message: string | null }> { return this.http.post<{ id: number; message: string | null }>(`${this.api}/parents`, p); }
  updateParent(id: number, p: ParentSave): Observable<{ id: number; message: string | null }> { return this.http.put<{ id: number; message: string | null }>(`${this.api}/parents/${id}`, p); }

  // Families (a mother and father and their children)
  getFamilies(): Observable<Family[]> { return this.http.get<Family[]>(`${this.api}/families`); }
  saveFamily(f: FamilySave): Observable<{ changed: number }> { return this.http.put<{ changed: number }>(`${this.api}/families`, f); }

  // Pick-up people: parents add, the office approves
  getPickupPeople(status: 'Pending' | 'all' = 'Pending'): Observable<PickupPerson[]> {
    return this.http.get<PickupPerson[]>(`${this.api}/pickup-people`, { params: { status } });
  }
  approvePickupPerson(id: number): Observable<PickupPerson> { return this.http.post<PickupPerson>(`${this.api}/pickup-people/${id}/approve`, {}); }
  rejectPickupPerson(id: number, reason: string | null): Observable<PickupPerson> {
    return this.http.post<PickupPerson>(`${this.api}/pickup-people/${id}/reject`, { reason });
  }

  // Parent: own Account page
  getAccount(): Observable<ParentAccount> { return this.http.get<ParentAccount>(`${this.api}/account`); }
  setMyPhone(phone: string): Observable<{ phone: string }> { return this.http.put<{ phone: string }>(`${this.api}/account/phone`, { phone }); }
  addPickupPerson(p: { studentIds: number[]; fullName: string; relationship: string; phone: string; note: string | null }): Observable<PickupPerson[]> {
    return this.http.post<PickupPerson[]>(`${this.api}/account/pickup-people`, p);
  }
  removePickupPerson(id: number): Observable<void> { return this.http.delete<void>(`${this.api}/account/pickup-people/${id}`); }
  inviteParent(id: number): Observable<{ message: string }> { return this.http.post<{ message: string }>(`${this.api}/parents/${id}/invite`, {}); }
  deleteParent(id: number): Observable<void> { return this.http.delete<void>(`${this.api}/parents/${id}`); }

  // ── Announcements ──

  getAnnouncements(): Observable<Announcement[]> { return this.http.get<Announcement[]>(`${this.api}/announcements`); }
  createAnnouncement(title: string, body: string, classId: number | null, file: File | null): Observable<{ id: number; sentTo: number }> {
    const form = new FormData();
    form.append('title', title);
    form.append('body', body);
    if (classId) form.append('classId', String(classId));
    if (file) form.append('file', file);
    return this.http.post<{ id: number; sentTo: number }>(`${this.api}/announcements`, form);
  }
  markAnnouncementRead(id: number): Observable<void> {
    return this.http.post<void>(`${this.api}/announcements/${id}/read`, {}).pipe(tap(() => this.refreshUnread()));
  }
  deleteAnnouncement(id: number): Observable<void> { return this.http.delete<void>(`${this.api}/announcements/${id}`); }
  announcementAttachment(id: number): Observable<Blob> {
    return this.http.get(`${this.api}/announcements/${id}/attachment`, { responseType: 'blob' });
  }

  // ── Messages ──

  getConversations(): Observable<ConversationSummary[]> { return this.http.get<ConversationSummary[]>(`${this.api}/conversations`); }
  openConversation(studentId: number, kind: 'Teacher' | 'Office'): Observable<{ id: number }> {
    return this.http.post<{ id: number }>(`${this.api}/conversations/open`, { studentId, kind });
  }
  /** Starts a new conversation about a child, with a subject and the first message. */
  startConversation(studentId: number, kind: 'Teacher' | 'Office', subject: string, body: string, file: File | null)
    : Observable<{ id: number; message: ChatMessage }> {
    const form = new FormData();
    form.append('studentId', String(studentId));
    form.append('kind', kind);
    form.append('subject', subject);
    form.append('body', body);
    if (file) form.append('file', file);
    return this.http.post<{ id: number; message: ChatMessage }>(`${this.api}/conversations`, form);
  }
  setConversationStatus(conversationId: number, close: boolean): Observable<{ status: ConversationStatus; closedByName: string | null }> {
    return this.http.post<{ status: ConversationStatus; closedByName: string | null }>(
      `${this.api}/conversations/${conversationId}/${close ? 'close' : 'reopen'}`, {});
  }
  getMessages(conversationId: number, before?: number): Observable<MessagePage> {
    const params: Record<string, string> = before ? { before: String(before) } : {};
    return this.http.get<MessagePage>(`${this.api}/conversations/${conversationId}/messages`, { params });
  }
  sendMessage(conversationId: number, body: string, file: File | null): Observable<ChatMessage> {
    const form = new FormData();
    form.append('body', body);
    if (file) form.append('file', file);
    return this.http.post<ChatMessage>(`${this.api}/conversations/${conversationId}/messages`, form);
  }
  markRead(conversationId: number, lastMessageId: number): Observable<void> {
    return this.http.post<void>(`${this.api}/conversations/${conversationId}/read`, { lastMessageId })
      .pipe(tap(() => this.refreshUnread()));
  }
  attachment(messageId: number): Observable<Blob> {
    return this.http.get(`${this.api}/attachments/${messageId}`, { responseType: 'blob' });
  }

  /**
   * Shows a protected file (needs the login token) in the preview window, with a Download button.
   * <paramref name="name"/> is the file name it is saved under (the extension follows the file's type when left out).
   */
  openBlob(blob$: Observable<Blob>, name = 'document'): void {
    blob$.subscribe({
      next: b => saveBlob(b, /\.[a-z0-9]{2,5}$/i.test(name) ? name : name + extensionFor(b.type)),
      error: () => {}
    });
  }
}

/** "3 years 2 months" from a date of birth (children's ages on the class lists). */
export function ageText(dob: string | null): string {
  if (!dob) return '';
  const d = new Date(dob);
  const now = new Date();
  let months = (now.getFullYear() - d.getFullYear()) * 12 + (now.getMonth() - d.getMonth());
  if (now.getDate() < d.getDate()) months--;
  if (months < 0) return '';
  const y = Math.floor(months / 12), m = months % 12;
  if (y === 0) return `${m} month${m === 1 ? '' : 's'}`;
  return m === 0 ? `${y} year${y === 1 ? '' : 's'}` : `${y}y ${m}m`;
}

/** GET /api/school/dashboard — see SchoolDashboardController. */
export interface SchoolDashboard {
  today: string;
  /** Current academic year's name (India, e.g. "2026-27"); null when none is set. */
  academicYear: string | null;
  classes: number;
  collectedToday: number;
  receiptsToday: number;
  /** Children who joined since the academic year began (else since 1 January). */
  admissionsThisYear: number;
  admissionsFrom: string;
  noticesThisMonth: number;
  students: { total: number; newThisMonth: number; present: number; absent: number; late: number; marked: number };
  staff: { total: number; present: number; onLeave: number };
  fees: {
    billedThisMonth: number; collectedThisMonth: number; overdue: number; overdueStudents: number;
    months: { month: string; billed: number; collected: number }[];
    byClass: { classId: number; className: string; billed: number; paid: number; percent: number }[];
    topOverdue: { studentId: number; name: string; className: string; amount: number; invoices: number }[];
  };
  attendance: {
    trend: { date: string; present: number; marked: number; percent: number }[];
    byClass: { classId: number; className: string; total: number; present: number }[];
    absentToday: { studentId: number; name: string; className: string; reason: string | null }[];
  };
  needs: { feeClaims: number; pickupPeople: number; leaveRequests: number; absenceNotesUnseen: number; absenceNotesToday: number };
  /** India only (null elsewhere); hasMarks false until marks are entered. */
  exams: null | {
    hasMarks: boolean; examId?: number; examName?: string; students?: number; passPercent?: number; average?: number; passMark?: number;
    byClass?: { className: string; average: number; students: number }[];
    grades?: { grade: string; count: number }[];
    top?: { studentId: number; name: string; className: string; percent: number }[];
    weakSubjects?: { subject: string; average: number }[];
  };
  birthdays: { name: string; kind: string }[];
  holidays: { name: string; date: string }[];
  /** School groups, head office on "All branches": each branch side by side (null otherwise). */
  branches?: null | {
    examName: string | null;
    rows: {
      branchId: number; name: string; students: number; presentToday: number; staff: number;
      billedThisMonth: number; collectedThisMonth: number; collectionPercent: number | null;
      overdue: number; attendancePercent: number | null; examPassPercent: number | null;
    }[];
  };
  announcements: { id: number; title: string; createdAt: string; createdByName: string }[];
}

/** API times are UTC; some arrive without a zone marker. Returns a Date for the date pipe. */
export function utc(value: string | null | undefined): Date | null {
  if (!value) return null;
  return new Date(/[zZ]|[+-]\d\d:?\d\d$/.test(value) ? value : value + 'Z');
}

/** ".pdf" for a PDF, ".jpg" for a JPEG … (preview file names). */
function extensionFor(type: string): string {
  const t = type.toLowerCase();
  return t.includes('pdf') ? '.pdf' : t.includes('png') ? '.png' : t.includes('jpeg') || t.includes('jpg') ? '.jpg'
    : t.includes('webp') ? '.webp' : t.includes('spreadsheetml') ? '.xlsx' : t.includes('csv') ? '.csv' : '';
}
