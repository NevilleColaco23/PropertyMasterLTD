import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { of } from 'rxjs';
import { environment } from '../../../environments/environment';
import { UserAccountsService } from '../UserAccounts/user-accounts.service';
import { NotificationService } from '../../../services/notification.service';
import { LIST_PREVIEW, USERS_PER_PAGE, UserAccessReportComponent, groupScreens, toAccessCsv } from './user-access-report.component';
import { UserAccessCell, UserAccessReport, UserAccessScreen, UserAccessUser } from './user-access-report.service';

const url = `${environment.apiUrl}/UserAccessReport`;

const user = (over: Partial<UserAccessUser> = {}): UserAccessUser => ({
  id: 1, userName: 'biselle', displayName: 'Biselle Souza', email: 'b@example.com', isActive: true, isSystemAdmin: false,
  writeCount: 1, readCount: 1, ...over
});
const screen = (over: Partial<UserAccessScreen> = {}): UserAccessScreen => ({
  menuId: 10, label: 'Bookings', path: '/propertyLanding/bookingsReport', section: null, adminOnly: false, isVisible: true,
  subScreens: [], ...over
});

const report = (): UserAccessReport => ({
  users: [user(), user({ id: 2, userName: 'old', displayName: null, isActive: false, writeCount: 0, readCount: 0 })],
  screens: [
    screen(),
    screen({ menuId: 11, label: 'Guest Master', path: '/propertyLanding/guest-master' }),
    screen({ menuId: 12, label: 'Access Report', section: 'Admin Reports', adminOnly: true }),
    screen({ menuId: 13, label: 'Staff', path: null, subScreens: ['Staff Master', 'Departments'] })
  ],
  access: [
    { userId: 1, menuId: 10, level: 'write', granted: 'write', note: null },
    { userId: 1, menuId: 11, level: 'read', granted: 'read', note: null },
    { userId: 1, menuId: 12, level: 'none', granted: 'write', note: 'System admins only' }
  ]
});

/** Many users, all with edit access to Bookings. */
const bigReport = (count: number): UserAccessReport => {
  const users = Array.from({ length: count }, (_, i) => user({ id: i + 1, userName: `user${String(i + 1).padStart(3, '0')}`, displayName: null }));
  const access: UserAccessCell[] = users.map(u => ({ userId: u.id, menuId: 10, level: 'write', granted: 'write', note: null }));
  return { users, screens: [screen()], access };
};

describe('User Access Report helpers', () => {
  it('groups screens by section in menu order', () => {
    const groups = groupScreens(report().screens.map(s => ({ screen: s })));
    expect(groups.map(g => g.name)).toEqual(['Main menu', 'Admin Reports']);
    expect(groups[0].rows.map(r => r.screen.label)).toEqual(['Bookings', 'Guest Master', 'Staff']);
  });

  it('CSV has one line per permission, with what it allows', () => {
    const lines = toAccessCsv(report()).split('\r\n');
    expect(lines.length).toBe(4);
    expect(lines[1]).toContain('Bookings');
    expect(lines[1]).toContain('Can edit');
    expect(lines[3]).toContain('No access');
    expect(lines[3]).toContain('System admins only');
  });
});

describe('UserAccessReportComponent', () => {
  let fixture: ComponentFixture<UserAccessReportComponent>;
  let backend: HttpTestingController;
  const el = () => fixture.nativeElement as HTMLElement;
  const text = () => el().textContent ?? '';
  const bodyRows = () => Array.from(el().querySelectorAll('tbody tr:not(.section-row)'));

  function create(isSystemAdmin: boolean): void {
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(), provideHttpClientTesting(),
        { provide: UserAccountsService, useValue: { me: () => of({ isSystemAdmin }) } },
        { provide: NotificationService, useValue: jasmine.createSpyObj('NotificationService', ['success', 'error']) }
      ]
    });
    backend = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(UserAccessReportComponent);
    fixture.detectChanges();
  }

  async function settle(): Promise<void> { fixture.detectChanges(); await fixture.whenStable(); fixture.detectChanges(); }

  async function open(r: UserAccessReport): Promise<void> {
    create(true);
    backend.expectOne(url).flush(r);
    await settle();
  }

  afterEach(() => backend.verify());

  it('shows "system admins only" and loads nothing for anyone else', async () => {
    create(false);
    await settle();
    expect(text()).toContain('System admins only');
  });

  it('by user: one row per active user, with screens sorted into edit, view and blocked', async () => {
    await open(report());

    const rows = bodyRows();
    expect(rows.length).toBe(1); // the deactivated login is left out by default
    const cells = rows[0].querySelectorAll('td');
    expect(rows[0].textContent).toContain('Biselle Souza');
    expect(cells[0].textContent).toContain('Bookings');
    expect(cells[1].textContent).toContain('Guest Master');
    expect(cells[2].textContent).toContain('Access Report');
  });

  it('by user: 100 users are rows on pages of 25, never columns', async () => {
    await open(bigReport(100));

    expect(el().querySelectorAll('thead th').length).toBe(4);
    expect(bodyRows().length).toBe(USERS_PER_PAGE);
    expect(text()).toContain('Page 1 of 4');

    fixture.componentInstance.goTo(4);
    await settle();
    expect(bodyRows()[USERS_PER_PAGE - 1].textContent).toContain('user100');
  });

  it('by user: search finds users and goes back to page 1', async () => {
    await open(bigReport(100));
    fixture.componentInstance.goTo(3);
    fixture.componentInstance.setUserSearch('user042');
    await settle();

    expect(bodyRows().length).toBe(1);
    expect(fixture.componentInstance.page()).toBe(1);
  });

  it('by screen: a screen lists its users, the first few and then "+N more"', async () => {
    await open(bigReport(30));
    fixture.componentInstance.setView('screens');
    await settle();

    const row = bodyRows()[0];
    expect(row.querySelectorAll('.chip.write').length).toBe(LIST_PREVIEW);
    const more = row.querySelector('button.more') as HTMLButtonElement;
    expect(more.textContent).toContain(`+${30 - LIST_PREVIEW} more`);

    more.click();
    await settle();
    expect(bodyRows()[0].querySelectorAll('.chip.write').length).toBe(30);
  });

  it('by screen: "only screens someone can open" hides screens without view or edit access', async () => {
    await open(report());
    fixture.componentInstance.setView('screens');
    fixture.componentInstance.onlyWithAccess.set(true);
    await settle();

    expect(text()).toContain('Guest Master');
    expect(text()).not.toContain('Opens: Staff Master');
    expect(text()).not.toContain('Admin Reports');
  });

  it('can show deactivated logins too', async () => {
    await open(report());
    fixture.componentInstance.setShowDeactivated(true);
    await settle();
    expect(bodyRows().length).toBe(2);
  });

  it('a 403 from the API switches to the "system admins only" message', async () => {
    create(true);
    backend.expectOne(url).flush({ message: 'no' }, { status: 403, statusText: 'Forbidden' });
    await settle();
    expect(text()).toContain('System admins only');
  });
});
