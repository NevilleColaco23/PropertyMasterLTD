import { Injectable } from '@angular/core';
import { HttpClient, HttpParams } from '@angular/common/http';
import { Observable } from 'rxjs';
import { environment } from '../../environments/environment';
import { getCurrentUserId } from '../../core/auth/current-user';

export interface BookingDTO {
  bookingId: string;
  propertyId: number;
  guestId: number;
  roomNumber: string;
  checkInDate: string;
  checkOutDate: string;
  // Add other booking properties as needed
}


/** A booking with its guest, as returned for the Edit & confirm screen. Master-data ids are strings (they exceed JS safe integers). */
export interface BookingEditDTO {
  bookingId: string;
  propertyId: number;
  roomNumber: string;
  checkInDate: string;
  checkOutDate: string;
  numberOfGuests: number;
  totalPrice: number;
  paymentStatusId: string;
  bookingSourceId: string;
  specialRequests: string;
  isConfirmed: boolean;
  /** "confirmed", "checkedin", "checkedout" or "cancelled" */
  status?: string;
  /** The booking's history, one line per action, oldest first */
  log?: string[];
  /** Money received so far (at check-in or check-out) */
  amountPaid?: number;
  paymentMethod?: string;
  guest: {
    guestId: number;
    firstName: string;
    lastName: string;
    email: string;
    phoneNumber: string;
    nationality: string;
    idType?: string;
    idNumber?: string;
    dateOfBirth?: string | null;
    address?: string;
  };
}

/** What staff fill in to check a guest in (see CheckInBookingRequest on the API). */
export interface CheckInPayload {
  userId: number;
  localDate: string;                 // the hotel's local date, yyyy-MM-dd
  earlyCheckInConfirmed: boolean;
  numberOfGuests: number;
  totalPrice: number;
  paymentStatusId: string;
  bookingSourceId: string;
  specialRequests: string;
  amountPaid: number | null;         // optional
  paymentMethod: string | null;      // optional
  guest: {
    firstName: string; lastName: string; email: string; phoneNumber: string; nationality: string;
    idType: string; idNumber: string; dateOfBirth: string | null; address: string;
  };
}

/** What staff fill in to check a guest out (see CheckOutBookingRequest on the API). */
export interface CheckOutPayload {
  userId: number;
  localDate: string;                 // the hotel's local date, yyyy-MM-dd
  earlyCheckOutConfirmed: boolean;
  balanceDueConfirmed: boolean;
  amountReceived: number | null;     // optional
  paymentMethod: string | null;      // optional
  notes: string;
}

/** How to reprice: a new nightly rate (x nights), a discount off the current total, or a new total. */
export type RepriceMode = 'rate' | 'discount' | 'total';

/** What staff fill in to reprice a booking (see RepriceBookingRequest on the API). */
export interface RepricePayload {
  userId: number;
  mode: RepriceMode;
  ratePerNight?: number | null;
  discountPercent?: number | null;
  discountAmount?: number | null;
  newTotal?: number | null;
  reason: string;
}

export interface RepriceResponse {
  success: boolean;
  message: string;
  totalPrice: number;
  amountPaid: number;
  balanceDue: number;
  /** Paid beyond the new total: a refund may be due */
  overpaid: number;
}

export const ID_TYPES =['Passport', 'National ID', 'Driving licence', 'Voter ID', 'Other'];
export const PAYMENT_METHODS = ['Cash', 'Card', 'UPI', 'Bank transfer', 'Other'];

export interface UpdateBookingDetailsPayload {
  numberOfGuests: number;
  totalPrice: number;
  paymentStatusId: string;
  bookingSourceId: string;
  specialRequests: string;
  isConfirmed: boolean;
  guest: { firstName: string; lastName: string; email: string; phoneNumber: string; nationality: string };
}

/** Payment status / booking source options. Ids are strings on purpose: as numbers they would be rounded by JavaScript. */
export const PAYMENT_STATUSES = [
  { id: '50000000000000013', label: 'Paid' },
  { id: '50000000000000012', label: 'Pending' },
  { id: '50000000000000011', label: 'Cancelled' },
];

export const BOOKING_SOURCES = [
  { id: '50000000000000002', label: 'Walk-in' },
  { id: '50000000000000003', label: 'Phone' },
  { id: '50000000000000004', label: 'OTA' },
];

export interface BookingsListResponse {
  results: BookingDTO[];
  pageIndex: number;
  pageSize: number;
  totalRowCount: number;
  // Add other response properties as needed
}

