import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { MatDialog } from '@angular/material/dialog';
import { of } from 'rxjs';
import { APP_CONFIG } from '../../configuration/app.config.token';

import { NotificationService } from '../../services/notification.service';
import { Booking, ReportsComponent } from './reports.component';

describe('ReportsComponent', () => {
  let component: ReportsComponent;
  let fixture: ComponentFixture<ReportsComponent>;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [ReportsComponent],
      providers: [
        provideRouter([]),
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: APP_CONFIG, useValue: { apiUrl: '' } }
      ]
    })
    .compileComponents();

    fixture = TestBed.createComponent(ReportsComponent);
    component = fixture.componentInstance;
    fixture.detectChanges();
  });

  it('should create', () => {
    expect(component).toBeTruthy();
  });

  describe('cancel booking', () => {
    const booking = { bookingId: 'BK1', guestId: 7, roomNumber: '101', status: 'confirmed' } as Booking;
    const isCancel = (r: { url: string }) => r.url.endsWith('/Bookings/BK1/cancel');
    let http: HttpTestingController;
    let reload: jasmine.Spy;

    const answerDialog = (reason?: string) =>
      spyOn(fixture.debugElement.injector.get(MatDialog), 'open').and.returnValue({ afterClosed: () => of(reason) } as any);

    beforeEach(() => {
      http = TestBed.inject(HttpTestingController);
      reload = spyOn(component, 'getBookings');
    });

    it('sends the reason to the API and reloads the list', () => {
      answerDialog('Guest changed plans');
      component.cancelBooking(booking);

      const req = http.expectOne(isCancel);
      expect(req.request.method).toBe('PUT');
      expect(req.request.body.cancellationReason).toBe('Guest changed plans');
      expect(reload).not.toHaveBeenCalled();
      req.flush({ success: true });
      expect(reload).toHaveBeenCalled();
    });

    it('does nothing when the dialog is dismissed', () => {
      answerDialog(undefined);
      component.cancelBooking(booking);

      http.expectNone(isCancel);
      expect(reload).not.toHaveBeenCalled();
    });

    it('shows why the API refused', () => {
      const error = spyOn(TestBed.inject(NotificationService), 'error');
      answerDialog('Mistake');
      component.cancelBooking(booking);

      http.expectOne(isCancel).flush({ message: 'already cancelled' }, { status: 400, statusText: 'Bad Request' });
      expect(error).toHaveBeenCalledWith('already cancelled', 'Close');
      expect(reload).not.toHaveBeenCalled();
    });

    it('is offered only before check-in', () => {
      const allowed = ['confirmed', undefined, 'checkedin', 'checkedout', 'cancelled']
        .filter(status => component.canCancel({ ...booking, status }));
      expect(allowed).toEqual(['confirmed', undefined]);
    });
  });
});
