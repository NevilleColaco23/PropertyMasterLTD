import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MAT_DIALOG_DATA, MatDialogRef } from '@angular/material/dialog';
import { Subject, of, throwError } from 'rxjs';
import { CheckOutDialogComponent } from './check-out-dialog.component';
import { BookingEditDTO, BookingsService } from '../services/bookings.service';

const PAID = '50000000000000013';
const PENDING = '50000000000000012';

function isoDay(offset: number): string {
  const d = new Date();
  return new Date(Date.UTC(d.getFullYear(), d.getMonth(), d.getDate() + offset)).toISOString();
}

function booking(over: Partial<BookingEditDTO> = {}): BookingEditDTO {
  return {
    bookingId: 'DUMMY-0023', propertyId: 1, roomNumber: '101',
    checkInDate: isoDay(-3), checkOutDate: isoDay(0),          // leaves today
    numberOfGuests: 1, totalPrice: 9000, paymentStatusId: PAID, bookingSourceId: '50000000000000002',
    specialRequests: '', isConfirmed: true, status: 'checkedin', amountPaid: 9000,
    guest: { guestId: 9000016, firstName: 'Daniel', lastName: 'Fernandes', email: '', phoneNumber: '', nationality: '' },
    ...over
  } as BookingEditDTO;
}

