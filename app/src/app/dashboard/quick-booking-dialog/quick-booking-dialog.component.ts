import { ChangeDetectorRef, Component, Inject, OnDestroy, OnInit, inject } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormControl, FormGroup, ReactiveFormsModule, Validators } from '@angular/forms';
import { MAT_DIALOG_DATA, MatDialogModule, MatDialogRef } from '@angular/material/dialog';
import { MatButtonModule } from '@angular/material/button';
import { MatIconModule } from '@angular/material/icon';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { MatAutocompleteModule } from '@angular/material/autocomplete';
import { MatDatepickerModule } from '@angular/material/datepicker';
import { MatNativeDateModule } from '@angular/material/core';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { Subscription, of } from 'rxjs';
import { catchError, debounceTime, distinctUntilChanged, switchMap, tap } from 'rxjs/operators';
import { GuestsService, GuestSummary } from '../../services/guests.service';
import { BookingsService, PAYMENT_STATUSES, BOOKING_SOURCES } from '../../bookings/services/bookings.service';

export interface QuickBookingData {
  propertyId: number;
  room: { roomNumber: string; roomName?: string; roomType?: string };
  date: Date;
}

// Same ids the full booking form uses
const PAYMENT_PENDING_ID = PAYMENT_STATUSES[1].id;
const SOURCE_WALK_IN_ID = BOOKING_SOURCES[0].id;

/**
 * Quick booking from the Room Planner: just a guest name, dates and head count.
 * The booking is saved UNCONFIRMED; staff add the rest (price, payment, ...) and confirm later.
 */
