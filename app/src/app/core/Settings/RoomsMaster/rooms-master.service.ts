import { Injectable, inject } from '@angular/core';
import { HttpClient, HttpParams } from '@angular/common/http';
import { Observable } from 'rxjs';
import { environment } from '../../../environments/environment';

export interface RoomMaster {
  id: number;
  propertyId: number;
  /** The room number bookings use (up to 10 characters). */
  roomCode: string;
  roomName: string;
  roomType: string | null;
  /** How many guests it sleeps. */
  capacity: number | null;
  /** Default nightly rate, filled into a new booking for this room. */
  pricePerNight: number | null;
  active: boolean;
  /** Bookings (not cancelled) for this room: it then cannot be deleted or have its code changed. */
  bookingCount: number;
}

export interface RoomsMasterList { propertyId: number; rooms: RoomMaster[]; roomTypes: string[]; }

export interface RoomsMasterAccess { canView: boolean; canEdit: boolean; propertyIds: number[]; }

export interface RoomFields {
  roomCode: string;
  roomName: string;
  roomType: string | null;
  capacity: number | null;
  pricePerNight: number | null;
  active: boolean;
}

interface SaveResponse { message: string; room: RoomMaster | null; }

@Injectable({ providedIn: 'root' })
export class RoomsMasterService {
  private http = inject(HttpClient);
  private url = `${environment.apiUrl}/RoomsMaster`;

  access(): Observable<RoomsMasterAccess> { return this.http.get<RoomsMasterAccess>(`${this.url}/access`); }

  list(propertyId: number): Observable<RoomsMasterList> {
    return this.http.get<RoomsMasterList>(this.url, { params: new HttpParams().set('propertyId', propertyId) });
  }

  create(propertyId: number, room: RoomFields): Observable<SaveResponse> {
    return this.http.post<SaveResponse>(this.url, room, { params: new HttpParams().set('propertyId', propertyId) });
  }

  update(propertyId: number, id: number, room: RoomFields): Observable<SaveResponse> {
    return this.http.put<SaveResponse>(`${this.url}/${id}`, room, { params: new HttpParams().set('propertyId', propertyId) });
  }

  delete(propertyId: number, id: number): Observable<{ message: string }> {
    return this.http.delete<{ message: string }>(`${this.url}/${id}`, { params: new HttpParams().set('propertyId', propertyId) });
  }
}
