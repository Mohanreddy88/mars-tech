import { Component, EventEmitter, Input, Output, inject } from '@angular/core';
import { map } from 'rxjs';
import { BookImportPreview, LibraryOverview, LibraryService } from '../../../../core/services/library.service';
import { SheetImportComponent, SheetKind } from '../sheet-import.component';

/** The school's old register from Excel. */
@Component({
  selector: 'app-book-import',
  standalone: true,
  imports: [SheetImportComponent],
  template: `<app-sheet-import [kind]="kind" [branches]="o.branches" (closed)="closed.emit($event)" />`
})
export class BookImportComponent {
  @Input({ required: true }) o!: LibraryOverview;
  @Output() closed = new EventEmitter<boolean>();
  private api = inject(LibraryService);
  readonly kind: SheetKind<BookImportPreview> = {
    title: 'Import books from Excel', intro: 'Your own register can be used as it is, with any headings.', templateName: 'Library-books.xlsx', first: 'First books',
    count: p => `${p.copies} books`, name: r => r.title,
    shown: [{ head: 'Number', text: r => r.number || 'next free' }, { head: 'Title', text: r => r.title }, { head: 'Author', text: r => r.author }, { head: 'Copies', text: r => r.copies }],
    template: () => this.api.importTemplate(),
    preview: (file, columns) => this.api.importPreview(file, columns),
    run: (file, columns, branchId) => this.api.import(file, columns, branchId).pipe(map(r => `${r.copies} books (${r.titles} titles) are added${r.leftOut ? `, ${r.leftOut} rows left out` : ''}.`))
  };
}
