import { ChangeDetectorRef, Component, Inject, OnInit, inject } from '@angular/core';
import { CommonModule, DecimalPipe, DatePipe } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { MAT_DIALOG_DATA, MatDialogModule, MatDialogRef } from '@angular/material/dialog';
import { MatButtonModule } from '@angular/material/button';
import { MatIconModule } from '@angular/material/icon';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { BookingEditDTO, BookingsService, RepriceMode, RepriceResponse } from '../services/bookings.service';
import { RoomsService } from '../../services/rooms.service';
import { getCurrentUserId } from '../../core/auth/current-user';

export interface RepriceDialogData {
  bookingId: string;
}

const PAID_STATUS_ID = '50000000000000013';
const REASONS = ['Early check-out', 'Rate correction', 'Goodwill discount', 'Room upgrade', 'Room downgrade', 'Corporate rate'];

/**
 * Reprice a booking's room bill: a new nightly rate (x nights), a discount, or a new total, with a reason. The preview uses
 * the same maths as the API (RepriceRules) and shows the balance or overpayment that results. Closes with the API's answer.
 */
@Component({
  selector: 'app-reprice-dialog',
  standalone: true,
  imports: [CommonModule, DecimalPipe, DatePipe, FormsModule, MatDialogModule, MatButtonModule, MatIconModule,
    MatFormFieldModule, MatInputModule, MatProgressSpinnerModule],
  template: `
    <header class="rp-head">
      <span class="rp-icon"><mat-icon>price_change</mat-icon></span>
      <div class="rp-title">
        <h2>Reprice room bill</h2>
        <p>
          @if (booking) { Room {{ booking.roomNumber }} · {{ guestName() }} · {{ nights }} {{ nights === 1 ? 'night' : 'nights' }} }
          @else { Booking {{ data.bookingId }} }
        </p>
      </div>
      <button mat-icon-button type="button" (click)="ref.close()" [disabled]="saving" aria-label="Close"><mat-icon>close</mat-icon></button>
    </header>

    <mat-dialog-content class="rp-body">
      @if (loadError) {
        <p class="notice error"><mat-icon>error_outline</mat-icon> {{ loadError }}</p>
      } @else if (!booking) {
        <div class="center"><mat-spinner diameter="32"></mat-spinner></div>
      } @else if (isCancelled()) {
        <p class="notice error"><mat-icon>block</mat-icon> This booking is cancelled, so its price can't be changed.</p>
      } @else {
        <div class="rp-now">
          <div><span class="label">Current total</span><span class="value">{{ currentTotal | number:'1.2-2' }}</span></div>
          <div><span class="label">Per night</span><span class="value">{{ currentTotal / nights | number:'1.2-2' }}</span></div>
          <div><span class="label">Paid</span><span class="value">{{ paid | number:'1.2-2' }}@if (markedPaid) { <small> · Paid</small> }</span></div>
          <div><span class="label">Stay</span><span class="value">{{ booking.checkInDate | date:'d MMM':'UTC' }} – {{ booking.checkOutDate | date:'d MMM':'UTC' }}</span></div>
        </div>

        <div class="rp-modes" role="radiogroup" aria-label="How to reprice">
          @for (m of modes; track m.id) {
            <button type="button" role="radio" class="rp-mode" [class.active]="mode === m.id" [attr.aria-checked]="mode === m.id" (click)="mode = m.id">
              <mat-icon>{{ m.icon }}</mat-icon>
              <span>{{ m.label }}</span>
            </button>
          }
        </div>

        @switch (mode) {
          @case ('rate') {
            <div class="rp-row">
              <mat-form-field appearance="outline" subscriptSizing="dynamic">
                <mat-label>New price per night</mat-label>
                <input matInput type="number" min="0" step="0.01" [(ngModel)]="rate" name="rate" cdkFocusInitial />
                <mat-hint>× {{ nights }} {{ nights === 1 ? 'night' : 'nights' }}</mat-hint>
              </mat-form-field>
              @if (roomRate !== null && roomRate !== rate) {
                <button mat-stroked-button type="button" (click)="rate = roomRate">
                  <mat-icon>meeting_room</mat-icon> Use room rate ({{ roomRate | number:'1.0-2' }})
                </button>
              }
            </div>
          }
          @case ('discount') {
            <div class="rp-row">
              <div class="rp-seg" role="radiogroup" aria-label="Discount type">
                <button type="button" [class.active]="discountKind === 'percent'" (click)="discountKind = 'percent'">%</button>
                <button type="button" [class.active]="discountKind === 'amount'" (click)="discountKind = 'amount'">Amount</button>
              </div>
              <mat-form-field appearance="outline" subscriptSizing="dynamic">
                <mat-label>{{ discountKind === 'percent' ? 'Discount %' : 'Discount amount' }}</mat-label>
                <input matInput type="number" min="0" [max]="discountKind === 'percent' ? 100 : currentTotal" step="0.01"
                       [(ngModel)]="discount" name="discount" />
                <mat-hint>Off the current total of {{ currentTotal | number:'1.2-2' }}</mat-hint>
              </mat-form-field>
            </div>
            <div class="rp-quick">
              @for (p of [5, 10, 15, 20, 25]; track p) {
                <button type="button" (click)="discountKind = 'percent'; discount = p">{{ p }}%</button>
              }
            </div>
          }
          @case ('total') {
            <div class="rp-row">
              <mat-form-field appearance="outline" subscriptSizing="dynamic">
                <mat-label>New total</mat-label>
                <input matInput type="number" min="0" step="0.01" [(ngModel)]="total" name="total" />
              </mat-form-field>
            </div>
          }
        }

        <!-- Preview -->
        @let next = newTotal();
        @if (next !== null) {
          <div class="rp-preview" [class.up]="next > currentTotal" [class.down]="next < currentTotal">
            <span class="old">{{ currentTotal | number:'1.2-2' }}</span>
            <mat-icon>arrow_forward</mat-icon>
            <span class="new">{{ next | number:'1.2-2' }}</span>
            <span class="diff">{{ next - currentTotal > 0 ? '+' : '' }}{{ next - currentTotal | number:'1.2-2' }}</span>
          </div>
          @let s = settle(next);
          @if (s.due > 0) {
            <p class="notice warn"><mat-icon>payments</mat-icon> Balance due after this change: <b>{{ s.due | number:'1.2-2' }}</b>
              @if (markedPaid) { (the booking will no longer be marked Paid) }</p>
          } @else if (s.over > 0) {
            <p class="notice warn"><mat-icon>currency_exchange</mat-icon> The guest has paid <b>{{ s.over | number:'1.2-2' }}</b> more than the new total. A refund may be due.</p>
          } @else if (paid > 0 || markedPaid) {
            <p class="notice ok"><mat-icon>check_circle</mat-icon> Fully paid at the new price.</p>
          }
        } @else if (inputError()) {
          <p class="notice error"><mat-icon>error_outline</mat-icon> {{ inputError() }}</p>
        }

        <mat-form-field appearance="outline" class="full" subscriptSizing="dynamic">
          <mat-label>Reason (kept in the booking history)</mat-label>
          <textarea matInput rows="2" maxlength="300" [(ngModel)]="reason" name="reason"></textarea>
          <mat-hint align="end">{{ reason.length }}/300</mat-hint>
        </mat-form-field>
        <div class="rp-quick">
          @for (r of reasons; track r) { <button type="button" (click)="reason = r">{{ r }}</button> }
        </div>

        @if (error) { <p class="notice error"><mat-icon>error_outline</mat-icon> {{ error }}</p> }
      }
    </mat-dialog-content>

    <footer class="rp-foot">
      <button mat-button type="button" (click)="ref.close()" [disabled]="saving">Cancel</button>
      <button mat-flat-button type="button" class="rp-save" (click)="save()" [disabled]="!canSave()">
        <mat-icon>price_check</mat-icon> {{ saving ? 'Saving...' : 'Reprice' }}
      </button>
    </footer>
  `,
  styles: [`
    :host { display: flex; flex-direction: column; max-height: 90vh; color: #101828; }
    .rp-head { display: flex; align-items: center; gap: 12px; padding: 18px 12px 14px 24px; border-bottom: 1px solid #eaecf0; }
    .rp-icon { display: grid; place-items: center; flex: 0 0 40px; width: 40px; height: 40px; border-radius: 10px; background: #fef6ee; color: #c4320a; }
    .rp-title { flex: 1; min-width: 0; }
    .rp-title h2 { margin: 0; font-size: 18px; font-weight: 700; }
    .rp-title p { margin: 2px 0 0; font-size: 13px; color: #667085; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }

    .rp-body.mat-mdc-dialog-content { padding: 16px 24px; max-height: none; flex: 1; overflow-y: auto; display: flex; flex-direction: column; gap: 14px; }
    .center { display: flex; justify-content: center; padding: 32px; }

    .rp-now { display: grid; grid-template-columns: repeat(4, minmax(0, 1fr)); gap: 12px; padding: 12px 16px; background: #f8fafc;
              border: 1px solid #e2e8f0; border-radius: 10px; }
    .rp-now > div { display: flex; flex-direction: column; gap: 2px; min-width: 0; }
    .label { font-size: 11px; font-weight: 600; color: #94a3b8; text-transform: uppercase; letter-spacing: .5px; }
    .value { font-size: 15px; font-weight: 600; font-variant-numeric: tabular-nums; }
    .value small { font-size: 11px; color: #027a48; font-weight: 700; }

    .rp-modes { display: grid; grid-template-columns: repeat(3, 1fr); gap: 8px; }
    .rp-mode { display: flex; align-items: center; justify-content: center; gap: 6px; padding: 10px; border: 1px solid #eaecf0; border-radius: 10px;
               background: #fff; font: inherit; font-size: 13.5px; font-weight: 600; color: #344054; cursor: pointer; }
    .rp-mode:hover { background: #f9fafb; }
    .rp-mode.active { border-color: #1d4ed8; background: #eff4ff; color: #1d4ed8; box-shadow: 0 0 0 1px #1d4ed8 inset; }
    .rp-mode mat-icon { font-size: 18px; width: 18px; height: 18px; }

    .rp-row { display: flex; align-items: flex-start; gap: 12px; flex-wrap: wrap; }
    .rp-row mat-form-field { flex: 1; min-width: 180px; }
    .rp-row > button { margin-top: 8px; }
    .rp-seg { display: inline-flex; margin-top: 8px; border: 1px solid #d0d5dd; border-radius: 8px; overflow: hidden; }
    .rp-seg button { padding: 8px 14px; border: none; background: #fff; font: inherit; font-size: 13px; font-weight: 600; color: #344054; cursor: pointer; }
    .rp-seg button + button { border-left: 1px solid #d0d5dd; }
    .rp-seg button.active { background: #eff4ff; color: #1d4ed8; }

    .rp-quick { display: flex; flex-wrap: wrap; gap: 6px; margin-top: -6px; }
    .rp-quick button { padding: 3px 10px; border: 1px solid #eaecf0; border-radius: 999px; background: #fff; font: inherit; font-size: 12px;
                       color: #475467; cursor: pointer; }
    .rp-quick button:hover { background: #f2f4f7; }

    .rp-preview { display: flex; align-items: center; gap: 10px; padding: 12px 16px; border-radius: 10px; background: #f8fafc; border: 1px solid #e2e8f0;
                  font-variant-numeric: tabular-nums; }
    .rp-preview .old { color: #98a2b3; text-decoration: line-through; }
    .rp-preview mat-icon { color: #98a2b3; font-size: 18px; width: 18px; height: 18px; }
    .rp-preview .new { font-size: 20px; font-weight: 700; }
    .rp-preview .diff { margin-left: auto; padding: 2px 10px; border-radius: 999px; font-size: 12.5px; font-weight: 700; }
    .rp-preview.up .diff { background: #fef3f2; color: #b42318; }
    .rp-preview.down .diff { background: #ecfdf3; color: #027a48; }

    .full { width: 100%; }
    .notice { display: flex; align-items: flex-start; gap: 8px; margin: 0; padding: 10px 12px; border-radius: 10px; font-size: 13px; }
    .notice mat-icon { font-size: 18px; width: 18px; height: 18px; flex-shrink: 0; }
    .notice.warn { background: #fffaeb; color: #93370d; }
    .notice.error { background: #fef3f2; color: #b42318; }
    .notice.ok { background: #ecfdf3; color: #027a48; }

    .rp-foot { display: flex; justify-content: flex-end; gap: 8px; padding: 12px 16px; border-top: 1px solid #eaecf0; }
    .rp-save.mat-mdc-unelevated-button:not(:disabled) { background: #1d4ed8; color: #fff; }

    @media (max-width: 560px) {
      .rp-now { grid-template-columns: repeat(2, minmax(0, 1fr)); }
      .rp-modes { grid-template-columns: 1fr; }
    }
  `]
})
export class RepriceDialogComponent implements OnInit {
  private bookings = inject(BookingsService);
  private rooms = inject(RoomsService);
  private cdr = inject(ChangeDetectorRef);

