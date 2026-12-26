import { ChangeDetectorRef, Component, Inject, OnInit, inject } from '@angular/core';
import { CommonModule, DatePipe, DecimalPipe } from '@angular/common';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { MAT_DIALOG_DATA, MatDialog, MatDialogModule, MatDialogRef } from '@angular/material/dialog';
import { MatButtonModule } from '@angular/material/button';
import { MatIconModule } from '@angular/material/icon';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { MatSelectModule } from '@angular/material/select';
import { MatCheckboxModule } from '@angular/material/checkbox';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import {
  BookingsService, BookingEditDTO, CheckInPayload,
  PAYMENT_STATUSES, BOOKING_SOURCES, ID_TYPES, PAYMENT_METHODS
} from '../services/bookings.service';
import { BookingHistoryComponent } from '../booking-history/booking-history.component';
import { REGISTRATION_FORM_HINT, RegistrationFormDialogComponent, RegistrationFormDialogData } from '../registration-form/registration-form-dialog.component';
import { registrationGuest } from '../registration-form/registration-form-pdf';
import { getCurrentUserId } from '../../core/auth/current-user';

export interface CheckInDialogData {
  bookingId: string;
}

/** Closes with { checkedIn: true } after a successful check-in, or nothing when dismissed. */
@Component({
  selector: 'app-check-in-dialog',
  standalone: true,
  imports: [CommonModule, DatePipe, DecimalPipe, ReactiveFormsModule, MatDialogModule, MatButtonModule, MatIconModule,
    MatFormFieldModule, MatInputModule, MatSelectModule, MatCheckboxModule, MatProgressSpinnerModule, BookingHistoryComponent],
  template: `
    <h2 mat-dialog-title>
      Check in
      @if (booking) { <span class="sub">· Room {{ booking.roomNumber }}</span> }
    </h2>

    <mat-dialog-content>
      @if (loading) {
        <div class="center"><mat-spinner diameter="32"></mat-spinner></div>
      } @else if (loadError) {
        <p class="notice error"><mat-icon>error_outline</mat-icon> {{ loadError }}</p>
      } @else if (booking) {
        <div class="stay">
          <div><span class="label">Arrival</span><span class="value">{{ booking.checkInDate | date:'EEE, d MMM y':'UTC' }}</span></div>
          <div><span class="label">Departure</span><span class="value">{{ booking.checkOutDate | date:'EEE, d MMM y':'UTC' }}</span></div>
          <div><span class="label">Nights</span><span class="value">{{ nights }}</span></div>
          <div><span class="label">Booking</span><span class="value mono">{{ booking.bookingId }}</span></div>
        </div>

        @if (blockedReason) {
          <p class="notice error"><mat-icon>block</mat-icon> {{ blockedReason }}</p>
        } @else {
          @if (!booking.isConfirmed) {
            <p class="notice info">
              <mat-icon>info</mat-icon>
              This booking isn't confirmed yet. Checking in will confirm it, so the price, payment status and source are needed.
            </p>
          }
          @if (isEarly) {
            <p class="notice warn">
              <mat-icon>schedule</mat-icon>
              Arrival is {{ daysEarly }} {{ daysEarly === 1 ? 'day' : 'days' }} from now.
              <mat-checkbox [formControl]="earlyCtrl" class="early">Check in early anyway</mat-checkbox>
            </p>
          }

          <form [formGroup]="form" (ngSubmit)="submit()" id="checkInForm">
            <h3>Guest</h3>
            <div class="grid">
              <mat-form-field appearance="outline"><mat-label>First name</mat-label>
                <input matInput formControlName="firstName" required autocomplete="off" /></mat-form-field>
              <mat-form-field appearance="outline"><mat-label>Last name</mat-label>
                <input matInput formControlName="lastName" autocomplete="off" /></mat-form-field>
              <mat-form-field appearance="outline"><mat-label>Phone</mat-label>
                <input matInput formControlName="phoneNumber" type="tel" autocomplete="off" /></mat-form-field>
              <mat-form-field appearance="outline"><mat-label>Email</mat-label>
                <input matInput formControlName="email" type="email" autocomplete="off" /></mat-form-field>
              <mat-form-field appearance="outline"><mat-label>Nationality</mat-label>
                <input matInput formControlName="nationality" autocomplete="off" /></mat-form-field>
              <mat-form-field appearance="outline"><mat-label>Date of birth</mat-label>
                <input matInput formControlName="dateOfBirth" type="date" /></mat-form-field>
              <mat-form-field appearance="outline"><mat-label>ID type</mat-label>
                <mat-select formControlName="idType" required>
                  @for (t of idTypes; track t) { <mat-option [value]="t">{{ t }}</mat-option> }
                </mat-select></mat-form-field>
              <mat-form-field appearance="outline"><mat-label>ID number</mat-label>
                <input matInput formControlName="idNumber" required autocomplete="off" /></mat-form-field>
              <mat-form-field appearance="outline" class="wide"><mat-label>Address</mat-label>
                <textarea matInput rows="2" formControlName="address"></textarea></mat-form-field>
            </div>
            <div class="reg-form">
              <button mat-stroked-button type="button" class="reg-form-btn" (click)="printRegistrationForm()" [disabled]="saving">
                <mat-icon>print</mat-icon> Print registration form
              </button>
              <span class="reg-form-hint">{{ registrationHint }}</span>
            </div>

            <h3>Stay</h3>
            <div class="grid">
              <mat-form-field appearance="outline"><mat-label>Number of guests</mat-label>
                <input matInput formControlName="numberOfGuests" type="number" min="1" max="20" required /></mat-form-field>
              <mat-form-field appearance="outline"><mat-label>Total price</mat-label>
                <input matInput formControlName="totalPrice" type="number" min="0" required /></mat-form-field>
              <mat-form-field appearance="outline"><mat-label>Payment status</mat-label>
                <mat-select formControlName="paymentStatusId" required>
                  @for (p of paymentStatuses; track p.id) { <mat-option [value]="p.id">{{ p.label }}</mat-option> }
                </mat-select></mat-form-field>
              <mat-form-field appearance="outline"><mat-label>Booking source</mat-label>
                <mat-select formControlName="bookingSourceId" required>
                  @for (s of bookingSources; track s.id) { <mat-option [value]="s.id">{{ s.label }}</mat-option> }
                </mat-select></mat-form-field>
              <mat-form-field appearance="outline" class="wide"><mat-label>Special requests</mat-label>
                <textarea matInput rows="2" formControlName="specialRequests"></textarea></mat-form-field>
            </div>

            <h3>Payment received <span class="optional">(optional)</span></h3>
            @if (alreadyPaid > 0) {
              <div class="paid">
                <div><span class="label">Already paid</span><span class="value">{{ alreadyPaid | number:'1.0-2' }}</span></div>
                <div [class.due]="balanceDue > 0">
                  <span class="label">Balance due</span>
                  <span class="value">{{ balanceDue | number:'1.0-2' }}</span>
                </div>
              </div>
            }
            <div class="grid">
              <mat-form-field appearance="outline"><mat-label>Amount received</mat-label>
                <input matInput formControlName="amountPaid" type="number" min="0" /></mat-form-field>
              <mat-form-field appearance="outline"><mat-label>Method</mat-label>
                <mat-select formControlName="paymentMethod">
                  <mat-option [value]="''">-</mat-option>
                  @for (m of paymentMethods; track m) { <mat-option [value]="m">{{ m }}</mat-option> }
                </mat-select></mat-form-field>
            </div>
          </form>

          @if (error) { <p class="notice error"><mat-icon>error_outline</mat-icon> {{ error }}</p> }
        }

        <app-booking-history class="history" [log]="booking.log ?? []"></app-booking-history>
      }
    </mat-dialog-content>

    <mat-dialog-actions align="end">
      <button mat-button type="button" (click)="ref.close()" [disabled]="saving">
        {{ blockedReason ? 'Close' : 'Cancel' }}
      </button>
      @if (booking && !blockedReason) {
        <button mat-flat-button color="primary" type="submit" form="checkInForm" [disabled]="saving || (isEarly && !earlyCtrl.value)">
          <mat-icon>login</mat-icon> {{ saving ? 'Checking in...' : 'Check in' }}
        </button>
      }
    </mat-dialog-actions>
  `,
  styles: [`
    h2 .sub { font-weight: 500; color: #64748b; }
    mat-dialog-content { max-height: 70vh; min-width: min(680px, 86vw); }
    .center { display: flex; justify-content: center; padding: 32px; }
    h3 { margin: 18px 0 8px; font-size: 13px; font-weight: 700; letter-spacing: .4px; text-transform: uppercase; color: #475569; }
    .optional { font-weight: 500; text-transform: none; letter-spacing: 0; color: #94a3b8; }

    .stay { display: grid; grid-template-columns: repeat(4, minmax(0, 1fr)); gap: 12px; padding: 12px 16px;
            background: #f8fafc; border: 1px solid #e2e8f0; border-radius: 10px; }
    .paid { display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); gap: 12px; margin-bottom: 14px; padding: 12px 16px;
            background: #f8fafc; border: 1px solid #e2e8f0; border-radius: 10px; }
    .paid .due .value { color: #b42318; }
    .stay > div, .paid > div { display: flex; flex-direction: column; gap: 2px; min-width: 0; }
    .label { font-size: 11px; font-weight: 600; color: #94a3b8; text-transform: uppercase; letter-spacing: .5px; }
    .value { font-size: 14px; font-weight: 600; color: #0f172a; overflow-wrap: anywhere; }
    .mono { font-family: ui-monospace, 'Courier New', monospace; font-size: 12px; }

    .grid { display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); gap: 0 16px; }
    .grid .wide { grid-column: 1 / -1; }

    .notice { display: flex; align-items: center; flex-wrap: wrap; gap: 8px; margin: 12px 0 0; padding: 10px 12px;
              border-radius: 8px; font-size: 13px; }
    .notice mat-icon { font-size: 18px; width: 18px; height: 18px; flex-shrink: 0; }
    .notice.info { background: #f3e8ff; color: #6b21a8; }
    .notice.warn { background: #fffaeb; color: #93370d; }
    .notice.error { background: #fef3f2; color: #b42318; }
    .early { margin-left: auto; }
    .reg-form { display: flex; align-items: center; flex-wrap: wrap; gap: 4px 12px; }
    .reg-form-hint { font-size: 12.5px; color: #64748b; }
    .history { margin-top: 16px; }

    @media (max-width: 560px) {
      .stay { grid-template-columns: repeat(2, minmax(0, 1fr)); }
      .grid { grid-template-columns: 1fr; }
    }
  `]
})
export class CheckInDialogComponent implements OnInit {
  readonly idTypes = ID_TYPES;
  readonly paymentMethods = PAYMENT_METHODS;
  readonly paymentStatuses = PAYMENT_STATUSES;
  readonly bookingSources = BOOKING_SOURCES;

