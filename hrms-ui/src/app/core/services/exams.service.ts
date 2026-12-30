import { Injectable, inject } from '@angular/core';
import { HttpClient, HttpParams } from '@angular/common/http';
import { Observable } from 'rxjs';
import { environment } from '../../../environments/environment';

// ── Exams and progress reports (India schools) ──

export type ExamKind = 'Formative' | 'Summative' | 'Other';

export interface SubjectItem {
  id: number; name: string; code: string | null; sortOrder: number; isActive: boolean; classIds: number[];
  /** 100 = full paper; 50 = half paper (out of 50 when the exam is out of 100). */
  maxPercent: number;
  /** False = shown with "#" but not added to totals / GPA. */
  countsInTotal: boolean;
}
export interface ClassItem { id: number; name: string; children: number; }
export interface ExamItem {
  id: number; name: string; kind: ExamKind; maxMarks: number; startDate: string | null; endDate: string | null;
  isLocked: boolean; sortOrder: number; classIds: number[];
  /** Marks entered so far (an exam with marks can't be deleted). */
  marks: number;
  /** Printed on hall tickets and the date sheet. */
  centre: string | null;
  /** "HH:mm". */
  reportingTime: string | null;
  /** One rule per line. */
  instructions: string | null;
  /** Papers on the date sheet (all classes). */
  papers: number;
  /** Summative: internal (FA) share of the marks, e.g. 20 (20% internal + 80% written); 0 = one mark per subject. */
  internalPercent: number;
  /** Share (%) of the yearly result; null = not set (the year's marks are added up). */
  weightPercent: number | null;
}
/** A co-curricular area graded with letters (Art, Sports, Behaviour …). */
export interface ExamAreaItem { id: number; name: string; isActive: boolean; }
export interface AreaGrade { areaId: number; area: string; grade: string; }
/** The class's co-curricular grades in one exam. */
export interface AreaSheet {
  exam: { id: number; name: string; isLocked: boolean; isPublished: boolean };
  /** The school's letters, best first. */
  scale: string[];
  areas: { id: number; name: string }[];
  students: { id: number; name: string; admissionNo: string | null; roll: number | null; gender: string | null; photoUpdatedAt: string | null; grades: { areaId: number; grade: string }[] }[];
}
export interface AreaGradeSave { studentId: number; areaId: number; grade: string | null; }
export interface GradeRow { grade: string; minPercent: number; gradePoint: number; remark: string | null; }

export interface ExamSetup {
  currentYear: { id: number; name: string } | null;
  subjects: SubjectItem[];
  classes: ClassItem[];
  exams: ExamItem[];
  grades: GradeRow[];
  standardSubjects: string[];
  /** Below this % a subject is a fail ("*"). */
  passPercent: number;
  areas: ExamAreaItem[];
  areaScale: string[];
  standardAreas: string[];
  /** Last year's exams that aren't in this year yet; null = nothing to copy. */
  copyFrom: { year: string; names: string[] } | null;
}

/** One child on the hall ticket list. */
export interface HallTicketStudent {
  studentId: number; fullName: string; admissionNo: string | null; rollNo: number | null; parentName: string | null;
  /** "Boy" / "Girl" and the photo's version (null = no photo): the picture beside the name. */
  gender: string | null; photoUpdatedAt: string | null;
  /** Whole year: everything billed so far and what is still to pay. */
  feesTotal: number; feesDue: number;
  /** Term-wise fees of the exam's year: still due in each term; and in one-time fees (admission, deposit). */
  termDues: { termNo: number; due: number }[]; oneTimeDue: number;
  ticketCode: string | null; issuedAt: string | null; issuedBy: string | null;
}
export interface HallTicketTerm { termNo: number; name: string; dueDate: string | null; }
export interface HallTicketList {
  exam: { id: number; name: string; startDate: string | null };
  /** The fee terms of the exam's year (empty = the school doesn't use term-wise fees). */
  terms: HallTicketTerm[];
  students: HallTicketStudent[];
}

