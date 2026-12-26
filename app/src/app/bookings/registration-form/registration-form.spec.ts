import { TestBed } from '@angular/core/testing';
import { MAT_DIALOG_DATA, MatDialog, MatDialogRef } from '@angular/material/dialog';
import { of, throwError } from 'rxjs';
import { UserPropertyAccessService } from '../../property/services/user-property-access.service';
import { BookingViewDialogComponent } from '../booking-view-dialog/booking-view-dialog.component';
import { CheckInDialogComponent } from '../check-in-dialog/check-in-dialog.component';
import { BookingEditDTO, BookingsService } from '../services/bookings.service';
import { REGISTRATION_FORM_HINT, RegistrationFormDialogComponent } from './registration-form-dialog.component';
import { RegistrationForm, buildRegistrationForm, registrationGuest } from './registration-form-pdf';

const day = (n: number) => { const d = new Date(); return new Date(Date.UTC(d.getFullYear(), d.getMonth(), d.getDate() + n)).toISOString(); };

const booking = {
  bookingId: 'BK-SECRET', propertyId: 12, roomNumber: 'ROOM-707', checkInDate: '2026-12-26T00:00:00Z', checkOutDate: '2026-12-30T00:00:00Z',
  numberOfGuests: 3, totalPrice: 4321.5, amountPaid: 1234.5, paymentStatusId: '50000000000000012', bookingSourceId: '50000000000000002',
  specialRequests: 'Late arrival', isConfirmed: true, status: 'confirmed', log: [],
  guest: {
    guestId: 5, firstName: 'Zoë Anne', lastName: 'Müller-Example', email: 'zoe@example.test', phoneNumber: '+33 555 0100', nationality: 'French',
    idType: 'Passport', idNumber: 'X1234567', dateOfBirth: '1988-04-12T00:00:00Z', address: '1 Sample Street, 75001 Paris, France'
  }
} as BookingEditDTO;

const full = (over: Partial<RegistrationForm> = {}): RegistrationForm => ({
  ...registrationGuest(booking, booking.guest), propertyName: 'Hotel Example', companionCount: 2, companionNationalities: 'French, Indian', ...over
});

/** Every text printed on the form, in order. */
async function printed(r: RegistrationForm): Promise<{ texts: string[]; pdf: string; pages: number }> {
  const doc = await buildRegistrationForm(r);
  const pdf = new TextDecoder('latin1').decode(doc.output('arraybuffer'));
  const texts = [...pdf.matchAll(/\(((?:\\.|[^\\)])*)\) Tj/g)].map(m => m[1].replace(/\\(.)/g, '$1'));
  return { texts, pdf, pages: doc.getNumberOfPages() };
}

const LABELS = [
  ['Beherbergungsstätte', 'Property'], ['Datum der Ankunft', 'Date of arrival'], ['Voraussichtliche Abreise', 'Expected date of departure'],
  ['Familienname', 'Family name'], ['Vornamen', 'First names'], ['Geburtsdatum', 'Date of birth'],
  ['Staatsangehörigkeit(en)', 'Nationality or nationalities'], ['Anschrift', 'Address'],
  ['Zahl der ausländischen Mitreisenden', 'Number of foreign companions'],
  ['Staatsangehörigkeit(en) der Mitreisenden', 'Nationalities of the companions'],
  ['Seriennummer des Passes / Ausweises', 'Passport or ID number'],
  ['Datum', 'Date'], ['Eigenhändige Unterschrift', 'Handwritten signature'],
  ['Nur für das Personal: Ausweis verglichen', 'Staff only: ID compared'],
  ['ja', 'yes'], ['Abweichungen', 'differences'], ['kein gültiger Ausweis', 'no valid ID shown']
];
const TITLE = ['Meldeschein', 'Registration form (§ 30 Bundesmeldegesetz, BMG)'];
const VALUES = ['Hotel Example', '26.12.2026', '30.12.2026', 'Müller-Example', 'Zoë Anne', '12.04.1988', 'French',
  '1 Sample Street, 75001 Paris, France', '2', 'French, Indian', 'X1234567'];

