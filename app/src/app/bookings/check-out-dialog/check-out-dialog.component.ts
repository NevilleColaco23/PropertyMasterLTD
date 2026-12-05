import { ChangeDetectorRef, Component, Inject, OnInit, inject } from '@angular/core';
import { CommonModule, DatePipe } from '@angular/common';
import { FormBuilder, ReactiveFormsModule } from '@angular/forms';
import { MAT_DIALOG_DATA, MatDialog, MatDialogModule, MatDialogRef } from '@angular/material/dialog';
import { MatButtonModule } from '@angular/material/button';
import { MatIconModule } from '@angular/material/icon';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { MatSelectModule } from '@angular/material/select';
import { MatCheckboxModule } from '@angular/material/checkbox';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { BookingsService, BookingEditDTO, CheckOutPayload, PAYMENT_STATUSES, PAYMENT_METHODS } from '../services/bookings.service';
import { BookingHistoryComponent } from '../booking-history/booking-history.component';
import { getCurrentUserId } from '../../core/auth/current-user';
import { RepriceDialogComponent, RepriceDialogData } from '../reprice-dialog/reprice-dialog.component';
import { downloadBookingPdf, receiptFromBooking } from '../booking-entry/booking-pdf';

export interface CheckOutDialogData {
  bookingId: string;
}

