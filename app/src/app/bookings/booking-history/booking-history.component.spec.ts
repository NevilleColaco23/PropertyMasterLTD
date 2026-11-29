import { AfterViewInit, Component, ViewChild } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { of, throwError } from 'rxjs';
import { BookingHistoryComponent, parseLogLine } from './booking-history.component';
import { BookingsService } from '../services/bookings.service';

const LOG = [
  '2026-11-29 16:45:28 UTC | Booking created | by neville@example.com (user 1) | room 101, 27 Nov 2026 to 30 Nov 2026',
  '2026-11-29 21:10:00 UTC | Checked in | by neville@example.com (user 1) | payment 500 by Cash',
  '2026-11-29 21:19:33 UTC | Check-in undone | by user 19 | booking details restored to before check-in'
];

describe('BookingHistoryComponent', () => {
  let detailsCalls: number;

  function setup(details: any) {
    detailsCalls = 0;
    TestBed.configureTestingModule({
      imports: [BookingHistoryComponent],
      providers: [{ provide: BookingsService, useValue: { getBookingDetails: () => { detailsCalls++; return details; } } }]
    });
  }

  function create(inputs: { bookingId?: string; log?: string[] | null }): ComponentFixture<BookingHistoryComponent> {
    const fixture = TestBed.createComponent(BookingHistoryComponent);
    Object.assign(fixture.componentInstance, inputs);
    fixture.componentInstance.ngOnChanges();   // inputs set directly (no host), so call what Angular would
    fixture.detectChanges();
    return fixture;
  }

  const el = (f: ComponentFixture<any>) => f.nativeElement as HTMLElement;
  const header = (f: ComponentFixture<any>) => el(f).querySelector('mat-expansion-panel-header') as HTMLElement;
  const open = async (f: ComponentFixture<any>) => {
    header(f).click();
    f.detectChanges();
    await f.whenStable();      // the history is applied after the click, not during rendering
    f.detectChanges();
  };

  describe('given only a booking id (loads when opened)', () => {
    it('is collapsed on load and has not asked for anything', () => {
      setup(of({ log: LOG }));
      const f = create({ bookingId: 'DUMMY-0023' });
      expect(el(f).querySelector('mat-expansion-panel')!.classList).not.toContain('mat-expanded');
      expect(header(f).getAttribute('aria-expanded')).toBe('false');
      expect(el(f).textContent).toContain('History');
      expect(detailsCalls).toBe(0);
    });

    it('loads once on opening and lists the entries oldest first', async () => {
      setup(of({ log: LOG }));
      const f = create({ bookingId: 'DUMMY-0023' });
      await open(f);

      expect(detailsCalls).toBe(1);
      const actions = Array.from(el(f).querySelectorAll('.entry-action')).map(e => e.textContent!.trim());
      expect(actions).toEqual(['Booking created', 'Checked in', 'Check-in undone']);
      expect(el(f).textContent).toContain('3 entries');
      expect(el(f).textContent).toContain('neville@example.com (user 1)');
      expect(el(f).textContent).toContain('payment 500 by Cash');
    });

    it('does not ask again when closed and reopened', async () => {
      setup(of({ log: LOG }));
      const f = create({ bookingId: 'DUMMY-0023' });
      await open(f);
      await open(f);   // closes
      await open(f);   // opens again
      expect(detailsCalls).toBe(1);
    });

    it('says so when there is no history yet, including older bookings with no log field', async () => {
      setup(of({}));
      const f = create({ bookingId: 'OLD-1' });
      await open(f);
      expect(el(f).textContent).toContain('No history recorded');
    });

    it('shows an error and can try again', async () => {
      setup(throwError(() => new Error('boom')));
      const f = create({ bookingId: 'DUMMY-0023' });
      await open(f);
      expect(el(f).textContent).toContain("Couldn't load the history");

      (el(f).querySelector('.note.error button') as HTMLElement).click();
      await f.whenStable();
      f.detectChanges();
      expect(detailsCalls).toBe(2);
    });
  });

  describe('given the log (no request needed)', () => {
    it('shows it without asking the server', async () => {
      setup(of({ log: ['should not be used'] }));
      const f = create({ log: LOG });
      await open(f);
      expect(detailsCalls).toBe(0);
      expect(el(f).querySelectorAll('.entry-action').length).toBe(3);
      expect(el(f).textContent).toContain('3 entries');
    });

    it('shows "No history" for an empty log, without asking the server', async () => {
      setup(of({}));
      const f = create({ log: [] });
      await open(f);
      expect(detailsCalls).toBe(0);
      expect(el(f).textContent).toContain('No history recorded');
    });
  });

  // Regression: the panel emits "opened" while Angular is still rendering. Changing state right then threw
  // ExpressionChangedAfterItHasBeenCheckedError and left the panel showing "0 entries".
  describe('opened during change detection', () => {
    @Component({
      standalone: true,
      imports: [BookingHistoryComponent],
      template: `<app-booking-history bookingId="DUMMY-0023" />`
    })
    class Host implements AfterViewInit {
      @ViewChild(BookingHistoryComponent) history!: BookingHistoryComponent;
      ngAfterViewInit(): void { this.history.load(); }   // runs inside the render, as the panel's "opened" does
    }

    it('does not throw, and shows the entries once rendering is done', async () => {
      setup(of({ log: LOG }));
      const f = TestBed.createComponent(Host);

      expect(() => f.detectChanges()).not.toThrow();
      await f.whenStable();
      f.detectChanges();

      expect(el(f).querySelectorAll('.entry-action').length).toBe(3);
    });
  });
});

