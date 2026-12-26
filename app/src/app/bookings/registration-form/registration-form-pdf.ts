import type { jsPDF } from 'jspdf';

/**
 * Everything the German registration form (Meldeschein) may contain: section 30 (2) BMG allows no more than this, so
 * don't add contact details, prices, the room or the booking number. Dates are yyyy-MM-dd (a time after them is ignored).
 */
export interface RegistrationForm {
  propertyName: string;
  arrival: string;
  departure: string;
  familyName: string;
  firstNames: string;
  dateOfBirth: string;
  nationality: string;
  address: string;
  /** null = not answered: an empty line is printed */
  companionCount: number | null;
  companionNationalities: string;
  idNumber: string;
}

/** The part of the form that comes from the booking and the guest; the rest is asked before printing. */
export type RegistrationGuest = Omit<RegistrationForm, 'propertyName' | 'companionCount' | 'companionNationalities'>;

/** Picks only what the form may contain, from a booking's stay and the guest's details (saved, or typed in at check-in). */
export function registrationGuest(
  stay: { checkInDate: string; checkOutDate: string },
  guest: { firstName?: string; lastName?: string; dateOfBirth?: string | null; nationality?: string; address?: string; idNumber?: string }
): RegistrationGuest {
  return {
    arrival: stay.checkInDate ?? '', departure: stay.checkOutDate ?? '',
    familyName: guest.lastName ?? '', firstNames: guest.firstName ?? '',
    dateOfBirth: guest.dateOfBirth ?? '', nationality: guest.nationality ?? '',
    address: guest.address ?? '', idNumber: guest.idNumber ?? ''
  };
}

/** yyyy-MM-dd as dd.MM.yyyy; empty when there is no date (the API sends year 1 for a missing one). */
function germanDate(iso: string): string {
  const m = /^(\d{4})-(\d{2})-(\d{2})/.exec(iso);
  return m && m[1] !== '0001' ? `${m[3]}.${m[2]}.${m[1]}` : '';
}

