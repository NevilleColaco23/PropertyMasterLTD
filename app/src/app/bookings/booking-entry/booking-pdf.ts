/** Everything printed on the booking PDF. Built from the form values at the moment the booking was saved. */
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
}

const fmtDate = (d: Date | null) =>
  d ? d.toLocaleDateString('en-GB', { weekday: 'short', day: 'numeric', month: 'short', year: 'numeric' }) : '';
const fmtMoney = (cur: string, n: number) =>
  `${cur} ${n.toLocaleString('en-US', { minimumFractionDigits: 2, maximumFractionDigits: 2 })}`;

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
  doc.text('Booking confirmation', left, y);
  y += 22;
  doc.setFont('helvetica', 'normal').setFontSize(11).setTextColor(102, 112, 133);
  doc.text(`Booking ID ${r.bookingId}  ·  ${r.confirmed ? 'Confirmed' : 'Unconfirmed'}`, left, y);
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
  row('Guests', `${r.adults} adult${r.adults === 1 ? '' : 's'}` +
    (r.children > 0 ? `, ${r.children} child${r.children === 1 ? '' : 'ren'}` : ''));
  y += 8;

  section('Payment');
  row('Price', fmtMoney(r.currency, r.price));
  if (r.tax > 0) row('Tax', fmtMoney(r.currency, r.tax));
  row('Total', fmtMoney(r.currency, r.price + r.tax), true);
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
