import { TestBed } from '@angular/core/testing';
import { MAT_DIALOG_DATA, MatDialogRef } from '@angular/material/dialog';
import { BookingContextMenuComponent } from './booking-context-menu.component';

describe('BookingContextMenuComponent', () => {
  function items(readOnly: boolean): string[] {
    const data = {
      bookingId: 'BK1', guestName: 'Ada', roomNumber: '101', checkInDate: new Date(), checkOutDate: new Date(),
      status: 'occupied', readOnly, position: { x: 0, y: 0 }
    };
    TestBed.configureTestingModule({
      imports: [BookingContextMenuComponent],
      providers: [{ provide: MAT_DIALOG_DATA, useValue: data }, { provide: MatDialogRef, useValue: {} }]
    });
    const fixture = TestBed.createComponent(BookingContextMenuComponent);
    fixture.detectChanges();
    return Array.from((fixture.nativeElement as HTMLElement).querySelectorAll('.menu-item span:first-of-type')).map(s => s.textContent!);
  }

  it('offers the changes with write access', () => {
    expect(items(false)).toEqual(jasmine.arrayContaining(['View Details', 'Check in', 'Cancel Booking']));
  });

  it('only opens the details without it', () => {
    expect(items(true)).toEqual(['View Details']);
  });
});
