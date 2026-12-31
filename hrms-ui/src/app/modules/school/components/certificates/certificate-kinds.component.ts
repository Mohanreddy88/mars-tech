import { ChangeDetectorRef, Component, ElementRef, OnInit, ViewChild, inject } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { CertificateKind, CertificateKindSave, CertificatesService } from '../../../../core/services/certificates.service';
import { ToastService } from '../../../../core/services/toast.service';
import { saveBlob } from '../../../../core/file-preview';

interface Sample { label: string; name: string; title: string; code: string; signLeft: string; body: string; }

const SAMPLES: Sample[] = [
  { label: 'Sports', name: 'Sports', title: 'Certificate of Achievement', code: 'SPT', signLeft: 'Sports Teacher',
    body: 'This is to certify that [Student], [Son/daughter of], of class [Class], has won [Position] in [Event] held on [Event date]. We appreciate [his/her] effort and sportsmanship.' },
  { label: 'Merit', name: 'Merit', title: 'Certificate of Merit', code: 'MRT', signLeft: 'Class Teacher',
    body: 'This is to certify that [Student], [Son/daughter of], of class [Class], has secured [Rank] in [Exam] during the academic year [Year]. We appreciate [his/her] hard work.' },
  { label: 'Participation', name: 'Participation', title: 'Certificate of Participation', code: 'PRT', signLeft: 'Class Teacher',
    body: 'This is to certify that [Student], [Son/daughter of], of class [Class], has actively taken part in [Event] held during the academic year [Year].' }
];