  readonly modes: { id: RepriceMode; label: string; icon: string }[] = [
    { id: 'rate', label: 'Nightly rate', icon: 'nights_stay' },
    { id: 'discount', label: 'Discount', icon: 'sell' },
    { id: 'total', label: 'New total', icon: 'edit' }
  ];
  readonly reasons = REASONS;

  booking: BookingEditDTO | null = null;
  loadError = '';
  error = '';
  saving = false;

  nights = 1;
  currentTotal = 0;
  paid = 0;
  markedPaid = false;
  /** The room's current rate in Rooms Master, when it has one. */
  roomRate: number | null = null;

  mode: RepriceMode = 'rate';
  rate: number | null = null;
  discountKind: 'percent' | 'amount' = 'percent';
  discount: number | null = null;
  total: number | null = null;
  reason = '';

  constructor(public ref: MatDialogRef<RepriceDialogComponent, RepriceResponse>, @Inject(MAT_DIALOG_DATA) public data: RepriceDialogData) {}

  ngOnInit(): void {
    this.bookings.getBookingDetails(this.data.bookingId).subscribe({
      next: b => {
        this.booking = b;
        const ms = new Date(b.checkOutDate).setUTCHours(0, 0, 0, 0) - new Date(b.checkInDate).setUTCHours(0, 0, 0, 0);
        this.nights = Math.max(1, Math.round(ms / 86400000));
        this.currentTotal = Number(b.totalPrice) || 0;
        this.paid = Number(b.amountPaid) || 0;
        this.markedPaid = String(b.paymentStatusId) === PAID_STATUS_ID;
        this.rate = Math.round(this.currentTotal / this.nights * 100) / 100;
        this.total = this.currentTotal;
        this.loadRoomRate(b);
        this.cdr.detectChanges();
      },
      error: err => {
        this.loadError = err?.status === 404 ? 'This booking was not found.' : "Couldn't load the booking.";
        this.cdr.detectChanges();
      }
    });
  }

