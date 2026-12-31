import { ChangeDetectorRef, Component, ElementRef, EventEmitter, Input, OnDestroy, OnInit, Output, ViewChild, inject } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { DomSanitizer, SafeResourceUrl } from '@angular/platform-browser';
import { CertificatesService, DraftRow, IssuedNumbers, ReviewJob } from '../../../../core/services/certificates.service';
import { DateInputComponent } from '../../../../shared/components/date-input/date-input.component';
import { MoneyPipe } from '../../../../shared/pipes/money.pipe';

interface ReviewRow extends DraftRow { edited: boolean; problem: string; }

const iso = (v: string) => /^\d\d-\d\d-\d{4}$/.test(v) ? v.split('-').reverse().join('-') : '';

/**
 * "Check and edit": what each certificate will say, to change before it is final, with the page as it will print beside it.
 * Nothing is saved and no number is used until "Finalize and print". Also gives a corrected certificate (job.correcting).
 */
@Component({
  selector: 'app-certificate-review',
  standalone: true,
  imports: [DateInputComponent, FormsModule, MoneyPipe],
  styleUrls: ['../../school-shared.scss'],
  styles: [`
    .modal-box { max-width: 1240px; height: calc(100vh - 32px); }
    .modal-header-row { padding: 12px 20px; }
    .modal-footer-row { padding: 10px 20px; align-items: center; }
    .work { flex: 1; min-height: 0; display: flex; }
    .people { flex: none; width: 200px; overflow-y: auto; border-right: 1px solid #e5e7eb; padding: 8px;
      button { display: block; width: 100%; text-align: left; border: 0; background: none; border-radius: 8px; padding: 6px 10px; font-size: 13px; color: #334155;
        &:hover { background: #f8fafc; } &.on { background: var(--area-tint); color: #0f172a; font-weight: 600; } } }
    .edit { flex: 1 1 46%; min-width: 0; overflow-y: auto; padding: 14px 18px; font-size: 14px;
      label.head { display: block; font-size: 13px; font-weight: 600; color: #374151; margin: 0 0 4px; }
      .box { margin-bottom: 12px; }
      input[type=text], textarea { width: 100%; padding: 6px 10px; border: 1.5px solid #d1d5db; border-radius: 8px; font-size: 13.5px; &:focus { border-color: var(--area); outline: none; } } }
    .page { flex: 1 1 54%; min-width: 0; background: #e2e8f0; display: flex; flex-direction: column; iframe { flex: 1; width: 100%; border: 0; } .wait { margin: auto; color: #475569; font-size: 13.5px; } }
    .check { display: flex; align-items: center; gap: 8px; font-size: 13.5px; margin: 0 0 5px; span { flex: 1; } }
    .all { border: 1px solid #dbe2ea; background: #f8fafc; border-radius: 10px; padding: 12px 14px; margin-bottom: 14px; }
    .chips { display: flex; flex-wrap: wrap; gap: 5px; margin-bottom: 6px;
      button { border: 1px solid #dbe2ea; background: #fff; border-radius: 999px; font-size: 12px; padding: 2px 9px; color: #334155; &:hover { background: var(--area-tint); } } }
    .top { display: flex; align-items: center; justify-content: space-between; gap: 8px; }
    .line { display: grid; grid-template-columns: 24px 2fr 3fr; gap: 8px; align-items: center; padding: 3px 0; font-size: 13px; }
    .link { border: 0; background: none; padding: 0; color: var(--area); font-size: 13px; font-weight: 600; }
    .note { font-size: 12.5px; color: #64748b; }
    .warn { color: #b45309; font-size: 12.5px; }
    .bad { color: #b91c1c; font-size: 12.5px; }
    @media (max-width: 900px) { .work { flex-direction: column; overflow-y: auto; } .people { width: auto; border: 0; max-height: 130px; flex: none; } .edit { flex: none; overflow: visible; } .page { flex: none; height: 70vh; } }
  `],
  template: `
    <div class="modal-overlay">
      <div class="modal-box" role="dialog" aria-modal="true" [attr.aria-label]="heading">
        <div class="modal-header-row"><h5>{{ heading }}</h5><button class="btn-close-modal" (click)="close()" aria-label="Close"><i class="bi bi-x-lg"></i></button></div>
        @if (!rows.length) {
          <div class="modal-form">@if (error) { <div class="alert alert-danger mb-0">{{ error }}@for (p of problems; track $index) { <div>{{ p.name }}: {{ p.message }}</div> }</div> }
            @else { <div class="text-center py-5"><div class="spinner-border text-primary"></div></div> }</div>
        } @else {
          <div class="work">
            @if (rows.length > 1) {
              <div class="people">
                @for (r of rows; track r.studentId; let i = $index) {
                  <button type="button" [class.on]="i === at" (click)="go(i)">{{ r.name }} @if (r.edited) { <i class="bi bi-pencil-fill" title="Changed"></i> }
                    @if (r.missing?.length || r.problem) { <i class="bi bi-exclamation-triangle-fill warn" title="Check this one"></i> }
                    <div class="cell-sub">{{ r.className || '' }}</div></button>
                }
              </div>
            }
            @if (row; as r) {
              <div class="edit">
                @if (rows.length > 1 && !r.lines) {
                  @if (!forAll) { <button type="button" class="link mb-3" (click)="forAll = true"><i class="bi bi-people"></i> Change for all {{ rows.length }} students</button> }
                  @else {
                    <div class="all">
                      <div class="top mb-2"><strong>For all students</strong><button type="button" class="link" (click)="forAll = false">Hide</button></div>
                      <div class="chips">@for (x of fields; track x) { <button type="button" (click)="insert(x)">{{ x }}</button> }</div>
                      @if (anyActive) { <textarea #common rows="6" maxlength="3000" [(ngModel)]="template" (focus)="target = 'active'" aria-label="Text for all"></textarea> }
                      @if (anyLeft && templateLeft !== null) {
                        <label class="head mt-2" for="cv-left">For students who left</label>
                        <textarea #commonLeft id="cv-left" rows="5" maxlength="3000" [(ngModel)]="templateLeft" (focus)="target = 'left'"></textarea>
                      }
                      <div class="note mb-2">Words in [brackets] are filled in for each student.</div>
                      <button type="button" class="btn btn-sm btn-primary" (click)="applyAll()" [disabled]="busy">Use this text for all</button>
                      @if (allFees.length) {
                        <label class="head mt-3">Fees on the certificates</label>
                        @for (f of allFees; track f.key) { <label class="check"><input type="checkbox" class="form-check-input mt-0" [checked]="!outForAll(f.key)" (change)="leaveOutForAll(f.key)" /> <span>{{ f.name }}</span></label> }
                      }
                    </div>
                  }
                }
                <div class="top mb-2"><strong>{{ r.name }}</strong><button type="button" class="link" (click)="restart()" [disabled]="busy" title="Undo the changes and take the student's details as they are now">Start again</button></div>
                @if (r.problem) { <div class="bad mb-2">{{ r.problem }}</div> }
                @if (r.missing?.length) { <div class="warn mb-2">Nothing on record for {{ r.missing!.join(', ') }}: check the text.</div> }

                @if (r.lines; as lines) {
                  @for (l of lines; track $index; let i = $index) {
                    <div class="line"><span>{{ i + 1 }}.</span><label [for]="'cv-l' + i">{{ l.label }}</label>
                      @if (l.date) { <app-date-input [inputId]="'cv-l' + i" [ngModel]="day(l.value)" (ngModelChange)="setDay(l, $event)" /> }
                      @else if (l.value.includes('\\n')) { <textarea [id]="'cv-l' + i" rows="2" maxlength="300" [(ngModel)]="l.value" (ngModelChange)="changed()"></textarea> }
                      @else { <input [id]="'cv-l' + i" type="text" maxlength="300" [(ngModel)]="l.value" (ngModelChange)="changed()" /> }
                    </div>
                  }
                  <div class="note mt-2">An empty line prints as "—".</div>
                } @else if (r.text) {
                  <div class="box"><label class="head" for="cv-title">Heading</label><input id="cv-title" type="text" maxlength="80" [(ngModel)]="r.text.title" (ngModelChange)="changed()" /></div>
                  <div class="box">
                    <div class="top"><label class="head" for="cv-text">Text</label><button type="button" class="link" (click)="bold()"><i class="bi bi-type-bold"></i> Bold</button></div>
                    <textarea #text id="cv-text" rows="9" maxlength="3000" [(ngModel)]="r.text.text" (ngModelChange)="changed()"></textarea>
                    <div class="note">Words between *stars* print bold. A new line starts a new paragraph.</div>
                  </div>
                  @if (r.fees?.length) {
                    <div class="box"><label class="head">Fees: untick what should not be on it</label>
                      @for (f of r.fees; track f.key) { <label class="check"><input type="checkbox" class="form-check-input mt-0" [checked]="!r.removed!.includes(f.key)" (change)="leaveOut(r, f.key)" /> <span>{{ f.name }}</span> {{ f.amount | money }}</label> }
                      <div class="top"><strong>Total</strong><strong>{{ total(r) | money }}</strong></div>
                      <label class="check mt-2"><input type="checkbox" class="form-check-input mt-0" [(ngModel)]="r.text.showReceipts" (ngModelChange)="changed()" /> Print the receipt numbers</label>
                    </div>
                  }
                  @if (r.hasTable) { <label class="check mb-3"><input type="checkbox" class="form-check-input mt-0" [(ngModel)]="r.text.showTable" (ngModelChange)="changed()" /> Print the years of study</label> }
                  <div class="box"><label class="head" for="cv-after">Last line (optional)</label><textarea id="cv-after" rows="2" maxlength="600" [(ngModel)]="r.text.after" (ngModelChange)="changed()"></textarea></div>
                }
              </div>
              <div class="page">
                @if (pageUrl) { <iframe [src]="pageUrl" title="The certificate as it will print"></iframe> }
                @else { <div class="wait">{{ pageError || 'Making the page…' }}</div> }
              </div>
            }
          </div>
          <div class="modal-footer-row">
            <span class="note me-auto">@if (error) { <span class="bad">{{ error }}</span> } @else { {{ job.note || '' }} {{ rows.length === 1 ? 'Number: ' + rows[0].number : 'Numbers start at ' + rows[0].number }}. After finalizing it can't be changed, only corrected with a new number. }</span>
            <button class="btn btn-secondary" (click)="close()">Go back</button>
            <button class="btn btn-primary" (click)="finalize()" [disabled]="busy">@if (busy) { <span class="spinner-border spinner-border-sm me-1"></span> } Finalize and print</button>
          </div>
        }
      </div>
    </div>`
})
export class CertificateReviewComponent implements OnInit, OnDestroy {
  @Input({ required: true }) job!: ReviewJob;
  /** The numbers given. */
  @Output() done = new EventEmitter<IssuedNumbers>();
  @Output() closed = new EventEmitter<void>();
  @ViewChild('text') private textBox?: ElementRef<HTMLTextAreaElement>;
  @ViewChild('common') private commonBox?: ElementRef<HTMLTextAreaElement>;
  @ViewChild('commonLeft') private leftBox?: ElementRef<HTMLTextAreaElement>;

