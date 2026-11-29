import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MAT_DIALOG_DATA, MatDialogRef } from '@angular/material/dialog';
import { of, throwError } from 'rxjs';
import { BookingDetailsDialogComponent, BookingDetailsData, parseLogLine } from './booking-details-dialog.component';
import { BookingsService } from '../../bookings/services/bookings.service';
import { DashboardService } from '../../services/dashboard.service';

const LOG = [
  '2026-11-29 16:45:28 UTC | Booking created | by user 1 | room 101, 27 Nov 2026 to 30 Nov 2026',
  '2026-11-29 21:10:00 UTC | Checked in | by user 19 | payment 500 by Cash',
  '2026-11-29 21:19:33 UTC | Check-in undone | by user 19 | booking details restored to before check-in'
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
  let detailsCalls: number;

  function create(d: BookingDetailsData, details: any) {
    detailsCalls = 0;
    TestBed.configureTestingModule({
      imports: [BookingDetailsDialogComponent],
      providers: [
        { provide: BookingsService, useValue: { getBookingDetails: () => { detailsCalls++; return details; } } },
        { provide: DashboardService, useValue: {} },
        { provide: MatDialogRef, useValue: { close: () => {} } },
        { provide: MAT_DIALOG_DATA, useValue: d }
      ]
    });
    fixture = TestBed.createComponent(BookingDetailsDialogComponent);
    fixture.detectChanges();
  }

  const header = () => fixture.nativeElement.querySelector('mat-expansion-panel-header') as HTMLElement | null;
  const panel = () => fixture.nativeElement.querySelector('mat-expansion-panel') as HTMLElement | null;
  const text = () => (fixture.nativeElement as HTMLElement).textContent ?? '';
  const open = () => { header()!.click(); fixture.detectChanges(); };

  it('shows a History section, collapsed, and loads nothing until it is opened', () => {
    create(data(), of({ log: LOG }));
    expect(panel()).not.toBeNull();
    expect(panel()!.classList).not.toContain('mat-expanded');
    expect(header()!.getAttribute('aria-expanded')).toBe('false');
    expect(detailsCalls).toBe(0);
  });

  it('loads the history when opened and lists it oldest first', () => {
    create(data(), of({ log: LOG }));
    open();

    expect(detailsCalls).toBe(1);
    const actions = Array.from(fixture.nativeElement.querySelectorAll('.entry-action')).map((e: any) => e.textContent.trim());
    expect(actions).toEqual(['Booking created', 'Checked in', 'Check-in undone']);
    expect(text()).toContain('3 entries');
    expect(text()).toContain('User 19');
    expect(text()).toContain('payment 500 by Cash');
  });

  it('loads only once however often it is opened and closed', () => {
    create(data(), of({ log: LOG }));
    open();
    open();   // close
    open();   // open again
    expect(detailsCalls).toBe(1);
  });

  it('says so when a booking has no history yet', () => {
    create(data(), of({ log: [] }));
    open();
    expect(text()).toContain('No history recorded');
  });

  it('copes with a booking that has no log field at all (older bookings)', () => {
    create(data(), of({}));
    open();
    expect(text()).toContain('No history recorded');
  });

  it('shows an error with a retry when loading fails', () => {
    create(data(), throwError(() => new Error('boom')));
    open();
    expect(text()).toContain("Couldn't load the history");
  });

  it('has no History for a maintenance block (not a booking)', () => {
    create(data('maintenance'), of({ log: LOG }));
    expect(panel()).toBeNull();
  });

  it('has no History for a free room', () => {
    create({ room: data().room, date: new Date() }, of({ log: LOG }));
    expect(panel()).toBeNull();
  });
});

describe('parseLogLine', () => {
  it('splits time, action, user and detail', () => {
    const e = parseLogLine(LOG[2]);
    expect(e.action).toBe('Check-in undone');
    expect(e.user).toBe('User 19');
    expect(e.detail).toBe('booking details restored to before check-in');
    expect(e.time!.toISOString()).toBe('2026-11-29T21:19:33.000Z');
  });

  it('handles a line with no user and no detail', () => {
    const e = parseLogLine('2026-11-29 16:45:28 UTC | Booking created');
    expect(e).toEqual(jasmine.objectContaining({ action: 'Booking created', user: '', detail: '' }));
  });

  it('handles a line with a detail but no user', () => {
    const e = parseLogLine('2026-11-29 16:45:28 UTC | Booking created | room 101');
    expect(e.user).toBe('');
    expect(e.detail).toBe('room 101');
  });

  it('keeps every part of a detail that contains the separator', () => {
    const e = parseLogLine('2026-11-29 21:10:00 UTC | Checked out | by user 7 | early | payment 100');
    expect(e.detail).toBe('early · payment 100');
  });

  it('shows a line it cannot parse as it is', () => {
    const e = parseLogLine('something written by hand');
    expect(e.time).toBeNull();
    expect(e.action).toBe('something written by hand');
  });
});
