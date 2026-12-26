import { Component, Inject, OnInit, inject, ChangeDetectorRef } from '@angular/core';
import { CommonModule, DatePipe, DecimalPipe } from '@angular/common';
import { MAT_DIALOG_DATA, MatDialog, MatDialogModule, MatDialogRef } from '@angular/material/dialog';
import { MatButtonModule } from '@angular/material/button';
import { MatIconModule } from '@angular/material/icon';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { BookingEditDTO, BookingsService } from '../services/bookings.service';
import { BookingHistoryComponent } from '../booking-history/booking-history.component';
import { RepriceDialogComponent, RepriceDialogData } from '../reprice-dialog/reprice-dialog.component';
import { downloadBookingPdf, receiptFromBooking } from '../booking-entry/booking-pdf';
import { REGISTRATION_FORM_HINT, RegistrationFormDialogComponent, RegistrationFormDialogData } from '../registration-form/registration-form-dialog.component';
import { registrationGuest } from '../registration-form/registration-form-pdf';

export interface BookingViewDialogData {
  bookingId: string;
  /** Without write access to bookings: no Reprice and no Edit. */
  readOnly?: boolean;
}

/** What the dialog was closed with: 'edit' = open the booking for editing, 'changed' = it was repriced (refresh the list). */
export type BookingViewDialogResult = 'edit' | 'changed' | undefined;

