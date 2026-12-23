import { ChangeDetectorRef, Component, HostListener, OnDestroy, OnInit, inject } from '@angular/core';
import { CommonModule } from '@angular/common';
import { DomSanitizer, SafeResourceUrl } from '@angular/platform-browser';
import { Subscription } from 'rxjs';
import { downloadNow, filePreview$, PreviewRequest } from '../../../core/file-preview';
import { readXlsx, SheetPreview } from '../../xlsx-preview';

type Kind = 'pdf' | 'image' | 'sheet' | 'text' | 'other';

/**
 * The preview window every download opens first (app root): PDFs and pictures are shown as they are,
 * Excel and CSV files as a table, and the file is saved only when the user presses Download.
 */
@Component({
  selector: 'app-file-preview',
  standalone: true,
  imports: [CommonModule],
  template: `
    @if (req) {
      <div class="fp-overlay" (click)="close()" role="presentation">
        <div class="fp-box" (click)="$event.stopPropagation()" role="dialog" aria-modal="true" [attr.aria-label]="'Preview of ' + req.fileName">
          <header class="fp-head">
            <i class="bi" [ngClass]="icon"></i>
            <div class="fp-title">
              <strong>{{ req.fileName }}</strong>
              <span>{{ sizeText }} · check it, then download</span>
            </div>
            <button type="button" class="btn btn-primary" (click)="download()"><i class="bi bi-download"></i> Download</button>
            <button type="button" class="fp-x" (click)="close()" aria-label="Close preview"><i class="bi bi-x-lg"></i></button>
          </header>

          <div class="fp-body">
            @switch (kind) {
              @case ('pdf') { <iframe [src]="safeUrl" title="PDF preview"></iframe> }
              @case ('image') { <div class="fp-img"><img [src]="safeUrl" [alt]="req.fileName" /></div> }
              @case ('sheet') {
                @if (loading) {
                  <div class="fp-msg"><span class="spinner-border spinner-border-sm"></span> Opening the sheet…</div>
                } @else if (error) {
                  <div class="fp-msg"><i class="bi bi-file-earmark-excel"></i> {{ error }}</div>
                } @else {
                  @if (sheets.length > 1) {
                    <div class="fp-tabs">
                      @for (s of sheets; track $index) {
                        <button type="button" [class.on]="$index === sheetIndex" (click)="sheetIndex = $index">{{ s.name }}</button>
                      }
                    </div>
                  }
                  <div class="fp-sheet">
                    @if (!sheets[sheetIndex]?.rows?.length) {
                      <div class="fp-msg">This sheet is empty.</div>
                    } @else {
                      <table>
                        <tbody>
                          @for (row of sheets[sheetIndex].rows; track $index; let r = $index) {
                            <tr><th>{{ r + 1 }}</th>@for (c of row; track $index) { <td>{{ c }}</td> }</tr>
                          }
                        </tbody>
                      </table>
                      @if (sheets[sheetIndex].more) { <div class="fp-more">Only the first 300 rows are shown here. The download has all of them.</div> }
                    }
                  </div>
                }
              }
              @case ('text') { <pre class="fp-text">{{ text }}</pre> }
              @default {
                <div class="fp-msg"><i class="bi bi-file-earmark"></i> This kind of file can't be shown here. Press Download to save it.</div>
              }
            }
          </div>
        </div>
      </div>
    }
  `,
  styles: [`
    .fp-overlay { position: fixed; inset: 0; z-index: 11000; background: rgba(15, 23, 42, .55); backdrop-filter: blur(3px);
      display: flex; align-items: center; justify-content: center; padding: 18px; }
    .fp-box { background: #fff; border-radius: 14px; width: min(1100px, 100%); height: min(92vh, 1000px); display: flex;
      flex-direction: column; overflow: hidden; box-shadow: 0 24px 60px rgba(15, 23, 42, .35); }
    .fp-head { display: flex; align-items: center; gap: 12px; padding: 12px 16px; border-bottom: 1px solid #e5e7eb; background: #f8fafc; }
    .fp-head > .bi { font-size: 1.6rem; color: #1e3a8a; }
    .fp-head .bi-file-earmark-excel { color: #15803d; }
    .fp-title { flex: 1; min-width: 0; display: flex; flex-direction: column; }
    .fp-title strong { white-space: nowrap; overflow: hidden; text-overflow: ellipsis; color: #0f172a; }
    .fp-title span { font-size: .8rem; color: #64748b; }
    .fp-x { border: 0; background: transparent; font-size: 1.15rem; color: #475569; padding: 6px 8px; border-radius: 8px; }
    .fp-x:hover { background: #e2e8f0; }
    .fp-body { flex: 1; min-height: 0; display: flex; flex-direction: column; background: #f1f5f9; }
    iframe { flex: 1; width: 100%; border: 0; background: #fff; }
    .fp-img { flex: 1; overflow: auto; display: flex; align-items: center; justify-content: center; padding: 16px; }
    .fp-img img { max-width: 100%; max-height: 100%; box-shadow: 0 4px 16px rgba(0,0,0,.15); background: #fff; }
    .fp-msg { margin: auto; color: #475569; display: flex; gap: 8px; align-items: center; padding: 24px; text-align: center; }
    .fp-tabs { display: flex; gap: 4px; padding: 8px 12px 0; background: #f8fafc; border-bottom: 1px solid #e5e7eb; overflow-x: auto; }
    .fp-tabs button { border: 1px solid #e5e7eb; border-bottom: 0; background: #fff; padding: 5px 12px; border-radius: 8px 8px 0 0;
      font-size: .85rem; color: #475569; white-space: nowrap; }
    .fp-tabs button.on { background: #1e3a8a; color: #fff; border-color: #1e3a8a; }
    .fp-sheet { flex: 1; overflow: auto; background: #fff; }
    table { border-collapse: collapse; font-size: .82rem; }
    th { position: sticky; left: 0; background: #f1f5f9; color: #64748b; font-weight: 500; text-align: right; padding: 4px 8px;
      border: 1px solid #e2e8f0; min-width: 40px; }
    td { border: 1px solid #e2e8f0; padding: 4px 8px; white-space: nowrap; max-width: 320px; overflow: hidden; text-overflow: ellipsis; }
    .fp-more { padding: 8px 12px; color: #64748b; font-size: .82rem; }
    .fp-text { flex: 1; margin: 0; padding: 14px; overflow: auto; background: #fff; font-size: .82rem; white-space: pre; }
    @media (max-width: 600px) {
      .fp-overlay { padding: 0; }
      .fp-box { border-radius: 0; height: 100vh; }
      .fp-title span { display: none; }
    }
  `]
})
export class FilePreviewComponent implements OnInit, OnDestroy {
  private sanitizer = inject(DomSanitizer);
  private cdr = inject(ChangeDetectorRef);
  private sub?: Subscription;
  private url: string | null = null;

