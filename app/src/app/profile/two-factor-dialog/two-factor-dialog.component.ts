import { ChangeDetectorRef, Component, inject } from '@angular/core';
import { HttpErrorResponse } from '@angular/common/http';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MAT_DIALOG_DATA, MatDialogModule, MatDialogRef } from '@angular/material/dialog';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { Observable } from 'rxjs';

import { TwoFactorService, TwoFactorSetup } from '../../core/auth/services/two-factor.service';
import { QrPicture, qrPicture } from './qr-picture';

export type TwoFactorAction = 'enable' | 'codes' | 'disable';

/**
 * Switches the user's two-step login on (password, QR code, first code, recovery codes), makes new recovery codes, or
 * switches it off. Closes with a message once something changed.
 */
@Component({
  selector: 'app-two-factor-dialog',
  standalone: true,
  imports: [ReactiveFormsModule, MatButtonModule, MatDialogModule, MatFormFieldModule, MatIconModule, MatInputModule],
  templateUrl: './two-factor-dialog.component.html',
  styleUrls: ['../profile-settings-dialog/profile-settings-dialog.component.css', './two-factor-dialog.component.css']
})
export class TwoFactorDialogComponent {
  private api = inject(TwoFactorService);
  private fb = inject(FormBuilder);
  private cdr = inject(ChangeDetectorRef);
  private dialogRef = inject<MatDialogRef<TwoFactorDialogComponent, string>>(MatDialogRef);
  readonly action = inject<TwoFactorAction>(MAT_DIALOG_DATA);

  step: 'password' | 'scan' | 'recovery' = 'password';
  busy = false;
  error = '';
  hidePassword = true;
  copied = false;

  /** The key and its QR code, only while they are on the screen. */
  setup: TwoFactorSetup | null = null;
  qr: QrPicture | null = null;
  recoveryCodes: string[] = [];

  form = this.fb.nonNullable.group({ password: ['', Validators.required], code: ['', Validators.required] });

  readonly title = { enable: 'Switch on two-step login', codes: 'New recovery codes', disable: 'Switch off two-step login' }[this.action];

  get needsPassword(): boolean { return this.step === 'password'; }
  get needsCode(): boolean { return this.step === 'scan' || (this.step === 'password' && this.action !== 'enable'); }

  /** The key in groups of four, which is easier to type over. */
  get keyText(): string { return this.setup?.key.match(/.{1,4}/g)?.join(' ') ?? ''; }

  cancel(): void {
    this.dialogRef.close();
  }

  next(): void {
    if (this.busy) return;
    const { password, code } = this.form.controls;
    if ((this.needsPassword && password.invalid) || (this.needsCode && code.invalid)) {
      this.form.markAllAsTouched();
      return;
    }

    if (this.step === 'scan') {
      this.send(this.api.enable(code.value), r => this.showRecoveryCodes(r.recoveryCodes));
    } else if (this.action === 'enable') {
      this.send(this.api.setup(password.value), setup => {
        this.setup = setup;
        this.qr = qrPicture(setup.uri);
        this.step = 'scan';
        this.form.reset();
      });
    } else if (this.action === 'codes') {
      this.send(this.api.newRecoveryCodes(password.value, code.value), r => this.showRecoveryCodes(r.recoveryCodes));
    } else {
      this.send(this.api.disable(password.value, code.value), r => this.dialogRef.close(r.message));
    }
  }

  private send<T>(call: Observable<T>, done: (answer: T) => void): void {
    this.busy = true;
    this.error = '';
    call.subscribe({
      next: answer => {
        this.busy = false;
        done(answer);
        this.cdr.markForCheck();
      },
      error: (err: HttpErrorResponse) => {
        this.busy = false;
        this.error = err.error?.message || 'Something went wrong. Please try again.';
        this.form.controls.code.reset();
        this.cdr.markForCheck();
      }
    });
  }

  private showRecoveryCodes(codes: string[]): void {
    this.recoveryCodes = codes;
    this.setup = this.qr = null;
    this.form.reset();
    this.step = 'recovery';
    // They can't be shown again, so a click beside the dialog must not close it
    this.dialogRef.disableClose = true;
  }

  copy(): void {
    navigator.clipboard.writeText(this.recoveryCodes.join('\n')).then(
      () => { this.copied = true; this.cdr.markForCheck(); },
      () => { this.error = 'Could not copy the codes. Please write them down or download them.'; this.cdr.markForCheck(); });
  }

  download(): void {
    const text = `Property Master recovery codes\r\nEach code works once. Keep them safe, not on your phone.\r\n\r\n${this.recoveryCodes.join('\r\n')}\r\n`;
    const url = URL.createObjectURL(new Blob([text], { type: 'text/plain' }));
    const link = document.createElement('a');
    link.href = url;
    link.download = 'property-master-recovery-codes.txt';
    link.click();
    URL.revokeObjectURL(url);
  }

  finish(): void {
    this.dialogRef.close(this.action === 'enable' ? 'Two-step login is on.' : 'Your new recovery codes are ready. The old ones no longer work.');
  }
}
