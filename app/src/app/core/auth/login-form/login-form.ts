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

import { AuthService } from '../services/auth.service'; //Tip: this services is injected based on classic method - constructor injection
import { LoaderService } from '../../../core/auth/services/loader-service.service'; //Tip: this services is injected using inject() function (popular in standalone) (NEW)
import { LOG_LOGIN_SUCCESS } from '../../../common/Constants/Constants';
import { LoggingService } from '../../system/service/logging.service';
import { AppVersionComponent } from '../../system/app-version/app-version';
import { environment } from '../../../environments/environment';
import { HelpButtonComponent } from '../../../shared/help-button/help-button.component';
import { LOGIN_HELP } from '../../../shared/page-help/auth-help.content';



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
  imports: [HelpButtonComponent, ReactiveFormsModule, MatFormFieldModule, MatIconModule, MatInputModule, MatButtonModule, AppVersionComponent],
  templateUrl: './login-form.html',
  styleUrls: ['../auth-page.css', './login-form.css']
})

export class LoginFormComponent  {
  /** The text of the Help button. */
  readonly help = LOGIN_HELP;
  /** The app runs without zone.js change detection, so fields set after an API call need markForCheck to show. */
  private cdr = inject(ChangeDetectorRef);

  hidePassword = true;
  /** Why the last login failed, shown above the form. */
  loginError = '';

  // Declare loginForm but initialize in constructor or after constructor
  loginForm;

  localLoginState = LocalLoginState.None;
  get localLoginStates() { return LocalLoginState; }
  private loaderService = inject(LoaderService);

  constructor(private as: AuthService, private fb: FormBuilder,private router: Router,private loggingService: LoggingService) {

    this.loginForm = this.fb.group({
      email: [environment.testData?.login.email || '', [Validators.required, Validators.email]],
      password: [environment.testData?.login.password || '', Validators.required]
    });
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
      _ => {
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

  goToCreateUser() {
    this.router.navigate(['/create-user']);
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
