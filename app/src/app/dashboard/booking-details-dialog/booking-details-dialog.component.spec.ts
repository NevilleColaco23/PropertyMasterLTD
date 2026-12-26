import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MAT_DIALOG_DATA, MatDialogRef } from '@angular/material/dialog';
import { of } from 'rxjs';
import { provideRouter } from '@angular/router';
import { BookingDetailsDialogComponent, BookingDetailsData } from './booking-details-dialog.component';
import { BookingsService } from '../../bookings/services/bookings.service';
import { DashboardService } from '../../services/dashboard.service';

const LOG = [
  '2026-11-29 16:45:28 UTC | Booking created | by neville@example.com (user 1)',
  '2026-11-29 21:10:00 UTC | Checked in | by neville@example.com (user 1)'
];

function data(type = 'occupied'): BookingDetailsData {
  return {
    room: { roomNumber: '101', roomName: 'Deluxe Room 101', roomType: 'Deluxe', status: 'occupied' },
    date: new Date(2026, 10, 27),
    booking: { type, guestName: 'Lucas Martin', bookingId: 'DUMMY-0023', color: '#ef4444' }
  };
}

describe('BookingDetailsDialogComponent history', () => {
  let fixture: ComponentFixture<BookingDetailsDialogComponent>;
  let requested: string[];

  function create(d: BookingDetailsData) {
    requested = [];
    TestBed.configureTestingModule({
      imports: [BookingDetailsDialogComponent],
      providers: [
        { provide: BookingsService, useValue: { getBookingDetails: (id: string) => { requested.push(id); return of({ log: LOG }); } } },
        { provide: DashboardService, useValue: {} },
        provideRouter([]),
        { provide: MatDialogRef, useValue: { close: () => {} } },
        { provide: MAT_DIALOG_DATA, useValue: d }
      ]
    });
    fixture = TestBed.createComponent(BookingDetailsDialogComponent);
    fixture.detectChanges();
  }

  const history = () => fixture.nativeElement.querySelector('app-booking-history') as HTMLElement | null;

  const buttons = () => Array.from((fixture.nativeElement as HTMLElement).querySelectorAll('mat-dialog-actions button')).map(b => b.textContent!);

  for (const [name, d] of Object.entries({
    'a booking': data(), 'a checked-in booking': data('checkin'), 'a checked-out booking': data('checkout'),
    'a maintenance block': data('maintenance'), 'a free day': { ...data(), booking: undefined }
  })) {
    it(`offers no change for ${name} without write access`, () => {
      create({ ...d, propertyId: 1, userId: 1, readOnly: true });
      expect(buttons().map(b => b.trim())).toEqual(['Close']);
      expect(fixture.nativeElement.querySelector('.status-pill--button')).toBeNull();
    });
  }

  for (const [type, label, colour] of [
    ['occupied', 'Booked', 'occupied'], ['confirmed', 'Booked', 'occupied'],
    ['checkin', 'Check-in', 'checkin'], ['checkout', 'Check-out', 'checkout'],
    ['maintenance', 'Maintenance', 'maintenance'], ['unconfirmed', 'Unconfirmed', 'checkout']
  ]) {
    it(`labels a booking of type ${type} "${label}" and keeps its colour`, () => {
      create(data(type));
      const pill = fixture.nativeElement.querySelector('.status-pill') as HTMLElement;
      expect(pill.textContent).toContain(label);
      expect(pill.classList).toContain(colour);
    });
  }

  it('shows a collapsed History for a booking, and asks for nothing until it is opened', () => {
    create(data());
    expect(history()).not.toBeNull();
    expect(history()!.querySelector('mat-expansion-panel')!.classList).not.toContain('mat-expanded');
    expect(requested).toEqual([]);
  });

  it('loads this booking\'s history when opened', async () => {
    create(data());
    (history()!.querySelector('mat-expansion-panel-header') as HTMLElement).click();
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();

    expect(requested).toEqual(['DUMMY-0023']);
    expect(history()!.textContent).toContain('Checked in');
  });

  it('has no History for a maintenance block (not a booking)', () => {
    create(data('maintenance'));
    expect(history()).toBeNull();
  });

  it('has no History for a free room', () => {
    create({ room: data().room, date: new Date() });
    expect(history()).toBeNull();
  });
});