describe('CheckOutDialogComponent', () => {
  let fixture: ComponentFixture<CheckOutDialogComponent>;
  let checkOutCalls: any[];

  async function create(details: any) {
    checkOutCalls = [];
    TestBed.configureTestingModule({
      imports: [CheckOutDialogComponent],
      providers: [
        {
          provide: BookingsService,
          useValue: {
            getBookingDetails: () => details,
            checkOut: (id: string, payload: any) => { checkOutCalls.push([id, payload]); return of({ success: true }); }
          }
        },
        { provide: MatDialogRef, useValue: { close: () => {} } },
        { provide: MAT_DIALOG_DATA, useValue: { bookingId: 'DUMMY-0023' } }
      ]
    });
    fixture = TestBed.createComponent(CheckOutDialogComponent);
    fixture.detectChanges();
    await fixture.whenStable();      // the loaded booking is applied after the first render
    fixture.detectChanges();
  }

  const text = () => (fixture.nativeElement as HTMLElement).textContent ?? '';

  it('shows the bill and lets a fully paid guest on their check-out day check out', async () => {
    await create(of(booking()));
    expect(text()).toContain('Room 101');
    expect(text()).toContain('Daniel Fernandes');
    expect(fixture.componentInstance.balanceDue).toBe(0);
    expect(fixture.componentInstance.canSubmit).toBeTrue();
    expect(fixture.nativeElement.querySelector('mat-spinner')).toBeNull();
  });

  it('applies a response that arrives after the first render (like real HTTP)', async () => {
    const response = new Subject<BookingEditDTO>();
    await create(response);
    expect(fixture.nativeElement.querySelector('mat-spinner')).not.toBeNull();
    response.next(booking());
    await fixture.whenStable();
    fixture.detectChanges();
    expect(text()).toContain('Room 101');
  });

  it('works for seeded "checkin" bookings', async () => {
    await create(of(booking({ status: 'checkin' })));
    expect(fixture.componentInstance.blockedReason).toBe('');
  });

  describe('balance due', () => {
    const owing = () => booking({ paymentStatusId: PENDING, amountPaid: 6000 });

    it('needs the tick when part of the bill is unpaid', async () => {
      await create(of(owing()));
      expect(fixture.componentInstance.balanceDue).toBe(3000);
      expect(fixture.componentInstance.canSubmit).toBeFalse();
      fixture.componentInstance.balanceCtrl.setValue(true);
      expect(fixture.componentInstance.canSubmit).toBeTrue();
    });

    it('is cleared by taking the payment now', async () => {
      await create(of(owing()));
      fixture.componentInstance.form.controls.amountReceived.setValue(3000);
      expect(fixture.componentInstance.balanceAfter).toBe(0);
      expect(fixture.componentInstance.canSubmit).toBeTrue();
    });

    it('is only reduced by a part payment', async () => {
      await create(of(owing()));
      fixture.componentInstance.form.controls.amountReceived.setValue(1000);
      expect(fixture.componentInstance.balanceAfter).toBe(2000);
      expect(fixture.componentInstance.canSubmit).toBeFalse();
    });

    it('is zero for a booking marked Paid, whatever amount was recorded', async () => {
      await create(of(booking({ paymentStatusId: PAID, amountPaid: 0 })));
      expect(fixture.componentInstance.balanceDue).toBe(0);
    });
  });

  describe('timing', () => {
    it('asks for confirmation when leaving before the booked date', async () => {
      await create(of(booking({ checkOutDate: isoDay(3) })));
      expect(fixture.componentInstance.isEarly).toBeTrue();
      expect(text()).toContain('Check out early anyway');
      expect(fixture.componentInstance.canSubmit).toBeFalse();
      fixture.componentInstance.earlyCtrl.setValue(true);
      expect(fixture.componentInstance.canSubmit).toBeTrue();
    });

    it('does not ask after the booked date has passed (an overstay)', async () => {
      await create(of(booking({ checkOutDate: isoDay(-1) })));
      expect(fixture.componentInstance.isEarly).toBeFalse();
      expect(fixture.componentInstance.canSubmit).toBeTrue();
    });
  });

  describe('who can be checked out', () => {
    it('refuses a guest who has not checked in', async () => {
      await create(of(booking({ status: 'confirmed' })));
      expect(fixture.componentInstance.blockedReason).toContain('Check them in first');
      expect(text()).toContain('Check them in first');
    });

    it('refuses a cancelled booking', async () => {
      await create(of(booking({ status: 'cancelled' })));
      expect(fixture.componentInstance.blockedReason).toContain('cancelled');
    });

    it('refuses a guest who already checked out', async () => {
      await create(of(booking({ status: 'checkedout' })));
      expect(fixture.componentInstance.blockedReason).toContain('already checked out');
    });
  });

  it('sends what the staff entered', async () => {
    await create(of(booking({ paymentStatusId: PENDING, amountPaid: 6000, checkOutDate: isoDay(2) })));
    const c = fixture.componentInstance;
    c.earlyCtrl.setValue(true);
    c.form.controls.amountReceived.setValue(3000);
    c.form.controls.paymentMethod.setValue('Card');
    c.form.controls.notes.setValue('  Towel missing ');

    c.submit();

    expect(checkOutCalls.length).toBe(1);
    const [id, payload] = checkOutCalls[0];
    expect(id).toBe('DUMMY-0023');
    expect(payload.earlyCheckOutConfirmed).toBeTrue();
    expect(payload.balanceDueConfirmed).toBeFalse();
    expect(payload.amountReceived).toBe(3000);
    expect(payload.paymentMethod).toBe('Card');
    expect(payload.notes).toBe('Towel missing');
    expect(payload.localDate).toMatch(/^\d{4}-\d{2}-\d{2}$/);
  });

  it('sends nothing when a required confirmation is missing', async () => {
    await create(of(booking({ paymentStatusId: PENDING, amountPaid: 0 })));
    fixture.componentInstance.submit();
    expect(checkOutCalls.length).toBe(0);
  });

  it('shows an error instead of spinning forever when loading fails', async () => {
    await create(throwError(() => ({ status: 404 })));
    expect(text()).toContain('not found');
    expect(fixture.nativeElement.querySelector('mat-spinner')).toBeNull();
  });
});

describe('CheckOutDialogComponent history', () => {
  it('shows the booking history from the log it already has, without another request', async () => {
    let calls = 0;
    TestBed.configureTestingModule({
      imports: [CheckOutDialogComponent],
      providers: [
        { provide: BookingsService, useValue: { getBookingDetails: () => { calls++; return of(booking({ log: ['2026-11-29 21:10:00 UTC | Checked in | by user 1'] } as any)); } } },
        { provide: MatDialogRef, useValue: { close: () => {} } },
        { provide: MAT_DIALOG_DATA, useValue: { bookingId: 'DUMMY-0023' } }
      ]
    });
    const f = TestBed.createComponent(CheckOutDialogComponent);
    f.detectChanges();
    await f.whenStable();
    f.detectChanges();

    (f.nativeElement.querySelector('mat-expansion-panel-header') as HTMLElement).click();
    f.detectChanges();
    await f.whenStable();
    f.detectChanges();

    expect(calls).toBe(1);
    expect(f.nativeElement.querySelector('app-booking-history')).not.toBeNull();
    expect(f.nativeElement.textContent).toContain('Checked in');
  });
});
