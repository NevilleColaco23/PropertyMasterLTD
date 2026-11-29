import { Injectable } from '@angular/core';
import { HttpClient, HttpParams } from '@angular/common/http';
import { Observable } from 'rxjs';
import { environment } from '../../environments/environment';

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
  guest: {
    guestId: number;
    firstName: string;
    lastName: string;
    email: string;
    phoneNumber: string;
    nationality: string;
  };
}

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

  createBooking(payload: any) {
    return this.http.post<any>(`${this.apiUrl}/CreateBooking`, payload);
  }

  getBookingDetails(bookingId: string) {
    return this.http.get<BookingEditDTO>(`${this.apiUrl}/${encodeURIComponent(bookingId)}/details`);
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