@Injectable({
  providedIn: 'root'
})
export class BookingsService {
  // environment.apiUrl already contains the api base and version (e.g. /api/v1)
  private apiUrl = `${environment.apiUrl}/Bookings`;

  constructor(private http: HttpClient) { }

  /** Emails the booking details to the guest (or to `to` when given). */
  emailBooking(bookingId: string, to?: string) {
    return this.http.post<{ success: boolean; message: string }>(
      `${this.apiUrl}/${encodeURIComponent(bookingId)}/email`, { to: to || null });
  }

  createBooking(payload: any) {
    return this.http.post<any>(`${this.apiUrl}/CreateBooking`, payload);
  }

  getBookingDetails(bookingId: string) {
    return this.http.get<BookingEditDTO>(`${this.apiUrl}/${encodeURIComponent(bookingId)}/details`);
  }

  checkIn(bookingId: string, payload: CheckInPayload) {
    return this.http.put<{ success: boolean; message: string }>(
      `${this.apiUrl}/${encodeURIComponent(bookingId)}/checkin`, payload);
  }

  /** Cancels a booking that has not been checked in. The reason is kept in its history. */
  cancelBooking(bookingId: string, reason: string) {
    return this.http.put<{ success: boolean; message: string }>(
      `${this.apiUrl}/${encodeURIComponent(bookingId)}/cancel`, { userId: getCurrentUserId(), cancellationReason: reason });
  }

  /** Takes a checked-in booking back to confirmed (a check-in done by mistake). */
  undoCheckIn(bookingId: string) {
    return this.http.put<{ success: boolean; message: string }>(
      `${this.apiUrl}/${encodeURIComponent(bookingId)}/undo-checkin`, { userId: getCurrentUserId() });
  }

  /** Takes a checked-out guest back into the house; `warning` is set when something couldn't be put back. */
  undoCheckOut(bookingId: string) {
    return this.http.put<{ success: boolean; message: string; stayRestored: boolean; warning: string | null }>(
      `${this.apiUrl}/${encodeURIComponent(bookingId)}/undo-checkout`, { userId: getCurrentUserId() });
  }

  checkOut(bookingId: string, payload: CheckOutPayload) {
    return this.http.put<{ success: boolean; message: string }>(
      `${this.apiUrl}/${encodeURIComponent(bookingId)}/checkout`, payload);
  }

  /** Change the room charge: a new nightly rate, a discount or a new total, with a reason (kept in the history). */
  repriceBooking(bookingId: string, payload: RepricePayload) {
    return this.http.put<RepriceResponse>(`${this.apiUrl}/${encodeURIComponent(bookingId)}/reprice`, payload);
  }

  updateBookingDetails(bookingId: string, payload: UpdateBookingDetailsPayload) {
    return this.http.put<{ success: boolean; message: string }>(
      `${this.apiUrl}/${encodeURIComponent(bookingId)}/details`, payload);
  }

  getBookings(
    propertyIds?: number[],
    bookingId?: string,
    searchItem?: string,
    pageIndex: number = 1,
    pageSize: number = 10,
    orderBy: string = 'checkInDate',
    sortDirection: number = -1
  ): Observable<BookingsListResponse> {
    let params = new HttpParams()
      .set('PageIndex', pageIndex.toString())
      .set('PageSize', pageSize.toString())
      .set('OrderBy', orderBy)
      .set('ActiveSortDirection', sortDirection.toString());

    if (propertyIds && propertyIds.length > 0) {
      propertyIds.forEach(id => {
        params = params.append('PropertyIds', id.toString());
      });
    }
    if (bookingId) {
      params = params.set('BookingId', bookingId);
    }
    if (searchItem) {
      params = params.set('SearchItem', searchItem);
    }

    return this.http.get<BookingsListResponse>(`${this.apiUrl}/GetBookings`, { params });
  }

  // Helper method to get bookings for the currently selected properties
  getBookingsForSelectedProperty(
    searchItem?: string,
    pageIndex: number = 1,
    pageSize: number = 10
  ): Observable<BookingsListResponse> {
    const propertyIds = this.getSelectedPropertyIds();

    return this.getBookings(propertyIds, undefined, searchItem, pageIndex, pageSize);
  }

  private getSelectedPropertyIds(): number[] {
    const stored = localStorage.getItem('selectedPropertyIds');
    if (!stored) return [];
    try {
      return JSON.parse(stored) as number[];
    } catch {
      return [];
    }
  }
}
