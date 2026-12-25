import { Injectable, inject, signal } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import { Observable, tap } from 'rxjs';

import { environment } from '../../../environments/environment';

export interface TwoFactorStatus {
  enabled: boolean;
  /** False when the API is not set up for it: it can't be switched on then. */
  available: boolean;
  recoveryCodesLeft: number;
}

/** Shown while setting it up. Never store it or send it anywhere: the QR code is drawn in the browser. */
export interface TwoFactorSetup { key: string; uri: string; }

export interface RecoveryCodes { recoveryCodes: string[]; }

/** The signed-in user's own two-step login. The code step of a login is in AuthService. */
@Injectable({ providedIn: 'root' })
export class TwoFactorService {
  private http = inject(HttpClient);
  private url = `${environment.apiUrl}/account/two-factor`;

  /** The latest answer of the API; null while unknown. Shared by the Profile page and the reminder for system admins. */
  readonly status = signal<TwoFactorStatus | null>(null);

  load(): Observable<TwoFactorStatus> {
    this.status.set(null);
    return this.http.get<TwoFactorStatus>(this.url).pipe(tap(s => this.status.set(s)));
  }

  setup(password: string): Observable<TwoFactorSetup> {
    return this.http.post<TwoFactorSetup>(`${this.url}/setup`, { password });
  }

  enable(code: string): Observable<RecoveryCodes> {
    return this.http.post<RecoveryCodes>(`${this.url}/enable`, { code }).pipe(tap(r => this.isOn(r)));
  }

  newRecoveryCodes(password: string, code: string): Observable<RecoveryCodes> {
    return this.http.post<RecoveryCodes>(`${this.url}/recovery-codes`, { password, code }).pipe(tap(r => this.isOn(r)));
  }

  disable(password: string, code: string): Observable<{ message: string }> {
    return this.http.post<{ message: string }>(`${this.url}/disable`, { password, code })
      .pipe(tap(() => this.status.set({ enabled: false, available: true, recoveryCodesLeft: 0 })));
  }

  private isOn(codes: RecoveryCodes): void {
    this.status.set({ enabled: true, available: true, recoveryCodesLeft: codes.recoveryCodes.length });
  }
}
