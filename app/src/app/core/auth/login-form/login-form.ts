import { ChangeDetectorRef, Component, inject } from '@angular/core';
import { FormBuilder, Validators } from '@angular/forms';
import { ReactiveFormsModule } from '@angular/forms';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon'; // For search icon
import { MatInputModule } from '@angular/material/input';
import { MatButtonModule } from '@angular/material/button';
import { Router } from '@angular/router';
import { timer } from 'rxjs';
import { finalize } from 'rxjs/operators';

import { needsCode } from '../model/login-data';
import { AuthService } from '../services/auth.service'; //Tip: this services is injected based on classic method - constructor injection
import { LoaderService } from '../../../core/auth/services/loader-service.service'; //Tip: this services is injected using inject() function (popular in standalone) (NEW)
import { LOG_LOGIN_SUCCESS } from '../../../common/Constants/Constants';
import { LoggingService } from '../../system/service/logging.service';
import { AppVersionComponent } from '../../system/app-version/app-version';
import { environment } from '../../../environments/environment';



enum LocalLoginState {
  None,
  Waiting,
  Success,
  ErrorWrongData,
  ErrorOther,
  ErrorGuest
}

@Component({
  selector: 'app-login-form',
  standalone: true,
  imports: [ReactiveFormsModule, MatFormFieldModule, MatIconModule, MatInputModule, MatButtonModule, AppVersionComponent],
  templateUrl: './login-form.html',
  styleUrls: ['../auth-page.css', './login-form.css']
})

export class LoginFormComponent  {
  /** The app runs without zone.js change detection, so fields set after an API call need markForCheck to show. */
  private cdr = inject(ChangeDetectorRef);

  hidePassword = true;
  /** Why the last login failed, shown above the form. */
  loginError = '';

  // Declare loginForm but initialize in constructor or after constructor
  loginForm;

  /** Set once the password was right and a two-step code is needed: the page then shows the code step. */
  ticket: string | null = null;
  /** The user types a recovery code instead of a code of the app. */
  useRecoveryCode = false;
  codeForm;

  localLoginState = LocalLoginState.None;
  get localLoginStates() { return LocalLoginState; }
  private loaderService = inject(LoaderService);

  constructor(private as: AuthService, private fb: FormBuilder,private router: Router,private loggingService: LoggingService) {

    this.loginForm = this.fb.group({
      email: [environment.testData?.login.email || '', [Validators.required, Validators.email]],
      password: [environment.testData?.login.password || '', Validators.required]
    });
    this.codeForm = this.fb.nonNullable.group({ code: ['', Validators.required] });
  }

  onSubmit() {
    if (this.loginForm.valid) {
    this.loaderService.show();

    this.loginError = '';
    const loginData = this.loginForm.value;
      
    this.localLoginState = LocalLoginState.Waiting;
    this.loginForm.disable();
    const email = loginData.email ?? '';
    const password = loginData.password ?? '';
    
     this.as.authenticate(email, password).pipe(
          finalize(() => this.loaderService.hide()) // Use finalize to ensure hide() is called whether the request succeeds or fails
        ).subscribe(
      res => {
        if (needsCode(res.body)) {
          this.ticket = res.body.ticket;
          this.localLoginState = LocalLoginState.None;
          this.loginForm.enable();
          this.cdr.markForCheck();
          return;
        }
        this.loggedIn(email);
        this.loginForm.enable();
      },
      err => {
        this.loginForm.enable();

        if (err.status == 401) {
          // An account that is not activated yet says so; anything else is a wrong email or password
          this.loginError = err.error?.message?.includes('activate') ? err.error.message : 'Wrong email or password.';
          this.localLoginState = LocalLoginState.ErrorWrongData;
        } else {
          // With a message: deactivated in User Account Master, locked for a few minutes, or too many requests
          this.loginError = err.error?.message || 'Could not log in. Please try again.';
          this.localLoginState = LocalLoginState.ErrorOther;
        }
        this.cdr.markForCheck();
      });
    }
  }

  private loggedIn(email: string): void {
    this.localLoginState = LocalLoginState.Success;
    this.loggingService.logPageNavigation(`loginSuccess`, LOG_LOGIN_SUCCESS, `User logged in successfully with email: ${email}`);

    // Check if there's a redirect URL from auth guard
    const redirectUrl = sessionStorage.getItem('redirect_after_login');
    if (redirectUrl) {
      sessionStorage.removeItem('redirect_after_login');
      this.router.navigate([redirectUrl]);
    } else {
      // Default navigation to property selector. auto=1: if the user ticked "Remember my choice", it opens their
      // remembered properties straight away instead of showing the list
      this.router.navigate(['/propertySelector'], { queryParams: { auto: 1 } }).then(navigated => {});
    }

    timer(5000).subscribe(() => this.localLoginState = LocalLoginState.None); // In case user logs out without navigating elsewhere; the 'success' would still be visible.
  }

  /** The second step of a login with two-step login on. */
  submitCode(): void {
    if (!this.ticket || this.codeForm.invalid || this.localLoginState === LocalLoginState.Waiting) return;
    this.loginError = '';
    this.localLoginState = LocalLoginState.Waiting;
    this.loaderService.show();

    this.as.authenticateWithCode(this.ticket, this.codeForm.getRawValue().code.trim())
      .pipe(finalize(() => this.loaderService.hide()))
      .subscribe({
        next: () => this.loggedIn(this.loginForm.value.email ?? ''),
        error: err => {
          this.localLoginState = LocalLoginState.ErrorOther;
          this.codeForm.reset();
          // Too late, or locked: the password is needed again
          if (err.error?.startAgain || err.status === 403) this.backToPassword();
          this.loginError = err.error?.message || 'Could not log in. Please try again.';
          this.cdr.markForCheck();
        }
      });
  }

  switchCodeKind(): void {
    this.useRecoveryCode = !this.useRecoveryCode;
    this.loginError = '';
    this.codeForm.reset();
  }

  backToPassword(): void {
    this.ticket = null;
    this.useRecoveryCode = false;
    this.loginError = '';
    this.codeForm.reset();
    this.loginForm.controls.password.reset();
  }

  goToCreateUser() {
    this.router.navigate(['/create-user']);
  }

  /** Passes on the typed address (not in the URL), so it doesn't have to be typed again. */
  goToForgotPassword() {
    this.router.navigate(['/forgot-password'], { state: { email: this.loginForm.value.email ?? '' } });
  }

  onGuestLogin() {
    this.loaderService.show();
    this.localLoginState = LocalLoginState.Waiting;

    this.as.guestLogin().pipe(
      finalize(() => this.loaderService.hide())
    ).subscribe({
      next: _ => {
        this.localLoginState = LocalLoginState.Success;
        this.router.navigate(['/propertySelector']);
      },
      error: err => {
        this.localLoginState = LocalLoginState.ErrorGuest;
        this.cdr.markForCheck();
        console.error('Guest login failed', err);
        // Auto-clear the error after 6 s so the user can retry
        timer(6000).subscribe(() => {
          if (this.localLoginState === LocalLoginState.ErrorGuest)
            this.localLoginState = LocalLoginState.None;
          this.cdr.markForCheck();
        });
      }
    });
  }
}