/** Read-only details of one booking (guest, stay, payment, requests, history), opened from the Bookings Report. */
@Component({
  selector: 'app-booking-view-dialog',
  standalone: true,
  imports: [CommonModule, DatePipe, DecimalPipe, MatDialogModule, MatButtonModule, MatIconModule, MatProgressSpinnerModule, BookingHistoryComponent],
  template: `
    <header class="bv-head">
      <span class="bv-icon"><mat-icon>receipt_long</mat-icon></span>
      <div class="bv-title">
        <h2>{{ booking ? guestName() : 'Booking' }}</h2>
        <p>Booking {{ data.bookingId }}</p>
      </div>
      @if (booking) { <span class="bv-status" [ngClass]="'s-' + statusKey()">{{ statusLabel() }}</span> }
      <button mat-icon-button type="button" (click)="close()" aria-label="Close"><mat-icon>close</mat-icon></button>
    </header>

    <mat-dialog-content class="bv-body">
      @if (error) {
        <div class="bv-state">
          <mat-icon>error_outline</mat-icon>
          <p>{{ error }}</p>
          <button mat-stroked-button type="button" (click)="load()">Try again</button>
        </div>
      } @else if (!booking) {
        <div class="bv-state"><mat-spinner diameter="32"></mat-spinner></div>
      } @else {
        <section class="bv-section">
          <h3><mat-icon>hotel</mat-icon> Stay</h3>
          <dl class="bv-grid">
            <div><dt>Room</dt><dd>{{ booking.roomNumber || '—' }}</dd></div>
            <div><dt>Guests</dt><dd>{{ booking.numberOfGuests || '—' }}</dd></div>
            <div><dt>Check-in</dt><dd>{{ booking.checkInDate | date:'EEE, d MMM y':'UTC' }}</dd></div>
            <div><dt>Check-out</dt><dd>{{ booking.checkOutDate | date:'EEE, d MMM y':'UTC' }}</dd></div>
            <div><dt>Nights</dt><dd>{{ nights() }}</dd></div>
          </dl>
        </section>

        <section class="bv-section">
          <h3><mat-icon>person</mat-icon> Guest</h3>
          <dl class="bv-grid">
            <div><dt>Name</dt><dd>{{ guestName() }}</dd></div>
            <div><dt>Email</dt><dd>{{ booking.guest.email || '—' }}</dd></div>
            <div><dt>Phone</dt><dd>{{ booking.guest.phoneNumber || '—' }}</dd></div>
            <div><dt>Nationality</dt><dd>{{ booking.guest.nationality || '—' }}</dd></div>
          </dl>
          <div class="bv-reg">
            <button mat-stroked-button type="button" class="reg-form-btn" (click)="printRegistrationForm()">
              <mat-icon>print</mat-icon> Print registration form
            </button>
            <span class="bv-reg-hint">{{ registrationHint }}</span>
          </div>
        </section>

        <section class="bv-section">
          <h3><mat-icon>payments</mat-icon> Payment
            @if (!data.readOnly && statusKey() !== 'cancelled') {
              <button mat-stroked-button type="button" class="bv-reprice" (click)="reprice()"><mat-icon>price_change</mat-icon> Reprice</button>
            }
          </h3>
          <dl class="bv-grid">
            <div><dt>Total</dt><dd>{{ (booking.totalPrice || 0) | number:'1.2-2' }}</dd></div>
            <div><dt>Paid</dt><dd>{{ (booking.amountPaid || 0) | number:'1.2-2' }}</dd></div>
            <div><dt>Balance</dt><dd [class.due]="balance() > 0">{{ balance() | number:'1.2-2' }}</dd></div>
            @if (booking.paymentMethod) { <div><dt>Method</dt><dd>{{ booking.paymentMethod }}</dd></div> }
          </dl>
        </section>

        @if (booking.specialRequests) {
          <section class="bv-section">
            <h3><mat-icon>room_service</mat-icon> Special requests</h3>
            <p class="bv-text">{{ booking.specialRequests }}</p>
          </section>
        }

        <section class="bv-section">
          <app-booking-history [bookingId]="booking.bookingId" [log]="booking.log ?? null"></app-booking-history>
        </section>
      }
    </mat-dialog-content>

    <footer class="bv-foot">
      <button mat-stroked-button type="button" class="bv-pdf" (click)="downloadPdf()" [disabled]="!booking || pdfBusy">
        <mat-icon>picture_as_pdf</mat-icon> {{ pdfBusy ? 'Preparing...' : 'Download PDF' }}
      </button>
      <span class="bv-spacer"></span>
      <button mat-button type="button" (click)="close()">Close</button>
      @if (!data.readOnly) {
        <button mat-flat-button type="button" class="bv-edit" (click)="edit()" [disabled]="!booking">
          <mat-icon>edit</mat-icon> Edit booking
        </button>
      }
    </footer>
  `,
  styles: [`
    :host { display: flex; flex-direction: column; max-height: 88vh; color: #101828; }
    .bv-head { display: flex; align-items: center; gap: 12px; padding: 18px 12px 14px 24px; border-bottom: 1px solid #eaecf0; }
    .bv-icon { display: grid; place-items: center; flex: 0 0 40px; width: 40px; height: 40px; border-radius: 10px; background: #eff4ff; color: #1d4ed8; }
    .bv-title { flex: 1; min-width: 0; }
    .bv-title h2 { margin: 0; font-size: 18px; font-weight: 700; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
    .bv-title p { margin: 2px 0 0; font-size: 12.5px; color: #667085; font-family: ui-monospace, monospace; }
    .bv-status { flex-shrink: 0; padding: 3px 10px; border-radius: 999px; font-size: 12px; font-weight: 600; }
    .s-confirmed { background: #ecfdf3; color: #027a48; }
    .s-unconfirmed { background: #f4ebff; color: #6941c6; }
    .s-checkedin { background: #eff8ff; color: #175cd3; }
    .s-checkedout { background: #f2f4f7; color: #344054; }
    .s-cancelled { background: #fef3f2; color: #b42318; }

    .bv-body.mat-mdc-dialog-content { padding: 8px 24px 16px; max-height: none; flex: 1; overflow-y: auto; }
    .bv-section { padding: 14px 0; border-top: 1px solid #f2f4f7; }
    .bv-section:first-child { border-top: none; }
    .bv-section h3 { display: flex; align-items: center; gap: 6px; margin: 0 0 10px; font-size: 13px; font-weight: 700; color: #475467;
                     text-transform: uppercase; letter-spacing: .03em; }
    .bv-section h3 mat-icon { font-size: 18px; width: 18px; height: 18px; color: #98a2b3; }
    .bv-grid { display: grid; grid-template-columns: repeat(auto-fill, minmax(150px, 1fr)); gap: 10px 16px; margin: 0; }
    .bv-grid dt { font-size: 12px; color: #667085; }
    .bv-grid dd { margin: 2px 0 0; font-size: 14px; font-weight: 500; overflow-wrap: anywhere; }
    .bv-grid dd.due { color: #b42318; font-weight: 700; }
    .bv-reg { display: flex; align-items: center; flex-wrap: wrap; gap: 4px 12px; margin-top: 12px; }
    .bv-reg-hint { font-size: 12.5px; color: #667085; }
    .bv-text { margin: 0; font-size: 14px; white-space: pre-line; }
    .bv-reprice { margin-left: auto; height: 30px; font-size: 12.5px; text-transform: none; letter-spacing: 0; }
    .bv-reprice mat-icon { font-size: 16px; width: 16px; height: 16px; color: inherit; }

    .bv-state { display: flex; flex-direction: column; align-items: center; justify-content: center; gap: 8px; min-height: 200px;
                color: #667085; text-align: center; }
    .bv-state mat-icon { font-size: 36px; width: 36px; height: 36px; color: #98a2b3; }
    .bv-state p { margin: 0; }

    .bv-foot { display: flex; justify-content: flex-end; gap: 8px; padding: 12px 16px; border-top: 1px solid #eaecf0; }
    .bv-edit.mat-mdc-unelevated-button:not(:disabled) { background: #1d4ed8; color: #fff; }
    .bv-spacer { flex: 1; }
    .bv-pdf mat-icon { color: #b42318; }
  `]
})
export class BookingViewDialogComponent implements OnInit {
  private bookings = inject(BookingsService);
  private cdr = inject(ChangeDetectorRef);
  private dialog = inject(MatDialog);