  booking: BookingEditDTO | null = null;
  loading = true;
  loadError = '';
  saving = false;
  error = '';

  private fb = inject(FormBuilder);
  private cdr = inject(ChangeDetectorRef);
  private dialog = inject(MatDialog);

  readonly registrationHint = REGISTRATION_FORM_HINT;

  /** Staff ticking "check in early anyway" */
  earlyCtrl = this.fb.nonNullable.control(false);

  form = this.fb.nonNullable.group({
    firstName: ['', Validators.required],
    lastName: [''],
    phoneNumber: [''],
    email: [''],
    nationality: [''],
    dateOfBirth: [''],
    idType: ['', Validators.required],
    idNumber: ['', Validators.required],
    address: [''],
    numberOfGuests: [1, [Validators.required, Validators.min(1), Validators.max(20)]],
    totalPrice: [0, [Validators.required, Validators.min(0.01)]],
    paymentStatusId: ['', Validators.required],
    bookingSourceId: ['', Validators.required],
    specialRequests: [''],
    amountPaid: [null as number | null],
    paymentMethod: ['']
  });

  constructor(
    private bookings: BookingsService,
    public ref: MatDialogRef<CheckInDialogComponent, { checkedIn: boolean }>,
    @Inject(MAT_DIALOG_DATA) public data: CheckInDialogData
  ) {}

