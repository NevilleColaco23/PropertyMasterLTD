import { BOOKING_SOURCES, BookingEditDTO, PAYMENT_STATUSES } from '../services/bookings.service';

/**
 * Everything printed on the booking PDF. Built from the form values when a booking is saved, or from a saved booking
 * (receiptFromBooking) when it is downloaded later, e.g. from View details in the Bookings Report.
 */
export interface BookingReceipt {
  bookingId: string;
  guestName: string;
  email: string;
  phone: string;
  nationality: string;
  dateOfBirth: Date | null;
  placeOfBirth: string;
  address: string;
  room: string;
  checkIn: Date;
  checkOut: Date;
  nights: number;
  adults: number;
  children: number;
  currency: string;
  price: number;
  tax: number;
  paymentStatus: string;
  source: string;
  confirmed: boolean;
  specialRequests: string;
  roomPreferences: string;
  remarks: string;
  /** The booking's state now, e.g. "Checked in" (shown instead of Confirmed/Unconfirmed when given). */
  statusLabel?: string;
  /** Total guests, used when adults/children aren't known. */
  guests?: number;
  /** Money received so far; when given, the paid amount and balance are printed. */
  amountPaid?: number;
  paymentMethod?: string;
}

const STATUS_LABELS: Record<string, string> = {
  checkedin: 'Checked in', checkin: 'Checked in', checkedout: 'Checked out', cancelled: 'Cancelled'
};

/** The PDF content for a booking loaded from the API (GET Bookings/{id}/details). */
export function receiptFromBooking(b: BookingEditDTO): BookingReceipt {
  const checkIn = new Date(b.checkInDate);
  const checkOut = new Date(b.checkOutDate);
  const day = (d: Date) => Date.UTC(d.getUTCFullYear(), d.getUTCMonth(), d.getUTCDate());
  const nights = Math.max(1, Math.round((day(checkOut) - day(checkIn)) / 86400000));
  const g = b.guest ?? ({} as BookingEditDTO['guest']);
  const status = (b.status || '').toLowerCase();
  return {
    bookingId: b.bookingId,
    guestName: `${g.firstName ?? ''} ${g.lastName ?? ''}`.trim() || 'Guest',
    email: g.email || '', phone: g.phoneNumber || '', nationality: g.nationality || '',
    dateOfBirth: g.dateOfBirth ? new Date(g.dateOfBirth) : null,
    placeOfBirth: '',
    address: g.address || '',
    room: b.roomNumber || '',
    checkIn, checkOut, nights,
    adults: 0, children: 0, guests: b.numberOfGuests || 0,
    currency: '',
    price: Number(b.totalPrice) || 0,
    tax: 0,
    paymentStatus: PAYMENT_STATUSES.find(p => p.id === String(b.paymentStatusId))?.label ?? '',
    source: BOOKING_SOURCES.find(s => s.id === String(b.bookingSourceId))?.label ?? '',
    confirmed: b.isConfirmed !== false,
    specialRequests: b.specialRequests || '',
    roomPreferences: '',
    remarks: '',
    statusLabel: STATUS_LABELS[status] ?? (b.isConfirmed === false ? 'Unconfirmed' : 'Confirmed'),
    amountPaid: Number(b.amountPaid) || 0,
    paymentMethod: b.paymentMethod || ''
  };
}

const fmtDate = (d: Date | null) =>
  d ? d.toLocaleDateString('en-GB', { weekday: 'short', day: 'numeric', month: 'short', year: 'numeric' }) : '';
const fmtMoney = (cur: string, n: number) =>
  `${cur} ${n.toLocaleString('en-US', { minimumFractionDigits: 2, maximumFractionDigits: 2 })}`.trim();