  guestName(): string {
    const g = this.booking?.guest;
    return `${g?.firstName ?? ''} ${g?.lastName ?? ''}`.trim() || 'Guest';
  }

  isCancelled(): boolean {
    return (this.booking?.status || '').toLowerCase() === 'cancelled';
  }

  /** The new total for the inputs (same maths as the API), or null when they're incomplete or invalid. */
  newTotal(): number | null {
    const round = (n: number) => Math.round(n * 100) / 100;
    switch (this.mode) {
      case 'rate':
        return this.rate !== null && this.rate >= 0 ? round(this.rate * this.nights) : null;
      case 'discount': {
        const d = this.discount;
        if (d === null || d <= 0) return null;
        if (this.discountKind === 'percent') return d > 100 ? null : round(this.currentTotal * (1 - d / 100));
        return d > this.currentTotal ? null : round(this.currentTotal - d);
      }
      default:
        return this.total !== null && this.total >= 0 ? round(this.total) : null;
    }
  }

  inputError(): string {
    if (this.mode === 'discount' && this.discount !== null) {
      if (this.discountKind === 'percent' && this.discount > 100) return 'The discount can\'t be more than 100%.';
      if (this.discountKind === 'amount' && this.discount > this.currentTotal) return 'The discount can\'t be more than the current total.';
    }
    return '';
  }

