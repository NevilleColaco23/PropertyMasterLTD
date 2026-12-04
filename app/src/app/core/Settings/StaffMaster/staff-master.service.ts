import { Injectable, inject } from '@angular/core';
import { HttpClient, HttpParams } from '@angular/common/http';
import { Observable } from 'rxjs';
import { environment } from '../../../environments/environment';
import { silentLoadingContext } from '../../interceptors/loading.interceptor';

export type StaffStatus = 'all' | 'active' | 'inactive';
export type StaffListKind = 'departments' | 'positions';

export interface StaffMember {
  staffId: number;
  firstName: string;
  lastName: string;
  email: string;
  phoneNumber: string;
  departmentId: number | null;
  departmentName: string;
  positionId: number | null;
  positionName: string;
  shift: string;
  isActive: boolean;
  hireDate: string | null;
  /** The signed-in user's properties this person works at. */
  propertyIds: number[];
  /** Properties this person also works at that the signed-in user can't see. */
  otherPropertyCount: number;
}

export interface StaffCounts { all: number; active: number; inactive: number; }
export interface StaffPage { items: StaffMember[]; total: number; counts: StaffCounts; canEdit: boolean; canEditLists: boolean; }

export interface StaffFields {
  firstName: string;
  lastName: string;
  email: string;
  phoneNumber: string;
  hireDate: string | null;
  departmentId: number | null;
  positionId: number | null;
  shift: string;
  isActive: boolean;
  propertyIds: number[];
}

/** A department or position, with how many staff (at any property) have it. */
export interface StaffListEntry { id: number; name: string; description: string; isActive: boolean; staffCount: number; }
export interface StaffOptions { departments: StaffListEntry[]; positions: StaffListEntry[]; shifts: string[]; canEditLists: boolean; }
export interface StaffListEntryFields { name: string; description: string; isActive: boolean; }

/** Staff Master and its shared Departments and Positions lists. */
@Injectable({ providedIn: 'root' })
export class StaffMasterService {
  private http = inject(HttpClient);
  private url = `${environment.apiUrl}/Staff`;
  // The pages show their own progress, so the full-screen loader stays out of the way
  private get quiet() { return { context: silentLoadingContext() }; }

  /** Staff of the given properties (the ones selected in the app); the API also limits them to the user's own access. */
  list(search: string, status: StaffStatus, departmentId: number | null, positionId: number | null,
       page: number, pageSize: number, propertyIds: number[]): Observable<StaffPage> {
    let params = new HttpParams().set('search', search).set('status', status === 'all' ? '' : status)
      .set('page', page).set('pageSize', pageSize);
    if (departmentId != null) params = params.set('departmentId', departmentId);
    if (positionId != null) params = params.set('positionId', positionId);
    propertyIds.forEach(id => params = params.append('propertyIds', id));
    return this.http.get<StaffPage>(this.url, { params, ...this.quiet });
  }

  details(staffId: number): Observable<StaffMember> {
    return this.http.get<StaffMember>(`${this.url}/${staffId}`, this.quiet);
  }

  create(staff: StaffFields): Observable<{ staffId: number }> {
    return this.http.post<{ staffId: number }>(this.url, staff, this.quiet);
  }

  update(staffId: number, staff: StaffFields): Observable<void> {
    return this.http.put<void>(`${this.url}/${staffId}`, staff, this.quiet);
  }

  options(): Observable<StaffOptions> {
    return this.http.get<StaffOptions>(`${this.url}/options`, this.quiet);
  }

  addEntry(kind: StaffListKind, entry: StaffListEntryFields): Observable<{ id: number }> {
    return this.http.post<{ id: number }>(`${this.url}/${kind}`, entry, this.quiet);
  }

  updateEntry(kind: StaffListKind, id: number, entry: StaffListEntryFields): Observable<void> {
    return this.http.put<void>(`${this.url}/${kind}/${id}`, entry, this.quiet);
  }

  deleteEntry(kind: StaffListKind, id: number): Observable<void> {
    return this.http.delete<void>(`${this.url}/${kind}/${id}`, this.quiet);
  }
}

/** The API's message for a failed request: the first validation error, or the message, or the fallback. */
export function apiErrorMessage(error: any, fallback: string): string {
  const errors = error?.error?.errors;
  if (errors && typeof errors === 'object') {
    const first = Object.values(errors as Record<string, string[] | string>).flat()[0];
    if (first) return String(first);
  }
  if (typeof error?.error?.message === 'string') return error.error.message;
  if (error?.status === 403) return 'You do not have access to do this.';
  return fallback;
}
