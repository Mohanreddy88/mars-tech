import { ChangeDetectorRef, Component, OnInit, inject } from '@angular/core';
import { Location } from '@angular/common';
import { ActivatedRoute } from '@angular/router';
import { toSignal } from '@angular/core/rxjs-interop';
import { BranchService } from '../../../../core/services/branch.service';
import { CertificateType } from '../../../../core/services/certificates.service';
import { CertificateIssueComponent } from '../../components/certificates/certificate-issue.component';
import { CertificateKindsComponent } from '../../components/certificates/certificate-kinds.component';
import { CertificateListComponent } from '../../components/certificates/certificate-list.component';

const TABS = ['issued', 'issue', 'types'] as const;
type Tab = typeof TABS[number];

/**
 * School → Certificates (India, admins): the certificates given in an academic year, and giving one
 * to a student or to many. `?tab=issue&ids=1,2` comes from the Students list,
 * `?tab=issue&student=1` from a student's page.
 */
@Component({
  selector: 'app-certificates',
  standalone: true,
  imports: [CertificateIssueComponent, CertificateKindsComponent, CertificateListComponent],
  styleUrls: ['../../school-shared.scss'],
  styles: [`.reg-tabs { display: flex; flex-wrap: wrap; button { border: 0; background: none; cursor: pointer; white-space: nowrap; } }`],
  template: `
    <div class="school-page">
      <div class="page-header"><div><h3>Certificates</h3><p>TC, bonafide, conduct, fee paid, date of birth and your own.</p></div></div>
      <div class="reg-tabs" role="tablist">
        <button type="button" role="tab" [attr.aria-selected]="tab === 'issued'" [class.active]="tab === 'issued'" (click)="go('issued')">Issued certificates</button>
        <button type="button" role="tab" [attr.aria-selected]="tab === 'issue'" [class.active]="tab === 'issue'" (click)="go('issue')">Issue a certificate</button>
        @if (!branch()?.isBranchAdmin) { <button type="button" role="tab" [attr.aria-selected]="tab === 'types'" [class.active]="tab === 'types'" (click)="go('types')">Types and numbers</button> }
      </div>
      @if (tab === 'issued') { <app-certificate-list (issue)="go('issue')" /> }
      @else if (tab === 'types') { <app-certificate-kinds /> }
      @else { <app-certificate-issue [type]="type" [ids]="ids" [studentId]="studentId" /> }
    </div>`
})
export class CertificatesComponent implements OnInit {
  private route = inject(ActivatedRoute);
  private location = inject(Location);
  private cdr = inject(ChangeDetectorRef);

  readonly branch = toSignal(inject(BranchService).info$);

  tab: Tab = 'issued';
  type: CertificateType = 'Bonafide';
  ids: number[] = [];
  studentId: number | null = null;

  ngOnInit(): void {
    this.route.queryParamMap.subscribe(q => {
      this.tab = TABS.find(t => t === q.get('tab')) ?? 'issued';
      this.type = q.get('type') || 'Bonafide';
      this.ids = (q.get('ids') ?? '').split(',').map(Number).filter(n => n > 0);
      this.studentId = +(q.get('student') ?? 0) || null;
      this.cdr.markForCheck();
    });
  }

  go(tab: Tab): void {
    this.tab = tab;
    this.ids = [];
    this.studentId = null;
    this.location.replaceState('/school/certificates', `tab=${tab}`);
  }
}
