import { TestBed } from '@angular/core/testing';
import { MAT_DIALOG_DATA, MatDialogRef } from '@angular/material/dialog';
import { Subject } from 'rxjs';
import { CheckInDialogComponent } from './check-in-dialog.component';
import { BookingEditDTO, BookingsService } from '../services/bookings.service';

const day = (n: number) => { const d = new Date(); return new Date(Date.UTC(d.getFullYear(), d.getMonth(), d.getDate() + n)).toISOString().replace('.000Z', 'Z'); };

// Shapes seen in the real data: seeded bookings have status confirmed/checkin/checkout, ids '' when unknown
const statuses: (string | undefined)[] = ['confirmed', 'checkin', 'checkout', 'checkedin', undefined];
const confirmed = [true, false];
const ranges: [number, number][] = [[-2, 1], [-1, 6], [0, 1], [2, 4]];

describe('CheckInDialogComponent variants (shapes from the real data)', () => {
  statuses.forEach(status => confirmed.forEach(isConfirmed => ranges.forEach(([a, b]) => {
    it(`renders: status=${status} isConfirmed=${isConfirmed} arrival=${a} departure=${b}`, async () => {
      const response = new Subject<BookingEditDTO>();
      TestBed.configureTestingModule({
        imports: [CheckInDialogComponent],
        providers: [
          { provide: BookingsService, useValue: { getBookingDetails: () => response, checkIn: () => response } },
          { provide: MatDialogRef, useValue: { close: () => {} } },
          { provide: MAT_DIALOG_DATA, useValue: { bookingId: 'DUMMY-0023' } }
        ]
      });
      const fixture = TestBed.createComponent(CheckInDialogComponent);
      fixture.detectChanges();
      response.next({
        bookingId: 'DUMMY-0023', propertyId: 1, roomNumber: '101', checkInDate: day(a), checkOutDate: day(b),
        numberOfGuests: 1, totalPrice: 0, paymentStatusId: '', bookingSourceId: '',
        specialRequests: '', isConfirmed, status,
        guest: { guestId: 9000016, firstName: 'Daniel', lastName: 'Fernandes', email: 'daniel@example.com',
                 phoneNumber: '+91-9800000000', nationality: 'India', idType: '', idNumber: '',
                 dateOfBirth: '1988-04-12T00:00:00Z', address: '' }
      } as any);
      await fixture.whenStable();
      fixture.detectChanges();
      expect(fixture.nativeElement.querySelector('mat-spinner')).toBeNull();
      expect((fixture.nativeElement as HTMLElement).textContent).toContain('Room 101');
    });
  })));
});
