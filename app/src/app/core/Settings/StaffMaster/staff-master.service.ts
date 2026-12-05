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
  /** The app login this person signs in with (shown by name in the Team Feed), if any. */
  userId: number | null;
  userName: string;
}

/** An app login that can be linked to a staff member, and the staff member it is already linked to, if any. */
export interface LinkableLogin {
  id: number;
  userName: string;
  email: string;
  /** The signed-in user's properties this login has access to. */
  propertyIds: number[];
  linkedStaffId: number | null;
  linkedStaffName: string;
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
  /** The linked app login; null for none. Always sent: the API saves what it is given, so leaving it out would unlink. */
  userId: number | null;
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

  /** Logins that can be linked to a staff member (editors only: it includes emails). */
  logins(): Observable<LinkableLogin[]> {
    return this.http.get<LinkableLogin[]>(`${this.url}/logins`, this.quiet);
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

  /** Data for the dashboard's staff widgets. 403 when the user has no Staff access. */
  dashboard(propertyIds: number[]): Observable<StaffDashboard> {
    let params = new HttpParams();
    propertyIds.forEach(id => params = params.append('propertyIds', id));
    return this.http.get<StaffDashboard>(`${this.url}/dashboard`, { params, ...this.quiet });
  }
}

/** One person on the staff widgets. */
export interface StaffDashboardPerson {
  staffId: number; name: string; position: string; department: string; shift: string; hireDate: string | null;
}
/** Active staff on one shift; shift '' = no shift set. */
export interface StaffShiftGroup { shift: string; count: number; people: StaffDashboardPerson[]; }
/** Active staff in one department ('' = none), and how many of them have no shift. */
export interface StaffDepartmentCount { department: string; count: number; withoutShift: number; }
export interface StaffDashboard {
  active: number;
  inactive: number;
  shifts: StaffShiftGroup[];
  departments: StaffDepartmentCount[];
  /** Hired in the last 90 days or due to start, newest first. */
  newStarters: StaffDashboardPerson[];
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
