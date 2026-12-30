import { ChangeDetectorRef, Component, ElementRef, EventEmitter, Input, OnDestroy, Output, ViewChild, inject } from '@angular/core';

/** Takes a small photo with the computer's camera, or from a file. Gives it as a "data:image/jpeg…" text; null = taken away again. */
@Component({
  selector: 'app-gate-photo',
  standalone: true,
  styles: [`:host { display: block; } .pic { width: 200px; height: 150px; border-radius: 10px; border: 1.5px dashed #cbd5e1; background: #f8fafc; display: flex; align-items: center; justify-content: center; overflow: hidden; color: #94a3b8; font-size: 34px; video, img { width: 100%; height: 100%; object-fit: cover; } }
    .btns { display: flex; flex-wrap: wrap; gap: 6px; margin-top: 8px; max-width: 240px; } input { display: none; } .err { color: #b91c1c; font-size: 12.5px; margin-top: 6px; max-width: 240px; }`],
  template: `
    <div class="pic">@if (photo) { <img [src]="photo" alt="Photo of the visitor" /> } @else if (live) { <video #video autoplay playsinline muted></video> } @else { <i class="bi bi-person-bounding-box"></i> }</div>
    <div class="btns">
      @if (live) { <button type="button" class="btn btn-sm btn-primary" (click)="snap()"><i class="bi bi-camera-fill"></i> Take the photo</button><button type="button" class="btn btn-sm btn-secondary" (click)="stop()">Cancel</button> }
      @else { <button type="button" class="btn btn-sm btn-outline-primary" (click)="start()"><i class="bi bi-camera"></i> {{ photo ? 'Again' : required ? 'Photo *' : 'Photo' }}</button>
        <button type="button" class="btn btn-sm btn-outline-secondary" (click)="file.click()"><i class="bi bi-upload"></i> From a file</button>
        @if (photo) { <button type="button" class="btn btn-sm btn-outline-secondary" (click)="set(null)" aria-label="Remove the photo"><i class="bi bi-trash"></i></button> } }
      <input #file type="file" accept="image/*" capture="environment" (change)="pick(file)" aria-label="Photo from a file" />
    </div>
    @if (error) { <div class="err" role="alert">{{ error }}</div> }`
})
export class GatePhotoComponent implements OnDestroy {
  @Input() required = false;
  @Output() changed = new EventEmitter<string | null>();
  @ViewChild('video') private set videoBox(v: ElementRef<HTMLVideoElement> | undefined) { this.video = v?.nativeElement; if (this.video && this.stream) this.video.srcObject = this.stream; }
  private video?: HTMLVideoElement;
  private stream: MediaStream | null = null;
  private gone = false;
  private cdr = inject(ChangeDetectorRef);
  photo: string | null = null;
  live = false;
  error = '';

  ngOnDestroy(): void { this.gone = true; this.stop(); }
  async start(): Promise<void> {
    this.error = '';
    try {
      const s = await navigator.mediaDevices.getUserMedia({ video: { width: { ideal: 1280 } } });
      if (this.gone) { s.getTracks().forEach(t => t.stop()); return; }   // the form was closed meanwhile
      this.stream = s; this.photo = null; this.live = true; this.changed.emit(null);
    } catch { this.error = 'The camera can\'t be used. Allow it in the browser, or choose a file.'; }
    this.cdr.markForCheck();
  }
  stop(): void { this.stream?.getTracks().forEach(t => t.stop()); this.stream = null; this.live = false; }
  snap(): void {
    if (!this.video?.videoWidth) return;   // the camera is still starting
    this.set(this.small(this.video, this.video.videoWidth, this.video.videoHeight));
    this.stop();
  }
  pick(input: HTMLInputElement): void {
    const f = input.files?.[0];
    input.value = '';
    if (!f) return;
    this.error = '';
    const url = URL.createObjectURL(f), img = new Image();
    img.onload = () => { URL.revokeObjectURL(url); this.set(this.small(img, img.naturalWidth, img.naturalHeight)); };
    img.onerror = () => { URL.revokeObjectURL(url); this.error = 'This file isn\'t a picture.'; this.cdr.markForCheck(); };
    img.src = url;
  }
  set(photo: string | null): void { this.photo = photo; this.changed.emit(photo); this.cdr.markForCheck(); }
  /** At most 800 pixels: enough to know a face, and quick to send. */
  private small(from: CanvasImageSource, w: number, h: number): string {
    const k = Math.min(1, 800 / Math.max(w, h)), c = document.createElement('canvas');
    c.width = Math.round(w * k); c.height = Math.round(h * k);
    c.getContext('2d')!.drawImage(from, 0, 0, c.width, c.height);
    return c.toDataURL('image/jpeg', 0.8);
  }
}