/** full = every subject, results and cards; otherwise a subject teacher (own subjects only). areas = may give co-curricular grades. */
export interface MyExamClass extends ClassItem { full: boolean; areas: boolean; }
export interface MyExams {
  currentYear: { id: number; name: string } | null;
  isAdmin: boolean;
  classes: MyExamClass[];
  /** Timetable subjects of a subject teacher that match no exam subject, e.g. "Karate (V-A)". */
  unmatched: string[];
  exams: ExamItem[];
  subjects: { classId: number; subjectId: number; name: string; code: string | null }[];
}

/** Enter marks for the whole class at once: every child × every subject. */
export interface GridSubject {
  id: number; name: string; code: string | null; countsInTotal: boolean;
  maxMarks: number; internalMax: number; writtenMax: number;
}
export interface GridCellData {
  subjectId: number; marks: number | null; internal: number | null; written: number | null; absent: boolean;
  /** From the term's FA exams (summatives with internal assessment). */
  suggestedInternal: number | null;
}
export interface MarksGrid {
  exam: { id: number; name: string; kind: ExamKind; maxMarks: number; isLocked: boolean; isPublished: boolean; internalPercent: number };
  /** False = a subject teacher: only their own subjects, no attendance. */
  full: boolean;
  /** The FA exams the suggested internal marks come from. */
  internalFrom: string[];
  passPercent: number;
  subjects: GridSubject[];
  grades: GradeRow[];
  students: { id: number; name: string; admissionNo: string | null; roll: number | null; gender?: string | null; photoUpdatedAt?: string | null; cells: GridCellData[];
    /** Attendance typed for the progress card (null = not typed), and the daily register's count used until then. */
    workingDays: number | null; presentDays: number | null; registerWorkingDays: number; registerPresentDays: number }[];
}
export interface GridAttendanceSave { studentId: number; workingDays: number | null; presentDays: number | null; }
export interface GridCellSave { studentId: number; subjectId: number; marks: number | null; internal: number | null; written: number | null; absent: boolean; }

export interface MarksSheet {
  exam: { id: number; name: string; maxMarks: number; isLocked: boolean };
  students: { id: number; name: string; admissionNo: string | null; roll: number | null; marks: number | null; absent: boolean; enteredBy: string | null }[];
}

export interface SubjectResult {
  subjectId: number; subject: string; maxMarks: number; marks: number | null; absent: boolean; percent: number | null; grade: string | null; gradePoint: number | null;
  /** Below the pass mark, or absent ("*"). */
  failed: boolean;
  /** False = "#": not added to the total. */
  countsInTotal: boolean;
  internal: number | null; written: number | null; internalMax: number | null; writtenMax: number | null;
}
export interface StudentResult {
  studentId: number; fullName: string; admissionNo: string | null; rollNo: number | null; gender: string | null;
  subjects: SubjectResult[]; total: number; maxTotal: number; percent: number | null; grade: string | null; gpa: number | null;
  complete: boolean; rank: number | null; remark: string | null;
  /** Every counted subject passed (null until complete). */
  passed: boolean | null;
  areas: AreaGrade[] | null;
}
/** A class's result over the whole year. share = the exam's part (%) of it; null = marks are added up. */
export interface YearResults {
  year: string;
  exams: { id: number; name: string; share: number | null }[];
  subjects: { id: number; name: string; code: string | null }[];
  results: StudentResult[];
}
/** What parents need to see a published result: null = nothing, fees due up to today paid, or the whole year's. */
export type ResultsFeeRule = 'DueNow' | 'Year' | null;
/** The publishing part of a class's results (null publishedAt = parents don't see them). */
export interface ResultsPublishing {
  canPublish: boolean; publishedAt: string | null; publishedBy: string | null;
  feeRule: ResultsFeeRule; showRank: boolean;
  /** Children the fees rule holds back (office only); allowed = the office lets the parents see it anyway. */
  held: { studentId: number; due: number; allowed: boolean }[];
}
export interface PublishClass { classId: number; name: string; children: number; complete: number; publishedAt: string | null; }
/** A parent's view of one published exam. */
export interface ChildExamResult {
  id: number; name: string; publishedAt: string; state: 'Ready' | 'NotReady' | 'FeesDue';
  feesDue: number | null; canPay: boolean; result: StudentResult | null;
}
export interface ChildResults { year: string | null; exams: ChildExamResult[]; }