  private api = inject(CertificatesService);
  private sanitizer = inject(DomSanitizer);
  private cdr = inject(ChangeDetectorRef);

  rows: ReviewRow[] = [];
  at = 0;
  fields: string[] = [];
  template = '';
  templateLeft: string | null = null;
  target: 'active' | 'left' = 'active';
  forAll = false;
  busy = false;
  error = '';
  problems: { studentId: number; name: string; message: string }[] = [];
  pageUrl: SafeResourceUrl | null = null;
  pageError = '';
  private url: string | null = null;
  private timer?: ReturnType<typeof setTimeout>;
  private turn = 0;

  get heading(): string { return this.job.correcting ? `Correct ${this.job.correcting}` : `Check and edit: ${this.job.label}`; }
  get row(): ReviewRow | undefined { return this.rows[this.at]; }
  get anyActive(): boolean { return this.templateLeft === null || this.rows.some(r => r.active); }
  get anyLeft(): boolean { return this.rows.some(r => !r.active); }
  /** Every fee of all the students, once. */
  get allFees(): { key: string; name: string }[] { return [...new Map(this.rows.flatMap(r => r.fees ?? []).map(f => [f.key, f])).values()]; }

  ngOnInit(): void {
    this.api.draft(this.job.url, this.job.body).subscribe({
      next: d => {
        this.rows = d.rows.map(r => this.fresh(r));
        this.fields = d.fields ?? [];
        this.template = d.template ?? '';
        this.templateLeft = d.templateLeft ?? null;
        if (!this.anyActive) this.target = 'left';
        this.showPage();
        this.cdr.markForCheck();
      },
      error: err => this.failed(err)
    });
  }
  ngOnDestroy(): void { clearTimeout(this.timer); this.turn++; if (this.url) URL.revokeObjectURL(this.url); }

