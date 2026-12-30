import { ChangeDetectorRef, Component, ElementRef, EventEmitter, Input, OnDestroy, Output, ViewChild, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { LibraryService, PersonHit } from '../../../../core/services/library.service';

/**
 * A box to type in or to scan into with a USB scanner. A scanner types the QR code and presses Enter; an ID card has several
 * lines, so it presses Enter after each one: the lines are gathered for a moment and sent as one code. `people` also offers
 * names while typing. An empty code = Enter was pressed in the empty box.
 */
@Component({
  selector: 'app-scan-box',
  standalone: true,
  styles: [`:host { display: block; position: relative; } label { display: block; font-size: 13px; font-weight: 600; color: #374151; margin-bottom: 6px; }
    .box { position: relative; i { position: absolute; left: 13px; top: 50%; transform: translateY(-50%); color: #64748b; font-size: 17px; }
      input { width: 100%; padding: 11px 14px 11px 40px; border: 1.5px solid #cbd5e1; border-radius: 10px; font-size: 15px; background: #fff; &:focus { outline: none; border-color: var(--area, #2563eb); box-shadow: 0 0 0 3px color-mix(in srgb, var(--area, #2563eb) 16%, transparent); } } }
    .hits { position: absolute; z-index: 20; left: 0; right: 0; top: calc(100% + 4px); background: #fff; border: 1px solid #e2e8f0; border-radius: 10px; box-shadow: 0 10px 28px rgba(15, 23, 42, .14); max-height: 300px; overflow-y: auto;
      button { display: block; width: 100%; text-align: left; border: 0; background: none; padding: 9px 14px; font-size: 14px; border-bottom: 1px solid #f1f5f9; &:last-child { border: 0; } &:hover, &:focus-visible { background: var(--area-tint, #eff6ff); outline: none; } small { display: block; color: #64748b; } } }
    .err { color: #b91c1c; font-size: 13px; margin-top: 5px; }`],
  template: `
    @if (label) { <label [for]="id">{{ label }}</label> }
    <div class="box"><i class="bi" [class.bi-person]="people" [class.bi-upc-scan]="!people"></i>
      <input #box [id]="id" type="text" (input)="typed()" (keydown.enter)="line($event)" (keydown.escape)="hits = []" [placeholder]="placeholder" autocomplete="off" spellcheck="false" [attr.aria-label]="label || placeholder" /></div>
    @if (hits.length) { <div class="hits">@for (h of hits; track h.kind + h.id) { <button type="button" (click)="choose(h)">{{ h.name }}<small>{{ h.detail }}</small></button> }</div> }
    @if (error) { <div class="err" role="alert">{{ error }}</div> }`
})
export class ScanBoxComponent implements OnDestroy {
  @Input() label = '';
  @Input() placeholder = '';
  @Input() people = false;
  /** Who looks up the names; the library itself when not given. */
  @Input() search?: (q: string) => Observable<PersonHit[]>;
  @Output() code = new EventEmitter<string>();
  @Output() picked = new EventEmitter<PersonHit>();
  @ViewChild('box', { static: true }) private box!: ElementRef<HTMLInputElement>;
  private static next = 0;
  readonly id = `scan-${ScanBoxComponent.next++}`;
  private api = inject(LibraryService);
  private cdr = inject(ChangeDetectorRef);
  /** Straight from the input: a scanner types faster than the page is redrawn. */
  get text(): string { return this.box.nativeElement.value; }
  set text(v: string) { this.box.nativeElement.value = v; }
  error = '';
  hits: PersonHit[] = [];
  private lines: string[] = [];
  private sending?: ReturnType<typeof setTimeout>;
  private searching?: ReturnType<typeof setTimeout>;

  ngOnDestroy(): void { clearTimeout(this.sending); clearTimeout(this.searching); }
  focus(): void { this.box.nativeElement.focus(); }
  /** The code wasn't found: the text comes back to correct it. */
  fail(message: string, text = ''): void {
    this.error = message;
    if (!text.includes('\n') && !this.text) this.text = text;
    if (this.people && this.text.trim().length > 1) this.find();
    this.cdr.markForCheck();
  }

  typed(): void {
    this.error = '';
    if (this.lines.length) { this.sendSoon(); return; }   // the scanner is still typing the next line
    clearTimeout(this.searching);
    if (!this.people) return;
    if (this.text.trim().length < 2) { this.hits = []; return; }
    this.searching = setTimeout(() => this.find(), 250);
  }
  private find(): void {
    const q = this.text.trim();
    (this.search?.(q) ?? this.api.people(q)).subscribe({ next: h => { if (q === this.text.trim()) { this.hits = h; this.cdr.markForCheck(); } }, error: () => {} });
  }

  line(e: Event): void {
    e.preventDefault();
    clearTimeout(this.searching);
    this.lines.push(this.text);
    this.text = '';
    this.sendSoon();
  }
  private sendSoon(): void {
    clearTimeout(this.sending);
    this.sending = setTimeout(() => {
      const code = [...this.lines, this.text].join('\n').trim();
      this.lines = []; this.text = ''; this.error = '';
      const only = this.hits.length === 1 && !code.includes('\n') ? this.hits[0] : null;
      this.hits = [];
      if (only) this.picked.emit(only); else this.code.emit(code);
      this.cdr.markForCheck();
    }, 180);
  }
  choose(h: PersonHit): void { this.text = ''; this.hits = []; this.error = ''; this.picked.emit(h); }
}