export interface ResultsSheet {
  publishing: ResultsPublishing;
  exam: { id: number; name: string; maxMarks: number; isLocked: boolean };
  subjects: { id: number; name: string; code: string | null }[];
  results: StudentResult[];
  /** Each child's photo version by student id (null = no photo). */
  photos?: Record<number, string | null>;
  grades: GradeRow[];
}

export interface SubjectSave {
  name: string; code: string | null; isActive: boolean; classIds: number[]; sortOrder?: number;
  maxPercent?: number; countsInTotal?: boolean;
}
export interface ExamSave {
  name: string; kind: ExamKind; maxMarks: number; startDate: string | null; endDate: string | null; classIds: number[]; isLocked: boolean;
  centre: string | null; reportingTime: string | null; instructions: string | null;
  /** Summative: internal (FA) share in %, 0 = one mark per subject. */
  internalPercent?: number;
}

/** The date sheet for editing: each class that sits the exam, with its subjects' papers. */
export interface ScheduleClass {
  id: number; name: string;
  subjects: { subjectId: number; name: string; code: string | null; date: string | null; startTime: string | null; endTime: string | null }[];
}
export interface ExamSchedule {
  exam: { id: number; name: string; startDate: string | null; endDate: string | null };
  classes: ScheduleClass[];
}
export interface ScheduleRow { subjectId: number; date: string | null; startTime: string | null; endTime: string | null; }

export type SignatureKind = 'signature' | 'seal';

@Injectable({ providedIn: 'root' })
export class ExamsService {
  private http = inject(HttpClient);
  private api = `${environment.apiUrl}/school/exams`;

  setup(): Observable<ExamSetup> { return this.http.get<ExamSetup>(`${this.api}/setup`); }

  createSubject(s: SubjectSave): Observable<{ id: number }> {
    return this.http.post<{ id: number }>(`${this.api}/subjects`, s);
  }
  updateSubject(id: number, s: SubjectSave): Observable<{ id: number }> {
    return this.http.put<{ id: number }>(`${this.api}/subjects/${id}`, s);
  }
  deleteSubject(id: number): Observable<void> { return this.http.delete<void>(`${this.api}/subjects/${id}`); }
  standardSubjects(names: string[]): Observable<{ added: number; skipped: number }> {
    return this.http.post<{ added: number; skipped: number }>(`${this.api}/subjects/standard`, { names });
  }

  createExam(e: ExamSave): Observable<{ id: number }> { return this.http.post<{ id: number }>(this.api, e); }
  updateExam(id: number, e: ExamSave): Observable<{ id: number }> { return this.http.put<{ id: number }>(`${this.api}/${id}`, e); }
  deleteExam(id: number): Observable<void> { return this.http.delete<void>(`${this.api}/${id}`); }
  standardExams(): Observable<{ added: number }> { return this.http.post<{ added: number }>(`${this.api}/standard`, {}); }

  /** Last year's exams for this year (no days, date sheets or marks). */
  copyPreviousExams(): Observable<{ added: number; year: string }> { return this.http.post<{ added: number; year: string }>(`${this.api}/copy-previous`, {}); }
  /** Every exam's share of the yearly result (100 together), or all null. */
  saveWeights(rows: { examId: number; percent: number | null }[]): Observable<void> { return this.http.put<void>(`${this.api}/weights`, { rows }); }
  annualResults(classId: number): Observable<YearResults> { return this.http.get<YearResults>(`${this.api}/annual-results`, { params: { classId } }); }

