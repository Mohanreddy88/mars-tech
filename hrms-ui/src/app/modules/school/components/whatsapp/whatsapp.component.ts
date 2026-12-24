import { ChangeDetectorRef, Component, OnDestroy, OnInit, inject } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { BranchService } from '../../../../core/services/branch.service';
import { ToastService } from '../../../../core/services/toast.service';
import {
  MessageChannel, SMS_WHY_LABELS, SmsMode, SmsSettings, SmsTemplateHelp,
  WHATSAPP_KIND_LABELS, WHATSAPP_STATUS_LABELS, WhatsAppKind, WhatsAppMessageList, WhatsAppMessageRow, WhatsAppService,
  WhatsAppSettings, WhatsAppState, WhatsAppTemplateHelp, whatsAppState, whatsAppTone
} from '../../../../core/services/whatsapp.service';

/**
 * WhatsApp & SMS to parents (India), two pages like Online payments:
 *   • School → Fees → WhatsApp & SMS (daily): every WhatsApp sent to parents — payment received, fees pending, payment not
 *     confirmed, admission confirmed — with why one failed and "Send again";
 *   • Master → WhatsApp & SMS (head office, once): connect the school's own WhatsApp Business number (Meta), the
 *     approved template names (with the wording to use), switch it on, send a test; and SMS (the school's own
 *     MSG91 account, DLT templates): only when WhatsApp can't deliver, or always as well.
 * The app's own notifications don't change; WhatsApp comes on top. "Send" in the office always goes straight from the
 * connected number; "Send automatically" is only for messages nobody presses Send for. Not connected: Send opens the parent's chat.
 * Delivery status: Meta reports delivered / read / failed to our webhook (needs the Meta app's App secret).
 */
@Component({
  selector: 'app-whatsapp',
  standalone: true,
  imports: [CommonModule, FormsModule, RouterLink],
  templateUrl: './whatsapp.component.html',
  styleUrls: ['../../school-shared.scss', '../online-payments/online-payments.component.scss', './whatsapp.component.scss']
})
export class WhatsAppComponent implements OnInit, OnDestroy {
  private wa = inject(WhatsAppService);
  private toast = inject(ToastService);
  private cdr = inject(ChangeDetectorRef);
  private branches = inject(BranchService);

  readonly kindLabels = WHATSAPP_KIND_LABELS;
  readonly statusLabels = WHATSAPP_STATUS_LABELS;
  readonly whyLabels = SMS_WHY_LABELS;
  readonly state = whatsAppState;
  readonly tone = whatsAppTone;
  readonly statuses: { key: WhatsAppState | ''; label: string }[] = [
    { key: '', label: 'All' }, { key: 'Sent', label: 'Sent' }, { key: 'Delivered', label: 'Delivered' }, { key: 'Failed', label: 'Failed' },
    { key: 'Queued', label: 'Waiting' }, { key: 'Skipped', label: 'Not sent' }
  ];

  /** Master menu = the set-up screen; as a tab of Fees = only the messages. */
  readonly settingsPage = !!inject(ActivatedRoute).snapshot.data['settings'];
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
  form = { enabled: false, language: 'en', receiptTemplate: '', dueTemplate: '', notConfirmedTemplate: '', admissionTemplate: '', attachReceipt: false, attachInvoice: false };
  formSaving = false;
  formError = '';

  // Test
  testKind: WhatsAppKind = 'Receipt';
  testPhone = '';
  testing = false;
  /** The last test: accepted, then what Meta reported. */
  testResult: { tone: 'info' | 'ok' | 'bad'; text: string; waiting: boolean } | null = null;

  // Delivery status (Meta's webhook)
  appSecret = '';
  editingWebhook = false;
  webhookSaving = false;
  webhookError = '';

  // SMS (MSG91)
  sms: SmsSettings | null = null;
  editingSms = false;
  smsKey = '';
  smsError = '';
  smsSaving = false;
  smsForm = { mode: 'Off' as SmsMode, receiptTemplateId: '', dueTemplateId: '', notConfirmedTemplateId: '', admissionTemplateId: '' };
  smsTestKind: WhatsAppKind = 'Admission';
  smsTesting = false;
  showSmsHowTo = false;
  readonly smsModes: { key: SmsMode; label: string; hint: string }[] = [
    { key: 'Off', label: 'Off', hint: 'No SMS.' },
    { key: 'Fallback', label: 'Only when WhatsApp can\'t deliver', hint: 'WhatsApp not set up for that message, or it failed after 3 tries. Cheapest.' },
    { key: 'Both', label: 'Always, as well as WhatsApp', hint: 'Every message goes on WhatsApp and by SMS.' }
  ];

  // Messages
  list: WhatsAppMessageList | null = null;
  channel: MessageChannel | '' = '';
  loadingList = true;
  status: WhatsAppState | '' = '';
  q = '';
  /** channel + id of the message being sent again. */
  busyId: string | null = null;

  ngOnInit(): void {
    this.loadSettings();
    if (this.settingsPage) this.loadSms();
    else this.loadList();
  }