  ngOnInit(): void {
    // The response is applied after the current change-detection pass, never during it: if it arrives while the
    // dialog is being rendered, changing `booking` mid-pass throws ExpressionChangedAfterItHasBeenChecked and the
    // dialog stays on its spinner.
    this.bookings.getBookingDetails(this.data.bookingId).subscribe({
      next: b => this.afterRender(() => this.onLoaded(b)),
      error: err => this.afterRender(() => this.onLoadFailed(err))
    });

    // Convenience: a payment that, with what was paid before, covers the whole price marks it Paid
    this.form.controls.amountPaid.valueChanges.subscribe(amount => {
      const total = Number(this.form.controls.totalPrice.value) || 0;
      if (amount != null && total > 0 && this.toCents(this.alreadyPaid + Number(amount)) >= this.toCents(total)) {
        this.form.controls.paymentStatusId.setValue(this.paymentStatuses[0].id);   // Paid
      }
    });
  }

  private afterRender(apply: () => void): void {
    Promise.resolve().then(() => {
      apply();
      this.cdr.markForCheck();
    });
  }

  private onLoadFailed(err: any): void {
    console.error('Check-in: could not load the booking', err);
    this.loadError = err?.status === 404 ? 'This booking was not found.' : 'Could not load this booking.';
    this.loading = false;
  }