  // ── Co-curricular grades ──
  saveAreas(areas: ExamAreaItem[], scale: string[]): Observable<void> { return this.http.put<void>(`${this.api}/areas`, { areas, scale }); }
  areaGrades(examId: number, classId: number): Observable<AreaSheet> {
    return this.http.get<AreaSheet>(`${this.api}/${examId}/area-grades`, { params: { classId } });
  }
  saveAreaGrades(examId: number, classId: number, cells: AreaGradeSave[]): Observable<{ changed: number }> {
    return this.http.put<{ changed: number }>(`${this.api}/${examId}/area-grades`, { classId, cells });
  }

  saveGrades(rows: GradeRow[]): Observable<void> { return this.http.put<void>(`${this.api}/grades`, rows); }

  mine(): Observable<MyExams> { return this.http.get<MyExams>(`${this.api}/mine`); }
  marks(examId: number, classId: number, subjectId: number): Observable<MarksSheet> {
    return this.http.get<MarksSheet>(`${this.api}/${examId}/marks`, { params: new HttpParams().set('classId', classId).set('subjectId', subjectId) });
  }
  grid(examId: number, classId: number): Observable<MarksGrid> {
    return this.http.get<MarksGrid>(`${this.api}/${examId}/marks/grid`, { params: { classId } });
  }
  saveGrid(examId: number, classId: number, cells: GridCellSave[], attendance: GridAttendanceSave[] = []): Observable<{ changed: number }> {
    return this.http.put<{ changed: number }>(`${this.api}/${examId}/marks/grid`, { classId, cells, attendance });
  }
  savePassMark(percent: number): Observable<{ passPercent: number }> {
    return this.http.put<{ passPercent: number }>(`${this.api}/pass-mark`, { percent });
  }
  saveMarks(examId: number, body: { classId: number; subjectId: number; rows: { studentId: number; marks: number | null; absent: boolean }[] }): Observable<{ changed: number }> {
    return this.http.put<{ changed: number }>(`${this.api}/${examId}/marks`, body);
  }
  results(examId: number, classId: number): Observable<ResultsSheet> {
    return this.http.get<ResultsSheet>(`${this.api}/${examId}/results`, { params: new HttpParams().set('classId', classId) });
  }
  saveRemarks(examId: number, classId: number, rows: { studentId: number; remark: string }[]): Observable<void> {
    return this.http.put<void>(`${this.api}/${examId}/remarks`, { classId, rows });
  }

  // ── Results for parents ──
  publishClasses(examId: number): Observable<PublishClass[]> { return this.http.get<PublishClass[]>(`${this.api}/${examId}/publishing`); }
  publish(examId: number, classId: number, notify: boolean): Observable<{ ready: number; notReady: number; told: number }> {
    return this.http.post<{ ready: number; notReady: number; told: number }>(`${this.api}/${examId}/publish`, { classId, notify });
  }
  unpublish(examId: number, classId: number): Observable<void> {
    return this.http.delete<void>(`${this.api}/${examId}/publish`, { params: { classId } });
  }
  setFeeWaiver(examId: number, studentId: number, allow: boolean): Observable<void> {
    return this.http.put<void>(`${this.api}/${examId}/fee-waiver`, { studentId, allow });
  }
  saveResultsSettings(feeRule: ResultsFeeRule, showRank: boolean): Observable<void> {
    return this.http.put<void>(`${this.api}/results-settings`, { feeRule, showRank });
  }
  /** A parent's own child. */
  myResults(studentId: number): Observable<ChildResults> {
    return this.http.get<ChildResults>(`${this.api}/my-results`, { params: { studentId } });
  }
  myCard(examId: number, studentId: number): Observable<Blob> {
    return this.http.get(`${this.api}/${examId}/my-card`, { params: { studentId }, responseType: 'blob' });
  }

