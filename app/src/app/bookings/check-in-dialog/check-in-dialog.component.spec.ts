import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MAT_DIALOG_DATA, MatDialogRef } from '@angular/material/dialog';
import { of, Subject, throwError } from 'rxjs';
import { CheckInDialogComponent } from './check-in-dialog.component';
import { BookingEditDTO, BookingsService } from '../services/bookings.service';

function isoDay(offsetFromToday: number): string {
  const d = new Date();
  const t = Date.UTC(d.getFullYear(), d.getMonth(), d.getDate() + offsetFromToday);
  return new Date(t).toISOString();
}

function booking(over: Partial<BookingEditDTO> = {}): BookingEditDTO {
  return {
    bookingId: 'HR0Y7W5LSZ', propertyId: 1, roomNumber: '202',
    checkInDate: isoDay(-1), checkOutDate: isoDay(6),
    numberOfGuests: 1, totalPrice: 0, paymentStatusId: '50000000000000012', bookingSourceId: '50000000000000002',
    specialRequests: '', isConfirmed: false, status: 'confirmed',
    guest: { guestId: 9000016, firstName: 'Emily', lastName: 'Carter', email: '', phoneNumber: '', nationality: '' },
    ...over
  } as BookingEditDTO;
}

describe('CheckInDialogComponent', () => {
  let fixture: ComponentFixture<CheckInDialogComponent>;

  async function create(getDetails: any) {
    TestBed.configureTestingModule({
      imports: [CheckInDialogComponent],
      providers: [
        { provide: BookingsService, useValue: { getBookingDetails: () => getDetails, checkIn: () => of({ success: true }) } },
        { provide: MatDialogRef, useValue: { close: () => {} } },
        { provide: MAT_DIALOG_DATA, useValue: { bookingId: 'HR0Y7W5LSZ' } }
      ]
    });
    fixture = TestBed.createComponent(CheckInDialogComponent);
    fixture.detectChanges();   // runs the dev-mode "expression changed" check too
    await fixture.whenStable();
    fixture.detectChanges();
  }

  it('shows the form for an overdue unconfirmed booking (no ExpressionChanged error)', async () => {
    await create(of(booking()));
    const text = (fixture.nativeElement as HTMLElement).textContent!;
    expect(text).toContain('Room 202');
    expect(text).toContain('confirm');       // the unconfirmed notice
    expect(fixture.nativeElement.querySelector('mat-spinner')).toBeNull();
  });

  it('shows the early warning for a future arrival', async () => {
    await create(of(booking({ checkInDate: isoDay(2), checkOutDate: isoDay(4) })));
    expect((fixture.nativeElement as HTMLElement).textContent).toContain('Check in early anyway');
  });

  it('refuses a stay that has ended', async () => {
    await create(of(booking({ checkInDate: isoDay(-5), checkOutDate: isoDay(-1) })));
    expect((fixture.nativeElement as HTMLElement).textContent).toContain('ended');
  });

  ([['checkedin', 'already checked in'], ['checkin', 'already checked in'],
    ['checkedout', 'already checked out'], ['cancelled', 'cancelled']] as const).forEach(([status, reason]) => {
    it(`blocks a booking with status ${status}`, async () => {
      await create(of(booking({ status })));
      expect(fixture.componentInstance.blockedReason).toContain(reason);
      expect(fixture.nativeElement.querySelector('#checkInForm')).toBeNull();
      expect(fixture.nativeElement.querySelector('button[type="submit"]')).toBeNull();
    });
  });

  describe('earlier payment', () => {
    const PENDING = '50000000000000012';
    const PAID = '50000000000000013';
    const paidBlock = () => (fixture.nativeElement as HTMLElement).querySelector('.paid');
    const status = () => fixture.componentInstance.form.controls.paymentStatusId.value;

    it('shows what was already paid and the balance due', async () => {
      await create(of(booking({ totalPrice: 9000, amountPaid: 2000 })));
      expect(paidBlock()!.textContent).toContain('Already paid2,000');
      expect(paidBlock()!.textContent).toContain('Balance due');
      expect(paidBlock()!.textContent).toContain('7,000');
    });

    it('shows neither when nothing was paid', async () => {
      await create(of(booking({ totalPrice: 9000, amountPaid: 0 })));
      expect(paidBlock()).toBeNull();
    });

    it('follows the price in the form, and never goes below zero', async () => {
      await create(of(booking({ totalPrice: 9000, amountPaid: 2000 })));
      fixture.componentInstance.form.controls.totalPrice.setValue(5000);
      expect(fixture.componentInstance.balanceDue).toBe(3000);
      fixture.componentInstance.form.controls.totalPrice.setValue(1500);
      expect(fixture.componentInstance.balanceDue).toBe(0);
    });

    it('owes nothing when the booking is already marked Paid', async () => {
      await create(of(booking({ totalPrice: 9000, amountPaid: 2000, paymentStatusId: PAID })));
      expect(fixture.componentInstance.balanceDue).toBe(0);
    });

    it('marks it Paid once the earlier payment plus this one covers the price', async () => {
      await create(of(booking({ totalPrice: 9000, amountPaid: 2000 })));
      const amount = fixture.componentInstance.form.controls.amountPaid;
      amount.setValue(6999);
      expect(status()).toBe(PENDING);
      amount.setValue(7000);
      expect(status()).toBe(PAID);
    });

    it('sends only the money received now', async () => {
      await create(of(booking({ totalPrice: 9000, amountPaid: 2000 })));
      const service = TestBed.inject(BookingsService);
      const checkIn = spyOn(service, 'checkIn').and.callThrough();
      fixture.componentInstance.form.patchValue({ phoneNumber: '000', idType: 'Passport', idNumber: 'X1', amountPaid: 3000 });
      fixture.componentInstance.submit();
      expect(checkIn.calls.mostRecent().args[1].amountPaid).toBe(3000);
    });
  });

  it('shows an error instead of spinning forever when loading fails', async () => {
    await create(throwError(() => new Error('boom')));
    const text = (fixture.nativeElement as HTMLElement).textContent!;
    expect(text).toContain('Could not load');
    expect(fixture.nativeElement.querySelector('mat-spinner')).toBeNull();
  });
});

