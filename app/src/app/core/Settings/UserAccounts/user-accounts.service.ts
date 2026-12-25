import { Injectable, inject } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import { Observable } from 'rxjs';
import { environment } from '../../../environments/environment';

export interface UserPropertyAccess {
  propertyId: number;
  propertyName: string;
  isActive: boolean;
}

/** One login in the system. */
export interface UserAccount {
  id: number;
  userName: string;
  email: string | null;
  phoneNumber: string | null;
  /** The user has clicked the activation link in their email. */
  emailConfirmed: boolean;
  /** False when a system admin has deactivated the login. */
  isActive: boolean;
  /** Locked for a few minutes after too many failed sign-ins (clears by itself). */
  isLockedOut: boolean;
  lockedUntil: string | null;
  createdOn: string | null;
  isSystemAdmin: boolean;
  staffName: string | null;
  staffPosition: string | null;
  properties: UserPropertyAccess[];
  /** AI assistant access, set by an admin. assistantEnabledUntil is the last day of access; a null limit uses the Admin Settings default. */
  assistantEnabled: boolean;
  assistantEnabledUntil: string | null;
  assistantDailyLimit: number | null;
  twoFactorEnabled: boolean;
}

export interface PropertyOption { id: number; name: string; }

export interface UserAccountsResponse { users: UserAccount[]; properties: PropertyOption[]; }

export interface PropertyAccessChange { propertyId: number; isActive: boolean; }

interface MessageResponse { message: string; }

/** User Account Master (system admins only; the API refuses everyone else). */
@Injectable({ providedIn: 'root' })
export class UserAccountsService {
  private http = inject(HttpClient);
  private url = `${environment.apiUrl}/UserAccounts`;

  me(): Observable<{ isSystemAdmin: boolean }> { return this.http.get<{ isSystemAdmin: boolean }>(`${this.url}/me`); }

  list(): Observable<UserAccountsResponse> { return this.http.get<UserAccountsResponse>(this.url); }

  setActive(userId: number, active: boolean): Observable<MessageResponse> {
    return this.http.post<MessageResponse>(`${this.url}/${userId}/${active ? 'activate' : 'deactivate'}`, null);
  }

  setProperties(userId: number, properties: PropertyAccessChange[]): Observable<MessageResponse> {
    return this.http.put<MessageResponse>(`${this.url}/${userId}/properties`, { properties });
  }

  setAssistant(userId: number, body: { enabled: boolean; enabledUntil: string | null; dailyLimit: number | null }): Observable<MessageResponse> {
    return this.http.put<MessageResponse>(`${this.url}/${userId}/assistant`, body);
  }

  resendActivation(userId: number): Observable<MessageResponse> {
    return this.http.post<MessageResponse>(`${this.url}/${userId}/resend-activation`, null);
  }

  /** For someone who lost their phone. Also signs them out everywhere. */
  turnOffTwoFactor(userId: number): Observable<MessageResponse> {
    return this.http.delete<MessageResponse>(`${this.url}/${userId}/two-factor`);
  }

  setSystemAdmin(userId: number, isAdmin: boolean): Observable<MessageResponse> {
    return isAdmin
      ? this.http.post<MessageResponse>(`${this.url}/${userId}/system-admin`, null)
      : this.http.delete<MessageResponse>(`${this.url}/${userId}/system-admin`);
  }
}