  req: PreviewRequest | null = null;
  kind: Kind = 'other';
  safeUrl: SafeResourceUrl | null = null;
  sheets: SheetPreview[] = [];
  sheetIndex = 0;
  text = '';
  loading = false;
  error = '';

  ngOnInit(): void {
    this.sub = filePreview$.subscribe(r => this.open(r));
  }

  ngOnDestroy(): void {
    this.sub?.unsubscribe();
    this.release();
  }

  get icon(): string {
    return { pdf: 'bi-file-earmark-pdf', image: 'bi-file-earmark-image', sheet: 'bi-file-earmark-excel', text: 'bi-file-earmark-text', other: 'bi-file-earmark' }[this.kind];
  }

  get sizeText(): string {
    const b = this.req?.blob.size ?? 0;
    return b < 1024 ? `${b} bytes` : b < 1024 * 1024 ? `${Math.round(b / 1024)} KB` : `${(b / 1024 / 1024).toFixed(1)} MB`;
  }

  private open(r: PreviewRequest): void {
    this.release();
    this.req = r;
    this.sheets = []; this.sheetIndex = 0; this.text = ''; this.error = '';
    const name = r.fileName.toLowerCase();
    const type = r.blob.type.toLowerCase();
    this.kind = type.includes('pdf') || name.endsWith('.pdf') ? 'pdf'
      : type.startsWith('image/') || /\.(png|jpe?g|gif|webp)$/.test(name) ? 'image'
      : name.endsWith('.xlsx') || type.includes('spreadsheetml') ? 'sheet'
      : name.endsWith('.csv') || name.endsWith('.txt') || type.startsWith('text/') ? 'text'
      : 'other';

    if (this.kind === 'pdf' || this.kind === 'image') {
      // A PDF blob without its type would download instead of showing
      const blob = this.kind === 'pdf' && !type.includes('pdf') ? new Blob([r.blob], { type: 'application/pdf' }) : r.blob;
      this.url = URL.createObjectURL(blob);
      this.safeUrl = this.sanitizer.bypassSecurityTrustResourceUrl(this.url);
    } else if (this.kind === 'sheet') {
      this.loading = true;
      readXlsx(r.blob)
        .then(s => { this.sheets = s; })
        .catch(() => { this.error = 'The sheet can\'t be shown here. Press Download to open it in Excel.'; })
        .finally(() => { this.loading = false; this.cdr.markForCheck(); this.cdr.detectChanges(); });
    } else if (this.kind === 'text') {
      r.blob.text().then(t => { this.text = t.length > 200_000 ? t.slice(0, 200_000) + '\n…' : t; this.cdr.detectChanges(); });
    }
    this.cdr.detectChanges();
  }

  download(): void {
    if (!this.req) return;
    downloadNow(this.req.blob, this.req.fileName);
    this.close();
  }

  @HostListener('document:keydown.escape')
  close(): void {
    if (!this.req) return;
    this.req = null;
    this.release();
    this.cdr.detectChanges();
  }

  private release(): void {
    if (this.url) URL.revokeObjectURL(this.url);
    this.url = null;
    this.safeUrl = null;
  }
}
