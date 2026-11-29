import { ApplicationRef } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { MatDialog } from '@angular/material/dialog';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { CheckInDialogComponent } from './check-in-dialog.component';

describe('CheckInDialogComponent in a real MatDialog with real HTTP', () => {
  it('renders the form after the response, without errors', async () => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    const dialog = TestBed.inject(MatDialog);
    const http = TestBed.inject(HttpTestingController);
    const app = TestBed.inject(ApplicationRef);

    const errors: any[] = [];
    const origError = console.error;
    console.error = (...a: any[]) => { errors.push(a); };

    const ref = dialog.open(CheckInDialogComponent, { width: '720px', data: { bookingId: 'HR0Y7W5LSZ' } });
    app.tick();

    const day = (n: number) => { const d = new Date(); return new Date(Date.UTC(d.getFullYear(), d.getMonth(), d.getDate() + n)).toISOString(); };
    const req = http.expectOne(r => r.url.includes('/details'));
    req.flush({
      bookingId: 'HR0Y7W5LSZ', propertyId: 1, roomNumber: '202', checkInDate: day(-1), checkOutDate: day(6),
      numberOfGuests: 1, totalPrice: 0, paymentStatusId: '50000000000000012', bookingSourceId: '',
      specialRequests: '', isConfirmed: false, status: 'confirmed',
      guest: { guestId: 9000016, firstName: 'Emily', lastName: 'Carter', email: '', phoneNumber: '', nationality: '',
               idType: '', idNumber: '', dateOfBirth: null, address: '' }
    });
    app.tick();
    await new Promise(r => setTimeout(r, 50));
    app.tick();

    console.error = origError;
    const text = document.querySelector('mat-dialog-container')?.textContent ?? '';
    expect(errors).toEqual([]);
    expect(document.querySelector('mat-dialog-container mat-spinner')).toBeNull();
    expect(text).toContain('Room 202');
    ref.close();
  });
});
