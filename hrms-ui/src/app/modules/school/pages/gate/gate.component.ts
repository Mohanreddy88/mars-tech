import { ChangeDetectorRef, Component, OnDestroy, OnInit, inject } from '@angular/core';
import { Location } from '@angular/common';
import { ActivatedRoute } from '@angular/router';
import { toSignal } from '@angular/core/rxjs-interop';
import { Subscription } from 'rxjs';
import { BranchService } from '../../../../core/services/branch.service';
import { GateOverview, GateService } from '../../../../core/services/gate.service';
import { SchoolService } from '../../../../core/services/school.service';
import { GateBlocksComponent } from '../../components/gate/gate-blocks.component';
import { GateNowComponent } from '../../components/gate/gate-now.component';
import { GatePassesComponent } from '../../components/gate/gate-passes.component';
import { GateReportsComponent } from '../../components/gate/gate-reports.component';
import { GateSettingsComponent } from '../../components/gate/gate-settings.component';
import { GateVisitsComponent } from '../../components/gate/gate-visits.component';

type Tab = 'now' | 'visits' | 'passes' | 'blocks' | 'reports';

/** Visitors & Gate (India). Admins and the gate staff the school chose; blocked people, reports and settings are for admins. */
@Component({
  selector: 'app-gate',
  standalone: true,
  imports: [GateBlocksComponent, GateNowComponent, GatePassesComponent, GateReportsComponent, GateSettingsComponent, GateVisitsComponent],
  styleUrls: ['../../school-shared.scss'],
  styles: [`.reg-tabs { display: flex; flex-wrap: wrap; button { border: 0; background: none; cursor: pointer; white-space: nowrap; } } .n { background: #b45309; color: #fff; border-radius: 999px; padding: 1px 7px; font-size: 11.5px; margin-left: 4px; }`],
  template: `
    <div class="school-page">
      <div class="page-header">
        <div><h3>Visitors & Gate</h3><p>Visitors, children leaving early and staff going out.</p></div>
        <div class="header-actions">@if (o?.isAdmin && !branch()?.isBranchAdmin) { <button class="btn btn-outline-secondary" (click)="settings = true"><i class="bi bi-gear"></i> Settings</button> }</div>
      </div>
      @if (error) { <div class="alert alert-danger">{{ error }}</div> }
      @else if (!o) { <div class="text-center py-5"><div class="spinner-border text-primary"></div></div> }
      @else {
        <div class="reg-tabs" role="tablist">@for (t of tabs; track t.key) { <button type="button" role="tab" [attr.aria-selected]="tab === t.key" [class.active]="tab === t.key" (click)="go(t.key)">{{ t.label }}@if (t.key === 'passes' && pending) { <span class="n">{{ pending }}</span> }</button> }</div>
        @if (tab === 'now') {
          <div class="stat-tiles">
            <div class="stat-tile tone-green"><i class="bi bi-person-check"></i><div><div class="label">Inside now</div><div class="value">{{ o.inside.length }}</div></div></div>
            <div class="stat-tile" [class.tone-red]="o.atGate.length" [class.tone-green]="!o.atGate.length"><i class="bi bi-hourglass-split"></i><div><div class="label">At the gate</div><div class="value">{{ o.atGate.length }}</div></div></div>
            <div class="stat-tile tone-purple"><i class="bi bi-people"></i><div><div class="label">Visitors today</div><div class="value">{{ o.visitorsToday }}</div></div></div>
          </div>
        }
        @switch (tab) {
          @case ('now') { <app-gate-now [o]="o" (changed)="load()" /> }
          @case ('visits') { <app-gate-visits [o]="o" /> }
          @case ('passes') { <app-gate-passes [today]="o.today" [runs]="true" [isAdmin]="o.isAdmin" [mayMake]="o.isAdmin || teacher" [hosts]="o.hosts" [branches]="o.branches" (changed)="load()" /> }
          @case ('blocks') { <app-gate-blocks /> }
          @case ('reports') { <app-gate-reports [o]="o" /> }
        }
      }
    </div>
    @if (settings) { <app-gate-settings (closed)="settings = false; load()" /> }`
})
export class GateComponent implements OnInit, OnDestroy {
  private api = inject(GateService);
  private school = inject(SchoolService);
  private cdr = inject(ChangeDetectorRef);
  private route = inject(ActivatedRoute);
  private location = inject(Location);
  readonly branch = toSignal(inject(BranchService).info$);
  private readonly allTabs: { key: Tab; label: string; admin?: boolean }[] = [{ key: 'now', label: 'At the gate' }, { key: 'visits', label: 'Visitors' }, { key: 'passes', label: 'Gate passes' }, { key: 'blocks', label: 'Blocked people', admin: true }, { key: 'reports', label: 'Reports', admin: true }];
  o: GateOverview | null = null;
  tab: Tab = 'now';
  settings = false;
  teacher = false;
  error = '';
  private subs = new Subscription();
  private timer?: ReturnType<typeof setInterval>;

  get tabs() { return this.allTabs.filter(t => !t.admin || this.o!.isAdmin); }
  get pending(): number { return this.o!.passes.filter(p => p.status === 'Pending').length; }
  ngOnInit(): void {
    this.subs.add(this.route.queryParamMap.subscribe(q => {
      const t = q.get('tab') as Tab | null;
      if (t && this.allTabs.some(x => x.key === t)) this.tab = t;
      this.load();
    }));
    this.subs.add(this.school.loadMe().subscribe(me => { this.teacher = !!me?.isTeacher; this.cdr.markForCheck(); }));
    // An answer shows at once; every half minute too, in case the connection was lost
    this.subs.add(this.school.liveGate$.subscribe(() => this.load()));
    this.timer = setInterval(() => { if (this.tab === 'now' && !document.hidden) this.load(); }, 30_000);
  }
  ngOnDestroy(): void { this.subs.unsubscribe(); clearInterval(this.timer); }
  load(): void {
    this.api.overview().subscribe({
      next: o => { this.o = o; this.error = ''; if (!this.tabs.some(t => t.key === this.tab)) this.tab = 'now'; this.cdr.markForCheck(); },
      error: err => { if (!this.o) this.error = err?.status === 403 ? 'You don\'t work at the gate. Ask the office.' : err?.error?.message ?? 'Could not load the gate.'; this.cdr.markForCheck(); }
    });
  }
  go(t: Tab): void { this.tab = t; this.location.replaceState('/school/gate', `tab=${t}`); }
}
