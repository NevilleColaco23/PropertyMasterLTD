import { BookingReceipt, downloadBookingPdf } from './booking-pdf';

describe('downloadBookingPdf', () => {
  const receipt: BookingReceipt = {
    bookingId: 'BK-1', guestName: 'Ada Example', email: 'ada@example.test', phone: '', nationality: '', dateOfBirth: null,
    placeOfBirth: '', address: '', room: '101', checkIn: new Date(2026, 4, 1), checkOut: new Date(2026, 4, 3), nights: 2,
    adults: 2, children: 1, currency: 'EUR', price: 200, tax: 20, paymentStatus: 'Paid', source: '', confirmed: true,
    specialRequests: 'A long request. '.repeat(400), roomPreferences: '', remarks: ''
  };

  it('saves a PDF with the booking in it, on as many pages as it needs', async () => {
    // jsPDF saves through an object URL and a link: catch the file and don't really download it
    let file: Blob | undefined;
    spyOn(URL, 'createObjectURL').and.callFake((b: Blob | MediaSource) => { file = b as Blob; return 'blob:test'; });
    spyOn(HTMLAnchorElement.prototype, 'dispatchEvent').and.returnValue(true);
    spyOn(HTMLAnchorElement.prototype, 'click');

    await downloadBookingPdf(receipt);

    expect(file).toBeDefined();
    const pdf = await file!.text();
    expect(pdf.startsWith('%PDF-')).toBeTrue();
    expect(pdf).toContain('Booking confirmation');
    expect(pdf).toContain('Ada Example');
    expect(pdf).toContain('EUR 220.00');
    expect(Number(/\/Count (\d+)/.exec(pdf)![1])).toBeGreaterThan(1);
  });
});