  progressCards(examId: number, classId: number, studentId?: number): Observable<Blob> {
    let p = new HttpParams().set('classId', classId);
    if (studentId) p = p.set('studentId', studentId);
    return this.http.get(`${this.api}/${examId}/progress-cards`, { params: p, responseType: 'blob' });
  }
  annualCards(classId: number, studentId?: number): Observable<Blob> {
    let p = new HttpParams().set('classId', classId);
    if (studentId) p = p.set('studentId', studentId);
    return this.http.get(`${this.api}/annual-cards`, { params: p, responseType: 'blob' });
  }
  hallTickets(examId: number, classId: number, studentId?: number): Observable<Blob> {
    let p = new HttpParams().set('classId', classId);
    if (studentId) p = p.set('studentId', studentId);
    return this.http.get(`${this.api}/${examId}/hall-tickets`, { params: p, responseType: 'blob' });
  }

  /** Exams & Subjects → Hall tickets: the class with each child's whole-year fees and ticket (if given). */
  hallTicketList(examId: number, classId: number): Observable<HallTicketList> {
    return this.http.get<HallTicketList>(`${this.api}/${examId}/hall-ticket-list`, { params: { classId } });
  }
  /** Gives the chosen children their hall tickets (new code the first time) and returns them as one PDF. */
  issueHallTickets(examId: number, classId: number, studentIds: number[]): Observable<Blob> {
    return this.http.post(`${this.api}/${examId}/hall-tickets/issue`, { classId, studentIds }, { responseType: 'blob' });
  }
  /** Takes back a hall ticket given by mistake (the child returns to the list). */
  cancelHallTicket(examId: number, studentId: number): Observable<void> {
    return this.http.delete<void>(`${this.api}/${examId}/hall-tickets/${studentId}`);
  }
  /** The empty marks list for teachers (one subject, or all the class's subjects when none is given). */
  blankMarks(examId: number, classId: number, subjectId: number | null, format: 'pdf' | 'xlsx'): Observable<Blob> {
    let p = new HttpParams().set('classId', classId).set('format', format);
    if (subjectId) p = p.set('subjectId', subjectId);
    return this.http.get(`${this.api}/${examId}/blank-marks`, { params: p, responseType: 'blob' });
  }

  // Date sheet
  schedule(examId: number): Observable<ExamSchedule> { return this.http.get<ExamSchedule>(`${this.api}/${examId}/schedule`); }
  saveSchedule(examId: number, classIds: number[], rows: ScheduleRow[]): Observable<{ saved: number; skipped: number }> {
    return this.http.put<{ saved: number; skipped: number }>(`${this.api}/${examId}/schedule`, { classIds, rows });
  }
  /** One class, or every class that sits the exam (admin). */
  dateSheet(examId: number, classId?: number): Observable<Blob> {
    let p = new HttpParams();
    if (classId) p = p.set('classId', classId);
    return this.http.get(`${this.api}/${examId}/date-sheet`, { params: p, responseType: 'blob' });
  }

  // Principal's signature and school seal
  signatures(): Observable<{ signature: boolean; seal: boolean; version: number }> {
    return this.http.get<{ signature: boolean; seal: boolean; version: number }>(`${this.api}/signatures`);
  }
  signatureImage(kind: SignatureKind): Observable<Blob> { return this.http.get(`${this.api}/signatures/${kind}`, { responseType: 'blob' }); }
  uploadSignature(kind: SignatureKind, file: File): Observable<void> {
    const form = new FormData();
    form.append('file', file);
    return this.http.post<void>(`${this.api}/signatures/${kind}`, form);
  }
  deleteSignature(kind: SignatureKind): Observable<void> { return this.http.delete<void>(`${this.api}/signatures/${kind}`); }
  resultsExcel(examId: number, classId: number): Observable<Blob> {
    return this.http.get(`${this.api}/${examId}/results/excel`, { params: new HttpParams().set('classId', classId), responseType: 'blob' });
  }
}
