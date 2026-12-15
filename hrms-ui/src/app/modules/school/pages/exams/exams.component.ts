import { Component, OnInit, DestroyRef, inject } from '@angular/core';
import { CommonModule, Location } from '@angular/common';
import { ActivatedRoute, Router } from '@angular/router';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { ExamsSetupComponent } from '../exams-setup/exams-setup.component';
import { ExamMarksComponent } from '../exam-marks/exam-marks.component';

type Tab = 'setup' | 'marks';

/**
 * Exams (India, admin): one page with tabs — Exams & Subjects (subjects, exams, grade scale) and
 * Marks & Results (enter marks, class results, progress cards). Class teachers still open
 * Marks & Results on its own (/school/marks). Tab in the address: ?tab=setup|marks.
 */
@Component({
  selector: 'app-exams',
  standalone: true,
  imports: [CommonModule, ExamsSetupComponent, ExamMarksComponent],
  templateUrl: './exams.component.html',
  styleUrls: ['../../school-shared.scss', './exams.component.scss']
})
export class ExamsComponent implements OnInit {
  private route = inject(ActivatedRoute);
  private router = inject(Router);
  private location = inject(Location);
  private destroyRef = inject(DestroyRef);

  tab: Tab = 'setup';

  ngOnInit(): void {
    // Links inside the tabs (e.g. "Exams & Subjects" from an empty marks page) only change ?tab=
    this.route.queryParamMap.pipe(takeUntilDestroyed(this.destroyRef)).subscribe(q => {
      this.tab = q.get('tab') === 'marks' ? 'marks' : 'setup';
    });
  }

  setTab(t: Tab): void {
    this.tab = t;
    this.location.replaceState(this.router.url.split('?')[0], `tab=${t}`);
  }
}