/** Certificates → Types and numbers (head office): the school's own certificates and the number style of every type. */
@Component({
  selector: 'app-certificate-kinds',
  standalone: true,
  imports: [FormsModule],
  styleUrls: ['../../school-shared.scss'],
  styles: [`
    .top { display: flex; align-items: center; justify-content: space-between; gap: 12px; flex-wrap: wrap; margin-bottom: 12px; }
    .number { font-weight: 600; white-space: nowrap; }
    .chips { display: flex; flex-wrap: wrap; gap: 6px; margin: 0 0 8px;
      button { border: 1px solid #dbe2ea; background: #f8fafc; border-radius: 999px; font-size: 12.5px; padding: 3px 10px; color: #334155; &:hover { background: var(--area-tint); } } }
    .note { font-size: 12.5px; color: #64748b; margin-top: 5px; }
    .check { display: inline-flex; align-items: center; gap: 7px; font-size: 14px; margin: 0; }
    .three { display: grid; grid-template-columns: 2fr 1fr 1fr; gap: 0 16px; }
    @media (max-width: 600px) { .three { grid-template-columns: 1fr; } }
  `],
  template: `
    <div class="top">
      <span class="cell-sub">Add certificates with your school's own wording, and choose how certificate numbers look.</span>
      <button type="button" class="btn btn-primary btn-sm" (click)="add()"><i class="bi bi-plus-lg"></i> Add your own certificate</button>
    </div>
    @if (error) { <div class="alert alert-danger">{{ error }}</div> }
    @if (!kinds) { @if (!error) { <div class="text-center py-5"><div class="spinner-border text-primary"></div></div> } }
    @else {
      <div class="table-card">
        <table class="table align-middle mb-0">
          <thead><tr><th>Certificate</th><th>Next number in {{ year }}</th><th>To fill in</th><th>Status</th><th></th></tr></thead>
          <tbody>
            @for (k of kinds; track k.type) {
              <tr>
                <td><strong>{{ k.name }}</strong><div class="cell-sub">{{ k.isOwn ? k.title : 'Comes with the app' }}</div></td>
                <td class="number">{{ k.nextNumber }}</td>
                <td>{{ k.blanks.length ? k.blanks.join(', ') : '—' }}</td>
                <td>@if (k.isActive) { <span class="tag ok">In use</span> } @else { <span class="tag muted">Switched off</span> }</td>
                <td class="actions-cell text-end">
                  @if (k.isOwn) { <button type="button" class="btn btn-sm btn-outline-secondary me-1" (click)="preview(k)" [disabled]="busy">Preview</button> }
                  <button type="button" class="btn btn-sm btn-outline-primary" (click)="edit(k)">{{ k.isOwn ? 'Edit' : 'Change number' }}</button>
                </td>
              </tr>
            }
          </tbody>
        </table>
      </div>
      <div class="note">Transfer Certificate numbers carry on from the last TC. You can type another number when you give a TC.</div>
    }

    @if (form; as f) {
      <div class="modal-overlay">
        <div class="modal-box wide" role="dialog" aria-label="Certificate type">
          <div class="modal-header-row"><h5>{{ own ? (type ? 'Edit certificate' : 'Add your own certificate') : f.name + ': number' }}</h5>
            <button class="btn-close-modal" (click)="form = null" aria-label="Close"><i class="bi bi-x-lg"></i></button></div>
          <div class="modal-form">
            @if (own) {
              @if (!type) {
                <div class="form-group"><label>Start from</label>
                  <div class="chips mb-0">@for (s of samples; track s.label) { <button type="button" (click)="use(s)">{{ s.label }}</button> }</div></div>
              }
              <div class="form-grid">
                <div class="form-group"><label for="ck-name">Name in the list</label><input id="ck-name" type="text" [(ngModel)]="f.name" maxlength="60" placeholder="e.g. Sports" /></div>
                <div class="form-group"><label for="ck-title">Heading on the certificate</label><input id="ck-title" type="text" [(ngModel)]="f.title" maxlength="80" placeholder="e.g. Certificate of Achievement" /></div>
              </div>
              <div class="form-group">
                <label for="ck-body">Wording</label>
                <div class="chips">@for (x of fields; track x) { <button type="button" (click)="insert('[' + x + ']')" [title]="'Add ' + x">{{ x }}</button> }</div>
                <textarea #body id="ck-body" [(ngModel)]="f.body" maxlength="800" rows="6" placeholder="This is to certify that [Student], of class [Class], has won [Position] in [Event]."></textarea>
                <div class="note">The buttons add details that fill in by themselves. For anything else, type your own name in square brackets, like [Event]: you are asked for it when you issue the certificate.</div>
                @if (blanks.length) { <div class="note"><strong>You will be asked for: {{ blanks.join(', ') }}</strong></div> }
              </div>
              <div class="form-grid">
                <div class="form-group"><label for="ck-look">Layout</label><select id="ck-look" [(ngModel)]="f.landscape"><option [ngValue]="true">Wide, with a border (for awards)</option><option [ngValue]="false">Upright, like the bonafide</option></select></div>
                <div class="form-group"><label for="ck-sign">Second signature on the left (optional)</label><input id="ck-sign" type="text" [(ngModel)]="f.signLeft" maxlength="40" placeholder="e.g. Sports Teacher" /></div>
              </div>
            }
            <div class="three">
              <div class="form-group"><label for="ck-pattern">Number style</label><input id="ck-pattern" type="text" [(ngModel)]="f.numberPattern" maxlength="30" /></div>
              <div class="form-group"><label for="ck-digits">Digits</label><select id="ck-digits" [(ngModel)]="f.digits">@for (d of [1, 2, 3, 4, 5]; track d) { <option [ngValue]="d">{{ d }}</option> }</select></div>
              <div class="form-group"><label for="ck-next">Next number</label><input id="ck-next" type="number" min="1" max="99999" [(ngModel)]="f.nextNo" /></div>
            </div>
            <div class="note" style="margin-top:-8px">Next one: <strong>{{ sample }}</strong>. [YEAR] is {{ year }}, [YY] is {{ year.slice(2) }}, [NO] is the running number, which starts again every academic year.</div>
            @if (own) { <label class="check mt-3"><input type="checkbox" class="form-check-input mt-0" [(ngModel)]="f.isActive" /> In use (shown when issuing certificates)</label> }
            @if (formError) { <div class="alert alert-danger py-2 mt-3 mb-0">{{ formError }}</div> }
          </div>
          <div class="modal-footer-row">
            @if (own && type && !used) { <button class="btn btn-outline-danger me-auto" (click)="remove()" [disabled]="busy">Delete</button> }
            <button class="btn btn-secondary" (click)="form = null">Close</button>
            @if (own) { <button class="btn btn-outline-primary" (click)="preview(f)" [disabled]="busy">Preview</button> }
            <button class="btn btn-primary" (click)="save()" [disabled]="busy">Save</button>
          </div>
        </div>
      </div>
    }`
})
export class CertificateKindsComponent implements OnInit {
  @ViewChild('body') private bodyBox?: ElementRef<HTMLTextAreaElement>;
  private api = inject(CertificatesService);
  private toast = inject(ToastService);
  private cdr = inject(ChangeDetectorRef);
  readonly samples = SAMPLES;

