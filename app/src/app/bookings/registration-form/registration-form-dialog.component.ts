import { Component, OnInit, inject, signal } from '@angular/core';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { MAT_DIALOG_DATA, MatDialogModule, MatDialogRef } from '@angular/material/dialog';
import { MatButtonModule } from '@angular/material/button';
import { MatIconModule } from '@angular/material/icon';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { UserPropertyAccessService } from '../../property/services/user-property-access.service';
import { RegistrationForm, RegistrationGuest, printRegistrationForm } from './registration-form-pdf';

/** Shown next to every "Print registration form" button. */
export const REGISTRATION_FORM_HINT = 'Required for guests who are not German nationals';

export interface RegistrationFormDialogData {
  propertyId: number;
  guest: RegistrationGuest;
}

/** Asks who travels with the guest, then prints the German registration form. The answers are only printed, never saved. */
@Component({
  selector: 'app-registration-form-dialog',
  standalone: true,
  imports: [ReactiveFormsModule, MatDialogModule, MatButtonModule, MatIconModule, MatFormFieldModule, MatInputModule],
  template: `
    <h2 mat-dialog-title>Print registration form</h2>
    <mat-dialog-content>
      <p class="hint">{{ hint }}. Anything left empty is printed as an empty line to fill in by hand.</p>
      <form [formGroup]="form" (ngSubmit)="print()" id="registrationForm">
        <mat-form-field appearance="outline"><mat-label>Number of foreign companions</mat-label>
          <input matInput formControlName="count" type="number" min="0" max="99" step="1" />
          @if (form.controls.count.invalid) { <mat-error>Enter a whole number from 0 to 99</mat-error> }</mat-form-field>
        @if (form.controls.count.value !== 0) {
          <mat-form-field appearance="outline"><mat-label>Their nationalities</mat-label>
            <input matInput formControlName="nationalities" maxlength="200" placeholder="e.g. French, Indian" autocomplete="off" /></mat-form-field>
        }
      </form>
      <p class="hint">The companions' details are only printed, not saved.</p>
      @if (nameMissing()) { <p class="notice">The property name could not be loaded, so its line will be empty.</p> }
      @if (error()) { <p class="notice error" role="alert">{{ error() }}</p> }
    </mat-dialog-content>
    <mat-dialog-actions align="end">
      <button mat-button type="button" (click)="ref.close()">Cancel</button>
      <button mat-flat-button color="primary" type="submit" form="registrationForm" [disabled]="busy() || propertyName() === null">
        <mat-icon>print</mat-icon> {{ busy() ? 'Preparing...' : 'Print' }}
      </button>
    </mat-dialog-actions>
  `,
  styles: [`
    form { display: flex; flex-direction: column; margin-top: 12px; }
    .hint { margin: 0; font-size: 13px; color: #667085; }
    .notice { margin: 10px 0 0; padding: 8px 12px; border-radius: 8px; font-size: 13px; background: #fffaeb; color: #93370d; }
    .notice.error { background: #fef3f2; color: #b42318; }
  `]
})
export class RegistrationFormDialogComponent implements OnInit {
  readonly hint = REGISTRATION_FORM_HINT;
  readonly ref = inject<MatDialogRef<RegistrationFormDialogComponent>>(MatDialogRef);
  private data = inject<RegistrationFormDialogData>(MAT_DIALOG_DATA);
  private properties = inject(UserPropertyAccessService);

  /** null while loading; empty when it could not be loaded */
  readonly propertyName = signal<string | null>(null);
  readonly nameMissing = () => this.propertyName() === '';
  readonly busy = signal(false);
  readonly error = signal('');

  form = inject(FormBuilder).nonNullable.group({
    count: [null as number | null, [Validators.min(0), Validators.max(99), Validators.pattern(/^\d+$/)]],
    nationalities: ['']
  });

  /** Replaced in tests */
  printer: (r: RegistrationForm) => Promise<void> = printRegistrationForm;

  ngOnInit(): void {
    this.properties.getDropdownOptions().subscribe({
      next: list => this.propertyName.set(list?.find(p => p.id === this.data.propertyId)?.name ?? ''),
      error: () => this.propertyName.set('')
    });
  }

  async print(): Promise<void> {
    if (this.busy() || this.form.invalid || this.propertyName() === null) return;
    this.busy.set(true);
    this.error.set('');
    const { count, nationalities } = this.form.getRawValue();
    try {
      await this.printer({
        ...this.data.guest, propertyName: this.propertyName() ?? '',
        companionCount: count, companionNationalities: nationalities
      });
      this.ref.close();
    } catch (e) {
      console.error('Registration form: could not create the PDF', e);
      this.error.set('Could not create the form. Please try again.');
    } finally {
      this.busy.set(false);
    }
  }
}