  /** Balance and overpayment at a new total (same rule as RepriceRules.Settle on the API). */
  settle(newTotal: number): { due: number; over: number } {
    const paid = this.markedPaid ? Math.max(this.paid, this.currentTotal) : this.paid;
    return { due: Math.max(0, newTotal - paid), over: Math.max(0, paid - newTotal) };
  }

  canSave(): boolean {
    const next = this.newTotal();
    return !!this.booking && !this.isCancelled() && !this.saving && next !== null
      && Math.abs(next - this.currentTotal) >= 0.005 && this.reason.trim().length > 0;
  }

  save(): void {
    if (!this.canSave() || !this.booking) return;
    this.saving = true;
    this.error = '';
    const percent = this.mode === 'discount' && this.discountKind === 'percent';
    this.bookings.repriceBooking(this.booking.bookingId, {
      userId: getCurrentUserId(),
      mode: this.mode,
      ratePerNight: this.mode === 'rate' ? this.rate : null,
      discountPercent: percent ? this.discount : null,
      discountAmount: this.mode === 'discount' && !percent ? this.discount : null,
      newTotal: this.mode === 'total' ? this.total : null,
      reason: this.reason.trim()
    }).subscribe({
      next: res => this.ref.close(res),
      error: err => {
        this.saving = false;
        this.error = err?.error?.message || "Couldn't reprice the booking.";
        this.cdr.detectChanges();
      }
    });
  }

  private loadRoomRate(b: BookingEditDTO): void {
    if (!b.propertyId) return;
    this.rooms.getRoomsByProperty(b.propertyId).subscribe({
      next: rooms => {
        const room = rooms.find(r => String(r.roomCode).toLowerCase() === String(b.roomNumber).toLowerCase());
        this.roomRate = room?.pricePerNight ?? null;
        this.cdr.detectChanges();
      },
      error: () => { /* the room rate is only a suggestion */ }
    });
  }
}
