import { Component, inject } from '@angular/core';
import { AbstractControl, FormBuilder, ValidationErrors, Validators } from '@angular/forms';
import { MatCardModule } from '@angular/material/card';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatButtonModule } from '@angular/material/button';
import { MatInputModule } from '@angular/material/input';
import { MatIconModule } from '@angular/material/icon';
import { MatDividerModule } from '@angular/material/divider';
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

function passwordMatchValidator(group: AbstractControl): ValidationErrors | null {
  const password = group.get('password')?.value;
  const confirm = group.get('confirmPassword')?.value;
  if (!password || !confirm) return null;
  return password === confirm ? null : { passwordMismatch: true };
}

@Component({
  selector: 'app-create-user',
  templateUrl: './create-user.html',
  styleUrls: ['./create-user.css'],
  standalone: true,
  imports: [MatCardModule, MatFormFieldModule, MatInputModule, ReactiveFormsModule, CommonModule,MatIconModule, MatButtonModule
    , MatDividerModule
  ],
})


export class CreateUserComponent {
private authService = inject(AuthService);
private router = inject(Router);
private errorHandling = inject(ErrorHandlingService);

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
  console.log('Going to login...');
    this.router.navigateByUrl('/').then(ok => console.log('navigateByUrl ok?', ok));
 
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
        // Say which properties the account was linked to (access is given when the account is created), and which
        // codes matched no property, so a mistyped code is noticed now rather than after activation
        const linked = res.body?.linkedProperties ?? [];
        const unknown = res.body?.unknownPropertyCodes ?? [];
        const lines = ['✅ Signup successful!', ''];
        if (linked.length) {
          lines.push(`Your account is linked to: ${linked.join(', ')}.`);
        }
        if (unknown.length) {
          lines.push(`These property codes were not found, so they were not linked: ${unknown.join(', ')}. ` +
            'Check the code with your property administrator; they can give you access later.');
        }
        if (!linked.length && !unknown.length) {
          lines.push('No property code was provided — you can be added to a property later by an administrator.');
        }
        lines.push('', 'Please check your email inbox for the activation link to activate your account.');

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
