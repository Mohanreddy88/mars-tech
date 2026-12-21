import { Component, Input, OnChanges, ChangeDetectionStrategy, ChangeDetectorRef, inject } from '@angular/core';
import { CommonModule } from '@angular/common';
import { Subscription } from 'rxjs';
import { SchoolExtrasService } from '../../../core/services/school-extras.service';
import { defaultAvatar } from '../../../core/avatar';

/**
 * Round profile photo of a child or parent (loaded with the login token), or the default picture
 * (boy / girl for a child, man / woman for a parent) when there is no photo. `version` is the record's
 * photoUpdatedAt (null = no photo); `gender` is the child's gender or the parent's relationship.
 */
@Component({
  selector: 'app-school-avatar',
  standalone: true,
  imports: [CommonModule],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <span class="avatar" [style.width.px]="size" [style.height.px]="size" [attr.title]="name">
      <img [src]="url ?? fallback" [alt]="name" />
    </span>`,
  styles: [`
    :host { display: inline-flex; flex-shrink: 0; }
    .avatar {
      border-radius: 50%; overflow: hidden; display: inline-flex; align-items: center; justify-content: center;
      background: #f1f5f9; user-select: none;
    }
    img { width: 100%; height: 100%; object-fit: cover; }
  `]
})
export class SchoolAvatarComponent implements OnChanges {
  private extras = inject(SchoolExtrasService);
  private cdr = inject(ChangeDetectorRef);
  private sub?: Subscription;

  @Input({ required: true }) kind: 'students' | 'parents' = 'students';
  @Input({ required: true }) id = 0;
  @Input() version: string | null | undefined = null;
  @Input() name = '';
  @Input() size = 36;
  /** Child: "Boy" / "Girl"; parent: "Father" / "Mother" (else the neutral picture). */
  @Input() gender: string | null | undefined = null;

  url: string | null = null;

  get fallback(): string { return defaultAvatar(this.kind === 'students' ? 'student' : 'parent', this.gender); }

  ngOnChanges(): void {
    this.sub?.unsubscribe();
    this.url = null;
    this.sub = this.extras.photo(this.kind, this.id, this.version).subscribe(u => { this.url = u; this.cdr.markForCheck(); });
  }
}
