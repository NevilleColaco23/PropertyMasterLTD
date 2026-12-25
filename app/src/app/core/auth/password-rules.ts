import { AbstractControl, FormGroup, ValidationErrors, Validators } from '@angular/forms';
import { ErrorStateMatcher } from '@angular/material/core';

/** What the API asks of a password (Identity/Startup.cs). */
export const newPasswordValidators = [Validators.required, Validators.minLength(8), Validators.pattern(/[0-9]/)];

/** For a form with a `password` and a `confirm` box. */
export function samePassword(group: AbstractControl): ValidationErrors | null {
  const { password, confirm } = group.value;
  return !password || !confirm || password === confirm ? null : { mismatch: true };
}

/** The mismatch error sits on the form, not on the confirm box, so the box needs telling when to show it. */
export const confirmPasswordMatcher = (form: () => FormGroup): ErrorStateMatcher => ({
  isErrorState: control => !!control?.touched && (control.invalid || form().hasError('mismatch'))
});
