import { Component, Inject } from '@angular/core';
import { CommonModule } from '@angular/common';
import { MAT_DIALOG_DATA, MatDialogModule, MatDialogRef } from '@angular/material/dialog';
import { MatButtonModule } from '@angular/material/button';
import { MatIconModule } from '@angular/material/icon';

export interface BookingDetailsData {
  room: {
    roomNumber: string;
    roomName: string;
    roomType: string;
    floor?: number;
    capacity?: number;
    status: string;
  };
  propertyName?: string;
  date: Date;
  booking?: {
    type: string;
    guestName: string;
    bookingId: string;
    color: string;
    checkInDate?: Date;
    checkOutDate?: Date;
    guestDetails?: {
      guestId: string;
      firstName: string;
      lastName: string;
      email: string;
      phoneNumber: string;
      nationality: string;
    };
  };
}

@Component({
  selector: 'app-booking-details-dialog',
  standalone: true,
  imports: [CommonModule, MatDialogModule, MatButtonModule, MatIconModule],
  template: `
    <!-- Header: what room/date this is + status at a glance -->
    <header class="dlg-header">
      <div class="dlg-title">
        <h2 mat-dialog-title>Room {{ data.room.roomNumber }}
          <span class="room-type">· {{ data.room.roomType }}</span>
        </h2>
        <p class="dlg-subtitle">
          {{ data.propertyName || 'Unknown Property' }} · {{ data.date | date:'EEE, d MMM y' }}
        </p>
      </div>
      <span class="status-pill" [ngClass]="getStatusClass()">
        <mat-icon>{{ getBookingIcon() }}</mat-icon>
        {{ getStatusLabel() }}
      </span>
      <button mat-icon-button class="dlg-close" aria-label="Close" (click)="close()">
        <mat-icon>close</mat-icon>
      </button>
    </header>

    <mat-dialog-content>
      <!-- Booked: guest + stay summary -->
      <ng-container *ngIf="data.booking">
        <section class="summary">
          <div class="avatar" [ngClass]="getStatusClass()">{{ getInitials() }}</div>
          <div class="summary-main">
            <div class="guest-name">{{ data.booking.guestName }}</div>
            <div class="booking-id">{{ data.booking.bookingId }}</div>
          </div>
        </section>

        <section class="stay" *ngIf="data.booking.checkInDate && data.booking.checkOutDate">
          <div class="stay-date">
            <span class="label">Check-in</span>
            <span class="value">{{ data.booking.checkInDate | date:'EEE, d MMM y' }}</span>
          </div>
          <div class="stay-middle">
            <span class="nights">{{ getNights() }} {{ getNights() === 1 ? 'night' : 'nights' }}</span>
            <span class="line"></span>
          </div>
          <div class="stay-date right">
            <span class="label">Check-out</span>
            <span class="value">{{ data.booking.checkOutDate | date:'EEE, d MMM y' }}</span>
          </div>
        </section>

        <section class="card">
          <h3><mat-icon>person</mat-icon> Guest</h3>
          <div class="info-grid" *ngIf="data.booking.guestDetails">
            <div class="info-item">
              <span class="label">Name</span>
              <span class="value">{{ data.booking.guestDetails.firstName }} {{ data.booking.guestDetails.lastName }}</span>
            </div>
            <div class="info-item">
              <span class="label">Nationality</span>
              <span class="value">{{ data.booking.guestDetails.nationality }}</span>
            </div>
            <div class="info-item">
              <span class="label">Email</span>
              <a class="value email" [href]="'mailto:' + data.booking.guestDetails.email">{{ data.booking.guestDetails.email }}</a>
            </div>
            <div class="info-item">
              <span class="label">Phone</span>
              <a class="value" [href]="'tel:' + data.booking.guestDetails.phoneNumber">{{ data.booking.guestDetails.phoneNumber }}</a>
            </div>
            <div class="info-item">
              <span class="label">Guest ID</span>
              <span class="value mono">{{ data.booking.guestDetails.guestId }}</span>
            </div>
          </div>
          <div class="guest-unavailable" *ngIf="!data.booking.guestDetails">
            <mat-icon>person_off</mat-icon>
            <span>Guest details unavailable</span>
          </div>
        </section>
      </ng-container>

      <!-- Free: friendly empty state -->
      <section class="empty-state" *ngIf="!data.booking">
        <mat-icon>event_available</mat-icon>
        <strong>Available on this date</strong>
        <span>No booking exists for this room on {{ data.date | date:'d MMM y' }}.</span>
      </section>

      <section class="card">
        <h3><mat-icon>hotel</mat-icon> Room</h3>
        <div class="info-grid">
          <div class="info-item">
            <span class="label">Name</span>
            <span class="value">{{ data.room.roomName }}</span>
          </div>
          <div class="info-item">
            <span class="label">Type</span>
            <span class="value">{{ data.room.roomType }}</span>
          </div>
          <div class="info-item" *ngIf="data.room.floor">
            <span class="label">Floor</span>
            <span class="value">{{ data.room.floor }}</span>
          </div>
          <div class="info-item" *ngIf="data.room.capacity">
            <span class="label">Capacity</span>
            <span class="value">{{ data.room.capacity }} {{ data.room.capacity === 1 ? 'guest' : 'guests' }}</span>
          </div>
        </div>
      </section>
    </mat-dialog-content>

    <mat-dialog-actions align="end">
      <button mat-button (click)="close()">Close</button>
      <button mat-flat-button color="primary" *ngIf="!data.booking" (click)="createBooking()">
        <mat-icon>add</mat-icon>
        Create Booking
      </button>
      <button mat-flat-button color="primary" *ngIf="data.booking" (click)="viewFullBooking()">
        <mat-icon>{{ data.booking.type === 'unconfirmed' ? 'task_alt' : 'edit' }}</mat-icon>
        {{ data.booking.type === 'unconfirmed' ? 'Confirm booking' : 'Edit booking' }}
      </button>
    </mat-dialog-actions>
  `,
  styles: [`
    :host {
      display: block;
      /* Status colours, same palette as the planner bars */
      --st-bg: #dcfce7; --st-edge: #16a34a; --st-text: #166534;
    }

    /* ---- Header ---- */
    .dlg-header {
      display: flex;
      align-items: flex-start;
      gap: 12px;
      padding: 20px 12px 16px 24px;
      border-bottom: 1px solid #e2e8f0;
    }
    .dlg-title { flex: 1; min-width: 0; }
    h2[mat-dialog-title] {
      margin: 0;
      padding: 0;
      font-size: 20px;
      font-weight: 700;
      color: #0f172a;
      line-height: 1.3;
    }
    h2[mat-dialog-title]::before { display: none; }
    .room-type { font-weight: 500; color: #64748b; }
    .dlg-subtitle { margin: 2px 0 0; font-size: 13px; color: #64748b; }
    .dlg-close { color: #64748b; flex-shrink: 0; }

    /* ---- Status pill (header) + avatar share the same colours ---- */
    .status-pill {
      display: inline-flex;
      align-items: center;
      gap: 6px;
      margin-top: 2px;
      padding: 4px 12px 4px 8px;
      border-radius: 999px;
      font-size: 12px;
      font-weight: 600;
      white-space: nowrap;
      background: var(--st-bg);
      color: var(--st-text);
      border: 1px solid var(--st-edge);
    }
    .status-pill mat-icon { font-size: 16px; width: 16px; height: 16px; }

    .available   { --st-bg: #dcfce7; --st-edge: #16a34a; --st-text: #166534; }
    .occupied    { --st-bg: #fee2e2; --st-edge: #ef4444; --st-text: #991b1b; }
    .checkin     { --st-bg: #dbeafe; --st-edge: #3b82f6; --st-text: #1e40af; }
    .checkout    { --st-bg: #fef3c7; --st-edge: #f59e0b; --st-text: #92400e; }
    .maintenance { --st-bg: #e2e8f0; --st-edge: #64748b; --st-text: #334155; }

    /* ---- Body ---- */
    mat-dialog-content {
      display: flex;
      flex-direction: column;
      gap: 16px;
      padding: 20px 24px !important;
      max-height: 65vh;
    }

    .summary { display: flex; align-items: center; gap: 14px; }
    .avatar {
      width: 48px; height: 48px;
      border-radius: 50%;
      display: flex; align-items: center; justify-content: center;
      font-size: 17px; font-weight: 700;
      background: var(--st-bg);
      color: var(--st-text);
      border: 1px solid var(--st-edge);
      flex-shrink: 0;
    }
    .summary-main { min-width: 0; }
    .guest-name { font-size: 18px; font-weight: 700; color: #0f172a; }
    .booking-id {
      display: inline-block;
      margin-top: 2px;
      font-family: ui-monospace, 'Courier New', monospace;
      font-size: 12px;
      color: #475569;
      background: #f1f5f9;
      padding: 1px 8px;
      border-radius: 4px;
    }

    /* Stay: check-in --- nights --- check-out */
    .stay {
      display: flex;
      align-items: center;
      gap: 12px;
      padding: 12px 16px;
      background: #f8fafc;
      border: 1px solid #e2e8f0;
      border-radius: 10px;
    }
    .stay-date { display: flex; flex-direction: column; gap: 2px; }
    .stay-date.right { text-align: right; }
    .stay-date .value { font-size: 14px; font-weight: 600; color: #0f172a; }
    .stay-middle {
      flex: 1;
      display: flex;
      flex-direction: column;
      align-items: center;
      gap: 4px;
      min-width: 56px;
    }
    .nights { font-size: 12px; font-weight: 600; color: #475569; }
    .line { width: 100%; height: 2px; background: var(--st-edge); border-radius: 2px; opacity: 0.6; }

    /* Cards */
    .card {
      border: 1px solid #e2e8f0;
      border-radius: 10px;
      padding: 14px 16px;
    }
    .card h3 {
      display: flex;
      align-items: center;
      gap: 6px;
      margin: 0 0 12px;
      font-size: 13px;
      font-weight: 700;
      letter-spacing: 0.4px;
      text-transform: uppercase;
      color: #475569;
    }
    .card h3 mat-icon { font-size: 18px; width: 18px; height: 18px; color: #64748b; }

    .info-grid { display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); gap: 12px 20px; }
    .info-item { display: flex; flex-direction: column; gap: 2px; min-width: 0; }
    .label {
      font-size: 11px;
      font-weight: 600;
      color: #94a3b8;
      text-transform: uppercase;
      letter-spacing: 0.5px;
    }
    .value { font-size: 14px; color: #0f172a; overflow-wrap: anywhere; }
    a.value { color: #2563eb; text-decoration: none; }
    a.value:hover { text-decoration: underline; }
    .mono { font-family: ui-monospace, 'Courier New', monospace; }

    .guest-unavailable {
      display: flex; align-items: center; gap: 8px;
      color: #94a3b8; font-size: 13px; font-style: italic;
    }

    .empty-state {
      display: flex; flex-direction: column; align-items: center; gap: 4px;
      padding: 20px; text-align: center;
      color: #64748b; font-size: 13px;
      background: #f0fdf4; border: 1px dashed #86efac; border-radius: 10px;
    }
    .empty-state mat-icon { font-size: 36px; width: 36px; height: 36px; color: #16a34a; }
    .empty-state strong { font-size: 15px; color: #166534; }

    /* ---- Actions ---- */
    mat-dialog-actions {
      padding: 12px 24px 16px !important;
      gap: 8px;
      border-top: 1px solid #e2e8f0;
    }
    mat-dialog-actions mat-icon { margin-right: 4px; }

    /* ---- Phones ---- */
    @media (max-width: 520px) {
      .dlg-header { flex-wrap: wrap; padding-left: 16px; }
      .status-pill { order: 3; margin-left: 0; }
      mat-dialog-content { padding: 16px !important; }
      .info-grid { grid-template-columns: 1fr; }
      .stay { flex-wrap: wrap; }
      .stay-middle { order: 3; flex-basis: 100%; flex-direction: row; justify-content: center; }
      .line { display: none; }
    }
  `]
})
export class BookingDetailsDialogComponent {
  constructor(
    public dialogRef: MatDialogRef<BookingDetailsDialogComponent>,
    @Inject(MAT_DIALOG_DATA) public data: BookingDetailsData
  ) {}

