import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { of, throwError } from 'rxjs';
import { Dashboard1Component } from './dashboard1.component';
import { DashboardService } from '../../services/dashboard.service';
import { BookingsService } from '../../bookings/services/bookings.service';
import { PostsService } from '../../profile/posts.service';
import { FeedSettingsService } from '../../profile/feed-settings.service';
import { MatDialog } from '@angular/material/dialog';
import { DashboardHelpDialogComponent } from '../dashboard-help/dashboard-help-dialog.component';
import { setAccessToken } from '../../core/auth/token-store';

/** A JWT with the given payload (the signature part is not checked). */
function jwt(payload: object): string {
  const b64url = (o: object) => btoa(JSON.stringify(o)).replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '');
  return `${b64url({ alg: 'HS256', typ: 'JWT' })}.${b64url(payload)}.signature`;
}

describe('Dashboard1Component: leaving the "Loading dashboard..." state', () => {
  let getUserDashboards: jasmine.Spy;

  function create(dashboards: any) {
    getUserDashboards = jasmine.createSpy('getUserDashboards').and.returnValue(dashboards);
    TestBed.configureTestingModule({
      imports: [Dashboard1Component],
      providers: [
        provideRouter([]),
        { provide: DashboardService, useValue: { getUserDashboards } },
        { provide: BookingsService, useValue: {} },
        { provide: PostsService, useValue: { unseenCount$: of(0) } },
        { provide: FeedSettingsService, useValue: {} }
      ]
    });
    const component = TestBed.createComponent(Dashboard1Component).componentInstance;   // not rendered: only the logic runs
    // the widgets themselves are not what is being tested
    spyOn(component, 'loadDefaultWidgets');
    spyOn(component, 'refreshAllWidgetData');
    return component;
  }

  beforeEach(() => setAccessToken(null));
  afterEach(() => setAccessToken(null));

  it('starts out showing the spinner', () => {
    expect(create(of([])).loading).toBeTrue();
  });

  // Regression: a user with no saved dashboard was left on the spinner for good
  it('stops showing the spinner when the user has no saved dashboard (default widgets are shown)', () => {
    const c = create(of([]));
    c.loadUserDashboards();

    expect(c.loadDefaultWidgets).toHaveBeenCalled();
    expect(c.loading).toBeFalse();
    expect(c.isLoadingDashboards).toBeFalse();
  });

  it('stops showing the spinner when the dashboards cannot be loaded', () => {
    const c = create(throwError(() => new Error('boom')));
    c.loadUserDashboards();

    expect(c.loadDefaultWidgets).toHaveBeenCalled();
    expect(c.loading).toBeFalse();
    expect(c.isLoadingDashboards).toBeFalse();
  });

  it('loads the saved dashboard when there is one (and that path clears the spinner itself)', () => {
    const c = create(of([{ id: 'd1', dashboardName: 'Mine', isDefault: true, widgets: [] }]));
    const loadDashboard = spyOn(c, 'loadDashboard');

    c.loadUserDashboards();

    expect(loadDashboard).toHaveBeenCalledWith('d1');
    expect(c.loadDefaultWidgets).not.toHaveBeenCalled();
  });

  it('loads the dashboards of the signed-in user, not a default test user', () => {
    setAccessToken(jwt({ sub: '19' }));
    const c = create(of([]));

    c.loadUserDashboards();

    expect(getUserDashboards).toHaveBeenCalledWith(19);
  });

  describe('the Help button', () => {
    it('opens the dashboard help with the widget library and the widgets on this dashboard', () => {
      const c = create(of([]));
      const dialog = (c as any).dialog as MatDialog;   // the component's own instance (its imports provide one)
      const open = spyOn(dialog, 'open').and.returnValue({} as any);
      (c as any).widgetLibrary = [{ widgetId: 'bookings-today' }, { widgetId: 'total-rooms' }];
      c.dashboardItems = [{ widgetId: 'total-rooms' } as any];

      c.openHelp();

      expect(open).toHaveBeenCalledTimes(1);
      const [component, config] = open.calls.mostRecent().args as [any, any];
      expect(component).toBe(DashboardHelpDialogComponent);
      expect(config.data.widgetLibrary.map((w: any) => w.widgetId)).toEqual(['bookings-today', 'total-rooms']);
      expect(config.data.addedWidgetIds).toEqual(['total-rooms']);
    });
  });
});
