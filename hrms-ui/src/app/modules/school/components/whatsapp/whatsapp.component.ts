import { ChangeDetectorRef, Component, OnInit, inject } from '@angular/core';
import { CommonModule, Location } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router } from '@angular/router';
import { BranchService } from '../../../../core/services/branch.service';
import { ToastService } from '../../../../core/services/toast.service';
import {
  WHATSAPP_KIND_LABELS, WHATSAPP_STATUS_LABELS, WhatsAppKind, WhatsAppMessageList, WhatsAppMessageRow, WhatsAppService,
  WhatsAppSettings, WhatsAppStatus, WhatsAppTemplateHelp
} from '../../../../core/services/whatsapp.service';

/**
 * School → Fees → WhatsApp (India), two screens like Online payments:
 *   • messages (daily): every WhatsApp sent to parents — payment received, fees pending, payment not
 *     confirmed — with why one failed and "Send again";
 *   • ⚙ settings (head office, once): connect the school's own WhatsApp Business number (Meta), the
 *     approved template names (with the wording to use), switch it on, send a test.
 * The app's own notifications don't change; WhatsApp comes on top. Not connected: the office sends each
 * message by hand from Fee Collection ("Open in WhatsApp"). The address keeps the screen (?tab=whatsapp&view=settings).
 */
@Component({
  selector: 'app-whatsapp',
  standalone: true,
  imports: [CommonModule, FormsModule],
  templateUrl: './whatsapp.component.html',
  styleUrls: ['../../school-shared.scss', '../online-payments/online-payments.component.scss', './whatsapp.component.scss']
})
export class WhatsAppComponent implements OnInit {
  private wa = inject(WhatsAppService);
  private toast = inject(ToastService);
  private cdr = inject(ChangeDetectorRef);
  private branches = inject(BranchService);
  private route = inject(ActivatedRoute);
  private router = inject(Router);
  private location = inject(Location);

  readonly kindLabels = WHATSAPP_KIND_LABELS;
  readonly statusLabels = WHATSAPP_STATUS_LABELS;
  readonly statuses: { key: WhatsAppStatus | ''; label: string }[] = [
    { key: '', label: 'All' }, { key: 'Sent', label: 'Sent' }, { key: 'Failed', label: 'Failed' },
    { key: 'Queued', label: 'Waiting' }, { key: 'Skipped', label: 'Not sent' }
  ];

  view: 'messages' | 'settings' = 'messages';
  get canSetUp(): boolean { return !this.branches.isBranchAdmin; }

  settings: WhatsAppSettings | null = null;
  loadingSettings = true;

  // Connect / change
  editingConnection = false;
  conn = { phoneNumberId: '', accessToken: '' };
  connError = '';
  connSaving = false;
  showHowTo = false;

  // Templates and switch
  form = { enabled: false, language: 'en', receiptTemplate: '', dueTemplate: '', notConfirmedTemplate: '', attachReceipt: false };
  formSaving = false;
  formError = '';

  // Test
  testKind: WhatsAppKind = 'Receipt';
  testPhone = '';
  testing = false;

  // Messages
  list: WhatsAppMessageList | null = null;
  loadingList = true;
  status: WhatsAppStatus | '' = '';
  q = '';
  busyId: number | null = null;

  ngOnInit(): void {
    if (this.route.snapshot.queryParamMap.get('view') === 'settings' && this.canSetUp) this.view = 'settings';
    this.loadSettings();
    this.loadList();
  }

  show(view: 'messages' | 'settings'): void {
    this.view = view;
    if (view === 'settings' && this.settings) this.useSettings(this.settings);
    if (view === 'messages') this.loadList();
    this.location.replaceState(this.router.url.split('?')[0], view === 'settings' ? 'tab=whatsapp&view=settings' : 'tab=whatsapp');
    if (typeof window !== 'undefined') window.scrollTo({ top: 0 });
  }

  loadSettings(): void {
    this.loadingSettings = true;
    this.wa.settings().subscribe({
      next: s => this.useSettings(s),
      error: err => { this.loadingSettings = false; this.toast.error('WhatsApp', err?.error?.message ?? 'Could not load.'); this.cdr.markForCheck(); }
    });
  }

  private useSettings(s: WhatsAppSettings): void {
    this.settings = s;
    this.form = {
      enabled: s.enabled, language: s.language || 'en',
      receiptTemplate: s.receiptTemplate ?? '', dueTemplate: s.dueTemplate ?? '', notConfirmedTemplate: s.notConfirmedTemplate ?? '',
      attachReceipt: s.attachReceipt
    };
    this.editingConnection = !s.connected;
    this.conn = { phoneNumberId: s.phoneNumberId ?? '', accessToken: '' };
    this.loadingSettings = false;
    this.cdr.markForCheck();
  }

  /** "{{1}}", "{{2}}"… (written here: braces can't be typed in the template). */
  slot(i: number): string { return '{{' + (i + 1) + '}}'; }

  help(kind: WhatsAppKind): WhatsAppTemplateHelp | undefined { return this.settings?.templates.find(t => t.kind === kind); }

