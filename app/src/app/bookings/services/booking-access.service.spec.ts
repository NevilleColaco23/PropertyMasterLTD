import { Signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { BookingAccessService } from './booking-access.service';

describe('BookingAccessService', () => {
  let canChange: Signal<boolean | undefined>;
  const request = () => TestBed.inject(HttpTestingController).expectOne(r => r.url.endsWith('/Bookings/access'));

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClientTesting()] });
    canChange = TestBed.runInInjectionContext(() => TestBed.inject(BookingAccessService).canChange());
  });

  it('is unknown until the API answers', () => {
    expect(canChange()).toBeUndefined();
    request().flush({ canChange: false });
    expect(canChange()).toBeFalse();
  });

  it('leaves the decision to the API when it cannot be asked', () => {
    request().flush(null, { status: 500, statusText: 'Error' });
    expect(canChange()).toBeTrue();
  });
});
