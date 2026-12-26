/**
 * The Room Planner's calculations, kept apart from the component so they can be tested on their own:
 * the month's day columns, how a stay becomes a bar on the grid, bar styles and colours, and which
 * planner room a booking or block belongs to.
 */

export interface GuestDetails {
  guestId: string;
  firstName: string;
  lastName: string;
  email: string;
  phoneNumber: string;
  nationality: string;
}

/** A booking or maintenance block drawn as one bar across the planner grid. */
export interface BookingBar {
  bookingId: string;
  guestName: string;
  type: string;
  color: string;
  startDate: Date;
  endDate: Date;
  startCol: number; // Grid column start (1-based)
  span: number; // Number of days to span
  continuesFromPreviousMonth?: boolean; // Indicates if booking starts in previous month
  continuesNextMonth?: boolean; // Indicates if booking extends into next month
  propertyName?: string;
  checkInDate?: Date;
  checkOutDate?: Date;
  reason?: string; // maintenance blocks only: why the room is blocked
  guestDetails?: GuestDetails;
}

/** What is known about a stay before it is placed on the grid. */
export type BarInput = Omit<BookingBar, 'startCol' | 'span' | 'continuesFromPreviousMonth' | 'continuesNextMonth'>;

export interface PlannerDay {
  date: Date;
  dayOfWeek: string;
}

export const MAINTENANCE_COLOR = '#64748b';

/** The legend above the planner: bar type (its colour class), the name staff see, and what it means. */
export const PLANNER_LEGEND: { type: string; label: string; tooltip: string }[] = [
  { type: 'occupied', label: 'Booked', tooltip: 'Reserved. The guest has not arrived yet.' },
  { type: 'checkin', label: 'Checked in', tooltip: 'The guest has arrived and is staying.' },
  { type: 'checkout', label: 'Checked out', tooltip: 'The guest has left.' },
  { type: 'unconfirmed', label: 'Unconfirmed', tooltip: 'Not confirmed yet. The room is still held.' },
  { type: 'maintenance', label: 'Maintenance', tooltip: 'Room blocked. It cannot be booked.' }
];

const DAY_MS = 1000 * 60 * 60 * 24;

/** One column per day of the month (local dates), with the short English weekday name. */
export function plannerDays(month: Date): PlannerDay[] {
  const year = month.getFullYear();
  const m = month.getMonth();
  const daysInMonth = new Date(year, m + 1, 0).getDate();

  const days: PlannerDay[] = [];
  for (let day = 1; day <= daysInMonth; day++) {
    const date = new Date(year, m, day);
    days.push({ date, dayOfWeek: date.toLocaleDateString('en-US', { weekday: 'short' }) });
  }
  return days;
}

/**
 * Map whatever status the data holds ("Confirmed", "checked-in", "Booked", ...) to one of the planner's
 * bar styles. Unrecognised values render as "occupied" instead of an uncoloured (white) bar.
 */
export function normalizeBookingType(status: string | null | undefined): string {
  const s = (status || '').toLowerCase().replace(/[\s_-]/g, '');
  switch (s) {
    case 'checkin':
    case 'checkedin':
      return 'checkin';
    case 'checkout':
    case 'checkedout':
      return 'checkout';
    case 'unconfirmed':
    case 'pending':
      return 'unconfirmed';
    case 'maintenance':
      return 'maintenance';
    default:
      return 'occupied';
  }
}

/** Bar colour for a bar style. */
export function bookingColor(type: string): string {
  switch (type?.toLowerCase()) {
    case 'confirmed': return '#4caf50';
    case 'checkin': return '#2196f3';
    case 'checkout': return '#ff9800';
    case 'cancelled': return '#f44336';
    case 'pending':
    case 'unconfirmed': return '#9333ea';
    default: return '#4caf50';
  }
}

/**
 * Place a stay on the month's grid: the bar starts at its first day in the month and spans to its last day
 * in the month, both included. Returns null when no part of the stay is in the month.
 */
export function bookingBar(month: Date, booking: BarInput): BookingBar | null {
  const monthStart = new Date(month.getFullYear(), month.getMonth(), 1);
  const monthEnd = new Date(month.getFullYear(), month.getMonth() + 1, 0);
  monthEnd.setHours(23, 59, 59, 999);   // include the whole last day

  const barStart = new Date(Math.max(booking.startDate.getTime(), monthStart.getTime()));
  const barEnd = new Date(Math.min(booking.endDate.getTime(), monthEnd.getTime()));

  const dayDiff = Math.floor((barStart.getTime() - monthStart.getTime()) / DAY_MS);
  const span = Math.min(
    Math.floor((barEnd.getTime() - barStart.getTime()) / DAY_MS) + 1,
    monthEnd.getDate() - dayDiff   // never past the last day of the month
  );
  if (span <= 0) return null;

  return {
    ...booking,
    startCol: dayDiff + 1,   // 1-based column
    span,
    continuesFromPreviousMonth: booking.startDate.getTime() < monthStart.getTime(),
    continuesNextMonth: booking.endDate.getTime() > monthEnd.getTime()
  };
}

/** Key of a room's day cell in the planner's day map: "<roomId>-<yyyy-mm-dd of the UTC date>". */
export function dayKey(roomId: number, date: Date): string {
  return `${roomId}-${date.toISOString().split('T')[0]}`;
}

/**
 * The planner room a booking or block belongs to. Room codes are per property ("101" can exist in two
 * properties), so when both sides know their property the property must match too.
 */
export function findPlannerRoom<R extends { roomNumber: string; propertyId?: number | null }>(
  rooms: R[], roomNumber: string, propertyId?: number | null
): R | undefined {
  return rooms.find(r => r.roomNumber === roomNumber && (!r.propertyId || !propertyId || r.propertyId === propertyId));
}