@Component({
  selector: 'app-quick-booking-dialog',
  standalone: true,
  imports: [CommonModule, ReactiveFormsModule, MatDialogModule, MatButtonModule, MatIconModule,
    MatFormFieldModule, MatInputModule, MatAutocompleteModule, MatDatepickerModule, MatNativeDateModule,
    MatProgressSpinnerModule],
  template: `
    <h2 mat-dialog-title>
      Quick booking · Room {{ data.room.roomNumber }}
      <span class="sub" *ngIf="data.room.roomType">· {{ data.room.roomType }}</span>
    </h2>

    <form [formGroup]="form" (ngSubmit)="save()">
      <mat-dialog-content>
        <p class="note">
          <mat-icon>info</mat-icon>
          Saved as <strong>unconfirmed</strong>. Staff can add the remaining details and confirm it later.
        </p>

        <mat-form-field appearance="outline" class="full">
          <mat-label>Guest name</mat-label>
          <input matInput formControlName="guest" [matAutocomplete]="auto" placeholder="Existing guest, or type a new name" autocomplete="off">
          <mat-spinner *ngIf="searching" diameter="18" matSuffix></mat-spinner>
          <mat-autocomplete #auto="matAutocomplete" (optionSelected)="onGuestSelected($event.option.value)" [displayWith]="displayGuest">
            <mat-option *ngFor="let g of guestOptions" [value]="g">
              {{ g.firstName }} {{ g.lastName }} <span class="opt-sub">{{ g.phoneNumber || g.email }}</span>
            </mat-option>
          </mat-autocomplete>
          <mat-hint *ngIf="selectedGuest">Existing guest selected</mat-hint>
          <mat-hint *ngIf="!selectedGuest && guestText.length >= 2">A new guest will be created</mat-hint>
          <mat-error>Enter the guest's name</mat-error>
        </mat-form-field>

        <mat-form-field appearance="outline" class="full" *ngIf="!selectedGuest">
          <mat-label>Phone (optional)</mat-label>
          <input matInput formControlName="phone" type="tel">
        </mat-form-field>

        <div class="row">
          <mat-form-field appearance="outline">
            <mat-label>Check-in</mat-label>
            <input matInput [matDatepicker]="inPicker" formControlName="checkIn">
            <mat-datepicker-toggle matSuffix [for]="inPicker"></mat-datepicker-toggle>
            <mat-datepicker #inPicker></mat-datepicker>
          </mat-form-field>

          <mat-form-field appearance="outline">
            <mat-label>Check-out</mat-label>
            <input matInput [matDatepicker]="outPicker" formControlName="checkOut" [min]="minCheckOut">
            <mat-datepicker-toggle matSuffix [for]="outPicker"></mat-datepicker-toggle>
            <mat-datepicker #outPicker [startAt]="minCheckOut"></mat-datepicker>
          </mat-form-field>

          <mat-form-field appearance="outline" class="narrow">
            <mat-label>Guests</mat-label>
            <input matInput type="number" min="1" max="20" formControlName="guests">
          </mat-form-field>
        </div>

        <p class="nights" *ngIf="nights > 0">{{ nights }} {{ nights === 1 ? 'night' : 'nights' }}</p>
        <p class="error" *ngIf="errorMessage"><mat-icon>error</mat-icon> {{ errorMessage }}</p>
      </mat-dialog-content>

      <mat-dialog-actions align="end">
        <button mat-button type="button" (click)="cancel()" [disabled]="saving">Cancel</button>
        <button mat-flat-button color="primary" type="submit" [disabled]="saving">
          <mat-spinner *ngIf="saving" diameter="18"></mat-spinner>
          {{ saving ? 'Saving...' : 'Save as unconfirmed' }}
        </button>
      </mat-dialog-actions>
    </form>
  `,
  styles: [`
    .sub { font-weight: 400; color: #667085; font-size: 16px; }
    .full { width: 100%; }
    .row { display: flex; gap: 12px; }
    .row mat-form-field { flex: 1; min-width: 0; }
    .row mat-form-field.narrow { flex: 0 0 96px; }
    .note { display: flex; align-items: center; gap: 8px; margin: 0 0 16px; padding: 10px 12px;
            background: #f3e8ff; border: 1px solid #d8b4fe; border-radius: 8px; color: #6b21a8; font-size: 13px; }
    .note mat-icon { font-size: 18px; width: 18px; height: 18px; }
    .opt-sub { margin-left: 8px; color: #667085; font-size: 13px; }
    .nights { margin: 0; color: #667085; font-size: 13px; }
    .error { display: flex; align-items: center; gap: 6px; margin: 8px 0 0; color: #b42318; font-size: 14px; }
    .error mat-icon { font-size: 18px; width: 18px; height: 18px; }
    button mat-spinner { display: inline-block; margin-right: 8px; }
  `]
})
export class QuickBookingDialogComponent implements OnInit, OnDestroy {
  form: FormGroup;
  guestOptions: GuestSummary[] = [];
  selectedGuest: GuestSummary | null = null;
  searching = false;
  saving = false;
  errorMessage = '';

  private sub = new Subscription();
  // The app is zoneless: state set in an HTTP callback must mark the view for check
  private cdr = inject(ChangeDetectorRef);

  constructor(
    private dialogRef: MatDialogRef<QuickBookingDialogComponent, { created: boolean } | undefined>,
    @Inject(MAT_DIALOG_DATA) public data: QuickBookingData,
    private guestsService: GuestsService,
    private bookingsService: BookingsService
  ) {
    const checkIn = this.dateOnly(data.date);
    const checkOut = new Date(checkIn.getFullYear(), checkIn.getMonth(), checkIn.getDate() + 1);
    this.form = new FormGroup({
      guest: new FormControl<string | GuestSummary>('', [Validators.required]),
      phone: new FormControl(''),
      checkIn: new FormControl<Date | null>(checkIn, [Validators.required]),
      checkOut: new FormControl<Date | null>(checkOut, [Validators.required]),
      guests: new FormControl(1, [Validators.required, Validators.min(1), Validators.max(20)])
    });
  }

  ngOnInit(): void {
    this.sub.add(this.form.get('guest')!.valueChanges.pipe(
      debounceTime(300),
      distinctUntilChanged(),
      switchMap(v => {
        if (typeof v !== 'string') return of([] as GuestSummary[]);   // an option was picked
        this.selectedGuest = null;                                    // typing again drops the selection
        const term = v.trim();
        if (term.length < 2) return of([] as GuestSummary[]);
        this.searching = true;
        return this.guestsService.searchGuests(term, this.data.propertyId).pipe(catchError(() => of([] as GuestSummary[])));
      })
    ).subscribe(list => { this.guestOptions = list; this.searching = false; }));
  }

