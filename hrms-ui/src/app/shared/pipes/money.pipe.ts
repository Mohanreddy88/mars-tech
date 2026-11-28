import { Pipe, PipeTransform } from '@angular/core';
import { money } from '../../core/country';

/**
 * {{ amount | money }} → "RM 1,234.00" (Malaysia) or "₹1,234.00" (India); {{ amount | money:0 }} → no decimals.
 * The country is loaded before the app starts (app.config.ts), so the pipe can stay pure.
 */
@Pipe({ name: 'money', standalone: true })
export class MoneyPipe implements PipeTransform {
  transform(value: number | string | null | undefined, decimals = 2): string {
    return money(value, decimals);
  }
}