  loadSms(): void {
    this.wa.smsSettings().subscribe({ next: s => this.useSms(s), error: () => {} });
  }

  private useSms(s: SmsSettings): void {
    this.sms = s;
    this.smsForm = {
      mode: s.mode, receiptTemplateId: s.receiptTemplateId ?? '', dueTemplateId: s.dueTemplateId ?? '',
      notConfirmedTemplateId: s.notConfirmedTemplateId ?? '', admissionTemplateId: s.admissionTemplateId ?? ''
    };
    this.editingSms = !s.connected;
    this.smsKey = '';
    this.cdr.markForCheck();
  }

  smsHelp(kind: WhatsAppKind): SmsTemplateHelp | undefined { return this.sms?.templates.find(t => t.kind === kind); }

  smsField(kind: WhatsAppKind): 'receiptTemplateId' | 'dueTemplateId' | 'notConfirmedTemplateId' | 'admissionTemplateId' {
    return kind === 'Receipt' ? 'receiptTemplateId' : kind === 'Due' ? 'dueTemplateId' : kind === 'Admission' ? 'admissionTemplateId' : 'notConfirmedTemplateId';
  }

  smsConnect(): void {
    this.smsError = '';
    const key = this.smsKey.trim();
    if (key.length < 10) { this.smsError = 'Paste the whole auth key from MSG91 → Authkey (API).'; return; }
    this.smsSaving = true;
    this.wa.smsConnect(key).subscribe({
      next: r => {
        this.smsSaving = false;
        this.useSms(r.settings);
        this.toast.success('MSG91 connected', r.credits != null ? `${r.credits} SMS credits in the account.` : 'Send yourself a test to check it.');
      },
      error: err => { this.smsSaving = false; this.smsError = err?.error?.message ?? 'Could not connect.'; this.cdr.markForCheck(); }
    });
  }

  smsDisconnect(): void {
    if (!confirm('Disconnect MSG91? SMS to parents stops.')) return;
    this.wa.smsDisconnect().subscribe({
      next: s => { this.useSms(s); this.toast.success('Disconnected', 'SMS is off.'); },
      error: err => this.toast.error('SMS', err?.error?.message ?? 'Could not disconnect.')
    });
  }

  smsSave(): void {
    this.smsError = '';
    const f = this.smsForm;
    const id = (v: string) => v.trim() || null;
    for (const v of [f.receiptTemplateId, f.dueTemplateId, f.notConfirmedTemplateId, f.admissionTemplateId])
      if (v.trim() && !/^[A-Za-z0-9_-]{6,50}$/.test(v.trim())) { this.smsError = 'Copy the template ID from MSG91 → SMS → Templates (letters and numbers only).'; return; }
    this.smsSaving = true;
    this.wa.smsSave({
      mode: f.mode, receiptTemplateId: id(f.receiptTemplateId), dueTemplateId: id(f.dueTemplateId),
      notConfirmedTemplateId: id(f.notConfirmedTemplateId), admissionTemplateId: id(f.admissionTemplateId)
    }).subscribe({
      next: s => {
        this.smsSaving = false;
        this.useSms(s);
        this.toast.success('Saved', s.mode === 'Off' ? 'SMS is off.' : s.mode === 'Both' ? 'Parents get SMS as well as WhatsApp.' : 'Parents get an SMS when WhatsApp can\'t deliver.');
      },
      error: err => { this.smsSaving = false; this.smsError = err?.error?.message ?? 'Could not save.'; this.cdr.markForCheck(); }
    });
  }

  smsSendTest(): void {
    if (!this.testPhone.trim()) { this.toast.error('Test', 'Enter your mobile number.'); return; }
    this.smsTesting = true;
    this.wa.smsTest(this.smsTestKind, this.testPhone.trim()).subscribe({
      next: r => { this.smsTesting = false; this.toast.success('Test SMS sent', r.message); this.cdr.markForCheck(); },
      error: err => { this.smsTesting = false; this.toast.error('Test SMS not sent', err?.error?.message ?? 'Could not send.'); this.cdr.markForCheck(); }
    });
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
      admissionTemplate: s.admissionTemplate ?? '', attachReceipt: s.attachReceipt, attachInvoice: s.attachInvoice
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
  templateField(kind: WhatsAppKind): 'receiptTemplate' | 'dueTemplate' | 'notConfirmedTemplate' | 'admissionTemplate' {
    return kind === 'Receipt' ? 'receiptTemplate' : kind === 'Due' ? 'dueTemplate' : kind === 'Admission' ? 'admissionTemplate' : 'notConfirmedTemplate';
  }

  readonly kinds: WhatsAppKind[] = ['Receipt', 'Due', 'NotConfirmed', 'Admission'];
  readonly suggestedNames: Record<WhatsAppKind, string> = {
    Receipt: 'fee_receipt', Due: 'fee_due', NotConfirmed: 'fee_not_confirmed', Admission: 'admission_confirmed'
  };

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
    for (const v of [f.receiptTemplate, f.dueTemplate, f.notConfirmedTemplate, f.admissionTemplate]) {
      if (v.trim() && !/^[a-z0-9_]+$/.test(v.trim())) { this.formError = 'Template names use small letters, numbers and _ only, exactly as in WhatsApp Manager.'; return; }
    }
    this.formSaving = true;
    this.wa.saveSettings({
      enabled: f.enabled, language: f.language.trim(), receiptTemplate: name(f.receiptTemplate), dueTemplate: name(f.dueTemplate),
      notConfirmedTemplate: name(f.notConfirmedTemplate), admissionTemplate: name(f.admissionTemplate), attachReceipt: f.attachReceipt, attachInvoice: f.attachInvoice
    }).subscribe({
      next: s => {
        this.formSaving = false;
        this.useSettings(s);
        this.toast.success('Saved', s.enabled ? 'Parents now get WhatsApp messages automatically.' : 'Automatic messages are off; Send in the office still works.');
      },
      error: err => { this.formSaving = false; this.formError = err?.error?.message ?? 'Could not save.'; this.cdr.markForCheck(); }
    });
  }

