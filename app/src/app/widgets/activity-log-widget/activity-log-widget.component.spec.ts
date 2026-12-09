import { ComponentFixture, TestBed } from '@angular/core/testing';
import { Observable, of, throwError } from 'rxjs';
import { ActivityService } from '../../services/activity.service';
import { ActivityWidgetDTO } from '../../models/activity.models';
import { ActivityLogWidgetComponent, groupByDay } from './activity-log-widget.component';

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
      providers: [{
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

  it('marks failed actions', () => {
    response = () => of([entry(1, { isSuccess: false, displayMessage: 'jane attempted BookingMove but it failed' })]);
    const page = create();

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
});
