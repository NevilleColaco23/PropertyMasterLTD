import { ChangeDetectorRef, Component, inject } from '@angular/core';
import { AbstractControl, FormBuilder, ReactiveFormsModule, ValidationErrors, Validators } from '@angular/forms';
import { HttpErrorResponse } from '@angular/common/http';
import { ActivatedRoute, Router } from '@angular/router';
import { MatButtonModule } from '@angular/material/button';
import { ErrorStateMatcher } from '@angular/material/core';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';

import { AuthService } from '../services/auth.service';
import { HelpButtonComponent } from '../../../shared/help-button/help-button.component';
import { RESET_PASSWORD_HELP } from '../../../shared/page-help/auth-help.content';

function samePassword(group: AbstractControl): ValidationErrors | null {
  const { password, confirm } = group.value;
  return !password || !confirm || password === confirm ? null : { mismatch: true };
}

/**
 * Forgot password, both halves. /forgot-password asks for the email address and sends a link; the link opens
 * /reset-password?userId=..&token=.., where the new password is chosen.
 */
@Component({
  selector: 'app-reset-password',
  standalone: true,
  imports: [HelpButtonComponent, ReactiveFormsModule, MatButtonModule, MatFormFieldModule, MatIconModule, MatInputModule],
  templateUrl: './reset-password.html',
  styleUrls: ['../auth-page.css', './reset-password.css']
})
export class ResetPasswordComponent {
  /** The text of the Help button. */
  readonly help = RESET_PASSWORD_HELP;

  private auth = inject(AuthService);
  private router = inject(Router);
  private fb = inject(FormBuilder);
  /** The app runs without zone.js change detection, so fields set after an API call need markForCheck to show. */
  private cdr = inject(ChangeDetectorRef);

  private query = inject(ActivatedRoute).snapshot.queryParamMap;
  private userId = Number(this.query.get('userId'));
  private token = this.query.get('token') ?? '';

  /** ask: type the email address. sent: the link is on its way. choose: type the new password. done: it is changed. */
  step: 'ask' | 'sent' | 'choose' | 'done' = this.userId > 0 && this.token ? 'choose' : 'ask';
  busy = false;
  error = '';
  message = '';
  hidePassword = true;

  /** The login page passes on the address that was typed there. */
  emailForm = this.fb.nonNullable.group({
    email: [String(history.state?.email ?? ''), [Validators.required, Validators.email]]
  });

  passwordForm = this.fb.nonNullable.group({
    password: ['', [Validators.required, Validators.minLength(8), Validators.pattern(/[0-9]/)]],
    confirm: ['', Validators.required]
  }, { validators: samePassword });

  /** The mismatch error sits on the form, not on this box, so the box needs telling when to show it. */
  readonly confirmMatcher: ErrorStateMatcher = {
    isErrorState: control => !!control?.touched && (control.invalid || this.passwordForm.hasError('mismatch'))
  };

  sendLink(): void {
    if (this.emailForm.invalid || this.busy) return;
    this.start();
    this.auth.forgotPassword(this.emailForm.getRawValue().email).subscribe({
      next: res => this.finish('sent', res.message),
      error: err => this.fail(err, 'Could not send the link. Please try again.')
    });
  }

  savePassword(): void {
    if (this.passwordForm.invalid || this.busy) return;
    this.start();
    this.auth.resetPassword(this.userId, this.token, this.passwordForm.getRawValue().password).subscribe({
      next: res => {
        this.passwordForm.reset();   // don't keep the password around
        this.finish('done', res.message);
      },
      error: err => this.fail(err, 'Could not change the password. Please try again.')
    });
  }

  /** Back to the first step, for a link that no longer works. */
  askAgain(): void {
    this.error = '';
    this.step = 'ask';
  }

  goToLogin(): void { this.router.navigateByUrl('/'); }

  private start(): void {
    this.busy = true;
    this.error = '';
  }

  private finish(step: 'sent' | 'done', message: string): void {
    this.busy = false;
    this.step = step;
    this.message = message;
    this.cdr.markForCheck();
  }

  private fail(err: HttpErrorResponse, fallback: string): void {
    this.busy = false;
    this.error = err.error?.message || fallback;
    this.cdr.markForCheck();
  }
}
