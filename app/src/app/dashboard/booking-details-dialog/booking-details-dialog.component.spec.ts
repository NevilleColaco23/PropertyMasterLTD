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
  let close: jasmine.Spy;

  function create(d: BookingDetailsData) {
    requested = [];
    close = jasmine.createSpy('close');
    TestBed.configureTestingModule({
      imports: [BookingDetailsDialogComponent],
      providers: [
        { provide: BookingsService, useValue: { getBookingDetails: (id: string) => { requested.push(id); return of({ log: LOG }); } } },
        { provide: DashboardService, useValue: {} },
        provideRouter([]),
        { provide: MatDialogRef, useValue: { close } },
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
    ['checkin', 'Checked in', 'checkin'], ['checkout', 'Checked out', 'checkout'],
    ['maintenance', 'Maintenance', 'maintenance'], ['unconfirmed', 'Unconfirmed', 'checkout']
  ]) {
    it(`labels a booking of type ${type} "${label}" and keeps its colour`, () => {
      create(data(type));
      const pill = fixture.nativeElement.querySelector('.status-pill') as HTMLElement;
      expect(pill.textContent).toContain(label);
      expect(pill.classList).toContain(colour);
    });
  }

  const note = () => (fixture.nativeElement as HTMLElement).querySelector('.dlg-header + .status-note')?.textContent;

  for (const [type, meaning, next, button] of [
    ['occupied', 'Guest not arrived yet.', 'Press Check in when they do.', 'Check in'],
    ['checkin', 'The guest has arrived and is staying.', 'Press Check out when they leave.', 'Check out'],
    ['checkout', 'The guest has left.', 'Press Undo check-out if that was a mistake.', 'Undo check-out'],
    ['unconfirmed', 'Not confirmed yet. The room is still held.', 'Press Confirm booking to complete it.', 'Confirm booking'],
    ['maintenance', 'Room blocked. It cannot be booked.', 'Press Remove block when it is ready again.', 'Remove block']
  ]) {
    it(`says under the header what type ${type} means and what to do next`, () => {
      create(data(type));
      expect(note()).toBe(`${meaning} ${next}`);
      expect(buttons().some(b => b.includes(button))).toBeTrue();   // the button it names is there
    });

    it(`leaves out the next step for type ${type} when view only`, () => {
      create({ ...data(type), readOnly: true });
      expect(note()).toBe(meaning);
    });
  }

  it('has no status line for a free day', () => {
    create({ ...data(), booking: undefined });
    expect(note()).toBeUndefined();
  });

  const cancelButton = () => Array.from((fixture.nativeElement as HTMLElement).querySelectorAll<HTMLButtonElement>('mat-dialog-actions button'))
    .find(b => b.textContent!.includes('Cancel booking'));

  for (const [type, shown] of [
    ['occupied', true], ['confirmed', true], ['unconfirmed', true],
    ['checkin', false], ['checkout', false], ['maintenance', false]
  ] as const) {
    it(`${shown ? 'offers' : 'does not offer'} Cancel booking for type ${type}, the same as Check in`, () => {
      create(data(type));
      expect(!!cancelButton()).toBe(shown);
      expect(buttons().some(b => b.includes('Check in'))).toBe(shown);
    });
  }

  it('has no Cancel booking for a free day', () => {
    create({ ...data(), booking: undefined });
    expect(cancelButton()).toBeUndefined();
  });

  it('closes with the cancel action and the booking id', () => {
    create(data());
    cancelButton()!.click();
    expect(close).toHaveBeenCalledOnceWith({ action: 'cancel', bookingId: 'DUMMY-0023' });
  });

  it('shows Cancel booking as a red text button', () => {
    create(data());
    expect(cancelButton()!.hasAttribute('mat-button')).toBeTrue();
    expect(getComputedStyle(cancelButton()!).color).toBe('rgb(180, 35, 24)');
  });

  it('wraps the buttons on a narrow screen, with none cut off or overlapping', () => {
    create(data('unconfirmed'));   // the longest set of buttons
    fixture.nativeElement.style.width = '300px';
    const bar = (fixture.nativeElement as HTMLElement).querySelector('mat-dialog-actions')!;
    const area = bar.getBoundingClientRect();
    const boxes = Array.from(bar.querySelectorAll('button')).map(b => b.getBoundingClientRect());

    expect(boxes.length).toBe(4);
    expect(new Set(boxes.map(b => Math.round(b.top))).size).toBeGreaterThan(1);
    boxes.forEach((b, i) => {
      expect(b.left).toBeGreaterThanOrEqual(area.left);
      expect(b.right).toBeLessThanOrEqual(area.right);
      boxes.slice(i + 1).forEach(o =>
        expect(b.right <= o.left || o.right <= b.left || b.bottom <= o.top || o.bottom <= b.top).toBeTrue());
    });
  });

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
