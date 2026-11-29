import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { of, throwError } from 'rxjs';
import { Dashboard1Component } from './dashboard1.component';
import { DashboardService } from '../../services/dashboard.service';
import { BookingsService } from '../../bookings/services/bookings.service';
import { PostsService } from '../../profile/posts.service';
import { FeedSettingsService } from '../../profile/feed-settings.service';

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

  beforeEach(() => localStorage.clear());
  afterEach(() => localStorage.clear());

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
    localStorage.setItem('auth_tokenString', `Bearer ${jwt({ sub: '19' })}`);
    const c = create(of([]));

    c.loadUserDashboards();

    expect(getUserDashboards).toHaveBeenCalledWith(19);
  });
});