  private fresh(r: DraftRow): ReviewRow { return { ...r, edited: false, problem: '' }; }

  go(i: number): void { this.at = i; this.showPage(); }

  changed(): void {
    this.row!.edited = true;
    this.row!.problem = '';
    this.error = '';
    clearTimeout(this.timer);
    this.timer = setTimeout(() => this.showPage(), 700);
  }

  day(v: string): string { return iso(v); }
  setDay(l: { value: string }, v: string): void { l.value = v ? v.split('-').reverse().join('-') : ''; this.changed(); }

  total(r: DraftRow): number { return (r.fees ?? []).filter(f => !r.removed!.includes(f.key)).reduce((s, f) => s + f.amount, 0); }
  leaveOut(r: ReviewRow, key: string): void {
    r.removed = r.removed!.includes(key) ? r.removed!.filter(k => k !== key) : [...r.removed!, key];
    this.changed();
  }
  outForAll(key: string): boolean { return this.rows.filter(r => r.fees?.some(f => f.key === key)).every(r => r.removed!.includes(key)); }
  leaveOutForAll(key: string): void {
    const out = !this.outForAll(key);
    for (const r of this.rows) if (r.fees?.some(f => f.key === key)) r.removed = [...r.removed!.filter(k => k !== key), ...(out ? [key] : [])];
    this.showPage();
  }

