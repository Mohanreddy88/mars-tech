import { Component, Input } from '@angular/core';
import { LibraryTable } from '../../../../core/services/library.service';
import { MoneyPipe } from '../../../../shared/pipes/money.pipe';

/** A report as the server made it; numbers are money. */
@Component({
  selector: 'app-library-table',
  standalone: true,
  imports: [MoneyPipe],
  styleUrls: ['../../school-shared.scss'],
  styles: [`.scroll { overflow-x: auto; } table { font-size: 14px; } tr.sum td { font-weight: 700; background: #f8fafc; }`],
  template: `
    @if (!t.rows.length) { <div class="table-card empty-state"><i class="bi bi-check2-circle"></i><h5>{{ t.empty }}</h5></div> }
    @else { <div class="table-card scroll"><table class="table align-middle mb-0"><thead><tr>@for (c of t.columns; track $index) { <th>{{ c }}</th> }</tr></thead>
      <tbody>@for (r of t.rows.slice(0, most); track $index) { <tr [class.sum]="t.total && $last">@for (v of r; track $index) { <td>{{ isNumber(v) ? (v | money) : (v ?? '') }}</td> }</tr> }</tbody></table></div>
      @if (t.rows.length > most) { <p class="cell-sub mt-2">The first {{ most }} of {{ t.rows.length }} are shown. PDF and Excel have all.</p> } }`
})
export class LibraryTableComponent {
  @Input({ required: true }) t!: LibraryTable;
  readonly most = 300;
  isNumber(v: unknown): v is number { return typeof v === 'number'; }
}
