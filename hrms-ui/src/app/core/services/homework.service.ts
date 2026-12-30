import { Injectable, inject } from '@angular/core';
import { HttpClient, HttpEvent } from '@angular/common/http';
import { Observable } from 'rxjs';
import { environment } from '../../../environments/environment';
import { saveBlob } from '../file-preview';

export interface HomeworkFile { id: number; homeworkId: number; fileName: string; contentType: string; sizeBytes: number; url: string; }

export interface HomeworkRow {
  id: number; classId: number; date: string; subject: string; text: string; dueDate: string;
  createdByName: string; createdAt: string;
  /** The parents already got the notice. */
  told: boolean;
  canEdit: boolean;
  files: HomeworkFile[];
}

export interface HomeworkClass {
  id: number; name: string; children: number;
  /** False: a teacher who only takes a subject here — `subjects` are the only ones allowed. */
  anySubject: boolean;
  subjects: string[];
  rows: HomeworkRow[];
}

export interface HomeworkDay {
  date: string; today: string; nextSchoolDay: string; maxDate: string; isSchoolDay: boolean;
  noticeAt: string; isAdmin: boolean; classes: HomeworkClass[];
}

export interface HomeworkSave { classIds?: number[]; date?: string; subject: string; text: string; dueDate: string | null; }

export interface ChildHomework { id: number; date: string; subject: string; text: string; dueDate: string; teacher: string; done: boolean; files: HomeworkFile[]; }
export interface ChildHomeworkList { today: string; dueSoon: ChildHomework[]; earlier: ChildHomework[]; }

export interface HomeworkSettings { enabled: boolean; noticeAt: string; }

/** "16:30" → "4:30 pm" */
export function clock12(t: string): string {
  const [h, m] = t.split(':').map(Number);
  return `${h % 12 || 12}:${String(m).padStart(2, '0')} ${h < 12 ? 'am' : 'pm'}`;
}

@Injectable({ providedIn: 'root' })
export class HomeworkService {
  private http = inject(HttpClient);
  private api = `${environment.apiUrl}/school/homework`;

  day(date?: string): Observable<HomeworkDay> { return this.http.get<HomeworkDay>(this.api, { params: date ? { date } : {} }); }
  create(h: HomeworkSave): Observable<{ ids: number[] }> { return this.http.post<{ ids: number[] }>(this.api, h); }
  update(id: number, h: HomeworkSave): Observable<{ id: number }> { return this.http.put<{ id: number }>(`${this.api}/${id}`, h); }
  remove(id: number): Observable<void> { return this.http.delete<void>(`${this.api}/${id}`); }

  /** One photo / PDF for the homework just given (every class gets it). */
  addFile(ids: number[], file: File): Observable<HttpEvent<unknown>> {
    const form = new FormData();
    form.append('file', file, file.name);
    return this.http.post(`${this.api}/files`, form, { params: { ids }, reportProgress: true, observe: 'events' });
  }
  removeFile(id: number): Observable<void> { return this.http.delete<void>(`${this.api}/files/${id}`); }

  /** Shows an attachment in the preview window (download from there). */
  openFile(f: HomeworkFile, failed: () => void): void {
    this.http.get(`${environment.apiUrl.replace(/\/$/, '')}/${f.url}`, { responseType: 'blob' })
      .subscribe({ next: b => saveBlob(b, f.fileName), error: failed });
  }

  // Parents
  child(studentId: number): Observable<ChildHomeworkList> { return this.http.get<ChildHomeworkList>(`${this.api}/child/${studentId}`); }
  setDone(id: number, studentId: number, done: boolean): Observable<void> { return this.http.put<void>(`${this.api}/${id}/done`, { studentId, done }); }

  // Company Settings
  settings(): Observable<HomeworkSettings> { return this.http.get<HomeworkSettings>(`${this.api}/settings`); }
  saveSettings(s: HomeworkSettings): Observable<HomeworkSettings> { return this.http.put<HomeworkSettings>(`${this.api}/settings`, s); }
}