  bold(): void {
    const box = this.textBox!.nativeElement, t = this.row!.text!;
    const [a, b] = [box.selectionStart, box.selectionEnd];
    if (a === b) return;
    t.text = `${t.text!.slice(0, a)}*${t.text!.slice(a, b)}*${t.text!.slice(b)}`;
    this.changed();
  }

  insert(field: string): void {
    const box = (this.target === 'left' ? this.leftBox : this.commonBox)?.nativeElement;
    if (!box) return;
    const text = `${box.value.slice(0, box.selectionStart)}[${field}]${box.value.slice(box.selectionEnd)}`;
    const cursor = box.selectionStart + field.length + 2;
    if (this.target === 'left') this.templateLeft = text; else this.template = text;
    setTimeout(() => { box.focus(); box.setSelectionRange(cursor, cursor); });
  }

  /** Students changed one by one lose their own text: asked first. */
  applyAll(): void {
    const own = this.rows.filter(r => r.edited).length;
    if (own && !confirm(`${own === 1 ? '1 student has' : own + ' students have'} their own changes. Use the text for all there too?`)) return;
    this.redo(this.rows, { common: this.template, commonLeft: this.templateLeft });
  }

  restart(): void { this.redo([this.row!], { fresh: true }); }

  /** New texts from the server for these students; ticked fees stay. */
  private redo(rows: ReviewRow[], extra: object): void {
    this.busy = true;
    this.error = '';
    const all = !('fresh' in extra);
    this.api.draft(this.job.url, { ...this.body(rows, false), ...extra }).subscribe({
      next: d => {
        this.busy = false;
        for (const n of d.rows) {
          const i = this.rows.findIndex(r => r.studentId === n.studentId), old = this.rows[i];
          this.rows[i] = { ...this.fresh(n), number: old.number, ...(all ? { removed: old.removed, text: { ...n.text!, title: old.text!.title, after: old.text!.after, showTable: old.text!.showTable, showReceipts: old.text!.showReceipts } } : {}) };
        }
        this.showPage();
        this.cdr.markForCheck();
      },
      error: err => this.failed(err)
    });
  }

  /** The request that opened this window, for these students, with (or without) their finalized texts. */
  private body(rows: ReviewRow[], texts = true): Record<string, unknown> {
    const b = this.job.body;
    const more = (r: ReviewRow) => !texts ? {} : r.lines ? { lines: r.lines.map(l => l.value) } : { text: r.text, removed: r.removed, feesTotal: r.fees ? this.total(r) : null };
    if (!b['rows']) return { ...b, ...more(rows[0]) };
    const sent = b['rows'] as { studentId: number }[];
    return { ...b, rows: rows.map(r => ({ ...sent.find(s => s.studentId === r.studentId), ...more(r) })) };
  }

  private showPage(): void {
    clearTimeout(this.timer);
    const r = this.row, turn = ++this.turn;
    if (!r) return;
    this.api.draftPage(this.job.url, this.body([r])).subscribe({
      next: b => {
        if (turn !== this.turn) return;
        if (this.url) URL.revokeObjectURL(this.url);
        this.url = URL.createObjectURL(b);
        this.pageUrl = this.sanitizer.bypassSecurityTrustResourceUrl(`${this.url}#toolbar=0&navpanes=0&view=Fit`);
        this.cdr.markForCheck();
      },
      error: async err => {
        // The answer comes as a file, so the message has to be read out of it
        let message = 'Could not make the page.';
        try { message = JSON.parse(await (err.error as Blob).text()).message ?? message; } catch { /* keep the general message */ }
        if (turn !== this.turn) return;
        this.pageUrl = null;
        this.pageError = message;
        this.cdr.markForCheck();
      }
    });
  }

  finalize(): void {
    this.busy = true;
    this.error = '';
    for (const r of this.rows) r.problem = '';
    this.api.finalize(this.job.url, this.body(this.rows)).subscribe({
      next: n => { this.busy = false; this.done.emit(n); },
      error: err => this.failed(err)
    });
  }

  private failed(err: { error?: { message?: string; problems?: { studentId: number; name: string; message: string }[] } }): void {
    this.busy = false;
    this.error = err?.error?.message ?? 'That did not work. Try again.';
    this.problems = err?.error?.problems ?? [];
    for (const p of this.problems) { const r = this.rows.find(x => x.studentId === p.studentId); if (r) r.problem = p.message; }
    const first = this.rows.findIndex(r => r.problem);
    if (first >= 0) this.at = first;
    this.cdr.markForCheck();
  }

  close(): void {
    if (!this.busy && (!this.rows.some(r => r.edited) || confirm('Go back without finalizing? Your changes here are lost.'))) this.closed.emit();
  }
}