  ngOnDestroy(): void { this.sub.unsubscribe(); }

  get guestText(): string {
    const v = this.form.get('guest')!.value;
    return typeof v === 'string' ? v.trim() : '';
  }

  get minCheckOut(): Date {
    const ci: Date = this.form.get('checkIn')!.value || this.dateOnly(this.data.date);
    return new Date(ci.getFullYear(), ci.getMonth(), ci.getDate() + 1);
  }

  get nights(): number {
    const ci: Date | null = this.form.get('checkIn')!.value;
    const co: Date | null = this.form.get('checkOut')!.value;
    if (!ci || !co) return 0;
    const days = Math.round((Date.UTC(co.getFullYear(), co.getMonth(), co.getDate())
      - Date.UTC(ci.getFullYear(), ci.getMonth(), ci.getDate())) / 86400000);
    return days > 0 ? days : 0;
  }

  displayGuest = (g: GuestSummary | string | null): string =>
    !g ? '' : typeof g === 'string' ? g : `${g.firstName} ${g.lastName}`.trim();

  onGuestSelected(g: GuestSummary): void {
    this.selectedGuest = g;
    this.guestOptions = [];
  }

  cancel(): void { this.dialogRef.close(); }

  save(): void {
    if (this.saving) return;
    this.errorMessage = '';
    if (this.form.invalid || (!this.selectedGuest && this.guestText.length < 2) || this.nights < 1) {
      this.form.markAllAsTouched();
      if (this.nights < 1) this.errorMessage = 'Check-out must be after check-in.';
      return;
    }

    this.saving = true;
    const guest$ = this.selectedGuest
      ? of(this.selectedGuest)
      : this.guestsService.createQuickGuest(...this.splitName(this.guestText), (this.form.value.phone || '').trim(), this.data.propertyId);

    guest$.pipe(
      // Keep the new guest picked, so trying again after an error doesn't create the guest a second time
      tap(g => { this.selectedGuest = g; this.form.get('guest')!.setValue(g, { emitEvent: false }); }),
      switchMap(g => this.bookingsService.createBooking({
        propertyId: this.data.propertyId,
        guestId: g.guestId,
        roomNumber: this.data.room.roomNumber,
        checkInDate: this.toIso(this.form.value.checkIn),
        checkOutDate: this.toIso(this.form.value.checkOut),
        numberOfGuests: this.form.value.guests,
        totalPrice: 0,
        paymentStatusId: PAYMENT_PENDING_ID,
        bookingSourceId: SOURCE_WALK_IN_ID,
        specialRequests: '',
        isConfirmed: false
      }))
    ).subscribe({
      next: () => this.dialogRef.close({ created: true }),
      error: err => {
        this.saving = false;
        this.errorMessage = QuickBookingDialogComponent.messageOf(err);
        this.cdr.markForCheck();
      }
    });
  }

  /** The API's reason: { message } from the controllers, or the first entry of a validation { errors } response */
  private static messageOf(err: any): string {
    const body = err?.error;
    if (typeof body?.message === 'string' && body.message) return body.message;
    const firstValidation = body?.errors && Object.values(body.errors).flat()[0];
    if (typeof firstValidation === 'string') return firstValidation;
    return 'Could not save the booking. Please try again.';
  }

  private splitName(full: string): [string, string] {
    const parts = full.split(/\s+/);
    return [parts[0], parts.slice(1).join(' ')];
  }

  private dateOnly(d: Date): Date {
    const x = new Date(d);
    return new Date(x.getFullYear(), x.getMonth(), x.getDate());
  }

  /** Send the picked calendar day as midnight UTC so it doesn't shift with the user's timezone. */
  private toIso(d: Date): string {
    return new Date(Date.UTC(d.getFullYear(), d.getMonth(), d.getDate())).toISOString();
  }
}
