import { ChangeDetectorRef, Component, OnInit, inject } from '@angular/core';
import { LibraryService, ReaderBooks } from '../../../../core/services/library.service';
import { SchoolService } from '../../../../core/services/school.service';
import { LibraryClassComponent } from '../../components/library/library-class.component';
import { ReaderBooksComponent } from '../../components/library/reader-books.component';

/** Staff: the library books they have themselves, and for class teachers their class's books. */
@Component({
  selector: 'app-library-books-page',
  standalone: true,
  imports: [LibraryClassComponent, ReaderBooksComponent],
  styleUrls: ['../../school-shared.scss'],
  styles: [`h4 { font-size: 16px; font-weight: 700; margin: 26px 0 12px; }`],
  template: `
    <div class="school-page">
      <div class="page-header"><div><h3>Library books</h3><p>{{ classes.length ? 'The books you have, and your class\\'s books.' : 'The books you have and when to return them.' }}</p></div></div>
      @if (error) { <div class="alert alert-danger">{{ error }}</div> }
      @else if (!books) { <div class="text-center py-5"><div class="spinner-border text-primary"></div></div> }
      @else {
        <app-reader-books [books]="books" none="You have no library books at the moment." />
        @if (classes.length) { <h4>{{ classes.length === 1 ? 'Class ' + classes[0].name : 'My classes' }}</h4><app-library-class [classes]="classes" [readOnly]="true" /> }
      }
    </div>`
})
export class LibraryBooksPageComponent implements OnInit {
  private api = inject(LibraryService);
  private school = inject(SchoolService);
  private cdr = inject(ChangeDetectorRef);
  books: ReaderBooks | null = null;
  classes: { id: number; name: string }[] = [];
  error = '';
  ngOnInit(): void {
    this.school.loadMe().subscribe(me => { this.classes = me?.isTeacher && !me.isAdmin ? me.classes : []; this.cdr.markForCheck(); });
    this.api.mine().subscribe({ next: b => { this.books = b; this.cdr.markForCheck(); }, error: err => { this.error = err?.error?.message ?? 'Could not load your books.'; this.cdr.markForCheck(); } });
  }
}