describe('Registration form PDF', () => {
  it('prints exactly the allowed fields on one page, in German with English below, and nothing else', async () => {
    const { texts, pages } = await printed(full());
    // The whole list, so a field that is added later fails here
    expect([...texts].sort()).toEqual([...TITLE, ...LABELS.flat(), ...VALUES].sort());
    LABELS.forEach(([german, english]) => expect(texts[texts.indexOf(german) + 1]).toBe(english));
    expect(pages).toBe(1);
  });

  it('has no phone, email, price, room or booking number', async () => {
    const { pdf } = await printed(full());
    ['0100', 'zoe@', 'example.test', '4321', '4,321', '1234.5', 'ROOM-707', 'BK-SECRET', 'Late arrival'].forEach(v => expect(pdf).not.toContain(v));
    expect(pdf).not.toMatch(/phone|telefon|e-?mail|price|preis|zimmer/i);
  });

  it('leaves an empty line for every missing value', async () => {
    const empty = registrationGuest({ checkInDate: '', checkOutDate: '0001-01-01T00:00:00Z' }, {});
    const { texts, pdf } = await printed({ ...empty, propertyName: '', companionCount: null, companionNationalities: '' });
    expect(texts.filter(t => t.trim()).sort()).toEqual([...TITLE, ...LABELS.flat()].sort());
    const lines = (p: string) => (p.match(/ l\s+S/g) ?? []).length;
    expect(lines(pdf)).toBe(13);   // 11 fields, the date and the signature
    expect(lines((await printed(full())).pdf)).toBe(13);
  });

  it('prints 0 companions as an answer, not as a missing value', async () => {
    const { texts } = await printed(full({ companionCount: 0, companionNationalities: '' }));
    expect(texts).toContain('0');
    expect(texts).toContain('-');
  });

  it('draws a name the PDF font cannot print as a picture', async () => {
    const { texts, pdf } = await printed(full({ familyName: 'Wałęsa Дмитрий' }));
    expect(pdf).toContain('/Subtype /Image');
    expect(texts.length).toBe(TITLE.length + LABELS.flat().length + VALUES.length - 1);
    expect((await printed(full())).pdf).not.toContain('/Subtype /Image');
  });
});

describe('Registration form dialog', () => {
  function create(properties: any = of([{ id: 3, name: 'Other' }, { id: 12, name: 'Hotel Example' }])) {
    const close = jasmine.createSpy('close');
    TestBed.configureTestingModule({
      imports: [RegistrationFormDialogComponent],
      providers: [
        { provide: UserPropertyAccessService, useValue: { getDropdownOptions: () => properties } },
        { provide: MatDialogRef, useValue: { close } },
        { provide: MAT_DIALOG_DATA, useValue: { propertyId: 12, guest: registrationGuest(booking, booking.guest) } }
      ]
    });
    const fixture = TestBed.createComponent(RegistrationFormDialogComponent);
    const printer = jasmine.createSpy('printer').and.resolveTo();
    fixture.componentInstance.printer = printer;
    fixture.detectChanges();
    return { fixture, printer, close, dialog: fixture.componentInstance };
  }

  it('asks for the companions and prints them with the guest and the property name', async () => {
    const { dialog, printer, close } = create();
    dialog.form.setValue({ count: 2, nationalities: 'French, Indian' });
    await dialog.print();
    expect(printer).toHaveBeenCalledOnceWith(full());
    expect(close).toHaveBeenCalled();
  });

  it('can be printed with nothing filled in, also when the property name does not load', async () => {
    const { dialog, printer, fixture } = create(throwError(() => new Error('offline')));
    expect(fixture.nativeElement.textContent).toContain('property name could not be loaded');
    await dialog.print();
    expect(printer).toHaveBeenCalledOnceWith(full({ propertyName: '', companionCount: null, companionNationalities: '' }));
  });

  it('does not print an impossible number of companions', async () => {
    const { dialog, printer } = create();
    for (const count of [-1, 1.5, 100]) {
      dialog.form.controls.count.setValue(count);
      await dialog.print();
    }
    expect(printer).not.toHaveBeenCalled();
  });
});

describe('Print registration form button', () => {
  async function open(component: any, b: BookingEditDTO) {
    TestBed.configureTestingModule({
      imports: [component],
      providers: [
        { provide: BookingsService, useValue: { getBookingDetails: () => of(b) } },
        { provide: MatDialogRef, useValue: { close: () => {} } },
        { provide: MAT_DIALOG_DATA, useValue: { bookingId: b.bookingId } }
      ]
    });
    const fixture = TestBed.createComponent<any>(component);
    const opened = spyOn((fixture.componentInstance as any).dialog as MatDialog, 'open');
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain(REGISTRATION_FORM_HINT);
    return {
      fixture,
      click: () => {
        (fixture.nativeElement.querySelector('.reg-form-btn') as HTMLButtonElement).click();
        expect(opened.calls.mostRecent().args[0]).toBe(RegistrationFormDialogComponent as any);
        return opened.calls.mostRecent().args[1]!.data as any;
      }
    };
  }

  it('in the check-in dialog uses what is in the form now', async () => {
    const stay = { ...booking, checkInDate: day(0), checkOutDate: day(4) };
    const { fixture, click } = await open(CheckInDialogComponent, stay);
    fixture.componentInstance.form.patchValue({ lastName: 'Typed', idNumber: 'NEW-1', dateOfBirth: '1990-01-02' });
    expect(click()).toEqual({
      propertyId: 12, guest: registrationGuest(stay, { ...booking.guest, lastName: 'Typed', idNumber: 'NEW-1', dateOfBirth: '1990-01-02' })
    });
  });

  it('in the booking view dialog uses the saved booking', async () => {
    const { click } = await open(BookingViewDialogComponent, booking);
    expect(click()).toEqual({ propertyId: 12, guest: registrationGuest(booking, booking.guest) });
  });
});