describe('CheckInDialogComponent (response arrives after the first render, like real HTTP)', () => {
  it('renders the form once the booking arrives, without an ExpressionChanged error', async () => {
    const response = new Subject<BookingEditDTO>();
    TestBed.configureTestingModule({
      imports: [CheckInDialogComponent],
      providers: [
        { provide: BookingsService, useValue: { getBookingDetails: () => response, checkIn: () => of({ success: true }) } },
        { provide: MatDialogRef, useValue: { close: () => {} } },
        { provide: MAT_DIALOG_DATA, useValue: { bookingId: 'HR0Y7W5LSZ' } }
      ]
    });
    const fixture = TestBed.createComponent(CheckInDialogComponent);
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('mat-spinner')).not.toBeNull();

    response.next(booking());
    await fixture.whenStable();
    fixture.detectChanges();   // dev mode also re-checks for changed expressions

    expect(fixture.nativeElement.querySelector('mat-spinner')).toBeNull();
    expect((fixture.nativeElement as HTMLElement).textContent).toContain('Room 202');
  });
});

describe('CheckInDialogComponent history', () => {
  it('shows the booking history from the log it already has, without another request', async () => {
    let calls = 0;
    TestBed.configureTestingModule({
      imports: [CheckInDialogComponent],
      providers: [
        { provide: BookingsService, useValue: { getBookingDetails: () => { calls++; return of(booking({ log: ['2026-11-29 16:45:28 UTC | Booking created | by user 1'] } as any)); } } },
        { provide: MatDialogRef, useValue: { close: () => {} } },
        { provide: MAT_DIALOG_DATA, useValue: { bookingId: 'HR0Y7W5LSZ' } }
      ]
    });
    const f = TestBed.createComponent(CheckInDialogComponent);
    f.detectChanges();
    await f.whenStable();
    f.detectChanges();

    (f.nativeElement.querySelector('mat-expansion-panel-header') as HTMLElement).click();
    f.detectChanges();
    await f.whenStable();
    f.detectChanges();

    expect(calls).toBe(1);   // the dialog's own load only
    expect(f.nativeElement.querySelector('app-booking-history')).not.toBeNull();
    expect(f.nativeElement.textContent).toContain('Booking created');
  });
});
