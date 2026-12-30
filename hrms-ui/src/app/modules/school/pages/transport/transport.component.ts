import { ChangeDetectorRef, Component, OnInit, inject } from '@angular/core';
import { CommonModule, Location } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { toSignal } from '@angular/core/rxjs-interop';
import { saveBlob } from '../../../../core/file-preview';
import { BranchService } from '../../../../core/services/branch.service';
import { dayLabel } from '../../../../core/services/school-day.service';
import { ToastService } from '../../../../core/services/toast.service';
import { Bus, BusCheck, BusChild, BusPerson, BusRoute, BusTrip, PaperStatus, TransportData, TransportService, clockText } from '../../../../core/services/transport.service';
import { ConfirmModalComponent } from '../../../../shared/components/confirm-modal/confirm-modal.component';
import { DateInputComponent } from '../../../../shared/components/date-input/date-input.component';
import { formatPhone } from '../../../../shared/phone';
import { MoneyPipe } from '../../../../shared/pipes/money.pipe';
import { BusChildDialogComponent } from '../../components/bus-child/bus-child-dialog.component';
import { BusStops, findStop } from '../../components/bus-child/bus-stops-picker.component';
import { BusFormComponent } from '../../components/bus-forms/bus-form.component';
import { BusMessageComponent } from '../../components/bus-forms/bus-message.component';
import { BusRouteFormComponent } from '../../components/bus-forms/bus-route-form.component';

type Tab = 'routes' | 'children' | 'buses' | 'people' | 'papers' | 'trips';
type Kind = 'buses' | 'people' | 'routes';

/** School → Transport (India): routes, the children on them, buses, drivers and attendants, papers and the day's trips. */
@Component({
  selector: 'app-transport',
  standalone: true,
  imports: [CommonModule, FormsModule, RouterLink, MoneyPipe, DateInputComponent, ConfirmModalComponent, BusChildDialogComponent, BusFormComponent, BusMessageComponent, BusRouteFormComponent],
  templateUrl: './transport.component.html',
  styleUrls: ['../../school-shared.scss', './transport.component.scss']
})
export class TransportComponent implements OnInit {
  private api = inject(TransportService);
  private toast = inject(ToastService);
  private cdr = inject(ChangeDetectorRef);
  private route = inject(ActivatedRoute);
  private location = inject(Location);
  readonly branch = toSignal(inject(BranchService).info$);
  readonly phone = formatPhone;
  readonly clock = clockText;
  readonly dayLabel = dayLabel;
  readonly checkText: Record<BusCheck, string> = { NoFee: 'On the bus, pays no transport fee', NoBus: 'Pays transport, has no bus', OtherSlab: 'Pays another slab than the stop\'s' };
  readonly paperTag: Record<PaperStatus, { text: string; tag: string }> = {
    Expired: { text: 'Ended', tag: 'bad' }, Soon: { text: 'Ends soon', tag: 'warn' }, Missing: { text: 'Date not entered', tag: 'muted' }, Ok: { text: 'Valid', tag: 'ok' }
  };

  data: TransportData | null = null;
  children: BusChild[] = [];
  childrenLoaded = false;
  tab: Tab = 'routes';
  error = '';

  // Children: search and choose
  q = '';
  classId: number | null = null;
  /** all | check | bus | none | a route's id */
  show: string = 'bus';
  readonly picked = new Set<number>();

  // Trips
  date = '';
  trips: BusTrip[] | null = null;
  openTrip: number | null = null;

  // Windows
  busForm: { kind: 'bus' | 'person'; bus: Bus | null; person: BusPerson | null } | null = null;
  routeForm: { route: BusRoute | null } | null = null;
  message: { route: BusRoute | null } | null = null;
  dialog: { children: BusChild[]; stops: BusStops; feesOnly: boolean } | null = null;
  deleting: { kind: Kind; id: number; name: string } | null = null;
  exporting = false;

  ngOnInit(): void {
    const t = this.route.snapshot.queryParamMap.get('tab') as Tab | null;
    if (t && ['routes', 'children', 'buses', 'people', 'papers', 'trips'].includes(t)) this.tab = t;
    this.load();
  }

  load(): void {
    this.api.get().subscribe({
      next: d => {
        this.data = d; this.error = '';
        if (!this.date) this.date = d.today;
        if (this.tab === 'trips' && !d.settings.busAttendance && !this.trips) this.tab = 'routes';
        if (this.tab === 'trips') this.loadTrips();
        this.cdr.markForCheck();
      },
      error: err => { this.error = err?.error?.message ?? 'Could not load transport.'; this.cdr.markForCheck(); }
    });
    this.api.children().subscribe({
      next: c => { this.children = c; this.childrenLoaded = true; if (!c.some(x => x.morningStopId || x.eveningStopId) && this.show === 'bus') this.show = 'all'; this.cdr.markForCheck(); },
      error: () => {}
    });
  }

  go(t: Tab): void {
    this.tab = t; this.location.replaceState('/school/transport', `tab=${t}`);
    if (t === 'trips') this.loadTrips();
  }

