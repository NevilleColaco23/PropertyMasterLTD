import { Component, inject } from '@angular/core';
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

    this.authService.signUp(signUpPayload).subscribe({
      next: res => {
        // Access to a property waits until a system admin approves it. Say which property codes were recognised and which matched no property, so a mistyped code is noticed
        // now rather than after activation. The API answers the same way when the address already has an account
        // (the owner is told by email instead), so the wording must be true in both cases.
        const linked = res.body?.linkedProperties ?? [];
        const unknown = res.body?.unknownPropertyCodes ?? [];
        const lines = ['✅ Thanks for signing up!', ''];
        if (linked.length) {
          lines.push(`Property codes recognised: ${linked.join(', ')}. ` +
            'Access is waiting for approval by an administrator; you will see the property after they approve it.');
        }
        if (unknown.length) {
          lines.push(`These property codes were not found, so they were not linked: ${unknown.join(', ')}. ` +
            'Check the code with your property administrator; they can give you access later.');
        }
        if (!linked.length && !unknown.length) {
          lines.push('No property code was provided — you can be added to a property later by an administrator.');
        }
        lines.push('', 'Please check your email inbox: the email we sent tells you how to sign in.');

        alert(lines.join('\n'));

        // Navigate to login page after user closes the alert
        this.router.navigateByUrl('/', { replaceUrl: true });
      },
      error: err => {
        console.error('SignUp failed:', err);

        // Show error message
        const errorMessage = err.error?.message || err.error || 'Signup failed. Please try again.';
        alert('❌ Signup failed:\n\n' + errorMessage);
      },
    });
  }

 
}