  getBookingIcon(): string {
    if (!this.data.booking) return 'event_available';

    switch (this.data.booking.type) {
      case 'checkin': return 'login';
      case 'checkout': return 'logout';
      case 'maintenance': return 'build';
      case 'unconfirmed': return 'hourglass_top';
      default: return 'person';
    }
  }

  /** Maps a booking type to one of the colour classes; "confirmed" (and anything unknown) shows as occupied, like the planner bar. */
  getStatusClass(): string {
    if (!this.data.booking) return 'available';
    const t = this.data.booking.type;
    if (t === 'unconfirmed') return 'checkout'; // amber pill, same family as the unconfirmed bar
    return t === 'checkin' || t === 'checkout' || t === 'maintenance' ? t : 'occupied';
  }

  getStatusLabel(): string {
    if (!this.data.booking) return 'Available';

    switch (this.data.booking.type) {
      case 'checkin': return 'Check-in';
      case 'checkout': return 'Check-out';
      case 'maintenance': return 'Maintenance';
      case 'unconfirmed': return 'Unconfirmed';
      default: return 'Occupied';
    }
  }

  getInitials(): string {
    const name = (this.data.booking?.guestName || '').trim();
    if (!name) return '?';
    const parts = name.split(/\s+/);
    return (parts[0][0] + (parts.length > 1 ? parts[parts.length - 1][0] : '')).toUpperCase();
  }

  getNights(): number {
    const b = this.data.booking;
    if (!b?.checkInDate || !b?.checkOutDate) return 0;
    const ms = new Date(b.checkOutDate).getTime() - new Date(b.checkInDate).getTime();
    return Math.max(1, Math.round(ms / 86400000));
  }

  close(): void {
    this.dialogRef.close();
  }

  createBooking(): void {
    // TODO: Navigate to booking creation page or open booking form dialog
    console.log('Create booking for room:', this.data.room.roomNumber, 'on', this.data.date);
    this.dialogRef.close({ action: 'create', room: this.data.room, date: this.data.date });
  }

  viewFullBooking(): void {
    // TODO: Navigate to booking details page
    console.log('View booking:', this.data.booking?.bookingId);
    this.dialogRef.close({ action: 'view', bookingId: this.data.booking?.bookingId });
  }
}
