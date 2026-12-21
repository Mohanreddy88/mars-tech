import { Subject } from 'rxjs';

/** A file waiting in the preview window for the user to download it. */
export interface PreviewRequest { blob: Blob; fileName: string; }

/** Opened by {@link saveBlob}; the preview window (app root) shows the file with a Download button. */
export const filePreview$ = new Subject<PreviewRequest>();

/**
 * Every download in the app goes through here: the file opens in a preview window first (PDFs, pictures,
 * Excel and CSV sheets are shown), and is saved only when the user presses Download there.
 */
export function saveBlob(blob: Blob, fileName: string): void {
  filePreview$.next({ blob, fileName });
}

/** Saves the file straight away (the preview window's Download button). */
export function downloadNow(blob: Blob, fileName: string): void {
  const url = URL.createObjectURL(blob);
  const a = document.createElement('a');
  a.href = url;
  a.download = fileName;
  document.body.appendChild(a);
  a.click();
  a.remove();
  setTimeout(() => URL.revokeObjectURL(url), 1000);
}

/** The file name from a Content-Disposition header, else the fallback. */
export function fileNameFrom(disposition: string | null | undefined, fallback: string): string {
  if (!disposition) return fallback;
  const star = /filename\*=UTF-8''([^;]+)/i.exec(disposition);
  if (star) return decodeURIComponent(star[1].trim().replace(/"/g, ''));
  const plain = /filename="?([^";]+)"?/i.exec(disposition);
  return plain ? plain[1].trim() : fallback;
}