  kinds: CertificateKind[] | null = null;
  fields: string[] = [];
  year = '';
  error = '';
  busy = false;

  form: CertificateKindSave | null = null;
  /** The type being edited; null = a new one. */
  type: string | null = null;
  own = true;
  used = false;
  formError = '';

  ngOnInit(): void { this.load(); }

  load(): void {
    this.api.kinds().subscribe({
      next: d => { this.kinds = d.kinds; this.fields = d.fields; this.year = d.year; this.error = ''; this.cdr.markForCheck(); },
      error: err => { this.error = err?.error?.message ?? 'Could not load the certificate types.'; this.cdr.markForCheck(); }
    });
  }

  get blanks(): string[] {
    const known = this.fields.map(f => f.toLowerCase()), found: string[] = [];
    for (const m of (this.form?.body ?? '').matchAll(/\[([^\[\]]{1,40})\]/g)) {
      const name = m[1].trim(), low = name.toLowerCase();
      if (name && !known.includes(low) && !found.some(x => x.toLowerCase() === low)) found.push(name);
    }
    return found;
  }

  get sample(): string {
    const f = this.form!;
    return f.numberPattern.replace('[YEAR]', this.year).replace('[YY]', this.year.slice(2)).replace('[NO]', String(f.nextNo ?? 1).padStart(f.digits, '0'));
  }

  add(): void {
    this.open(null, true, false, { name: '', title: '', body: '', landscape: true, signLeft: '', isActive: true, numberPattern: 'CERT/[YEAR]/[NO]', digits: 3, nextNo: 1 });
  }

  edit(k: CertificateKind): void {
    this.open(k.type, k.isOwn, k.used, {
      name: k.name, title: k.title ?? '', body: k.body ?? '', landscape: k.landscape, signLeft: k.signLeft ?? '', isActive: k.isActive,
      numberPattern: k.numberPattern, digits: k.digits, nextNo: k.nextNo
    });
  }

  private open(type: string | null, own: boolean, used: boolean, f: CertificateKindSave): void {
    this.type = type; this.own = own; this.used = used; this.formError = ''; this.form = f;
  }

  use(s: Sample): void { Object.assign(this.form!, { name: s.name, title: s.title, body: s.body, signLeft: s.signLeft, numberPattern: `${s.code}/[YEAR]/[NO]` }); }

  /** Puts the field where the cursor is. */
  insert(text: string): void {
    const box = this.bodyBox!.nativeElement, f = this.form!;
    const at = box.selectionStart ?? f.body.length, end = box.selectionEnd ?? at;
    if (f.body.length - (end - at) + text.length > 800) return;
    f.body = f.body.slice(0, at) + text + f.body.slice(end);
    setTimeout(() => { box.focus(); box.setSelectionRange(at + text.length, at + text.length); });
  }

  preview(k: CertificateKind | CertificateKindSave): void {
    this.busy = true;
    this.api.previewKind({ name: k.name, title: k.title ?? '', body: k.body ?? '', landscape: k.landscape, signLeft: k.signLeft ?? '', isActive: true, numberPattern: k.numberPattern, digits: k.digits, nextNo: null }).subscribe({
      next: b => { this.busy = false; saveBlob(b, `${k.name || 'Certificate'}-preview.pdf`); this.cdr.markForCheck(); },
      error: async err => {
        this.busy = false;
        // The answer comes as a file, so the message has to be read out of it
        let message = 'Could not make the preview.';
        try { message = JSON.parse(await (err.error as Blob).text()).message ?? message; } catch { /* keep the general message */ }
        if (this.form) this.formError = message; else this.toast.error('Preview', message);
        this.cdr.markForCheck();
      }
    });
  }

  save(): void { this.run(this.type ? this.api.saveKind(this.type, this.form!) : this.api.addKind(this.form!), `${this.form!.name} saved.`); }

  remove(): void {
    if (confirm(`Delete "${this.form!.name}"? It was never given to a student.`)) this.run(this.api.deleteKind(this.type!), `${this.form!.name} deleted.`);
  }

  private run(call: ReturnType<CertificatesService['deleteKind']>, done: string): void {
    this.busy = true;
    this.formError = '';
    call.subscribe({
      next: () => { this.busy = false; this.form = null; this.toast.success('Certificates', done); this.load(); },
      error: err => { this.busy = false; this.formError = err?.error?.message ?? 'Could not save.'; this.cdr.markForCheck(); }
    });
  }
}