/** Builds the form as a one-page A4 PDF. jsPDF is loaded on demand so it stays out of the main bundle. */
export async function buildRegistrationForm(r: RegistrationForm): Promise<jsPDF> {
  const { jsPDF } = await import('jspdf');
  const doc = new jsPDF({ unit: 'pt', format: 'a4' });
  doc.setProperties({ title: 'Meldeschein' });
  const left = 48;
  const right = 595 - 48;
  const valueX = left + 210;
  const valueSize = 11;
  let y = 60;

  const label = (german: string, english: string, x: number, top: number) => {
    doc.setFont('helvetica', 'bold').setFontSize(10).setTextColor(16, 24, 40).text(german, x, top);
    doc.setFont('helvetica', 'normal').setFontSize(8.5).setTextColor(102, 112, 133).text(english, x, top + 11);
  };

  const line = (x1: number, x2: number, at: number) => doc.setDrawColor(71, 84, 103).setLineWidth(0.6).line(x1, at, x2, at);

  const value = (text: string, x: number, top: number) => {
    // The PDF's built-in font only has Western European letters. Anything else (Polish, Turkish, Cyrillic, Chinese...)
    // is drawn by the browser and added as a picture, so the guest's name is never printed garbled.
    if (/^[\u0020-\u00ff]*$/.test(text)) {
      doc.setFont('helvetica', 'normal').setFontSize(valueSize).setTextColor(16, 24, 40).text(text, x, top);
      return;
    }
    const scale = 4;
    const font = `${valueSize * scale}px Helvetica, Arial, sans-serif`;
    const canvas = document.createElement('canvas');
    const ctx = canvas.getContext('2d')!;
    ctx.font = font;
    canvas.width = Math.ceil(ctx.measureText(text).width) + scale;
    canvas.height = Math.ceil(valueSize * 1.4 * scale);
    ctx.fillStyle = '#fff';
    ctx.fillRect(0, 0, canvas.width, canvas.height);
    ctx.font = font;   // resizing the canvas resets it
    ctx.fillStyle = '#101828';
    ctx.fillText(text, 0, valueSize * 1.05 * scale);
    const width = Math.min(canvas.width / scale, right - x);
    doc.addImage(canvas, 'PNG', x, top - valueSize * 1.05, width, canvas.height / scale);
  };

  /** One label with its value; a missing value leaves an empty line to fill in by hand. */
  const row = (german: string, english: string, text: string) => {
    doc.setFont('helvetica', 'normal').setFontSize(valueSize);
    const lines = (doc.splitTextToSize(text.normalize('NFC').trim(), right - valueX) as string[]).map(l => l.replace(/\s+/g, ' '));
    const height = Math.max(34, lines.length * 14 + 20);
    if (y + height > 800) { doc.addPage(); y = 60; }
    label(german, english, left, y);
    lines.forEach((l, i) => value(l, valueX, y + i * 14));
    line(valueX, right, y + (lines.length - 1) * 14 + 7);
    y += height;
  };

  doc.setFont('helvetica', 'bold').setFontSize(18).setTextColor(16, 24, 40).text('Meldeschein', left, y);
  y += 16;
  doc.setFont('helvetica', 'normal').setFontSize(10).setTextColor(102, 112, 133)
    .text('Registration form (§ 30 Bundesmeldegesetz, BMG)', left, y);
  y += 38;

  row('Beherbergungsstätte', 'Property', r.propertyName);
  row('Datum der Ankunft', 'Date of arrival', germanDate(r.arrival));
  row('Voraussichtliche Abreise', 'Expected date of departure', germanDate(r.departure));
  row('Familienname', 'Family name', r.familyName);
  row('Vornamen', 'First names', r.firstNames);
  row('Geburtsdatum', 'Date of birth', germanDate(r.dateOfBirth));
  row('Staatsangehörigkeit(en)', 'Nationality or nationalities', r.nationality);
  row('Anschrift', 'Address', r.address);
  row('Zahl der ausländischen Mitreisenden', 'Number of foreign companions', r.companionCount === null ? '' : String(r.companionCount));
  row('Staatsangehörigkeit(en) der Mitreisenden', 'Nationalities of the companions', r.companionCount === 0 ? '-' : r.companionNationalities);
  row('Seriennummer des Passes / Ausweises', 'Passport or ID number', r.idNumber);

  if (y + 150 > 800) { doc.addPage(); y = 60; }
  y += 50;
  line(left, left + 150, y);
  line(valueX, right, y);
  label('Datum', 'Date', left, y + 14);
  label('Eigenhändige Unterschrift', 'Handwritten signature', valueX, y + 14);

  // For staff, who tick it by hand after looking at the passport or ID card
  y += 60;
  doc.setDrawColor(208, 213, 221).setLineWidth(0.6).rect(left, y, right - left, 42);
  label('Nur für das Personal: Ausweis verglichen', 'Staff only: ID compared', left + 8, y + 18);
  const tick = (german: string, english: string, x: number) => {
    doc.setDrawColor(71, 84, 103).rect(x, y + 10, 9, 9);
    label(german, english, x + 14, y + 18);
  };
  tick('ja', 'yes', left + 222);
  tick('Abweichungen', 'differences', left + 266);
  tick('kein gültiger Ausweis', 'no valid ID shown', left + 366);

  return doc;
}

/**
 * Opens the form in a new tab with the print window. Nothing is sent to the server or stored: the hotel keeps the signed
 * paper. If the browser blocks the new tab, the PDF is downloaded instead.
 */
export async function printRegistrationForm(r: RegistrationForm): Promise<void> {
  const doc = await buildRegistrationForm(r);
  doc.autoPrint();
  const url = URL.createObjectURL(doc.output('blob'));
  if (!window.open(url, '_blank')) doc.save('meldeschein.pdf');
  setTimeout(() => URL.revokeObjectURL(url), 60000);
}
