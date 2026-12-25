import { ChangeDetectorRef, Component, inject } from '@angular/core';
import { HttpErrorResponse } from '@angular/common/http';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatDialogModule, MatDialogRef } from '@angular/material/dialog';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';

import { confirmPasswordMatcher, newPasswordValidators, samePassword } from '../../core/auth/password-rules';
import { AuthService } from '../../core/auth/services/auth.service';

/** Changes the user's own password. Closes with the API's message once it is changed: the user must then log in again. */
@Component({
  selector: 'app-change-password-dialog',
  standalone: true,
  imports: [ReactiveFormsModule, MatButtonModule, MatDialogModule, MatFormFieldModule, MatIconModule, MatInputModule],
  templateUrl: './change-password-dialog.component.html',
  styleUrls: ['../profile-settings-dialog/profile-settings-dialog.component.css', './change-password-dialog.component.css']
})
export class ChangePasswordDialogComponent {
  private auth = inject(AuthService);
  private fb = inject(FormBuilder);
  private cdr = inject(ChangeDetectorRef);
  private dialogRef = inject<MatDialogRef<ChangePasswordDialogComponent, string>>(MatDialogRef);

  busy = false;
  error = '';
  hidePasswords = true;

  form = this.fb.nonNullable.group({
    current: ['', Validators.required],
    password: ['', newPasswordValidators],
    confirm: ['', Validators.required]
  }, { validators: samePassword });

  readonly confirmMatcher = confirmPasswordMatcher(() => this.form);

  cancel(): void {
    this.dialogRef.close();
  }

  save(): void {
    if (this.busy) return;
    if (this.form.invalid) {
      this.form.markAllAsTouched();
      return;
    }
    this.busy = true;
    this.error = '';
    const { current, password } = this.form.getRawValue();
    this.auth.changePassword(current, password).subscribe({
      next: res => this.dialogRef.close(res.message),
      error: (err: HttpErrorResponse) => {
        this.busy = false;
        this.error = err.error?.message || 'Could not change the password. Please try again.';
        this.cdr.markForCheck();
      }
    });
  }
}