/** Closes with { checkedOut: true } after a successful check-out, or nothing when dismissed. */
@Component({
  selector: 'app-check-out-dialog',
  standalone: true,
  imports: [CommonModule, DatePipe, ReactiveFormsModule, MatDialogModule, MatButtonModule, MatIconModule,
    MatFormFieldModule, MatInputModule, MatSelectModule, MatCheckboxModule, MatProgressSpinnerModule, BookingHistoryComponent],
  template: `
    <h2 mat-dialog-title>
      Check out
      @if (booking) { <span class="sub">· Room {{ booking.roomNumber }}</span> }
    </h2>

    <mat-dialog-content>
      @if (loading) {
        <div class="center"><mat-spinner diameter="32"></mat-spinner></div>
      } @else if (loadError) {
        <p class="notice error"><mat-icon>error_outline</mat-icon> {{ loadError }}</p>
      } @else if (booking) {
        <div class="stay">
          <div><span class="label">Guest</span><span class="value">{{ guestName }}</span></div>
          <div><span class="label">Arrived</span><span class="value">{{ booking.checkInDate | date:'d MMM y':'UTC' }}</span></div>
          <div><span class="label">Booked until</span><span class="value">{{ booking.checkOutDate | date:'d MMM y':'UTC' }}</span></div>
          <div><span class="label">Booking</span><span class="value mono">{{ booking.bookingId }}</span></div>
        </div>

        @if (blockedReason) {
          <p class="notice error"><mat-icon>block</mat-icon> {{ blockedReason }}</p>
        } @else {
          <h3 class="bill-head">Bill
            <button mat-stroked-button type="button" class="reprice-btn" (click)="reprice()" [disabled]="saving">
              <mat-icon>price_change</mat-icon> Reprice
            </button>
          </h3>
          <div class="bill">
            <div><span class="label">Total</span><span class="value">{{ booking.totalPrice | number:'1.0-2' }}</span></div>
            <div><span class="label">Paid so far</span><span class="value">{{ paidBefore | number:'1.0-2' }}</span></div>
            <div [class.due]="balanceDue > 0">
              <span class="label">Balance due</span>
              <span class="value">{{ balanceDue | number:'1.0-2' }}</span>
            </div>
          </div>

          @if (isEarly) {
            <p class="notice warn">
              <mat-icon>schedule</mat-icon>
              Booked until {{ booking.checkOutDate | date:'d MMM':'UTC' }}. Checking out early shortens the stay, so the room is free from today.
              <mat-checkbox [formControl]="earlyCtrl" class="tick">Check out early anyway</mat-checkbox>
            </p>
          }

          <form [formGroup]="form" (ngSubmit)="submit()" id="checkOutForm">
            <h3>Payment received <span class="optional">(optional)</span></h3>
            <div class="grid">
              <mat-form-field appearance="outline"><mat-label>Amount received</mat-label>
                <input matInput formControlName="amountReceived" type="number" min="0" /></mat-form-field>
              <mat-form-field appearance="outline"><mat-label>Method</mat-label>
                <mat-select formControlName="paymentMethod">
                  <mat-option [value]="''">-</mat-option>
                  @for (m of paymentMethods; track m) { <mat-option [value]="m">{{ m }}</mat-option> }
                </mat-select></mat-form-field>
            </div>

            @if (balanceAfter > 0) {
              <p class="notice warn">
                <mat-icon>payments</mat-icon>
                {{ balanceAfter | number:'1.0-2' }} would still be unpaid.
                <mat-checkbox [formControl]="balanceCtrl" class="tick">Check out with balance due</mat-checkbox>
              </p>
            }

            <h3>Notes <span class="optional">(optional)</span></h3>
            <mat-form-field appearance="outline" class="full"><mat-label>Room condition, items left behind...</mat-label>
              <textarea matInput rows="2" maxlength="500" formControlName="notes"></textarea></mat-form-field>
          </form>

          @if (error) { <p class="notice error"><mat-icon>error_outline</mat-icon> {{ error }}</p> }
        }

        <app-booking-history class="history" [log]="booking.log ?? []"></app-booking-history>
      }
    </mat-dialog-content>

    <mat-dialog-actions align="end">
      @if (booking) {
        <button mat-stroked-button type="button" class="pdf-btn" (click)="downloadPdf()" [disabled]="pdfBusy">
          <mat-icon>picture_as_pdf</mat-icon> {{ pdfBusy ? 'Preparing...' : 'Download PDF' }}
        </button>
        <span class="actions-spacer"></span>
      }
      <button mat-button type="button" (click)="ref.close()" [disabled]="saving">
        {{ blockedReason ? 'Close' : 'Cancel' }}
      </button>
      @if (booking && !blockedReason) {
        <button mat-flat-button color="primary" type="submit" form="checkOutForm" [disabled]="saving || !canSubmit">
          <mat-icon>logout</mat-icon> {{ saving ? 'Checking out...' : 'Check out' }}
        </button>
      }
    </mat-dialog-actions>
  `,
  styles: [`
    h2 .sub { font-weight: 500; color: #64748b; }
    .bill-head { display: flex; align-items: center; justify-content: space-between; gap: 8px; }
    .reprice-btn { height: 30px; font-size: 12.5px; text-transform: none; letter-spacing: 0; }
    .reprice-btn mat-icon { font-size: 16px; width: 16px; height: 16px; }
    .pdf-btn mat-icon { color: #b42318; }
    .actions-spacer { flex: 1; }
    mat-dialog-content { max-height: 70vh; min-width: min(560px, 86vw); }
    .center { display: flex; justify-content: center; padding: 32px; }
    h3 { margin: 18px 0 8px; font-size: 13px; font-weight: 700; letter-spacing: .4px; text-transform: uppercase; color: #475569; }
    .optional { font-weight: 500; text-transform: none; letter-spacing: 0; color: #94a3b8; }

    .stay, .bill { display: grid; gap: 12px; padding: 12px 16px; background: #f8fafc; border: 1px solid #e2e8f0; border-radius: 10px; }
    .stay { grid-template-columns: repeat(4, minmax(0, 1fr)); }
    .bill { grid-template-columns: repeat(3, minmax(0, 1fr)); }
    .stay > div, .bill > div { display: flex; flex-direction: column; gap: 2px; min-width: 0; }
    .label { font-size: 11px; font-weight: 600; color: #94a3b8; text-transform: uppercase; letter-spacing: .5px; }
    .value { font-size: 14px; font-weight: 600; color: #0f172a; overflow-wrap: anywhere; }
    .mono { font-family: ui-monospace, 'Courier New', monospace; font-size: 12px; }
    .bill .due .value { color: #b42318; }

    .grid { display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); gap: 0 16px; }
    .full { width: 100%; }

    .notice { display: flex; align-items: center; flex-wrap: wrap; gap: 8px; margin: 12px 0 0; padding: 10px 12px;
              border-radius: 8px; font-size: 13px; }
    .notice mat-icon { font-size: 18px; width: 18px; height: 18px; flex-shrink: 0; }
    .notice.warn { background: #fffaeb; color: #93370d; }
    .notice.error { background: #fef3f2; color: #b42318; }
    .tick { margin-left: auto; }
    .history { margin-top: 16px; }

    @media (max-width: 560px) {
      .stay { grid-template-columns: repeat(2, minmax(0, 1fr)); }
      .grid { grid-template-columns: 1fr; }
    }
  `]
})
export class CheckOutDialogComponent implements OnInit {
  readonly paymentMethods = PAYMENT_METHODS;

  booking: BookingEditDTO | null = null;
  loading = true;
  loadError = '';
  saving = false;
  error = '';

  private fb = inject(FormBuilder);
  private cdr = inject(ChangeDetectorRef);
  private dialog = inject(MatDialog);

  earlyCtrl = this.fb.nonNullable.control(false);
  balanceCtrl = this.fb.nonNullable.control(false);

  form = this.fb.nonNullable.group({
    amountReceived: [null as number | null],
    paymentMethod: [''],
    notes: ['']
  });