/** Builds the PDF and saves it. jsPDF is loaded on demand so it stays out of the main bundle. */
export async function downloadBookingPdf(r: BookingReceipt): Promise<void> {
  const { jsPDF } = await import('jspdf');
  const doc = new jsPDF({ unit: 'pt', format: 'a4' });
  const left = 48;
  const right = 595 - 48;
  const labelW = 130;
  let y = 56;

  const ensureSpace = (needed: number) => {
    if (y + needed > 800) { doc.addPage(); y = 56; }
  };

  doc.setFont('helvetica', 'bold').setFontSize(20).setTextColor(16, 24, 40);
  doc.text(r.statusLabel === 'Cancelled' ? 'Booking (cancelled)' : 'Booking confirmation', left, y);
  y += 22;
  doc.setFont('helvetica', 'normal').setFontSize(11).setTextColor(102, 112, 133);
  doc.text(`Booking ID ${r.bookingId}  ·  ${r.statusLabel ?? (r.confirmed ? 'Confirmed' : 'Unconfirmed')}`, left, y);
  y += 14;
  doc.setDrawColor(29, 78, 216).setLineWidth(1.5).line(left, y, right, y);
  y += 24;

  const section = (title: string) => {
    ensureSpace(40);
    doc.setFont('helvetica', 'bold').setFontSize(12).setTextColor(29, 78, 216);
    doc.text(title, left, y);
    y += 8;
    doc.setDrawColor(228, 231, 236).setLineWidth(0.5).line(left, y, right, y);
    y += 16;
  };

  const row = (label: string, value: string, bold = false) => {
    if (!value) return;
    const lines = doc.splitTextToSize(value, right - left - labelW) as string[];
    ensureSpace(lines.length * 14 + 4);
    doc.setFont('helvetica', 'normal').setFontSize(10).setTextColor(102, 112, 133);
    doc.text(label, left, y);
    doc.setFont('helvetica', bold ? 'bold' : 'normal').setFontSize(10.5).setTextColor(16, 24, 40);
    doc.text(lines, left + labelW, y);
    y += lines.length * 14 + 4;
  };

  section('Guest');
  row('Name', r.guestName);
  row('Email', r.email);
  row('Phone', r.phone);
  row('Nationality', r.nationality);
  row('Date of birth', fmtDate(r.dateOfBirth));
  row('Place of birth', r.placeOfBirth);
  row('Home address', r.address);
  y += 8;

  section('Stay');
  row('Room', r.room);
  row('Check-in', fmtDate(r.checkIn));
  row('Check-out', fmtDate(r.checkOut));
  row('Nights', r.nights > 0 ? String(r.nights) : '');
  if (r.adults > 0) {
    row('Guests', `${r.adults} adult${r.adults === 1 ? '' : 's'}` +
      (r.children > 0 ? `, ${r.children} child${r.children === 1 ? '' : 'ren'}` : ''));
  } else if (r.guests) {
    row('Guests', String(r.guests));
  }
  y += 8;

  section('Payment');
  row('Price', fmtMoney(r.currency, r.price));
  if (r.tax > 0) row('Tax', fmtMoney(r.currency, r.tax));
  row('Total', fmtMoney(r.currency, r.price + r.tax), true);
  if (r.amountPaid !== undefined) {
    // A booking marked Paid owes nothing, even when no amount was recorded
    const paid = r.paymentStatus === 'Paid' ? Math.max(r.amountPaid, r.price + r.tax) : r.amountPaid;
    row('Paid', fmtMoney(r.currency, paid));
    row('Balance due', fmtMoney(r.currency, Math.max(0, r.price + r.tax - paid)), true);
    row('Payment method', r.paymentMethod ?? '');
  }
  row('Payment status', r.paymentStatus);
  row('Booking source', r.source);

  if (r.specialRequests || r.roomPreferences || r.remarks) {
    y += 8;
    section('Notes');
    row('Special requests', r.specialRequests);
    row('Room preferences', r.roomPreferences);
    row('Remarks', r.remarks);
  }

  doc.setFont('helvetica', 'normal').setFontSize(9).setTextColor(152, 162, 179);
  doc.text(`Generated ${new Date().toLocaleString('en-GB')}`, left, 820);

  doc.save(`booking-${r.bookingId}.pdf`);
}
