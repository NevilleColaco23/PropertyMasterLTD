import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { of } from 'rxjs';
import { environment } from '../../../environments/environment';
import { UserAccountsService } from '../UserAccounts/user-accounts.service';
import { NotificationService } from '../../../services/notification.service';
import { AccessReportComponent, csvField, periodRange, toCsv } from './access-report.component';
import { AccessReportPage, AccessReportRow } from './access-report.service';

const base = `${environment.apiUrl}/AccessReport`;

const row = (over: Partial<AccessReportRow> = {}): AccessReportRow => ({
  id: 1, timestamp: '2026-12-23T10:00:00Z', userId: 7, username: 'biselle', propertyId: 3, propertyName: 'Sunset Villa',
  module: 'Bookings', activityType: 'Update', action: 'Updated booking', displayMessage: 'biselle updated booking B-9',
  entityType: 'Booking', entityRef: 'B-9', isSuccess: true, errorMessage: null, changes: 'Price: 1 → 2',
  ipAddress: '10.0.0.1', device: 'Chrome on Windows', userAgent: 'Mozilla/5.0', durationMs: 12, ...over
});

const page = (rows: AccessReportRow[], total = rows.length): AccessReportPage => ({
  rows, total, page: 1, pageSize: 50, from: '2026-12-16T00:00:00Z', to: '2026-12-23T12:00:00Z',
  totals: { actions: total, users: 1, failed: rows.filter(r => !r.isSuccess).length, changes: 1 }
});

describe('Access Report helpers', () => {
  it('a custom period runs from the start of its first day to the end of its last', () => {
    const r = periodRange('custom', new Date(), '2026-12-01', '2026-12-03')!;
    expect(new Date(r.from).getTime()).toBe(new Date(2026, 11, 1).getTime());
    expect(new Date(r.to).getTime()).toBe(new Date(2026, 11, 4).getTime());
  });

  it('a reversed or incomplete custom period is refused', () => {
    expect(periodRange('custom', new Date(), '2026-12-05', '2026-12-01')).toBeNull();
    expect(periodRange('custom', new Date(), '', '2026-12-01')).toBeNull();
  });

  it('"today" starts at local midnight', () => {
    const now = new Date(2026, 11, 23, 15, 30);
    const r = periodRange('today', now, '', '')!;
    expect(new Date(r.from).getTime()).toBe(new Date(2026, 11, 23).getTime());
    expect(r.to).toBe(now.toISOString());
  });

  it('CSV quotes commas and quotes, and stops formulas', () => {
    expect(csvField('a,b')).toBe('"a,b"');
    expect(csvField('say "hi"')).toBe('"say ""hi"""');
    expect(csvField('=HYPERLINK("x")')).toBe(`"'=HYPERLINK(""x"")"`);
    expect(csvField(null)).toBe('');
  });

  it('CSV has a header and one line per row', () => {
    const lines = toCsv([row(), row({ id: 2, isSuccess: false })]).split('\r\n');
    expect(lines.length).toBe(3);
    expect(lines[0]).toContain('Time (UTC)');
    expect(lines[2]).toContain('Failed');
  });
});

describe('AccessReportComponent', () => {
  let fixture: ComponentFixture<AccessReportComponent>;
  let backend: HttpTestingController;
  let notify: jasmine.SpyObj<NotificationService>;
  const el = () => fixture.nativeElement as HTMLElement;
  const text = () => el().textContent ?? '';

  function create(isSystemAdmin: boolean): void {
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(), provideHttpClientTesting(),
        { provide: UserAccountsService, useValue: { me: () => of({ isSystemAdmin }) } },
        { provide: NotificationService, useValue: notify }
      ]
    });
    backend = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(AccessReportComponent);
    fixture.detectChanges();
  }

  async function settle(): Promise<void> { fixture.detectChanges(); await fixture.whenStable(); fixture.detectChanges(); }

  const reportRequest = () => backend.expectOne(r => r.url === base);
  const optionsRequest = () => backend.expectOne(`${base}/options`);

  beforeEach(() => {
    notify = jasmine.createSpyObj<NotificationService>('NotificationService', ['success', 'error']);
  });
  afterEach(() => backend.verify());

  it('shows "system admins only" and loads nothing for anyone else', async () => {
    create(false);
    await settle();
    expect(text()).toContain('System admins only');
  });

  it('loads the options and the last 7 days for a system admin', async () => {
    create(true);
    optionsRequest().flush({ users: [{ id: 7, name: 'biselle' }], properties: [], modules: ['Bookings'], activityTypes: ['Update'] });
    const req = reportRequest();
    expect(req.request.params.get('page')).toBe('1');
    expect(req.request.params.get('pageSize')).toBe('50');
    expect(req.request.params.has('userId')).toBeFalse();
    const days = (new Date(req.request.params.get('to')!).getTime() - new Date(req.request.params.get('from')!).getTime()) / 864e5;
    expect(Math.round(days)).toBe(7);
    req.flush(page([row()]));
    await settle();

    expect(text()).toContain('biselle updated booking B-9');
    expect(text()).toContain('Sunset Villa');
    expect(text()).toContain('Chrome on Windows');
  });

  it('shows the empty state when nothing matches', async () => {
    create(true);
    optionsRequest().flush({ users: [], properties: [], modules: [], activityTypes: [] });
    reportRequest().flush(page([]));
    await settle();
    expect(text()).toContain('No activity found');
  });

  it('a filter goes back to page 1 and is sent to the API', async () => {
    create(true);
    optionsRequest().flush({ users: [], properties: [], modules: [], activityTypes: [] });
    reportRequest().flush(page([row()], 120));
    await settle();

    fixture.componentInstance.goTo(2);
    const second = reportRequest();
    expect(second.request.params.get('page')).toBe('2');
    second.flush({ ...page([row()], 120), page: 2 });

    fixture.componentInstance.setOutcome('failed');
    const filtered = reportRequest();
    expect(filtered.request.params.get('outcome')).toBe('failed');
    expect(filtered.request.params.get('page')).toBe('1');
    filtered.flush(page([]));
  });

  it('opens a row to show its details', async () => {
    create(true);
    optionsRequest().flush({ users: [], properties: [], modules: [], activityTypes: [] });
    reportRequest().flush(page([row({ isSuccess: false, errorMessage: 'Guest name is required' })]));
    await settle();

    (el().querySelector('tr.row') as HTMLElement).click();
    await settle();
    expect(text()).toContain('Guest name is required');
    expect(text()).toContain('Price: 1 → 2');
  });

  it('a 403 from the API switches to the "system admins only" message', async () => {
    create(true);
    optionsRequest().flush({ users: [], properties: [], modules: [], activityTypes: [] });
    reportRequest().flush({ message: 'no' }, { status: 403, statusText: 'Forbidden' });
    await settle();
    expect(text()).toContain('System admins only');
  });
});
