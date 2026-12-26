import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { of } from 'rxjs';
import { Dashboard1Component } from './dashboard1.component';
import { DashboardService } from '../../services/dashboard.service';
import { BookingsService } from '../../bookings/services/bookings.service';
import { PostsService } from '../../profile/posts.service';
import { FeedSettingsService } from '../../profile/feed-settings.service';
import { PLANNER_LEGEND, normalizeBookingType } from './room-planner-layout';

/**
 * The Room Planner's calculations: day columns, booking bars, colours, which room a booking or block lands on.
 * Dates use June 2026 (no daylight-saving change), so they hold in any time zone.
 */
describe('Room Planner layout', () => {
  it('names and explains every bar type in the legend', () => {
    expect(PLANNER_LEGEND.map(l => [l.label, l.tooltip])).toEqual([
      ['Booked', 'Reserved. The guest has not arrived yet.'],
      ['Checked in', 'The guest has arrived and is staying.'],
      ['Checked out', 'The guest has left.'],
      ['Unconfirmed', 'Not confirmed yet. The room is still held.'],
      ['Maintenance', 'Room blocked. It cannot be booked.']
    ]);
    for (const l of PLANNER_LEGEND) expect(normalizeBookingType(l.type)).toBe(l.type);   // real bar types, so the swatch gets its colour
  });

  function planner(month = new Date(2026, 5, 1)) {
    TestBed.configureTestingModule({
      imports: [Dashboard1Component],
      providers: [
        provideRouter([]),
        { provide: DashboardService, useValue: {} },
        { provide: BookingsService, useValue: {} },
        { provide: PostsService, useValue: { unseenCount$: of(0) } },
        { provide: FeedSettingsService, useValue: {} }
      ]
    });
    const c = TestBed.createComponent(Dashboard1Component).componentInstance as any;   // not rendered: only the logic runs
    c.currentPlannerMonth = month;
    return c;
  }

  const rooms = [
    { id: 1, roomNumber: '101', propertyId: 10, propertyName: 'Sea View' },
    { id: 2, roomNumber: '101', propertyId: 20, propertyName: 'City Inn' },   // same room code, other property
    { id: 3, roomNumber: '102', propertyId: 10, propertyName: 'Sea View' }
  ];

  function booking(over: any = {}) {
    return {
      bookingId: 'B1', roomNumber: '101', propertyId: 20, propertyName: 'City Inn', status: 'Confirmed',
      checkInDate: '2026-06-10T00:00:00Z', checkOutDate: '2026-06-13T00:00:00Z',
      guestId: 'G1', guestFirstName: 'Ann', guestLastName: 'Lee', guestEmail: 'ann@example.com',
      guestPhoneNumber: '1', guestNationality: 'DE', ...over
    };
  }

  beforeEach(() => spyOn(console, 'warn'));

  it('has one column per day of the month, with the short weekday name', () => {
    const c = planner(new Date(2028, 1, 1));   // February of a leap year
    c.generatePlannerDays();

    expect(c.plannerDays.length).toBe(29);
    expect(c.plannerDays[0].date).toEqual(new Date(2028, 1, 1));
    expect(c.plannerDays[0].dayOfWeek).toBe('Tue');
    expect(c.plannerDays[28].date).toEqual(new Date(2028, 1, 29));
  });

  it('maps every status spelling to one of the bar styles', () => {
    const c = planner();
    const cases: Array<[string | null | undefined, string]> = [
      ['Checked-In', 'checkin'], ['check_in', 'checkin'], ['CheckIn', 'checkin'],
      ['checked out', 'checkout'], ['CheckOut', 'checkout'],
      ['Pending', 'unconfirmed'], ['unconfirmed', 'unconfirmed'],
      ['Maintenance', 'maintenance'],
      ['Confirmed', 'occupied'], ['Booked', 'occupied'], ['', 'occupied'], [null, 'occupied'], [undefined, 'occupied']
    ];
    for (const [status, type] of cases) expect(c.normalizeBookingType(status)).withContext(String(status)).toBe(type);
  });

  it('colours each bar style', () => {
    const c = planner();
    expect(c.getBookingColor('checkin')).toBe('#2196f3');
    expect(c.getBookingColor('checkout')).toBe('#ff9800');
    expect(c.getBookingColor('unconfirmed')).toBe('#9333ea');
    expect(c.getBookingColor('pending')).toBe('#9333ea');
    expect(c.getBookingColor('cancelled')).toBe('#f44336');
    expect(c.getBookingColor('occupied')).toBe('#4caf50');
    expect(c.getBookingColor('Confirmed')).toBe('#4caf50');
  });

  describe('booking bars', () => {
    function bar(start: Date, end: Date) {
      const c = planner();
      c.addBookingBar(7, { bookingId: 'X', guestName: 'G', type: 'occupied', color: '#4caf50', startDate: start, endDate: end });
      return c.getBookingBars(7);
    }

    it('starts at the check-in day and spans check-in to check-out inclusive', () => {
      const [b] = bar(new Date(2026, 5, 10), new Date(2026, 5, 13));
      expect(b.startCol).toBe(10);
      expect(b.span).toBe(4);
      expect(b.continuesFromPreviousMonth).toBeFalse();
      expect(b.continuesNextMonth).toBeFalse();
    });

    it('is cut at the month start when the stay began last month', () => {
      const [b] = bar(new Date(2026, 4, 28), new Date(2026, 5, 3));
      expect(b.startCol).toBe(1);
      expect(b.span).toBe(3);
      expect(b.continuesFromPreviousMonth).toBeTrue();
      expect(b.continuesNextMonth).toBeFalse();
    });

    it('is cut at the month end when the stay goes on into next month', () => {
      const [b] = bar(new Date(2026, 5, 28), new Date(2026, 6, 4));
      expect(b.startCol).toBe(28);
      expect(b.span).toBe(3);
      expect(b.continuesNextMonth).toBeTrue();
    });

    it('is not drawn for a stay outside the month', () => {
      expect(bar(new Date(2026, 6, 2), new Date(2026, 6, 5))).toEqual([]);
    });

    it('a room with no bookings has no bars', () => {
      expect(planner().getBookingBars(99)).toEqual([]);
    });
  });

  describe('placing bookings', () => {
    it('draws the booking on its room with guest name, style and colour', () => {
      const c = planner();
      c.rooms = rooms;
      c.processBookingsForPlanner([booking({ propertyId: 10 })]);

      const [b] = c.getBookingBars(1);
      expect(b.bookingId).toBe('B1');
      expect(b.guestName).toBe('Ann Lee');
      expect(b.type).toBe('occupied');
      expect(b.color).toBe('#4caf50');
      // The API sends UTC midnight; the planner places it by local date (day 10 in Europe, day 9 west of UTC)
      expect(b.startCol).toBe(new Date('2026-06-10T00:00:00Z').getDate());
      expect(b.guestDetails.email).toBe('ann@example.com');
      // one day cell per night, check-out day included
      const cells = [...c.roomBookings.keys()].filter((k: string) => k.startsWith('1-'));
      expect(cells.length).toBe(4);
    });

    // Room codes are per property: with two properties on the planner, "101" exists twice
    it('draws the booking on the room of its own property when two properties share the room code', () => {
      const c = planner();
      c.rooms = rooms;
      c.processBookingsForPlanner([booking({ propertyId: 20 })]);

      expect(c.getBookingBars(1)).toEqual([]);
      expect(c.getBookingBars(2).map((b: any) => b.bookingId)).toEqual(['B1']);
    });

    it('falls back to the room code alone for a booking without a property', () => {
      const c = planner();
      c.rooms = rooms;
      c.processBookingsForPlanner([booking({ propertyId: 0 })]);
      expect(c.getBookingBars(1).length).toBe(1);
    });

    it('shows "Guest" when the guest name is not available', () => {
      const c = planner();
      c.rooms = rooms;
      c.processBookingsForPlanner([booking({ propertyId: 10, guestFirstName: 'Unavailable', guestLastName: 'Unavailable' })]);
      const [b] = c.getBookingBars(1);
      expect(b.guestName).toBe('Guest');
      expect(b.guestDetails).toBeUndefined();
    });

    it('skips a booking whose room is not on the planner', () => {
      const c = planner();
      c.rooms = rooms;
      c.processBookingsForPlanner([booking({ roomNumber: '999' })]);
      expect(c.roomBookingBars.size).toBe(0);
    });

    it('replaces the previous month\'s bookings', () => {
      const c = planner();
      c.rooms = rooms;
      c.processBookingsForPlanner([booking({ propertyId: 10 })]);
      c.processBookingsForPlanner([]);
      expect(c.roomBookingBars.size).toBe(0);
      expect(c.roomBookings.size).toBe(0);
    });
  });

  describe('placing maintenance blocks', () => {
    const block = { blockId: 'K1', roomNumber: '101', propertyId: 20, startDate: '2026-06-20T00:00:00Z', endDate: '2026-06-22T00:00:00Z', reason: 'Paint' };

    it('draws the block on the room of its own property', () => {
      const c = planner();
      c.rooms = rooms;
      c.processBlocksForPlanner([block]);

      expect(c.getBookingBars(1)).toEqual([]);
      const [b] = c.getBookingBars(2);
      expect(b.type).toBe('maintenance');
      expect(b.guestName).toBe('Maintenance · Paint');
      expect(b.color).toBe('#64748b');
    });

    it('marks the blocked nights only (the end day is back in service) and never covers a booking', () => {
      const c = planner();
      c.rooms = rooms;
      c.roomBookings.set(`2-${new Date('2026-06-21T00:00:00Z').toISOString().split('T')[0]}`, { type: 'occupied' });
      c.processBlocksForPlanner([block]);

      const cells = [...c.roomBookings.entries()].filter(([k]: [string, any]) => k.startsWith('2-'));
      expect(cells.map(([, v]: [string, any]) => v.type)).toEqual(['occupied', 'maintenance']);
    });
  });
});
