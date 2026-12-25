import { TestBed } from '@angular/core/testing';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ActivatedRoute, convertToParamMap, provideRouter } from '@angular/router';
import { BookingEditComponent } from './booking-edit.component';

describe('BookingEditComponent write access', () => {
  async function open(canChange: boolean) {
    TestBed.configureTestingModule({
      imports: [BookingEditComponent],
      providers: [
        provideRouter([]), provideHttpClientTesting(),
        { provide: ActivatedRoute, useValue: { snapshot: { paramMap: convertToParamMap({ bookingId: 'BK1' }) } } }
      ]
    });
    const fixture = TestBed.createComponent(BookingEditComponent);
    const http = TestBed.inject(HttpTestingController);
    fixture.detectChanges();
    http.expectOne(r => r.url.endsWith('/Bookings/BK1/details')).flush({
      bookingId: 'BK1', roomNumber: '101', isConfirmed: true, checkInDate: '2030-01-01', checkOutDate: '2030-01-02',
      numberOfGuests: 1, totalPrice: 10, guest: { firstName: 'Ada', lastName: 'L', email: '', phoneNumber: '1', nationality: '' }
    });
    http.expectOne(r => r.url.endsWith('/Bookings/access')).flush({ canChange });
    fixture.changeDetectorRef.markForCheck();
    fixture.detectChanges();
    await fixture.whenStable();
    return { page: fixture.nativeElement as HTMLElement, form: fixture.componentInstance.form };
  }

  it('can be saved with write access', async () => {
    const { page, form } = await open(true);
    expect(page.querySelector('.save-btn')).not.toBeNull();
    expect(form.enabled).toBeTrue();
  });

  it('shows the booking locked, and why, without it', async () => {
    const { page, form } = await open(false);
    expect(page.querySelector('.save-btn')).toBeNull();
    expect(page.querySelector('.view-only')!.textContent).toContain('not change them');
    expect(form.disabled).toBeTrue();
    expect(form.value.firstName).toBe('Ada');
  });
});