  constructor(
    private bookings: BookingsService,
    public ref: MatDialogRef<CheckOutDialogComponent, { checkedOut: boolean }>,
    @Inject(MAT_DIALOG_DATA) public data: CheckOutDialogData
  ) {}

  ngOnInit(): void {
    this.load();
  }

  pdfBusy = false;

  /** Saves the booking and its bill (as it stands now) as a PDF, e.g. to give the guest at check-out. */
  async downloadPdf(): Promise<void> {
    if (!this.booking || this.pdfBusy) return;
    this.pdfBusy = true;
    this.cdr.markForCheck();
    try {
      await downloadBookingPdf(receiptFromBooking(this.booking));
    } finally {
      this.pdfBusy = false;
      this.cdr.markForCheck();
    }
  }

  /** Change the room charge before checking out (e.g. an early check-out); the bill is reloaded afterwards. */
  reprice(): void {
    if (!this.booking) return;
    this.dialog.open(RepriceDialogComponent, {
      width: '620px', maxWidth: '96vw',
      data: { bookingId: this.booking.bookingId } as RepriceDialogData
    }).afterClosed().subscribe(res => { if (res) this.load(); });
  }

  private load(): void {
    // Applied after the current change-detection pass, never during it (see the check-in dialog for why)
    this.bookings.getBookingDetails(this.data.bookingId).subscribe({
      next: b => this.afterRender(() => { this.booking = b; this.loading = false; }),
      error: err => this.afterRender(() => {
        console.error('Check-out: could not load the booking', err);
        this.loadError = err?.status === 404 ? 'This booking was not found.' : 'Could not load this booking.';
        this.loading = false;
      })
    });
  }

  private afterRender(apply: () => void): void {
    Promise.resolve().then(() => {
      apply();
      this.cdr.markForCheck();
    });
  }

  get guestName(): string {
    const g = this.booking?.guest;
    return g ? `${g.firstName} ${g.lastName}`.trim() || 'Guest' : '';
  }

  get paidBefore(): number { return this.booking?.amountPaid ?? 0; }

  get received(): number {
    const v = Number(this.form.controls.amountReceived.value);
    return v > 0 ? v : 0;
  }

  /** Marked Paid (or paid in full) means nothing is owed. Mirrors the server rule. */
  private settled(): boolean {
    return this.booking?.paymentStatusId === PAYMENT_STATUSES[0].id;
  }

  /** Owed before taking any payment now */
  get balanceDue(): number {
    if (!this.booking || this.settled()) return 0;
    return Math.max(0, Math.round((this.booking.totalPrice - this.paidBefore) * 100) / 100);
  }

  /** Still owed after the payment typed in */
  get balanceAfter(): number {
    return Math.max(0, Math.round((this.balanceDue - this.received) * 100) / 100);
  }

  get isEarly(): boolean {
    return !!this.booking && this.dayDiff(this.booking.checkOutDate.slice(0, 10), this.localToday()) > 0;
  }

  get blockedReason(): string {
    const s = this.booking?.status;
    if (!this.booking) return '';
    if (s === 'cancelled') return "This booking is cancelled, so it can't be checked out.";
    if (s === 'checkedout') return 'This guest is already checked out.';
    if (s !== 'checkedin' && s !== 'checkin') return "This guest hasn't been checked in yet. Check them in first.";
    return '';
  }

  /** The button is off until the staff have ticked what needs confirming */
  get canSubmit(): boolean {
    return (!this.isEarly || this.earlyCtrl.value) && (this.balanceAfter === 0 || this.balanceCtrl.value);
  }

  submit(): void {
    if (this.saving || !this.booking || !this.canSubmit) return;
    this.error = '';
    const v = this.form.getRawValue();
    const amount = this.received > 0 ? this.received : null;

    const payload: CheckOutPayload = {
      userId: getCurrentUserId(),
      localDate: this.localToday(),
      earlyCheckOutConfirmed: this.earlyCtrl.value,
      balanceDueConfirmed: this.balanceCtrl.value,
      amountReceived: amount,
      paymentMethod: amount && v.paymentMethod ? v.paymentMethod : null,
      notes: v.notes.trim()
    };

    this.saving = true;
    this.bookings.checkOut(this.booking.bookingId, payload).subscribe({
      next: () => this.ref.close({ checkedOut: true }),
      error: err => {
        this.saving = false;
        this.error = err?.error?.message || 'Could not check out. Please try again.';
      }
    });
  }

  private localToday(): string {
    const d = new Date();
    return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`;
  }

  /** a - b in days, both yyyy-MM-dd. */
  private dayDiff(a: string, b: string): number {
    return Math.round((Date.parse(a + 'T00:00:00Z') - Date.parse(b + 'T00:00:00Z')) / 86400000);
  }
}