  booking: BookingEditDTO | null = null;
  /** Set once the booking was repriced here, so the report can refresh its total. */
  private changed = false;
  error = '';

  constructor(
    private dialogRef: MatDialogRef<BookingViewDialogComponent, BookingViewDialogResult>,
    @Inject(MAT_DIALOG_DATA) public data: BookingViewDialogData
  ) {}

  ngOnInit(): void {
    this.load();
  }

  load(): void {
    this.error = '';
    this.booking = null;
    this.bookings.getBookingDetails(this.data.bookingId).subscribe({
      next: b => { this.booking = b; this.cdr.detectChanges(); },
      error: err => {
        this.error = err?.status === 404 ? 'This booking was not found. It may have been deleted.' : "Couldn't load the booking.";
        this.cdr.detectChanges();
      }
    });
  }

  guestName(): string {
    const g = this.booking?.guest;
    return `${g?.firstName ?? ''} ${g?.lastName ?? ''}`.trim() || 'Guest';
  }

  nights(): number {
    if (!this.booking) return 0;
    const ms = new Date(this.booking.checkOutDate).getTime() - new Date(this.booking.checkInDate).getTime();
    return Math.max(0, Math.round(ms / 86400000));
  }

  balance(): number {
    return Math.max(0, (this.booking?.totalPrice || 0) - (this.booking?.amountPaid || 0));
  }

  statusKey(): string {
    const s = (this.booking?.status || '').toLowerCase();
    if (s === 'cancelled' || s === 'checkedout') return s;
    if (s === 'checkedin' || s === 'checkin') return 'checkedin';
    return this.booking?.isConfirmed === false ? 'unconfirmed' : 'confirmed';
  }

  statusLabel(): string {
    return { confirmed: 'Confirmed', unconfirmed: 'Unconfirmed', checkedin: 'Checked in', checkedout: 'Checked out', cancelled: 'Cancelled' }[this.statusKey()] ?? 'Confirmed';
  }

  pdfBusy = false;

  /** Saves the booking as a PDF (guest, stay, bill with paid and balance, requests). */
  async downloadPdf(): Promise<void> {
    if (!this.booking || this.pdfBusy) return;
    this.pdfBusy = true;
    try {
      await downloadBookingPdf(receiptFromBooking(this.booking));
    } finally {
      this.pdfBusy = false;
      this.cdr.detectChanges();
    }
  }

  readonly registrationHint = REGISTRATION_FORM_HINT;

  /** The German registration form, from the saved booking and guest. */
  printRegistrationForm(): void {
    if (!this.booking) return;
    this.dialog.open<RegistrationFormDialogComponent, RegistrationFormDialogData>(RegistrationFormDialogComponent, {
      width: '460px', maxWidth: '96vw',
      data: { propertyId: this.booking.propertyId, guest: registrationGuest(this.booking, this.booking.guest) }
    });
  }

  /** Change the room charge; the details are reloaded afterwards. */
  reprice(): void {
    this.dialog.open(RepriceDialogComponent, {
      width: '620px', maxWidth: '96vw',
      data: { bookingId: this.data.bookingId } as RepriceDialogData
    }).afterClosed().subscribe(res => {
      if (res) { this.changed = true; this.load(); }
    });
  }

  edit(): void {
    this.dialogRef.close('edit');
  }

  close(): void {
    this.dialogRef.close(this.changed ? 'changed' : undefined);
  }
}
