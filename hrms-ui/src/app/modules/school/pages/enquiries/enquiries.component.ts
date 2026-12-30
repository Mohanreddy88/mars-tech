import { ChangeDetectorRef, Component, DestroyRef, OnInit, inject } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute } from '@angular/router';
import { takeUntilDestroyed, toSignal } from '@angular/core/rxjs-interop';
import { BranchService } from '../../../../core/services/branch.service';
import { ENQUIRY_STATUS, Enquiry, EnquiryList, EnquiryOptions, EnquiryService, EnquiryView } from '../../../../core/services/enquiry.service';
import { dayLabel } from '../../../../core/services/school-day.service';
import { whatsAppChatUrl } from '../../../../core/services/whatsapp.service';
import { formatPhone } from '../../../../shared/phone';
import { EnquiryDetailComponent } from '../../components/enquiry-detail/enquiry-detail.component';
import { EnquiryFormComponent } from '../../components/enquiry-form/enquiry-form.component';
import { EnquiryReportComponent } from '../../components/enquiry-report/enquiry-report.component';
import { EnquirySettingsComponent } from '../../components/enquiry-settings/enquiry-settings.component';

type Tab = EnquiryView | 'report';

/** School → Enquiries (India): opens on the parents to call today, late ones first. */
@Component({
  selector: 'app-enquiries',
  standalone: true,
  imports: [CommonModule, FormsModule, EnquiryDetailComponent, EnquiryFormComponent, EnquiryReportComponent, EnquirySettingsComponent],
  templateUrl: './enquiries.component.html',
  styleUrls: ['../../school-shared.scss', './enquiries.component.scss']
})
export class EnquiriesComponent implements OnInit {
  private api = inject(EnquiryService);
  private cdr = inject(ChangeDetectorRef);
  private route = inject(ActivatedRoute);
  private destroyed = inject(DestroyRef);

  readonly status = ENQUIRY_STATUS;
  readonly dayLabel = dayLabel;
  readonly phone = formatPhone;
  /** Branch admins don't have the settings (the head office's). */
  readonly branch = toSignal(inject(BranchService).info$);

  options: EnquiryOptions | null = null;
  data: EnquiryList | null = null;
  tab: Tab = 'today';
  year = '';
  handler = '';
  q = '';
  loading = true;
  error = '';
  /** Open windows: an enquiry, the form (new or edit), settings. */
  detailId: number | null = null;
  form: { enquiry: Enquiry | null } | null = null;
  settings = false;
  private asked = 0;
  private typing?: ReturnType<typeof setTimeout>;

  ngOnInit(): void {
    this.api.options().subscribe({
      next: o => {
        this.options = o; this.year = o.usualYear;
        // From a notification: ?id= opens that enquiry (also when this page is already open)
        this.route.queryParamMap.pipe(takeUntilDestroyed(this.destroyed)).subscribe(p => {
          if (Number(p.get('id'))) this.detailId = Number(p.get('id'));
          this.load();
        });
      },
      error: err => { this.loading = false; this.error = err?.status === 403 ? 'You are not allowed to open Enquiries. Ask an admin.' : err?.error?.message ?? 'Could not load the enquiries.'; this.cdr.markForCheck(); }
    });
  }

  get tabs(): { key: Tab; label: string; count?: number; late?: boolean }[] {
    const c = this.data?.counts;
    return [
      { key: 'today', label: 'Call today', count: c?.today, late: !!c?.late },
      { key: 'open', label: 'Open', count: c?.open },
      { key: 'admitted', label: 'Admitted', count: c?.admitted },
      { key: 'notjoining', label: 'Not joining', count: c?.notJoining },
      { key: 'all', label: 'All', count: c?.all },
      ...(this.options?.isAdmin ? [{ key: 'report' as Tab, label: 'Report' }] : [])
    ];
  }
  /** The year matters for the finished ones and the report; calls and open enquiries are shown whatever the year. */
  get usesYear(): boolean { return !this.q.trim() && this.tab !== 'today' && this.tab !== 'open'; }

  load(): void {
    const n = ++this.asked;
    this.loading = true;
    this.api.list({ view: this.tab === 'report' ? 'all' : this.tab, year: this.year, q: this.q.trim(), handler: this.handler }).subscribe({
      next: d => { if (n !== this.asked) return; this.data = d; this.loading = false; this.error = ''; this.cdr.markForCheck(); },
      error: err => { if (n !== this.asked) return; this.loading = false; this.error = err?.error?.message ?? 'Could not load the enquiries.'; this.cdr.markForCheck(); }
    });
  }

  go(t: Tab): void { this.tab = t; this.q = ''; this.load(); }
  search(): void { clearTimeout(this.typing); this.typing = setTimeout(() => { if (this.tab === 'report') this.tab = 'all'; this.load(); }, 300); }

  chat(e: Enquiry): string { return whatsAppChatUrl({ phone: e.mobile, text: e.whatsAppText }); }

  detailClosed(changed: boolean): void { this.detailId = null; if (changed) this.load(); }
  edit(e: Enquiry): void { this.detailId = null; this.form = { enquiry: e }; }
  formClosed(id: number | null): void {
    const edited = this.form?.enquiry;
    this.form = null;
    if (edited) this.detailId = edited.id;   // back to the enquiry it came from
    if (id != null) this.load();
  }
  openOther(id: number): void { this.form = null; this.detailId = id; }
  settingsClosed(): void { this.settings = false; this.api.options().subscribe({ next: o => { this.options = o; this.cdr.markForCheck(); }, error: () => {} }); }
}
