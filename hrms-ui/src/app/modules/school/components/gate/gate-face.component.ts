import { ChangeDetectorRef, Component, Input, OnChanges, OnDestroy, inject } from '@angular/core';
import { GateService } from '../../../../core/services/gate.service';

/** The photo of a visit; press it to see it large. */
@Component({
  selector: 'app-gate-face',
  standalone: true,
  styles: [`:host { display: inline-block; flex: none; } .f { width: 44px; height: 44px; border-radius: 10px; border: 0; padding: 0; overflow: hidden; background: #e2e8f0; color: #64748b; display: flex; align-items: center; justify-content: center; font-size: 20px; img { width: 100%; height: 100%; object-fit: cover; } }
    button.f { cursor: zoom-in; } .big { position: fixed; inset: 0; z-index: 10000; background: rgba(15, 23, 42, .75); display: flex; align-items: center; justify-content: center; border: 0; width: 100%; cursor: zoom-out; img { max-width: 90vw; max-height: 86vh; border-radius: 12px; } }`],
  template: `
    @if (url) { <button type="button" class="f" (click)="large = true" aria-label="Show the photo"><img [src]="url" alt="" /></button> } @else { <span class="f"><i class="bi bi-person"></i></span> }
    @if (large && url) { <button type="button" class="big" (click)="large = false" aria-label="Close the photo"><img [src]="url" alt="Photo of the visitor" /></button> }`
})
export class GateFaceComponent implements OnChanges, OnDestroy {
  /** The visit with the photo; null = there is none. */
  @Input() visitId: number | null = null;
  private api = inject(GateService);
  private cdr = inject(ChangeDetectorRef);
  private shown: number | null = null;
  url: string | null = null;
  large = false;
  ngOnChanges(): void {
    if (this.visitId === this.shown) return;
    this.free();
    const id = this.shown = this.visitId;
    if (id !== null) this.api.photo(id).subscribe({ next: b => { if (id === this.shown) { this.url = URL.createObjectURL(b); this.cdr.markForCheck(); } }, error: () => {} });
  }
  ngOnDestroy(): void { this.shown = null; this.free(); }
  private free(): void { if (this.url) URL.revokeObjectURL(this.url); this.url = null; this.large = false; }
}