describe('parseLogLine', () => {
  it('splits time, action, user and detail', () => {
    const e = parseLogLine(LOG[0]);
    expect(e.action).toBe('Booking created');
    expect(e.user).toBe('neville@example.com (user 1)');
    expect(e.detail).toBe('room 101, 27 Nov 2026 to 30 Nov 2026');
    expect(e.time!.toISOString()).toBe('2026-11-29T16:45:28.000Z');
  });

  it('shows older lines that only have an id as they were written', () => {
    expect(parseLogLine(LOG[2]).user).toBe('user 19');
  });

  it('handles a line with no user and no detail', () => {
    expect(parseLogLine('2026-11-29 16:45:28 UTC | Booking created'))
      .toEqual(jasmine.objectContaining({ action: 'Booking created', user: '', detail: '' }));
  });

  it('handles a line with a detail but no user', () => {
    const e = parseLogLine('2026-11-29 16:45:28 UTC | Booking created | room 101');
    expect(e.user).toBe('');
    expect(e.detail).toBe('room 101');
  });

  it('keeps every part of a detail that contains the separator', () => {
    const e = parseLogLine('2026-11-29 21:10:00 UTC | Checked out | by user 7 | early | payment 100');
    expect(e.user).toBe('user 7');
    expect(e.detail).toBe('early · payment 100');
  });

  it('splits the detail into one item per change, so each can be shown on its own line', () => {
    const e = parseLogLine('2026-11-29 21:35:45 UTC | Checked in | by neville@example.com (user 19) | Price: (none) → 10; Payment status: Pending → Paid; Guest details changed: phone');
    expect(e.items).toEqual(['Price: (none) → 10', 'Payment status: Pending → Paid', 'Guest details changed: phone']);
  });

  it('has no items when there is no detail', () => {
    expect(parseLogLine('2026-11-29 16:45:28 UTC | Booking created | by user 1').items).toEqual([]);
  });

  it('shows NA when the user could not be worked out', () => {
    expect(parseLogLine('2026-11-29 16:45:28 UTC | Checked in | by NA | Price: (none) → 10').user).toBe('NA');
    expect(parseLogLine('2026-11-29 16:45:28 UTC | Checked in | by NA (user 19)').user).toBe('NA (user 19)');
  });

  it('shows a line it cannot parse as it is', () => {
    const e = parseLogLine('something written by hand');
    expect(e.time).toBeNull();
    expect(e.action).toBe('something written by hand');
  });
});
