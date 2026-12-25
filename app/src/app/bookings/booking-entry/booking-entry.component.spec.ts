import { provideZonelessChangeDetection } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';

import { AuthService } from '../../core/auth/services/auth.service';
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

  it('shows a message instead of the form without write access to bookings', async () => {
    const page = fixture.nativeElement as HTMLElement;
    expect(page.querySelector('form')).not.toBeNull();
    http.expectOne(r => r.url.endsWith('/Bookings/access')).flush({ canChange: false });
    await fixture.whenStable();

    expect(page.querySelector('form')).toBeNull();
    expect(page.querySelector('.view-only')!.textContent).toContain('not change them');
  });

  it('says why when the API does not allow the booking', () => {
    save().flush({ message: 'No write access' }, { status: 403, statusText: 'Forbidden' });

    expect(error).toHaveBeenCalledOnceWith('No write access');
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

describe('BookingEntryComponent for the demo guest', () => {
  let component: BookingEntryComponent;
  let fixture: ComponentFixture<BookingEntryComponent>;
  let http: HttpTestingController;
  let selected: string | null;
  const page = () => fixture.nativeElement as HTMLElement;
  const headers = () => Array.from(page().querySelectorAll('.mat-step-text-label')).map(e => e.textContent!.trim());
  /** The step on screen, and one of its buttons (the other steps stay in the page, hidden). */
  const step = () => page().querySelectorAll<HTMLElement>('.step-nav')[component.stepIndex];
  const press = async (text: string) => {
    Array.from(step().querySelectorAll('button')).find(b => b.textContent!.includes(text))!.click();
    await fixture.whenStable();
  };

  const create = async (guest: boolean) => {
    spyOn(TestBed.inject(AuthService), 'isGuestUser').and.returnValue(guest);
    fixture = TestBed.createComponent(BookingEntryComponent);
    component = fixture.componentInstance;
    http = TestBed.inject(HttpTestingController);
    await fixture.whenStable();
  };

  beforeEach(() => {
    selected = localStorage.getItem('selectedPropertyIds');
    localStorage.setItem('selectedPropertyIds', '[1]');
    TestBed.configureTestingModule({
      imports: [BookingEntryComponent],
      providers: [provideZonelessChangeDetection(), provideRouter([]), provideHttpClient(), provideHttpClientTesting()]
    });
  });

  afterEach(() => {
    component.saved ??= {} as any;   // no draft left behind
    fixture.destroy();
    selected === null ? localStorage.removeItem('selectedPropertyIds') : localStorage.setItem('selectedPropertyIds', selected);
  });

  const fill = async () => {
    component.bookingForm.patchValue({
      guestId: 7, roomNumber: '101', checkInDate: new Date(2030, 0, 1), checkOutDate: new Date(2030, 0, 3),
      guest: { email: 'guest@example.com' }
    });
    component.saveDraft();   // in real use the form has saved itself (after 800 ms) before anyone presses Next
    fixture.componentRef.changeDetectorRef.markForCheck();
    await fixture.whenStable();
  };

  it('keeps the Documents step for staff', async () => {
    await create(false);
    expect(headers()).toEqual(['Stay', 'Room', 'Guest', 'Payment', 'Documents']);
  });

  it('walks through the four other steps and back with the step buttons', async () => {
    await create(true);
    await fill();
    expect(headers()).toEqual(['Stay', 'Room', 'Guest', 'Payment']);
    expect(page().querySelector('input[type=file]')).toBeNull();

    for (const [i, next] of ['Room', 'Guest', 'Payment'].entries()) {
      expect(step().textContent).toContain(`Step ${i + 1} of 4`);
      await press(`Next: ${next}`);
      expect(component.stepIndex).toBe(i + 1);
    }
    expect(step().textContent).toContain('Step 4 of 4');
    expect(step().textContent).not.toContain('Next');
    expect(step().textContent).toContain('Save booking');

    await press('Back');
    expect(component.stepIndex).toBe(2);
  });

  it('saves from the last step without uploading anything', async () => {
    await create(true);
    const upload = spyOn(component, 'uploadDocuments').and.callThrough();
    await fill();
    component.goTo(3);
    await fixture.whenStable();
    await press('Save booking');
    http.expectOne(r => r.url.endsWith('/CreateBooking')).flush({ data: { bookingId: 'BK1' } });
    await fixture.whenStable();

    expect(component.saved?.bookingId).toBe('BK1');
    expect(upload).not.toHaveBeenCalled();
    http.expectNone(r => r.url.includes('/documents'));
  });

  it('opens a draft left on the Documents step on the last step there is', async () => {
    await create(true);
    component.goTo(4);
    expect(component.stepIndex).toBe(3);
  });
});
