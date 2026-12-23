import { Component, Input } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { MoneyPipe } from '../../../../shared/pipes/money.pipe';
import { FeePlanState } from './fee-plan';

/** The boxes for a child's yearly fees and what the parents pay, term by term (India). State and saving: FeePlanState. */
@Component({
  selector: 'app-fee-plan-form',
  standalone: true,
  imports: [CommonModule, FormsModule, MoneyPipe],
  templateUrl: './fee-plan-form.component.html',
  styleUrls: ['../../school-shared.scss', './fee-plan-form.component.scss']
})
export class FeePlanFormComponent {
  @Input({ required: true }) fees!: FeePlanState;
}