  /** Template name box for a kind. */
  templateField(kind: WhatsAppKind): 'receiptTemplate' | 'dueTemplate' | 'notConfirmedTemplate' {
    return kind === 'Receipt' ? 'receiptTemplate' : kind === 'Due' ? 'dueTemplate' : 'notConfirmedTemplate';
  }

  readonly kinds: WhatsAppKind[] = ['Receipt', 'Due', 'NotConfirmed'];
  readonly suggestedNames: Record<WhatsAppKind, string> = { Receipt: 'fee_receipt', Due: 'fee_due', NotConfirmed: 'fee_not_confirmed' };

  connect(): void {
    this.connError = '';
    const c = { phoneNumberId: this.conn.phoneNumberId.trim(), accessToken: this.conn.accessToken.trim() };
    if (!/^\d{6,30}$/.test(c.phoneNumberId)) { this.connError = 'The Phone number ID is a long number from WhatsApp Manager → API setup (not the phone number).'; return; }
    if (!c.accessToken && !this.settings?.connected) { this.connError = 'Paste the access token too.'; return; }
    this.connSaving = true;
    this.wa.connect(c).subscribe({
      next: s => {
        this.connSaving = false;
        this.useSettings(s);
        this.toast.success('WhatsApp connected', `Messages will come from ${s.displayNumber}${s.verifiedName ? ' (' + s.verifiedName + ')' : ''}.`);
      },
      error: err => { this.connSaving = false; this.connError = err?.error?.message ?? 'Could not connect.'; this.cdr.markForCheck(); }
    });
  }

  disconnect(): void {
    if (!confirm('Disconnect WhatsApp? Automatic messages stop. The office can still send each message by hand.')) return;
    this.wa.disconnect().subscribe({
      next: s => { this.useSettings(s); this.toast.success('Disconnected', 'Automatic WhatsApp messages are off.'); },
      error: err => this.toast.error('WhatsApp', err?.error?.message ?? 'Could not disconnect.')
    });
  }

  saveForm(): void {
    this.formError = '';
    const f = this.form;
    const name = (v: string) => v.trim() || null;
    for (const v of [f.receiptTemplate, f.dueTemplate, f.notConfirmedTemplate]) {
      if (v.trim() && !/^[a-z0-9_]+$/.test(v.trim())) { this.formError = 'Template names use small letters, numbers and _ only, exactly as in WhatsApp Manager.'; return; }
    }
    this.formSaving = true;
    this.wa.saveSettings({
      enabled: f.enabled, language: f.language.trim(), receiptTemplate: name(f.receiptTemplate), dueTemplate: name(f.dueTemplate),
      notConfirmedTemplate: name(f.notConfirmedTemplate), attachReceipt: f.attachReceipt
    }).subscribe({
      next: s => {
        this.formSaving = false;
        this.useSettings(s);
        this.toast.success('Saved', s.enabled ? 'Parents now get WhatsApp messages automatically.' : 'Automatic WhatsApp messages are off.');
      },
      error: err => { this.formSaving = false; this.formError = err?.error?.message ?? 'Could not save.'; this.cdr.markForCheck(); }
    });
  }

  sendTest(): void {
    if (!this.testPhone.trim()) { this.toast.error('Test', 'Enter your mobile number.'); return; }
    this.testing = true;
    this.wa.test(this.testKind, this.testPhone.trim()).subscribe({
      next: r => { this.testing = false; this.toast.success('Test sent', r.message); this.cdr.markForCheck(); },
      error: err => { this.testing = false; this.toast.error('Test not sent', err?.error?.message ?? 'Could not send.'); this.cdr.markForCheck(); }
    });
  }

  copy(text: string): void {
    navigator.clipboard?.writeText(text).then(() => this.toast.success('Copied', text.length > 60 ? text.slice(0, 60) + '…' : text));
  }

  loadList(): void {
    this.loadingList = true;
    this.wa.messages(this.status || undefined, this.q.trim() || undefined).subscribe({
      next: r => { this.list = r; this.loadingList = false; this.cdr.markForCheck(); },
      error: err => { this.loadingList = false; this.toast.error('WhatsApp', err?.error?.message ?? 'Could not load.'); this.cdr.markForCheck(); }
    });
  }

  setStatus(s: WhatsAppStatus | ''): void { this.status = s; this.loadList(); }

  retry(m: WhatsAppMessageRow): void {
    this.busyId = m.id;
    this.wa.retry(m.id).subscribe({
      next: () => {
        this.busyId = null;
        this.toast.success('Sending again', `To ${m.parentName}.`);
        // The background sender needs a moment
        setTimeout(() => this.loadList(), 2500);
        this.loadList();
      },
      error: err => { this.busyId = null; this.toast.error('WhatsApp', err?.error?.message ?? 'Could not send again.'); this.cdr.markForCheck(); }
    });
  }

  tone(s: WhatsAppStatus): string {
    return s === 'Sent' ? 'ok' : s === 'Failed' ? 'bad' : s === 'Skipped' ? 'muted' : 'warn';
  }
}
