import { Injectable, inject } from '@angular/core';
import { HttpClient, HttpParams } from '@angular/common/http';
import { Observable } from 'rxjs';
import { environment } from '../../../environments/environment';
import { silentLoadingContext } from '../../interceptors/loading.interceptor';

export interface GuestListItem {
  guestId: number; firstName: string; lastName: string; email: string; phoneNumber: string;
  nationality: string; needsDetails: boolean; photoId: string | null; hasIdDocument: boolean;
}
export type GuestFilter = 'all' | 'needsDetails' | 'noIdDocument';
export interface GuestCounts { all: number; needsDetails: number; noIdDocument: number; }
export interface GuestList { items: GuestListItem[]; total: number; canEdit: boolean; counts: GuestCounts; }
export interface GuestDocument { id: string; type: string; fileName: string; contentType: string; size: number; uploadedAt: string; }
export interface GuestStay { bookingId: string; roomNumber: string; checkIn: string | null; checkOut: string | null; status: string; }
export interface GuestFields {
  firstName: string; lastName: string; email: string; phoneNumber: string; nationality: string; address: string;
  placeOfBirth: string; dateOfBirth: string | null; idType: string; idNumber: string;
}
export interface GuestDetails extends GuestFields {
  guestId: number; photoId: string | null; canEdit: boolean; documents: GuestDocument[]; stays: GuestStay[];
}

/** Guest photos and documents are private: they are fetched with the login token, never through a public link. */
@Injectable({ providedIn: 'root' })
export class GuestMasterService {
  private http = inject(HttpClient);
  private url = `${environment.apiUrl}/GuestMaster`;
  // The page shows its own progress, so the full-screen loader stays out of the way
  private get quiet() { return { context: silentLoadingContext() }; }

  /** Guests of the given properties (the ones selected in the app); the API also limits them to the user's own access */
  list(search: string, filter: GuestFilter, page: number, pageSize: number, propertyIds: number[]): Observable<GuestList> {
    let params = new HttpParams().set('search', search).set('filter', filter === 'all' ? '' : filter)
      .set('page', page).set('pageSize', pageSize);
    propertyIds.forEach(id => params = params.append('propertyIds', id));
    return this.http.get<GuestList>(this.url, { params, ...this.quiet });
  }

  details(guestId: number): Observable<GuestDetails> {
    return this.http.get<GuestDetails>(`${this.url}/${guestId}`, this.quiet);
  }

  create(guest: GuestFields, propertyId: number): Observable<{ guestId: number }> {
    return this.http.post<{ guestId: number }>(this.url, { ...guest, propertyId }, this.quiet);
  }

  update(guestId: number, guest: GuestFields): Observable<void> {
    return this.http.put<void>(`${this.url}/${guestId}`, guest, this.quiet);
  }

  photo(guestId: number, fileId: string): Observable<Blob> {
    return this.http.get(`${this.url}/${guestId}/photo/${fileId}`, { responseType: 'blob', ...this.quiet });
  }

  document(guestId: number, fileId: string): Observable<Blob> {
    return this.http.get(`${this.url}/${guestId}/documents/${fileId}`, { responseType: 'blob', ...this.quiet });
  }

  setPhoto(guestId: number, photo: Blob): Observable<{ id: string }> {
    const form = new FormData();
    form.append('file', photo, 'photo.jpg');
    return this.http.put<{ id: string }>(`${this.url}/${guestId}/photo`, form, this.quiet);
  }

  addDocument(guestId: number, file: File, type: string): Observable<{ id: string }> {
    const form = new FormData();
    form.append('file', file, file.name);
    form.append('type', type);
    return this.http.post<{ id: string }>(`${this.url}/${guestId}/documents`, form, this.quiet);
  }

  deleteFile(guestId: number, fileId: string): Observable<void> {
    return this.http.delete<void>(`${this.url}/${guestId}/files/${fileId}`, this.quiet);
  }
}