  private onLoaded(b: BookingEditDTO): void {
        try {
          const g = b.guest ?? ({} as BookingEditDTO['guest']);
          const knownPayment = this.paymentStatuses.some(p => p.id === b.paymentStatusId);
          const knownSource = this.bookingSources.some(s => s.id === b.bookingSourceId);
          this.form.patchValue({
            firstName: g.firstName ?? '',
            lastName: g.lastName ?? '',
            phoneNumber: g.phoneNumber ?? '',
            email: g.email ?? '',
            nationality: g.nationality ?? '',
            dateOfBirth: g.dateOfBirth ? g.dateOfBirth.slice(0, 10) : '',
            idType: g.idType || '',
            idNumber: g.idNumber || '',
            address: g.address || '',
            numberOfGuests: b.numberOfGuests,
            totalPrice: b.totalPrice,
            // Ids that match no known option stay empty so staff choose
            paymentStatusId: knownPayment ? b.paymentStatusId : this.paymentStatuses[1].id,   // Pending
            bookingSourceId: knownSource ? b.bookingSourceId : '',
            specialRequests: b.specialRequests ?? ''
          });
          this.booking = b;
        } catch (e) {
          // Never leave the dialog spinning: say what went wrong
          console.error('Check-in: could not read the booking', e, b);
          this.loadError = `Could not read this booking (${(e as Error)?.message ?? 'unexpected data'}).`;
        }
        this.loading = false;
  }

  get nights(): number {
    if (!this.booking) return 0;
    return Math.max(0, this.dayDiff(this.booking.checkOutDate.slice(0, 10), this.booking.checkInDate.slice(0, 10)));
  }

  /** Days from today (hotel local date) until arrival; positive = arrives in the future. */
  get daysEarly(): number {
    return this.booking ? this.dayDiff(this.booking.checkInDate.slice(0, 10), this.localToday()) : 0;
  }

  get isEarly(): boolean { return this.daysEarly > 0; }

  /** Received before this check-in; the amount typed in is added to it. */
  get alreadyPaid(): number { return Number(this.booking?.amountPaid) || 0; }

