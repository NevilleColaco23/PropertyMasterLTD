import { provideZonelessChangeDetection } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';

import { NotificationService } from '../../services/notification.service';
import { BookingEntryComponent } from './booking-entry.component';

describe('BookingEntryComponent documents', () => {
  let component: BookingEntryComponent;
  let fixture: ComponentFixture<BookingEntryComponent>;
  let http: HttpTestingController;
  let error: jasmine.Spy;
  let selected: string | null;

  const isUpload = (r: { url: string }) => r.url.endsWith('/GuestMaster/7/documents');
  const pdf = (name: string) => new File(['%PDF-'], name, { type: 'application/pdf' });
  const add = (...files: File[]) => {
    const data = new DataTransfer();
    files.forEach(f => data.items.add(f));
    component.onDrop({ preventDefault: () => {}, dataTransfer: data } as unknown as DragEvent);
  };
  const save = () => {
    component.bookingForm.patchValue({
      guestId: 7, roomNumber: '101', checkInDate: new Date(2030, 0, 1), checkOutDate: new Date(2030, 0, 3),
      guest: { email: 'guest@example.com' }
    });
    component.submit();
    return http.expectOne(r => r.url.endsWith('/CreateBooking'));
  };

  beforeEach(() => {
    selected = localStorage.getItem('selectedPropertyIds');
    localStorage.setItem('selectedPropertyIds', '[1]');
    TestBed.configureTestingModule({
      imports: [BookingEntryComponent],
      providers: [provideZonelessChangeDetection(), provideRouter([]), provideHttpClient(), provideHttpClientTesting()]
    });
    fixture = TestBed.createComponent(BookingEntryComponent);
    component = fixture.componentInstance;
    http = TestBed.inject(HttpTestingController);
    error = spyOn(TestBed.inject(NotificationService), 'error');
    fixture.detectChanges();
  });

  afterEach(() => {
    component.saved ??= {} as any;   // no draft left behind
    fixture.destroy();
    selected === null ? localStorage.removeItem('selectedPropertyIds') : localStorage.setItem('selectedPropertyIds', selected);
  });

  it('uploads the files to the guest after the booking is saved', () => {
    add(pdf('a.pdf'));
    component.documentType.setValue('Visa');
    add(pdf('b.pdf'));
    const booking = save();
    http.expectNone(isUpload);
    booking.flush({ data: { bookingId: 'BK1' } });

    const first = http.expectOne(isUpload);
    expect(first.request.body.get('type')).toBe('Passport');
    expect(first.request.body.get('file').name).toBe('a.pdf');
    first.flush({ id: '1' });
    const second = http.expectOne(isUpload);
    expect(second.request.body.get('type')).toBe('Visa');
    second.flush({ id: '2' });

    expect(component.documents.map(d => d.status)).toEqual(['saved', 'saved']);
    expect(error).not.toHaveBeenCalled();
  });

  it('uploads nothing when the booking is refused', () => {
    add(pdf('a.pdf'));
    save().flush({}, { status: 400, statusText: 'Bad Request' });

    http.expectNone(isUpload);
    expect(component.saved).toBeNull();
  });

  it('keeps going after a refused file, says so, and tries only that one again', () => {
    add(pdf('a.pdf'), pdf('b.pdf'));
    save().flush({ data: { bookingId: 'BK1' } });
    http.expectOne(isUpload).flush({ message: 'no' }, { status: 403, statusText: 'Forbidden' });
    http.expectOne(isUpload).flush({ id: '2' });

    expect(component.documents.map(d => d.status)).toEqual(['failed', 'saved']);
    expect(component.documents[0].error).toContain('Guest Master');
    expect(error).toHaveBeenCalledTimes(1);

    component.uploadDocuments();
    const retry = http.expectOne(isUpload);
    expect(retry.request.body.get('file').name).toBe('a.pdf');
    retry.flush({ id: '1' });
    expect(component.failedDocuments).toBe(0);
  });

  it('shows the saved screen with the result of each file', async () => {
    add(pdf('a.pdf'));
    const booking = save();
    await fixture.whenStable();
    booking.flush({ data: { bookingId: 'BK1' } });
    await fixture.whenStable();
    const page = () => (fixture.nativeElement as HTMLElement).querySelector('.saved-card')?.textContent;
    expect(page()).toContain('Uploading');

    http.expectOne(isUpload).flush({ id: '1' });
    await fixture.whenStable();
    expect(page()).toContain('Saved to the guest');
  });

  it('refuses files the API would not take', () => {
    add(new File(['x'], 'a.heic', { type: 'image/heic' }),
      new File([new Uint8Array(5 * 1024 * 1024 + 1)], 'big.pdf', { type: 'application/pdf' }));

    expect(component.documents).toEqual([]);
    expect(error).toHaveBeenCalledTimes(2);
  });
});
