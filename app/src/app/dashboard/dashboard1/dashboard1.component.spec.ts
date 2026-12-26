import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { MatSelectChange } from '@angular/material/select';
import { of } from 'rxjs';
import { Dashboard1Component } from './dashboard1.component';
import { DashboardService } from '../../services/dashboard.service';
import { BookingsService } from '../../bookings/services/bookings.service';
import { PostsService } from '../../profile/posts.service';
import { FeedSettingsService } from '../../profile/feed-settings.service';
import { NotificationService } from '../../services/notification.service';
import { BookingDetailsDialogComponent } from '../booking-details-dialog/booking-details-dialog.component';
import { CancelBookingDialogComponent } from '../cancel-booking-dialog/cancel-booking-dialog.component';

describe('Dashboard1Component: switching dashboards', () => {
  let confirmUnsavedChanges: jasmine.Spy;

  function create() {
    confirmUnsavedChanges = jasmine.createSpy('confirmUnsavedChanges');
    TestBed.configureTestingModule({
      imports: [Dashboard1Component],
      providers: [
        provideRouter([]),
        { provide: DashboardService, useValue: {} },
        { provide: BookingsService, useValue: {} },
        { provide: PostsService, useValue: { unseenCount$: of(0) } },
        { provide: FeedSettingsService, useValue: {} },
        { provide: NotificationService, useValue: { confirmUnsavedChanges } }
      ]
    });
    const component = TestBed.createComponent(Dashboard1Component).componentInstance;   // not rendered: only the logic runs
    spyOn(component, 'loadDashboard');
    spyOn(component, 'loadDefaultWidgets');
    spyOn(component, 'refreshAllWidgetData');
    return component;
  }

  /** The event mat-select raises; `source.value` is what the select shows. */
  function selectChange(value: string, shown = value): MatSelectChange {
    return { value, source: { value: shown } } as unknown as MatSelectChange;
  }

  for (const canChange of [true, false]) {
    it(`${canChange ? 'lets' : 'does not let'} a booking be dragged or resized ${canChange ? 'with' : 'without'} write access`, () => {
      const c = create();
      (c as any).canChangeBookings = () => canChange;
      const bar = { bookingId: 'BK1', type: 'occupied', span: 2, startCol: 1 } as any;
      const target = document.createElement('div');

      c.onBookingDragStart(bar, 1, { preventDefault: () => {}, target } as any);
      expect(c.isDragging).toBe(canChange);
      c.onResizeStart(bar, 1, 'right', { preventDefault: () => {}, stopPropagation: () => {}, clientX: 0, target } as any);
      expect(c.isResizing).toBe(canChange);
      document.dispatchEvent(new MouseEvent('mouseup'));   // lets go: nothing changed
      document.body.classList.remove('resizing');
    });
  }

  describe('Cancel booking in the booking details', () => {
    const day = new Date(2026, 10, 27);
    const bar = (bookingId: string, guestName: string) =>
      ({ bookingId, guestName, type: 'occupied', color: '', startDate: day, endDate: day, startCol: 1, span: 1 });
    let c: any;
    let open: jasmine.Spy;
    let cancelBooking: jasmine.Spy;

    /** The details dialog closes with "cancel"; the reason dialog then closes with `reason`. */
    function setUp(reason?: string) {
      c = create();
      c.canChangeBookings = () => true;
      c.getCurrentUserId = () => 5;
      c.rooms = [{ id: 1, roomNumber: '101', propertyId: 1 }, { id: 2, roomNumber: '102', propertyId: 1 }];
      c.roomBookingBars = new Map([[1, [bar('BK1', 'Ana')]], [2, [bar('BK2', 'Lucas'), bar('BK3', 'Mia')]]]);
      cancelBooking = jasmine.createSpy('cancelBooking').and.returnValue(of({}));
      c.dashboardService = { cancelBooking };
      c.notificationService = { success: () => {}, error: () => {} };
      spyOn(c.cdr, 'detectChanges');
      open = spyOn(c.dialog, 'open').and.callFake((dialog: unknown) => ({
        afterClosed: () => of(dialog === BookingDetailsDialogComponent ? { action: 'cancel', bookingId: 'BK2' } : reason)
      }));
    }

    for (const [from, act] of [
      ['a click on the planner', () => c.onRoomDayClick(c.rooms[1], day)],
      ['View Details in the right-click menu', () => c.openBookingDetailsDialog(c.roomBookingBars.get(2)[0], 2)]
    ] as [string, () => void][]) {
      it(`asks for the reason and cancels that booking, opened from ${from}`, () => {
        setUp('Guest changed plans');
        act();

        const [dialog, config] = open.calls.mostRecent().args;
        expect(dialog).toBe(CancelBookingDialogComponent);
        expect(config.data).toEqual({ guestName: 'Lucas', roomNumber: '102' });
        expect(cancelBooking).toHaveBeenCalledOnceWith('BK2', 5, 'Guest changed plans');
        expect(c.roomBookingBars.get(2).map((b: any) => b.bookingId)).toEqual(['BK3']);
      });
    }

    it('cancels nothing when no reason is given', () => {
      setUp(undefined);
      c.onRoomDayClick(c.rooms[1], day);
      expect(open).toHaveBeenCalledTimes(2);
      expect(cancelBooking).not.toHaveBeenCalled();
      expect(c.roomBookingBars.get(2).length).toBe(2);
    });
  });

  it('creates with no dashboard selected until the saved ones are loaded', () => {
    const c = create();
    expect(c).toBeTruthy();
    expect(c.selectedDashboard).toBeNull();
  });

  it('loads the chosen dashboard', () => {
    const c = create();
    c.onDashboardChange(selectChange('dash-2'));

    expect(c.selectedDashboard).toBe('dash-2');
    expect(c.loadDashboard).toHaveBeenCalledWith('dash-2');
    expect(confirmUnsavedChanges).not.toHaveBeenCalled();
  });

  it('"Create New" (no id) shows the default widgets instead of loading a dashboard', () => {
    const c = create();
    c.onDashboardChange(selectChange(''));

    expect(c.loadDashboard).not.toHaveBeenCalled();
    expect(c.dashboardConfig).toBeNull();
    expect(c.loadDefaultWidgets).toHaveBeenCalled();
    expect(c.refreshAllWidgetData).toHaveBeenCalled();
  });

  it('with unsaved changes, keeps the current dashboard when the user does not discard them', () => {
    const c = create();
    c.selectedDashboard = 'dash-1';
    c.hasUnsavedChanges = true;
    confirmUnsavedChanges.and.returnValue(of(false));
    const event = selectChange('dash-2');

    c.onDashboardChange(event);

    expect(c.selectedDashboard).toBe('dash-1');
    expect(event.source.value).toBe('dash-1');   // the select goes back to the current dashboard
    expect(c.loadDashboard).not.toHaveBeenCalled();
  });

  it('with unsaved changes, switches when the user discards them', () => {
    const c = create();
    c.selectedDashboard = 'dash-1';
    c.hasUnsavedChanges = true;
    confirmUnsavedChanges.and.returnValue(of(true));

    c.onDashboardChange(selectChange('dash-2'));

    expect(c.selectedDashboard).toBe('dash-2');
    expect(c.loadDashboard).toHaveBeenCalledWith('dash-2');
  });
});
