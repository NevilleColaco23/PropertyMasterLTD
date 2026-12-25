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