  sendTest(): void {
    if (!this.testPhone.trim()) { this.toast.error('Test', 'Enter your mobile number.'); return; }
    this.testing = true;
    this.testResult = null;
    this.wa.test(this.testKind, this.testPhone.trim()).subscribe({
      next: r => {
        this.testing = false;
        this.testResult = r.tracked
          ? { tone: 'info', text: r.message + ' Waiting for the delivery report…', waiting: true }
          : { tone: 'info', text: r.message + ' That doesn\'t mean it has arrived: set up "Delivery status" below to see that here.', waiting: false };
        if (r.tracked) this.watchTest(r.id, 20);
        this.cdr.markForCheck();
      },
      error: err => { this.testing = false; this.toast.error('Test not sent', err?.error?.message ?? 'Could not send.'); this.cdr.markForCheck(); }
    });
  }

  /** Asks every 3 seconds what Meta reported about the test. */
  private watchTest(id: string, tries: number): void {
    clearTimeout(this.testTimer);
    this.testTimer = setTimeout(() => this.wa.testStatus(id).subscribe({
      next: r => {
        if (r.status === 'failed') this.testResult = { tone: 'bad', text: 'Not delivered. ' + (r.error ?? ''), waiting: false };
        else if (r.status) this.testResult = { tone: 'ok', text: r.status === 'read' ? 'Delivered and read.' : 'Delivered to the phone.', waiting: false };
        else if (tries > 1) { this.watchTest(id, tries - 1); return; }
        else this.testResult = { tone: 'info', waiting: false,
          text: 'WhatsApp accepted it, but no delivery report came in a minute. The phone may be off or offline, or the webhook in Meta isn\'t set up yet (step 3 below: "messages").' };
        this.cdr.markForCheck();
      },
      error: () => { this.testResult = null; this.cdr.markForCheck(); }
    }), 3000);
  }
  private testTimer: ReturnType<typeof setTimeout> | undefined;
  ngOnDestroy(): void { clearTimeout(this.testTimer); }

  saveWebhook(off = false): void {
    this.webhookError = '';
    const secret = off ? '' : this.appSecret.trim();
    if (off && !confirm('Switch delivery status off? Messages still go out; you only see "Sent".')) return;
    if (!off && !/^[A-Za-z0-9]{32}$/.test(secret)) { this.webhookError = 'The App secret is 32 letters and numbers: Meta → your app → App settings → Basic → App secret → Show.'; return; }
    this.webhookSaving = true;
    this.wa.saveWebhook(secret).subscribe({
      next: s => {
        this.webhookSaving = false;
        this.appSecret = '';
        this.editingWebhook = false;
        // Only this part: template names typed but not saved yet stay
        if (this.settings) this.settings = { ...this.settings, tracked: s.tracked, webhookAt: s.webhookAt };
        this.toast.success('Saved', off ? 'Delivery status is off.' : 'Now send a test to check that delivery reports come in.');
        this.cdr.markForCheck();
      },
      error: err => { this.webhookSaving = false; this.webhookError = err?.error?.message ?? 'Could not save.'; this.cdr.markForCheck(); }
    });
  }

  copy(text: string): void {
    navigator.clipboard?.writeText(text).then(() => this.toast.success('Copied', text.length > 60 ? text.slice(0, 60) + '…' : text));
  }

  loadList(): void {
    this.loadingList = true;
    this.wa.messages(this.status || undefined, this.q.trim() || undefined, this.channel || undefined).subscribe({
      next: r => { this.list = r; this.loadingList = false; this.cdr.markForCheck(); },
      error: err => { this.loadingList = false; this.toast.error('WhatsApp', err?.error?.message ?? 'Could not load.'); this.cdr.markForCheck(); }
    });
  }

  setStatus(s: WhatsAppState | ''): void { this.status = s; this.loadList(); }
  setChannel(c: MessageChannel | ''): void { this.channel = c; this.loadList(); }

  retry(m: WhatsAppMessageRow): void {
    this.busyId = m.channel + m.id;
    this.wa.retry(m.id, m.channel).subscribe({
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
}
