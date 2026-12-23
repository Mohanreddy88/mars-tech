import { Directive, HostListener } from '@angular/core';

/** Number boxes (cheque, Aadhaar, PEN, PIN…): a typed letter doesn't appear. Pasted text is cleaned by the form itself. */
@Directive({ selector: 'input[appDigitsOnly]', standalone: true })
export class DigitsOnlyDirective {
  @HostListener('beforeinput', ['$event'])
  onBeforeInput(e: InputEvent): void {
    if (e.inputType === 'insertText' && e.data && /\D/.test(e.data)) e.preventDefault();
  }
}
