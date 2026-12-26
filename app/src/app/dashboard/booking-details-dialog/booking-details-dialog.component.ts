import { Component, Inject } from '@angular/core';
import { CommonModule } from '@angular/common';
import { MAT_DIALOG_DATA, MatDialogModule, MatDialogRef } from '@angular/material/dialog';
import { MatButtonModule } from '@angular/material/button';
import { MatIconModule } from '@angular/material/icon';
import { MatMenuModule } from '@angular/material/menu';
import { BookingHistoryComponent } from '../../bookings/booking-history/booking-history.component';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { FormsModule } from '@angular/forms';
import { DashboardService } from '../../services/dashboard.service';
import { Router } from '@angular/router';
import { MatTooltipModule } from '@angular/material/tooltip';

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
  /** Needed to block the room for maintenance / remove a block */
  propertyId?: number;
  userId?: number;
  /** Without write access to bookings: the details only, no buttons that change something. */
  readOnly?: boolean;
  date: Date;
  booking?: {
    type: string;
    guestName: string;
    bookingId: string;
    color: string;
    checkInDate?: Date;
    checkOutDate?: Date;
    /** Maintenance blocks: why the room is blocked */
    reason?: string;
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
  imports: [CommonModule, FormsModule, MatDialogModule, MatButtonModule, MatIconModule, MatMenuModule, MatTooltipModule, BookingHistoryComponent, MatFormFieldModule, MatInputModule],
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
      <!-- A free room's status can be changed: block it for maintenance from here -->
      <button type="button" class="status-pill status-pill--button" *ngIf="!data.booking && canBlock"
              [ngClass]="getStatusClass()" [matMenuTriggerFor]="statusMenu" aria-label="Change room status">
        <mat-icon>{{ getBookingIcon() }}</mat-icon>
        {{ getStatusLabel() }}
        <mat-icon class="caret">arrow_drop_down</mat-icon>
      </button>
      <span class="status-pill" *ngIf="data.booking || !canBlock" [ngClass]="getStatusClass()">
        <mat-icon>{{ getBookingIcon() }}</mat-icon>
        {{ getStatusLabel() }}
      </span>
      <mat-menu #statusMenu="matMenu">
        <button mat-menu-item (click)="blockMode = false">
          <mat-icon>event_available</mat-icon><span>Available</span>
        </button>
        <button mat-menu-item (click)="startBlock()">
          <mat-icon>build</mat-icon><span>Under maintenance (block room)</span>
        </button>
      </mat-menu>
      <button mat-icon-button class="dlg-close" aria-label="Close" (click)="close()">
        <mat-icon>close</mat-icon>
      </button>
    </header>
    <p class="status-note" *ngIf="statusNote">{{ statusNote }}</p>

    <mat-dialog-content>
      <!-- Booked: guest + stay summary -->
      <ng-container *ngIf="data.booking && data.booking.type !== 'maintenance'">
        <section class="summary">
          <div class="avatar" [ngClass]="getStatusClass()">{{ getInitials() }}</div>
          <div class="summary-main">
            <button type="button" class="guest-name guest-link" *ngIf="guestMasterId; else plainName" (click)="openGuest()"
                    matTooltip="Open in Guest Master" [attr.aria-label]="'Open ' + data.booking.guestName + ' in Guest Master'">{{ data.booking.guestName }}</button>
            <ng-template #plainName><div class="guest-name">{{ data.booking.guestName }}</div></ng-template>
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

      <!-- An existing maintenance block -->
      <section class="card" *ngIf="data.booking?.type === 'maintenance'">
        <h3><mat-icon>build</mat-icon> Maintenance block</h3>
        <div class="info-grid">
          <div class="info-item">
            <span class="label">From</span>
            <span class="value">{{ data.booking!.checkInDate | date:'EEE, d MMM y' }}</span>
          </div>
          <div class="info-item">
            <span class="label">Back in service</span>
            <span class="value">{{ data.booking!.checkOutDate | date:'EEE, d MMM y' }}</span>
          </div>
          <div class="info-item wide">
            <span class="label">Reason</span>
            <span class="value">{{ data.booking!.reason || 'No reason given' }}</span>
          </div>
        </div>
        <p class="hint">Bookings can't be made for this room while it is blocked.</p>
      </section>

      <!-- Block this room for maintenance -->
      <section class="card" *ngIf="!data.booking && blockMode">
        <h3><mat-icon>build</mat-icon> Block room for maintenance</h3>
        <div class="block-form">
          <mat-form-field appearance="outline">
            <mat-label>From</mat-label>
            <input matInput type="date" [(ngModel)]="startStr" name="startStr" />
          </mat-form-field>
          <mat-form-field appearance="outline">
            <mat-label>Back in service on</mat-label>
            <input matInput type="date" [(ngModel)]="endStr" name="endStr" [min]="startStr" />
          </mat-form-field>
          <mat-form-field appearance="outline" class="wide">
            <mat-label>Reason (optional)</mat-label>
            <textarea matInput rows="2" maxlength="200" [(ngModel)]="reason" name="reason"
                      placeholder="e.g. Plumbing repair"></textarea>
          </mat-form-field>
        </div>
        <p class="hint">The room can't be booked from the first date until the day it is back in service.</p>
        <p class="error" *ngIf="error"><mat-icon>error_outline</mat-icon> {{ error }}</p>
      </section>

      <!-- Free: friendly empty state -->
      <section class="empty-state" *ngIf="!data.booking && !blockMode">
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
      <!-- Booking history: collapsed on open, loaded the first time it is opened -->
      <app-booking-history *ngIf="canShowHistory" [bookingId]="data.booking!.bookingId"></app-booking-history>
    </mat-dialog-content>

    <mat-dialog-actions align="end">
      <ng-container *ngIf="!data.booking && blockMode">
        <button mat-button (click)="blockMode = false" [disabled]="saving">Back</button>
        <button mat-flat-button color="primary" (click)="saveBlock()" [disabled]="saving">
          <mat-icon>build</mat-icon>
          {{ saving ? 'Blocking...' : 'Block room' }}
        </button>
      </ng-container>

      <ng-container *ngIf="data.booking?.type === 'maintenance'">
        <p class="error inline" *ngIf="error"><mat-icon>error_outline</mat-icon> {{ error }}</p>
        <button mat-button (click)="close()" [disabled]="saving">Close</button>
        <button mat-button class="danger" *ngIf="!data.readOnly && !confirmingRemove" (click)="confirmingRemove = true">
          <mat-icon>delete_outline</mat-icon> Remove block
        </button>
        <button mat-flat-button color="warn" *ngIf="confirmingRemove" (click)="removeBlock()" [disabled]="saving">
          {{ saving ? 'Removing...' : 'Yes, remove it' }}
        </button>
      </ng-container>

      <ng-container *ngIf="!blockMode && data.booking?.type !== 'maintenance'">
        <button mat-button (click)="close()">Close</button>
      </ng-container>
      <button mat-stroked-button *ngIf="!data.booking && !blockMode && canBlock" (click)="startBlock()">
        <mat-icon>build</mat-icon>
        Block room
      </button>
      <button mat-flat-button color="primary" *ngIf="!data.readOnly && !data.booking && !blockMode" (click)="createBooking()">
        <mat-icon>add</mat-icon>
        Create Booking
      </button>
      <button mat-button *ngIf="canUndoCheckIn" (click)="undo('undo-checkin')">
        <mat-icon>undo</mat-icon>
        Undo check-in
      </button>
      <button mat-button *ngIf="canUndoCheckOut" (click)="undo('undo-checkout')">
        <mat-icon>undo</mat-icon>
        Undo check-out
      </button>
      <button mat-stroked-button *ngIf="canCheckOut" (click)="checkOut()">
        <mat-icon>logout</mat-icon>
        Check out
      </button>
      <button mat-button class="danger" *ngIf="canCheckIn" (click)="cancelBooking()">
        <mat-icon>cancel</mat-icon>
        Cancel booking
      </button>
      <button mat-stroked-button *ngIf="canCheckIn" (click)="checkIn()">
        <mat-icon>login</mat-icon>
        Check in
      </button>
      <button mat-flat-button color="primary" *ngIf="!data.readOnly && data.booking && data.booking.type !== 'maintenance'" (click)="viewFullBooking()">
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

    .status-note {
      margin: 0;
      padding: 10px 24px;
      font-size: 13px;
      color: #475569;
      border-bottom: 1px solid #e2e8f0;
    }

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
    .status-pill--button { cursor: pointer; font-family: inherit; padding-right: 4px; }
    .status-pill--button:hover { filter: brightness(0.97); }
    .status-pill .caret { font-size: 20px; width: 20px; height: 20px; }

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
    .guest-link { display: block; max-width: 100%; padding: 0; border: 0; background: none; font-family: inherit; text-align: left; cursor: pointer;
                  overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
    .guest-link:hover, .guest-link:focus-visible { color: #1d4ed8; text-decoration: underline; }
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

    .wide { grid-column: 1 / -1; }
    .block-form { display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); gap: 4px 16px; }
    .block-form mat-form-field.wide { grid-column: 1 / -1; }
    .hint { margin: 4px 0 0; font-size: 12px; color: #64748b; }
    .error { display: flex; align-items: center; gap: 6px; margin: 8px 0 0; font-size: 13px; color: #b42318; }
    .error mat-icon { font-size: 18px; width: 18px; height: 18px; }
    .error.inline { margin: 0 auto 0 0; }
    .danger { color: #b42318; --mat-button-text-label-text-color: #b42318; }

    /* ---- Actions ---- */
    mat-dialog-actions {
      padding: 12px 24px 16px !important;
      gap: 8px;
      flex-wrap: wrap;
      border-top: 1px solid #e2e8f0;
    }
    mat-dialog-actions mat-icon { margin-right: 4px; }

    /* ---- Phones ---- */
    @media (max-width: 520px) {
      .dlg-header { flex-wrap: wrap; padding-left: 16px; }
      .status-pill { order: 3; margin-left: 0; }
      .status-note { padding: 10px 16px; }
      mat-dialog-content { padding: 16px !important; }
      mat-dialog-actions { padding: 12px 16px 16px !important; }
      .info-grid, .block-form { grid-template-columns: 1fr; }
      .stay { flex-wrap: wrap; }
      .stay-middle { order: 3; flex-basis: 100%; flex-direction: row; justify-content: center; }
      .line { display: none; }
    }
  `]
})
export class BookingDetailsDialogComponent {
  /** Showing the "block for maintenance" form for a free room */
  blockMode = false;
  startStr = '';
  endStr = '';
  reason = '';
  saving = false;
  error = '';
  confirmingRemove = false;

  constructor(
    public dialogRef: MatDialogRef<BookingDetailsDialogComponent>,
    @Inject(MAT_DIALOG_DATA) public data: BookingDetailsData,
    private dashboardService: DashboardService,
    private router: Router
  ) {}

  /** Maintenance blocks aren't bookings and have no history */
  get canShowHistory(): boolean {
    return !!this.data.booking && this.data.booking.type !== 'maintenance';
  }

  /** A booking that is not yet checked in (maintenance blocks aren't bookings) */
  get canCheckIn(): boolean {
    const t = this.data.booking?.type;
    return !this.data.readOnly && !!this.data.booking && t !== 'maintenance' && t !== 'checkin' && t !== 'checkout';
  }

  /** In the house (the planner's blue "Checked in" style) */
  get canCheckOut(): boolean {
    return !this.data.readOnly && this.data.booking?.type === 'checkin';
  }

  checkIn(): void {
    this.dialogRef.close({ action: 'checkin', bookingId: this.data.booking?.bookingId });
  }

  /** The planner asks for the reason and cancels; same rule as Check in: only before the guest has arrived */
  cancelBooking(): void {
    this.dialogRef.close({ action: 'cancel', bookingId: this.data.booking?.bookingId });
  }

  checkOut(): void {
    this.dialogRef.close({ action: 'checkout', bookingId: this.data.booking?.bookingId });
  }

  /** A mistake can be taken back: in the house (blue) -> undo check-in, checked out (amber) -> undo check-out */
  get canUndoCheckIn(): boolean { return !this.data.readOnly && this.data.booking?.type === 'checkin'; }
  get canUndoCheckOut(): boolean { return !this.data.readOnly && this.data.booking?.type === 'checkout'; }

  undo(kind: 'undo-checkin' | 'undo-checkout'): void {
    this.dialogRef.close({ action: kind, bookingId: this.data.booking?.bookingId, guestName: this.data.booking?.guestName });
  }

  /** Blocking needs to know the property and the user */
  get canBlock(): boolean {
    return !this.data.readOnly && !!this.data.propertyId && !!this.data.userId;
  }

  startBlock(): void {
    const d = new Date(this.data.date);
    const next = new Date(d.getFullYear(), d.getMonth(), d.getDate() + 1);
    this.startStr = this.toInputDate(d);
    this.endStr = this.toInputDate(next);   // one night by default
    this.error = '';
    this.blockMode = true;
  }

  saveBlock(): void {
    this.error = '';
    if (!this.startStr || !this.endStr) { this.error = 'Choose both dates.'; return; }
    const start = this.fromInputDate(this.startStr);
    const end = this.fromInputDate(this.endStr);
    if (end <= start) { this.error = 'The room must be back in service after the first blocked day.'; return; }

    this.saving = true;
    this.dashboardService.createRoomBlock({
      propertyId: this.data.propertyId!,
      roomNumber: this.data.room.roomNumber,
      startDate: start,
      endDate: end,
      reason: this.reason.trim(),
      userId: this.data.userId!
    }).subscribe({
      next: () => this.dialogRef.close({ action: 'blockChanged', message: `Room ${this.data.room.roomNumber} blocked for maintenance` }),
      error: err => {
        this.error = err?.error?.message || 'Could not block the room. Please try again.';
        this.saving = false;
      }
    });
  }

  removeBlock(): void {
    if (!this.data.booking || !this.data.userId) return;
    this.error = '';
    this.saving = true;
    this.dashboardService.removeRoomBlock(this.data.booking.bookingId, this.data.userId).subscribe({
      next: () => this.dialogRef.close({ action: 'blockChanged', message: `Maintenance block removed from Room ${this.data.room.roomNumber}` }),
      error: err => {
        this.error = err?.error?.message || 'Could not remove the block. Please try again.';
        this.saving = false;
        this.confirmingRemove = false;
      }
    });
  }

  private toInputDate(d: Date): string {
    return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`;
  }

  private fromInputDate(s: string): Date {
    const [y, m, d] = s.split('-').map(Number);
    return new Date(y, m - 1, d);
  }

  getBookingIcon(): string {
    if (this.blockMode) return 'build';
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
    if (this.blockMode) return 'maintenance';
    if (!this.data.booking) return 'available';
    const t = this.data.booking.type;
    if (t === 'unconfirmed') return 'checkout'; // amber pill, same family as the unconfirmed bar
    return t === 'checkin' || t === 'checkout' || t === 'maintenance' ? t : 'occupied';
  }

  getStatusLabel(): string {
    if (this.blockMode) return 'Maintenance';
    if (!this.data.booking) return 'Available';

    switch (this.data.booking.type) {
      case 'checkin': return 'Checked in';
      case 'checkout': return 'Checked out';
      case 'maintenance': return 'Maintenance';
      case 'unconfirmed': return 'Unconfirmed';
      default: return 'Booked'; // confirmed, guest not checked in yet
    }
  }

  /** What the status means and, unless view only, what to do next. Empty for a free day. */
  get statusNote(): string {
    if (!this.data.booking) return '';
    const [meaning, next] = this.statusTexts(this.data.booking.type);
    return this.data.readOnly ? meaning : `${meaning} ${next}`;
  }

  private statusTexts(type: string): [meaning: string, next: string] {
    switch (type) {
      case 'checkin': return ['The guest has arrived and is staying.', 'Press Check out when they leave.'];
      case 'checkout': return ['The guest has left.', 'Press Undo check-out if that was a mistake.'];
      case 'maintenance': return ['Room blocked. It cannot be booked.', 'Press Remove block when it is ready again.'];
      case 'unconfirmed': return ['Not confirmed yet. The room is still held.', 'Press Confirm booking to complete it.'];
      default: return ['Guest not arrived yet.', 'Press Check in when they do.'];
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

  /** The booking's guest id, when there is one Guest Master can open */
  get guestMasterId(): number | null {
    const id = Number(this.data.booking?.guestDetails?.guestId);
    return Number.isInteger(id) && id > 0 ? id : null;
  }

  /** Closes the popup and opens the guest in Guest Master */
  openGuest(): void {
    const guestId = this.guestMasterId;
    if (guestId === null) return;
    this.dialogRef.close();
    this.router.navigate(['/propertyLanding/guest-master'], { queryParams: { guestId } });
  }

  close(): void {
    this.dialogRef.close();
  }

  createBooking(): void {
    // TODO: Navigate to booking creation page or open booking form dialog
    this.dialogRef.close({ action: 'create', room: this.data.room, date: this.data.date });
  }

  viewFullBooking(): void {
    // TODO: Navigate to booking details page
    this.dialogRef.close({ action: 'view', bookingId: this.data.booking?.bookingId });
  }
}
