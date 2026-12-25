import { Component, OnInit, effect, inject } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormBuilder, FormGroup, ReactiveFormsModule, Validators } from '@angular/forms';
import { ActivatedRoute, Router } from '@angular/router';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { MatSelectModule } from '@angular/material/select';
import { MatButtonModule } from '@angular/material/button';
import { MatIconModule } from '@angular/material/icon';
import { MatTooltipModule } from '@angular/material/tooltip';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import {
  BookingsService, BookingEditDTO, UpdateBookingDetailsPayload, PAYMENT_STATUSES, BOOKING_SOURCES
} from '../services/bookings.service';
import { NotificationService } from '../../services/notification.service';
import { BOOKINGS_VIEW_ONLY_TEXT, BookingAccessService } from '../services/booking-access.service';
import { HelpButtonComponent } from '../../shared/help-button/help-button.component';
import { EDIT_BOOKING_HELP } from '../../shared/page-help/bookings-help.content';

/**
 * Edit & confirm a booking. Mainly used to complete quick bookings (saved unconfirmed from the
 * Room Planner): staff add guest contact details, price and payment, then confirm.
 * Dates and room are changed from the planner (drag / resize / move), not here.
 */
@Component({
  selector: 'app-booking-edit',
  standalone: true,
  imports: [HelpButtonComponent, CommonModule, ReactiveFormsModule, MatFormFieldModule, MatInputModule, MatSelectModule,
    MatButtonModule, MatIconModule, MatTooltipModule, MatProgressSpinnerModule],
  templateUrl: './booking-edit.component.html',
  // Same page / card / summary look as the New Booking form
  styleUrls: ['../booking-entry/booking-entry.component.css', './booking-edit.component.css']
})
export class BookingEditComponent implements OnInit {
  /** The text of the Help button. */
  readonly help = EDIT_BOOKING_HELP;

  private fb = inject(FormBuilder);
  private route = inject(ActivatedRoute);
  private bookings = inject(BookingsService);
  private notifications = inject(NotificationService);
  router = inject(Router);

  paymentStatuses = PAYMENT_STATUSES;
  bookingSources = BOOKING_SOURCES;

  booking: BookingEditDTO | null = null;
  loading = true;
  notFound = false;
  saving = false;
  errorMessage = '';

  form: FormGroup = this.fb.group({
    firstName: ['', [Validators.required]],
    lastName: [''],
    phoneNumber: [''],
    email: ['', [Validators.email]],
    nationality: [''],
    numberOfGuests: [1, [Validators.required, Validators.min(1), Validators.max(20)]],
    totalPrice: [0, [Validators.required, Validators.min(0)]],
    paymentStatusId: ['', [Validators.required]],
    bookingSourceId: ['', [Validators.required]],
    specialRequests: ['']
  });

  /** Without write access to bookings the details are shown but can't be changed. */
  readonly canChange = inject(BookingAccessService).canChange();
  readonly viewOnlyText = BOOKINGS_VIEW_ONLY_TEXT;
  private readonly lockForm = effect(() => { if (this.canChange() === false) this.form.disable(); });

  get f() { return this.form.controls; }

  ngOnInit(): void {
    const id = this.route.snapshot.paramMap.get('bookingId');
    if (!id) { this.notFound = true; this.loading = false; return; }

    this.bookings.getBookingDetails(id).subscribe({
      next: b => {
        this.booking = b;
        // Ids that don't match a known option (older, rounded data) stay empty so staff pick one.
        const knownPayment = this.paymentStatuses.some(p => p.id === b.paymentStatusId);
        const knownSource = this.bookingSources.some(s => s.id === b.bookingSourceId);
        this.form.patchValue({
          firstName: b.guest.firstName,
          lastName: b.guest.lastName,
          phoneNumber: b.guest.phoneNumber,
          email: b.guest.email,
          nationality: b.guest.nationality,
          numberOfGuests: b.numberOfGuests,
          totalPrice: b.totalPrice,
          paymentStatusId: knownPayment ? b.paymentStatusId : '',
          bookingSourceId: knownSource ? b.bookingSourceId : '',
          specialRequests: b.specialRequests
        });
        this.loading = false;
      },
      error: () => { this.notFound = true; this.loading = false; }
    });
  }

  get nights(): number {
    if (!this.booking) return 0;
    const ci = new Date(this.booking.checkInDate);
    const co = new Date(this.booking.checkOutDate);
    return Math.max(0, Math.round((co.getTime() - ci.getTime()) / 86400000));
  }

  /** What is still missing before the booking can be confirmed (mirrors the server rules). */
  get missingToConfirm(): string[] {
    const v = this.form.value;
    const missing: string[] = [];
    if (!(v.firstName || '').trim()) missing.push('Guest name');
    if (!(v.phoneNumber || '').trim() && !(v.email || '').trim()) missing.push('Phone or email');
    if (!(Number(v.totalPrice) > 0)) missing.push('Total price');
    if (!v.paymentStatusId) missing.push('Payment status');
    if (!v.bookingSourceId) missing.push('Booking source');
    return missing;
  }

  get canConfirm(): boolean { return this.form.valid && this.missingToConfirm.length === 0; }

  cancel(): void {
    this.router.navigate(['/propertyLanding/bookingsReport']);
  }

  /** confirm=true confirms the booking; false saves progress and keeps it unconfirmed. */
  save(confirm: boolean): void {
    if (this.saving || !this.booking) return;
    this.errorMessage = '';
    this.form.markAllAsTouched();
    if (this.form.invalid) return;
    if (confirm && this.missingToConfirm.length > 0) {
      this.errorMessage = `To confirm, add: ${this.missingToConfirm.join(', ')}.`;
      return;
    }

    const v = this.form.value;
    const payload: UpdateBookingDetailsPayload = {
      numberOfGuests: v.numberOfGuests,
      totalPrice: Number(v.totalPrice) || 0,
      // The server needs a value even when only saving progress; fall back to Pending / Walk-in
      paymentStatusId: v.paymentStatusId || this.paymentStatuses[1].id,
      bookingSourceId: v.bookingSourceId || this.bookingSources[0].id,
      specialRequests: (v.specialRequests || '').trim(),
      isConfirmed: confirm,
      guest: {
        firstName: (v.firstName || '').trim(),
        lastName: (v.lastName || '').trim(),
        email: (v.email || '').trim(),
        phoneNumber: (v.phoneNumber || '').trim(),
        nationality: (v.nationality || '').trim()
      }
    };

    this.saving = true;
    this.bookings.updateBookingDetails(this.booking.bookingId, payload).subscribe({
      next: res => {
        this.notifications.success(res?.message || (confirm ? 'Booking confirmed' : 'Booking saved'));
        this.router.navigate(['/propertyLanding/bookingsReport']);
      },
      error: err => {
        this.saving = false;
        this.errorMessage = err?.error?.message || 'Could not save the booking. Please try again.';
      }
    });
  }
}
