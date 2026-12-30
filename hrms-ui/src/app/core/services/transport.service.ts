import { Injectable, inject } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import { Observable } from 'rxjs';
import { environment } from '../../../environments/environment';

export type BusRole = 'Driver' | 'Attendant';
export type TripDirection = 'Morning' | 'Evening';
export type PaperStatus = 'Missing' | 'Expired' | 'Soon' | 'Ok';
export type BusCheck = 'NoFee' | 'NoBus' | 'OtherSlab';

export interface Bus {
  id: number; branchId: number | null; name: string; number: string; seats: number;
  insuranceUntil: string | null; fitnessUntil: string | null; permitUntil: string | null; pollutionUntil: string | null;
  notes: string | null; isActive: boolean; routes: string[];
}
export interface BusPerson {
  id: number; branchId: number | null; role: BusRole; employeeId: number | null; name: string; mobile: string;
  licenceNo: string | null; licenceUntil: string | null; isActive: boolean;
  /** A staff member who can sign in to the app and mark the trips. */
  hasLogin: boolean; routes: string[];
}
export interface BusStop { id: number; name: string; pickupTime: string | null; dropTime: string | null; slabName: string | null; children: number; }
export interface BusRoute {
  id: number; branchId: number | null; name: string; busId: number | null; busName: string | null; busNumber: string | null; seats: number | null;
  driverId: number | null; driverName: string | null; attendantId: number | null; attendantName: string | null; notes: string | null;
  isActive: boolean; morning: number; evening: number; stops: BusStop[];
}
export interface BusPaper { owner: string; paper: string; until: string | null; status: PaperStatus; }
export interface TransportSettings { busAttendance: boolean; showDriverPhone: boolean; }
export interface TransportData {
  today: string; year: string | null; settings: TransportSettings;
  /** To choose from; empty without branches or when this login works in one. */
  branches: { id: number; name: string }[];
  slabs: { name: string; amount: number; branchId: number | null }[];
  staff: { id: number; name: string; designation: string; branchId: number | null; hasLogin: boolean; mobile: string | null }[];
  buses: Bus[]; people: BusPerson[]; routes: BusRoute[]; papers: BusPaper[];
}

export interface BusChild {
  id: number; fullName: string; admissionNo: string | null; classId: number | null; className: string | null; branchId: number | null;
  morningStopId: number | null; eveningStopId: number | null; hasPlan: boolean; fee: number; feeSlab: string | null; check: BusCheck | null;
}
export interface BusFeeRow {
  studentId: number; fullName: string; className: string | null; hasPlan: boolean; onBus: boolean; oneWay: boolean;
  feeNow: number; slabNow: string | null; slabs: { id: number; name: string; amount: number }[];
  suggestedId: number | null; suggestedAmount: number; change: boolean;
}
export interface BusTrip {
  id: number; routeName: string; busName: string | null; direction: TripDirection; startedAt: string; endedAt: string | null; endedByName: string | null;
  children: { studentId: number; fullName: string; className: string | null; onAt: string; onByName: string; offAt: string | null; offByName: string | null }[];
}

/** One way of a child's bus, as parents, teachers and the office see it. */
export interface ChildBusWay {
  stopId: number; stop: string; time: string | null; routeId: number; route: string; busName: string | null; busNumber: string | null;
  people: { role: BusRole; name: string; phone: string | null }[]; onAt: string | null; offAt: string | null;
}
export interface ChildBus { morning: ChildBusWay | null; evening: ChildBusWay | null; attendance: boolean; officePhone: string | null; }

/** "07:40" → "7:40 am". */
export function clockText(t: string | null | undefined): string {
  const m = /^(\d{2}):(\d{2})/.exec(t ?? '');
  return m ? `${+m[1] % 12 || 12}:${m[2]} ${+m[1] < 12 ? 'am' : 'pm'}` : '';
}

/** School transport (India). */
@Injectable({ providedIn: 'root' })
export class TransportService {
  private http = inject(HttpClient);
  private base = `${environment.apiUrl}/school/transport`;
  private bus = `${environment.apiUrl}/school/bus`;

  get(): Observable<TransportData> { return this.http.get<TransportData>(this.base); }
  saveSettings(s: TransportSettings): Observable<TransportSettings> { return this.http.put<TransportSettings>(`${this.base}/settings`, s); }

  /** Adds (id null) or changes a bus, person or route. */
  save(kind: 'buses' | 'people' | 'routes', id: number | null, body: object): Observable<{ id: number }> {
    return id == null ? this.http.post<{ id: number }>(`${this.base}/${kind}`, body) : this.http.put<{ id: number }>(`${this.base}/${kind}/${id}`, body);
  }
  remove(kind: 'buses' | 'people' | 'routes', id: number): Observable<void> { return this.http.delete<void>(`${this.base}/${kind}/${id}`); }

  children(): Observable<BusChild[]> { return this.http.get<BusChild[]>(`${this.base}/children`); }
  assign(studentIds: number[], morningStopId: number | null, eveningStopId: number | null): Observable<{ saved: number; warning: string | null }> {
    return this.http.put<{ saved: number; warning: string | null }>(`${this.base}/children`, { studentIds, morningStopId, eveningStopId });
  }
  feePreview(studentIds: number[]): Observable<{ year: string | null; rows: BusFeeRow[] }> {
    return this.http.post<{ year: string | null; rows: BusFeeRow[] }>(`${this.base}/fees/preview`, { studentIds });
  }
  saveFees(items: { studentId: number; slabId: number | null; amount: number | null }[]): Observable<{ changed: number; invoiceIds: number[]; problems: string[] }> {
    return this.http.post<{ changed: number; invoiceIds: number[]; problems: string[] }>(`${this.base}/fees`, { items });
  }
  message(routeId: number, text: string, direction: TripDirection | null): Observable<{ parents: number; withoutApp: number }> {
    return this.http.post<{ parents: number; withoutApp: number }>(`${this.base}/routes/${routeId}/message`, { text, direction });
  }
  trips(date: string): Observable<{ date: string; trips: BusTrip[] }> { return this.http.get<{ date: string; trips: BusTrip[] }>(`${this.base}/trips`, { params: { date } }); }
  export(list: 'children' | 'routes' | 'papers', format: 'pdf' | 'xlsx', routeId: number | null): Observable<Blob> {
    return this.http.get(`${this.base}/export/${list}`, { params: { format, ...(routeId != null ? { routeId } : {}) }, responseType: 'blob' });
  }

  child(studentId: number): Observable<ChildBus> { return this.http.get<ChildBus>(`${this.bus}/child/${studentId}`); }
  /** Which bus each child takes (class teachers: their own classes). */
  classBuses(): Observable<{ studentId: number; morning: string | null; evening: string | null }[]> {
    return this.http.get<{ studentId: number; morning: string | null; evening: string | null }[]>(`${this.bus}/children`);
  }
}
