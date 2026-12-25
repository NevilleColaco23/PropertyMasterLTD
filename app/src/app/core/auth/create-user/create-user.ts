import { ChangeDetectorRef, Component, inject } from '@angular/core';
import { AbstractControl, FormBuilder, ValidationErrors, Validators } from '@angular/forms';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatButtonModule } from '@angular/material/button';
import { MatInputModule } from '@angular/material/input';
import { MatIconModule } from '@angular/material/icon';
import { ErrorStateMatcher } from '@angular/material/core';
import { ReactiveFormsModule } from '@angular/forms';
import { CommonModule } from '@angular/common';
import { Router } from '@angular/router';
import { AuthService } from '../services/auth.service';
import { map } from 'rxjs/internal/operators/map';
import { Observable } from 'rxjs/internal/Observable';
import { catchError } from 'rxjs/internal/operators/catchError';
import { environment } from '../../../environments/environment';
import { HttpClient } from '@angular/common/http';
import { ErrorHandlingService } from '../../system/service/error-handling-service.service';
import { HelpButtonComponent } from '../../../shared/help-button/help-button.component';
import { CREATE_USER_HELP } from '../../../shared/page-help/auth-help.content';

function passwordMatchValidator(group: AbstractControl): ValidationErrors | null {
  const password = group.get('password')?.value;
  const confirm = group.get('confirmPassword')?.value;
  if (!password || !confirm) return null;
  return password === confirm ? null : { passwordMismatch: true };
}

@Component({
  selector: 'app-create-user',
  templateUrl: './create-user.html',
  styleUrls: ['../auth-page.css', './create-user.css'],
  standalone: true,
  imports: [HelpButtonComponent, MatFormFieldModule, MatInputModule, ReactiveFormsModule, CommonModule, MatIconModule, MatButtonModule],
})


export class CreateUserComponent {
private authService = inject(AuthService);
private router = inject(Router);
private errorHandling = inject(ErrorHandlingService);

  /** The text of the Help button. */
  readonly help = CREATE_USER_HELP;

  /** The mismatch error sits on the form, not on this box, so the box needs telling when to show it. */
  readonly confirmMatcher: ErrorStateMatcher = {
    isErrorState: control => !!control?.touched && (control.invalid || this.form.hasError('passwordMismatch'))
  };

  /** The app runs without zone.js change detection, so fields set after an API call need markForCheck to show. */
  private cdr = inject(ChangeDetectorRef);

  submitting = false;
  /** Why the sign-up failed, shown above the form. */
  error = '';
  /**
   * Set once the sign-up went through; the page then shows what happens next instead of the form. The API answers
   * the same way when the address already has an account (its owner is told by email), so the wording on the page
   * must be true in both cases.
   */
  done: { email: string; linked: string[]; unknown: string[] } | null = null;

  hidePassword = true;
  hideConfirmPassword = true;
  private fb = inject(FormBuilder);
  private pathAPI: string = environment.apiUrl;

  form = this.fb.group(
    {
      username: [environment.testData?.signup.username || '', [Validators.required, Validators.minLength(3), Validators.maxLength(30)]],
      email: [environment.testData?.signup.email || '', [Validators.required, Validators.email]],
      password: [environment.testData?.signup.password || '', [Validators.required, Validators.minLength(8)]],
      confirmPassword: [environment.testData?.signup.confirmPassword || '', [Validators.required]],
      phone: [environment.testData?.signup.phone || '', [Validators.required, Validators.pattern(/^\+?[0-9\s\-()]{7,20}$/)]],
      propertyCode: [environment.testData?.signup.propertyCode || ''],
    }, 
    { validators: passwordMatchValidator }
  );

  constructor(private http: HttpClient) {}

  goToLogin() {
    this.router.navigateByUrl('/');
 
  }

  get f() {
    return this.form.controls;
  }

  submit() {
    if (this.form.invalid) {
      this.form.markAllAsTouched();
      return;
    }

    const signUpPayload = {
      username: this.f.username.value!,
      email: this.f.email.value!,
      password: this.f.password.value!,
      phone: this.f.phone.value!,
      propertyCode: this.f.propertyCode.value || ''  // ✅ Include property code (empty string if not provided)
    };

    this.error = '';
    this.submitting = true;
    this.authService.signUp(signUpPayload).subscribe({
      next: res => {
        this.submitting = false;
        this.done = {
          email: signUpPayload.email,
          linked: res.body?.linkedProperties ?? [],
          unknown: res.body?.unknownPropertyCodes ?? []
        };
        this.form.reset();   // don't keep the password around
        this.cdr.markForCheck();
        window.scrollTo(0, 0);
      },
      error: err => {
        console.error('SignUp failed:', err);
        this.submitting = false;
        // The API answers with plain text or with a message
        const reason = typeof err.error === 'string' ? err.error : err.error?.message;
        this.error = reason || 'Could not create the account. Please try again.';
        this.cdr.markForCheck();
        window.scrollTo(0, 0);
      },
    });
  }

 
}
