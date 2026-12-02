import { Injectable } from '@angular/core';
import { HttpClient, HttpParams } from '@angular/common/http';
import { Observable } from 'rxjs';
import { environment } from '../environments/environment';

export interface GuestSummary {
  guestId: number;
  firstName: string;
  lastName: string;
  email?: string;
  phoneNumber?: string;
  nationality?: string;
  address?: string;
  placeOfBirth?: string;
  /** yyyy-MM-dd */
  dateOfBirth?: string | null;
}

@Injectable({ providedIn: 'root' })
export class GuestsService {
  // environment.apiUrl already contains the api base and version (e.g. /api/v1)
  private apiUrl = `${environment.apiUrl}/Guests`;

  constructor(private http: HttpClient) {}

  // Every guest belongs to one property: all calls say which property they are for, and only get its guests

  // Search the guests of a property by name, email or phone
  searchGuests(query: string, propertyId: number, limit: number = 20): Observable<GuestSummary[]> {
    const params = new HttpParams().set('q', query).set('propertyId', propertyId).set('limit', limit.toString());
    return this.http.get<GuestSummary[]>(`${this.apiUrl}/search`, { params });
  }

  // Create a guest of a property with just a name (+ optional phone) for quick bookings
  createQuickGuest(firstName: string, lastName: string, phoneNumber: string, propertyId: number): Observable<GuestSummary> {
    return this.http.post<GuestSummary>(`${this.apiUrl}/quick`, { firstName, lastName, phoneNumber, propertyId });
  }

  // Get a single guest of a property by id
  getGuestById(guestId: number, propertyId: number): Observable<GuestSummary> {
    const params = new HttpParams().set('propertyId', propertyId);
    return this.http.get<GuestSummary>(`${this.apiUrl}/${guestId}`, { params });
  }
}