  /** Owed before taking any payment now, at the price in the form. A booking that came in marked Paid owes nothing. */
  get balanceDue(): number {
    const paid = this.paymentStatuses[0].id;
    if (this.booking?.paymentStatusId === paid && this.form.controls.paymentStatusId.value === paid) return 0;
    const total = Number(this.form.controls.totalPrice.value) || 0;
    return Math.max(0, this.toCents(total) - this.toCents(this.alreadyPaid)) / 100;
  }

  /** Reasons check-in isn't possible at all (mirrors the server rules). */
  get blockedReason(): string {
    const b = this.booking;
    if (!b) return '';
    if (b.status === 'cancelled') return "This booking is cancelled, so it can't be checked in.";
    if (b.status === 'checkedin' || b.status === 'checkin') return 'This booking is already checked in.';
    if (b.status === 'checkedout') return 'This booking is already checked out.';
    if (this.dayDiff(this.localToday(), b.checkOutDate.slice(0, 10)) >= 0) {
      return `The stay ended on ${b.checkOutDate.slice(0, 10)}, so it can't be checked in.`;
    }
    return '';
  }

  /** The German registration form, with the guest details as they are in the form now (saved or not). */
  printRegistrationForm(): void {
    if (!this.booking) return;
    this.dialog.open<RegistrationFormDialogComponent, RegistrationFormDialogData>(RegistrationFormDialogComponent, {
      width: '460px', maxWidth: '96vw',
      data: { propertyId: this.booking.propertyId, guest: registrationGuest(this.booking, this.form.getRawValue()) }
    });
  }

  submit(): void {
    if (this.saving || !this.booking) return;
    this.error = '';
    this.form.markAllAsTouched();
    const v = this.form.getRawValue();

    if (this.form.invalid) { this.error = 'Fill in the highlighted fields.'; return; }
    if (!v.phoneNumber.trim() && !v.email.trim()) { this.error = 'Add a phone number or email for the guest.'; return; }
    if (this.isEarly && !this.earlyCtrl.value) { this.error = 'Tick "Check in early anyway" to continue.'; return; }

    const amount = v.amountPaid != null && Number(v.amountPaid) > 0 ? Number(v.amountPaid) : null;
    const payload: CheckInPayload = {
      userId: getCurrentUserId(),
      localDate: this.localToday(),
      earlyCheckInConfirmed: this.earlyCtrl.value,
      numberOfGuests: Number(v.numberOfGuests),
      totalPrice: Number(v.totalPrice),
      paymentStatusId: v.paymentStatusId,
      bookingSourceId: v.bookingSourceId,
      specialRequests: v.specialRequests.trim(),
      amountPaid: amount,
      paymentMethod: amount && v.paymentMethod ? v.paymentMethod : null,
      guest: {
        firstName: v.firstName.trim(), lastName: v.lastName.trim(),
        email: v.email.trim(), phoneNumber: v.phoneNumber.trim(), nationality: v.nationality.trim(),
        idType: v.idType, idNumber: v.idNumber.trim(),
        dateOfBirth: v.dateOfBirth || null, address: v.address.trim()
      }
    };

    this.saving = true;
    this.bookings.checkIn(this.booking.bookingId, payload).subscribe({
      next: () => this.ref.close({ checkedIn: true }),
      error: err => {
        this.saving = false;
        this.error = err?.error?.message || 'Could not check in. Please try again.';
      }
    });
  }

  /** Whole cents, so adding amounts can't leave a rounding error. */
  private toCents(amount: number): number { return Math.round(amount * 100); }

  /** The hotel's local date as yyyy-MM-dd (booking dates are whole days, so compare as dates, not times). */
  private localToday(): string {
    const d = new Date();
    return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`;
  }

  /** a - b in days, both yyyy-MM-dd. */
  private dayDiff(a: string, b: string): number {
    return Math.round((Date.parse(a + 'T00:00:00Z') - Date.parse(b + 'T00:00:00Z')) / 86400000);
  }
}
