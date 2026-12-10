import { ComponentFixture, TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { Observable, of, throwError } from 'rxjs';
import { ActivityService } from '../../services/activity.service';
import { ActivityWidgetDTO } from '../../models/activity.models';
import { ActivityLogWidgetComponent, groupByDay, parseChanges } from './activity-log-widget.component';

describe('ActivityLogWidgetComponent', () => {
  let fixture: ComponentFixture<ActivityLogWidgetComponent>;
  let component: ActivityLogWidgetComponent;
  let requestedCount: number | undefined;
  let response: () => Observable<ActivityWidgetDTO[]>;

  const minutesAgo = (m: number) => new Date(Date.now() - m * 60000).toISOString();
  const entry = (m: number, extra: Partial<ActivityWidgetDTO> = {}): ActivityWidgetDTO =>
    ({ displayMessage: `action ${m}`, action: 'Update Booking', timestamp: minutesAgo(m), activityType: 'Update', isSuccess: true, ...extra });

  beforeEach(async () => {
    requestedCount = undefined;
    response = () => of([]);
    await TestBed.configureTestingModule({
      imports: [ActivityLogWidgetComponent],
      providers: [provideRouter([]), {
        provide: ActivityService,
        useValue: { getWidgetData: (count: number) => { requestedCount = count; return response(); } }
      }]
    }).compileComponents();
  });

  function create(): HTMLElement {
    fixture = TestBed.createComponent(ActivityLogWidgetComponent);
    component = fixture.componentInstance;
    fixture.detectChanges();
    return fixture.nativeElement as HTMLElement;
  }

  it('asks the API for the latest 50 actions', () => {
    create();
    expect(requestedCount).toBe(50);
  });

  it('never shows more than 50 rows, newest first', () => {
    response = () => of(Array.from({ length: 70 }, (_, i) => entry(i)));
    const page = create();

    expect(component.count).toBe(50);
    expect(page.querySelectorAll('.al-row').length).toBe(50);
    expect(page.querySelector('.al-message')?.textContent).toContain('action 0');
    expect(page.textContent).toContain('Your last 50 actions');
  });

  it('marks failed actions and says why', () => {
    response = () => of([entry(1, { isSuccess: false, displayMessage: 'jane tried to check in booking K7Q2M9XP4A', errorMessage: 'Guest name is required' })]);
    const page = create();

    expect(page.querySelector('.al-reason')?.textContent).toContain('Guest name is required');

    expect(page.querySelector('.al-row.failed')).toBeTruthy();
    expect(page.querySelector('.al-failed')?.textContent).toContain('Failed');
  });

  it('shows the module next to the time', () => {
    response = () => of([entry(1, { module: 'Bookings' })]);
    const page = create();

    expect(page.querySelector('.al-meta')?.textContent).toContain('Bookings');
  });

  it('says when nothing has been logged', () => {
    const page = create();
    expect(page.textContent).toContain('No activity yet');
  });

  it('offers to try again when loading fails', () => {
    response = () => throwError(() => new Error('500'));
    const page = create();

    expect(component.error).toBeTrue();
    expect(page.textContent).toContain("Couldn't load your activity.");

    response = () => of([entry(1)]);
    component.load();
    fixture.detectChanges();
    expect(component.error).toBeFalse();
    expect(component.count).toBe(1);
  });

  it('groups rows into Today, Yesterday and earlier days', () => {
    const now = new Date(2026, 11, 10, 12, 0);
    const at = (d: number, h: number) => entry(0, { timestamp: new Date(2026, 11, d, h, 0).toISOString() });

    const days = groupByDay([at(10, 11), at(10, 9), at(9, 18), at(8, 8)], now);

    expect(days.map(d => d.label)).toEqual(['Today', 'Yesterday', 'Tue 8 Dec']);
    expect(days.map(d => d.items.length)).toEqual([2, 1, 1]);
  });

  it('shows what changed, one line per field, old and new', () => {
    response = () => of([entry(1, {
      displayMessage: 'jane checked in booking K7Q2M9XP4A (John Smith, Room 101)',
      changes: 'Status: confirmed → checkedin; Price: (none) → 3000; early check-out, stay shortened'
    })]);
    const page = create();

    const lines = page.querySelectorAll('.al-changes li');
    expect(lines.length).toBe(3);
    expect(lines[0].querySelector('.al-field')?.textContent).toContain('Status');
    expect(lines[0].querySelector('.al-old')?.textContent).toContain('confirmed');
    expect(lines[0].querySelector('.al-new')?.textContent).toContain('checkedin');
    expect(lines[2].textContent).toContain('early check-out, stay shortened');
    expect(page.querySelector('.al-message')?.textContent).toContain('John Smith, Room 101');
  });

  it('opens the booking a row is about', () => {
    response = () => of([entry(1, { entityType: 'Booking', entityRef: 'K7Q2M9XP4A' })]);
    const page = create();
    const navigate = spyOn(TestBed.inject(Router), 'navigate').and.resolveTo(true);

    (page.querySelector('.al-row.linked') as HTMLElement).click();

    expect(navigate).toHaveBeenCalledWith(['/propertyLanding/bookingsReport/edit', 'K7Q2M9XP4A']);
  });

  it('does not make rows about other records clickable', () => {
    response = () => of([entry(1, { entityType: 'Dashboard', entityRef: '4' })]);
    const page = create();

    expect(page.querySelector('.al-row.linked')).toBeNull();
  });

  it('parses change text', () => {
    expect(parseChanges(null)).toEqual([]);
    expect(parseChanges('no changes')).toEqual([]);
    expect(parseChanges('Room: 101 → 204')).toEqual([{ field: 'Room', from: '101', to: '204' }]);
    expect(parseChanges('Status: cancelled; Reason: Guest asked')).toEqual([
      { field: 'Status', from: null, to: 'cancelled' },
      { field: 'Reason', from: null, to: 'Guest asked' }
    ]);
  });
});