  get tabs(): { key: Tab; label: string; count?: number }[] {
    const late = this.data!.papers.filter(p => p.status === 'Expired' || p.status === 'Soon').length;
    return [{ key: 'routes', label: 'Routes' }, { key: 'children', label: 'Children', count: this.toCheck }, { key: 'buses', label: 'Buses' },
      { key: 'people', label: 'Drivers & attendants' }, { key: 'papers', label: 'Papers', count: late },
      ...(this.data!.settings.busAttendance ? [{ key: 'trips' as Tab, label: 'Trips' }] : [])];
  }
  get toCheck(): number { return this.children.filter(c => c.check).length; }
  branchName(id: number | null): string { return this.data?.branches.find(b => b.id === id)?.name ?? ''; }

  // ── Routes ──
  most(r: BusRoute): number { return Math.max(r.morning, r.evening); }
  showRoute(r: BusRoute): void { this.show = String(r.id); this.q = ''; this.classId = null; this.go('children'); }

  // ── Children ──
  get classes(): { id: number; name: string }[] {
    return [...new Map(this.children.filter(c => c.classId).map(c => [c.classId!, { id: c.classId!, name: c.className! }])).values()];
  }
  get rows(): BusChild[] {
    const q = this.q.trim().toLowerCase();
    const route = this.data!.routes.find(r => String(r.id) === this.show);
    const stops = new Set(route?.stops.map(s => s.id));
    return this.children.filter(c =>
      (this.classId == null || c.classId === this.classId)
      && (!q || c.fullName.toLowerCase().includes(q) || (c.admissionNo ?? '').toLowerCase().includes(q))
      && (this.show === 'all' || (this.show === 'check' ? !!c.check : this.show === 'bus' ? !!(c.morningStopId || c.eveningStopId)
        : this.show === 'none' ? !c.morningStopId && !c.eveningStopId : stops.has(c.morningStopId!) || stops.has(c.eveningStopId!))));
  }
  stopText(id: number | null, way: 'pickupTime' | 'dropTime'): { route: string; stop: string } | null {
    const x = findStop(this.data!.routes, id);
    return x && { route: x.route.busName ?? x.route.name, stop: x.stop.name + (x.stop[way] ? `, ${clockText(x.stop[way])}` : '') };
  }
  toggle(id: number): void { if (!this.picked.delete(id)) this.picked.add(id); }
  get allPicked(): boolean { const r = this.rows; return r.length > 0 && r.every(c => this.picked.has(c.id)); }
  pickAll(): void { const all = this.allPicked; for (const c of this.rows) { if (all) this.picked.delete(c.id); else this.picked.add(c.id); } }

  assign(list: BusChild[], feesOnly = false): void {
    if (new Set(list.map(c => c.branchId)).size > 1) { this.toast.error('School bus', 'Choose children of one branch at a time.'); return; }
    const one = list.length === 1 ? list[0] : null;
    this.dialog = { children: list, stops: { morning: one?.morningStopId ?? null, evening: one?.eveningStopId ?? null }, feesOnly };
  }
  assignPicked(): void { this.assign(this.children.filter(c => this.picked.has(c.id))); }

  closed(saved: boolean): void {
    this.busForm = this.routeForm = this.message = this.dialog = null;
    if (saved) { this.picked.clear(); this.load(); }
  }

  remove(): void {
    const d = this.deleting!;
    this.deleting = null;
    this.api.remove(d.kind, d.id).subscribe({
      next: () => { this.toast.success('Transport', `${d.name} deleted.`); this.load(); },
      error: err => { this.toast.error('Could not delete', err?.error?.message ?? 'Please try again.'); this.cdr.markForCheck(); }
    });
  }

  // ── Trips ──
  loadTrips(): void {
    if (!this.date) return;
    const day = this.date;
    this.api.trips(day).subscribe({
      next: r => { if (day === this.date) { this.trips = r.trips; this.cdr.markForCheck(); } },
      error: err => { this.toast.error('Trips', err?.error?.message ?? 'Could not load the trips.'); this.cdr.markForCheck(); }
    });
  }
  stillOn(t: BusTrip): number { return t.children.filter(c => !c.offAt).length; }

  // ── Lists ──
  download(list: 'children' | 'routes' | 'papers', format: 'pdf' | 'xlsx'): void {
    const routeId = list === 'children' && Number(this.show) ? Number(this.show) : null;
    const name = { children: 'Bus-children', routes: 'Bus-routes', papers: 'Bus-papers' }[list];
    this.exporting = true;
    this.api.export(list, format, routeId).subscribe({
      next: b => { this.exporting = false; saveBlob(b, `${name}.${format}`); this.cdr.markForCheck(); },
      error: async err => {
        this.exporting = false;
        let msg = 'Could not make the list.';
        try { msg = JSON.parse(await (err?.error as Blob).text())?.message ?? msg; } catch { /* keep the default */ }
        this.toast.error('List', msg); this.cdr.markForCheck();
      }
    });
  }
}
