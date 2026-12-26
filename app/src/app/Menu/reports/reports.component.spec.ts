import { ComponentFixture, TestBed } from '@angular/core/testing';
import { ActivatedRoute, Router, provideRouter } from '@angular/router';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { MatDialog } from '@angular/material/dialog';
import { Subject, of } from 'rxjs';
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

  describe('write access', () => {
    const rowButtons = () => Array.from((fixture.nativeElement as HTMLElement).querySelectorAll('.row-actions button')).map(b => b.className.match(/action-\w+/)![0]);
    const page = () => fixture.nativeElement as HTMLElement;

    async function answer(canChange: boolean) {
      component.dataSource.data = [{ bookingId: 'BK1', guestId: 7, roomNumber: '101', status: 'confirmed' } as Booking];
      TestBed.inject(HttpTestingController).expectOne(r => r.url.endsWith('/Bookings/access')).flush({ canChange });
      fixture.changeDetectorRef.markForCheck();
      fixture.detectChanges();
      await fixture.whenStable();
    }

    it('offers New Booking and the change buttons with write access', async () => {
      await answer(true);
      expect(page().querySelector('.new-booking-btn')).not.toBeNull();
      expect(page().querySelector('.view-only')).toBeNull();
      expect(rowButtons()).toEqual(['action-view', 'action-checkin', 'action-edit', 'action-cancel']);
    });

    it('is view only, and says so, without it', async () => {
      await answer(false);
      expect(page().querySelector('.new-booking-btn')).toBeNull();
      expect(page().querySelector('.view-only')!.textContent).toContain('not change them');
      expect(rowButtons()).toEqual(['action-view']);
    });
  });

  describe('Arriving today chip', () => {
    const page = () => fixture.nativeElement as HTMLElement;
    const chips = () => Array.from(page().querySelectorAll<HTMLButtonElement>('.filter-chips .chip'));
    const isList = (r: { url: string }) => r.url.endsWith('/Bookings/GetBookings');
    let http: HttpTestingController;

    beforeEach(() => {
      http = TestBed.inject(HttpTestingController);
      http.match(isList);   // the first load
      jasmine.clock().install();
      jasmine.clock().mockDate(new Date(2026, 2, 5, 0, 30));   // half past midnight: UTC may still be on the day before
    });

    afterEach(() => jasmine.clock().uninstall());

    it('comes after All bookings and asks for arrivals on the local date', () => {
      const navigate = spyOn(TestBed.inject(Router), 'navigate').and.resolveTo(true);
      expect(chips()[0].textContent).toContain('All bookings');
      expect(chips()[1].textContent).toContain('Arriving today');

      chips()[1].click();

      const params = http.expectOne(isList).request.params;
      expect(params.get('Confirmation')).toBe('arriving');
      expect(params.get('LocalDate')).toBe('2026-03-05');
      expect(navigate.calls.mostRecent().args[1]!.queryParams).toEqual({ confirmation: 'arriving' });
      fixture.changeDetectorRef.markForCheck();
      fixture.detectChanges();
      expect(chips()[1].classList).toContain('active');
    });

    it('exports with the same filter', () => {
      component.confirmationFilter = 'arriving';
      component.exportCsv();

      const params = http.expectOne(r => r.url.endsWith('/Bookings/ExportBookings')).request.params;
      expect(params.get('Confirmation')).toBe('arriving');
      expect(params.get('LocalDate')).toBe('2026-03-05');
    });

    it('sends no local date with the other chips', () => {
      component.setConfirmationFilter('checkedin');
      expect(http.expectOne(isList).request.params.has('LocalDate')).toBeFalse();
    });

    it('opens from a link', () => {
      const queryParams = new Subject<Record<string, string>>();
      TestBed.inject(ActivatedRoute).queryParams = queryParams;
      const linked = TestBed.createComponent(ReportsComponent);
      linked.detectChanges();
      queryParams.next({ confirmation: 'arriving' });
      expect(linked.componentInstance.confirmationFilter).toBe('arriving');
    });

    it('shows the Check in button with the arrow-into-door icon on its rows', () => {
      http.expectOne(r => r.url.endsWith('/Bookings/access')).flush({ canChange: true });
      component.dataSource.data = [{ bookingId: 'BK1', guestId: 7, roomNumber: '101', status: 'confirmed' } as Booking];
      fixture.changeDetectorRef.markForCheck();
      fixture.detectChanges();
      expect(page().querySelector('.action-checkin mat-icon')!.textContent!.trim()).toBe('login');
    });
  });

  it('says which date the date selector filters by', () => {
    const text = (fixture.nativeElement as HTMLElement).querySelector('.date-range')!.textContent!;
    expect(text).toContain('Booking date');
    expect(text).toContain('not check-in or check-out');
  });

  describe('ID links', () => {
    const page = () => fixture.nativeElement as HTMLElement;

    function show(guestId: number) {
      component.dataSource.data = [{ bookingId: 'BK1', guestId, roomNumber: '101', status: 'confirmed' } as Booking];
      fixture.changeDetectorRef.markForCheck();
      fixture.detectChanges();
    }

    it('opens the booking details from the Booking ID', () => {
      const view = spyOn(component, 'viewBooking');
      show(7);
      page().querySelector<HTMLButtonElement>('button.booking-id')!.click();
      expect(view).toHaveBeenCalledOnceWith(component.dataSource.data[0]);
    });

    it('links the Guest ID to that guest in Guest Master', () => {
      show(7);
      expect(page().querySelector('a.guest-id')!.getAttribute('href')).toBe('/propertyLanding/guest-master?guestId=7');
    });

    it('has no guest link when the booking has no guest record', () => {
      show(0);
      expect(page().querySelector('a.guest-id')).toBeNull();
      expect(page().querySelector('.guest-id')!.textContent).toContain('0');
    });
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
