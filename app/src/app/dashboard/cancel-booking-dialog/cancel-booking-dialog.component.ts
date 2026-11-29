import { Component, Inject } from '@angular/core';
import { FormControl, ReactiveFormsModule, Validators } from '@angular/forms';
import { MAT_DIALOG_DATA, MatDialogModule, MatDialogRef } from '@angular/material/dialog';
import { MatButtonModule } from '@angular/material/button';
import { MatIconModule } from '@angular/material/icon';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';

export interface CancelBookingDialogData {
  guestName: string;
  roomNumber: string;
}

/** Closes with the trimmed reason (string) when confirmed, or undefined when dismissed. */
@Component({
  selector: 'app-cancel-booking-dialog',
  standalone: true,
  imports: [ReactiveFormsModule, MatDialogModule, MatButtonModule, MatIconModule, MatFormFieldModule, MatInputModule],
  template: `
    <h2 mat-dialog-title>Cancel booking?</h2>
    <mat-dialog-content>
      <p class="msg">
        Cancel the booking for <strong>{{ data.guestName }}</strong> in Room {{ data.roomNumber }}?
        This action cannot be undone.
      </p>
      <mat-form-field appearance="outline" class="full">
        <mat-label>Reason for cancellation</mat-label>
        <textarea matInput rows="3" maxlength="300" [formControl]="reason"
                  placeholder="e.g. Guest changed plans"></textarea>
        <mat-hint align="end">{{ reason.value.length }}/300</mat-hint>
        @if (reason.touched && reason.invalid) { <mat-error>Please enter a reason</mat-error> }
      </mat-form-field>
    </mat-dialog-content>
    <mat-dialog-actions align="end">
      <button mat-button type="button" (click)="ref.close()">Keep booking</button>
      <button mat-flat-button color="warn" type="button" (click)="confirm()">
        <mat-icon>cancel</mat-icon> Cancel booking
      </button>
    </mat-dialog-actions>
  `,
  styles: [`
    .msg { margin: 0 0 16px; color: #475467; }
    .full { width: 100%; }
  `]
})
export class CancelBookingDialogComponent {
  reason = new FormControl('', { nonNullable: true, validators: [Validators.required, Validators.pattern(/\S/)] });

  constructor(
    public ref: MatDialogRef<CancelBookingDialogComponent, string>,
    @Inject(MAT_DIALOG_DATA) public data: CancelBookingDialogData
  ) {}

  confirm(): void {
    this.reason.markAsTouched();
    if (this.reason.invalid) return;
    this.ref.close(this.reason.value.trim());
  }
}
