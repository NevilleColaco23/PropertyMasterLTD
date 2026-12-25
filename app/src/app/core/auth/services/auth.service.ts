import { Injectable, PLATFORM_ID, inject } from '@angular/core';
import { BehaviorSubject, Observable, defer, from } from 'rxjs';
import { HttpClient, HttpResponse } from '@angular/common/http';
import { shareReplay, tap, timeout } from 'rxjs/operators';
import { firstValueFrom } from 'rxjs';
import { Router } from '@angular/router';
import { isPlatformBrowser } from '@angular/common';

import { AuthenticationSuccessData, LoginAnswer, needsCode } from '../model/login-data';
import { environment } from '../../../environments/environment';
import { silentLoadingContext } from '../../interceptors/loading.interceptor';
import { getAccessToken, setAccessToken } from '../token-store';
import { getCurrentUserId } from '../current-user';
import { bookingDraftPrefix } from '../../../bookings/booking-draft-key';

export interface SignUpDto {
  username: string;
  email: string;
  password: string;
  phone: string;
  /** Comma-separated property codes: the user gets access to those properties when the account is created. */
  propertyCode?: string;
}

/** The sign-up result: which of the entered property codes were linked to the new account, and which were not found. */
/** The same shape whether or not the address already had an account (the API never says which). */
export interface SignUpResponse {
  email: string;
  linkedProperties: string[];
  unknownPropertyCodes: string[];
}

/**
 * Sign-in state.
 *
 * The access token (15 minutes) lives in memory only. The long-lived refresh token is an httpOnly cookie that
 * scripts cannot read: the API sets it at login and rotates it on every refresh(). A page load therefore starts
 * signed out and calls refresh() once (see the app initializer) to pick the session up again.
 */
@Injectable({
  providedIn: 'root' //makes it a singleton app-wide, no module registration needed.
})
export class AuthService {
  private readonly platformId = inject(PLATFORM_ID);
  private readonly isBrowser = isPlatformBrowser(this.platformId);

  public signInState: Observable<AuthenticationSuccessData | null>;
  private _signInState = new BehaviorSubject<AuthenticationSuccessData | null>(null);

  /** The one refresh in progress, shared by everything that needs it. */
  private inFlightRefresh?: Promise<boolean>;
  /** Bumped on sign-out, so a refresh that was already under way cannot sign the user back in. */
  private generation = 0;

  constructor(private _http: HttpClient, private router: Router) {
    this.signInState = this._signInState.asObservable();

    // Earlier versions kept the token in localStorage; don't leave it lying around after an upgrade
    if (this.isBrowser) {
      for (const key of ['auth_userData', 'auth_tokenString', 'auth_tokenExpiresAt', 'token']) {
        localStorage.removeItem(key);
      }
    }
  }

  /** The signed-in user's details, or null. */
  public get currentUser(): AuthenticationSuccessData | null {
    return this._signInState.value;
  }

  /** With two-step login on, the answer is a ticket for authenticateWithCode() and the user is not signed in yet. */
  public authenticate(username: string, password: string): Observable<HttpResponse<LoginAnswer>> {
    return this.login(`${environment.apiUrl}/account/login`, { username, password });
  }

  /** The second step: a code of the authenticator app, or a recovery code. */
  public authenticateWithCode(ticket: string, code: string): Observable<HttpResponse<LoginAnswer>> {
    return this.login(`${environment.apiUrl}/account/login/two-factor`, { ticket, code });
  }

  public guestLogin(): Observable<HttpResponse<LoginAnswer>> {
    return this.login(`${environment.apiUrl}/account/guest-login`, {});
  }

  private login(url: string, body: object): Observable<HttpResponse<LoginAnswer>> {
    // withCredentials: without it the browser ignores the refresh cookie the API sets. Under the session lock, so a
    // sign-out that is still being sent cannot revoke the session this login creates.
    return defer(() => from(this.withSessionLock(() =>
      firstValueFrom(this._http.post<LoginAnswer>(url, body, { observe: 'response', withCredentials: true })))))
      .pipe(
        tap(res => {
          if (res.body && !needsCode(res.body)) {
            this.signIn(res.body);
          }
        }),
        shareReplay()
      );
  }

public signUp(data: SignUpDto){
  const signUpmodel = {
    username: data.username,
    password: data.password,
    email: data.email,
    Phone: data.phone,
    // Was left out before, so the codes never reached the API and the user was never linked to the property
    propertyCode: data.propertyCode ?? ''
  };
  // The new account must be activated by email before it can sign in, and the API returns no token here: nothing to
  // sign in with (the password is deliberately not logged either)
  return this._http.post<SignUpResponse>(`${environment.apiUrl}/account/SignUp`, signUpmodel, { observe: 'response' })
      .pipe(shareReplay());
}

  /**
   * Changes the signed-in user's password. The API then ends every session of the user (withCredentials: it also clears
   * the refresh cookie), so they must log in again: see endSession().
   */
  changePassword(currentPassword: string, newPassword: string): Observable<{ message: string }> {
    return this._http.post<{ message: string }>(`${environment.apiUrl}/account/ChangePassword`, { currentPassword, newPassword },
      { withCredentials: true });
  }

  /** Forgets a session that the API has already ended, and opens the login page. */
  endSession(): void {
    this.generation++;
    this.clearSession();
    void this.router.navigate(['/']);
  }

  /** Asks for an email with a link to choose a new password. The answer is the same whether or not the address has an account. */
  forgotPassword(email: string): Observable<{ message: string }> {
    return this._http.post<{ message: string }>(`${environment.apiUrl}/account/ForgotPassword`, { email });
  }

  /** Sets a new password with the user id and token of the emailed link. */
  resetPassword(userId: number, token: string, newPassword: string): Observable<{ message: string }> {
    return this._http.post<{ message: string }>(`${environment.apiUrl}/account/ResetPassword`, { userId, token, newPassword });
  }

  private signIn(data: AuthenticationSuccessData) {
    setAccessToken(data.accessToken);
    this._signInState.next(data);
  }

  private clearSession() {
    setAccessToken(null);
    this._signInState.next(null);
  }

  /**
   * Gets a new access token with the refresh cookie. Every caller in the same moment shares ONE request, and tabs
   * take turns (the cookie is shared, and rotating it twice at once would look like a stolen token).
   * Emits true when the session continues. On false the session is over: the state is cleared, and a user who was
   * signed in is sent to the login page. Called once at start-up, where being signed out is simply normal.
   */
  public refresh(): Observable<boolean> {
    this.inFlightRefresh ??= this.doRefresh().finally(() => this.inFlightRefresh = undefined);
    return from(this.inFlightRefresh);
  }

  private async doRefresh(): Promise<boolean> {
    const generation = this.generation;
    const wasSignedIn = this.isSignedIn();

    try {
      const data = await this.withSessionLock(() => firstValueFrom(
        this._http.post<AuthenticationSuccessData>(`${environment.apiUrl}/auth/refresh`, {},
          { withCredentials: true, context: silentLoadingContext() })));

      if (generation !== this.generation) return false;   // signed out while it was on its way
      this.signIn(data);
      return true;
    } catch {
      if (generation === this.generation) {
        this.clearSession();
        if (wasSignedIn) {
          sessionStorage.setItem('logout_message', 'Your session has expired. Please login again.');
          void this.router.navigate(['/']);
        }
      }
      return false;
    }
  }

  /**
   * Signs out here at once, then has the API revoke the session and clear the refresh cookie. Emits when that is
   * done (also when it could not be reached: the cookie then stays, and a reload would sign the user in again).
   */
  public signOut() : Observable<void> {
    this.generation++;
    this.removeBookingDrafts(getCurrentUserId());   // before the session (and with it the user id) is forgotten
    this.clearSession();

    const done = this.withSessionLock(() => firstValueFrom(
      this._http.post(`${environment.apiUrl}/auth/logout`, {}, { withCredentials: true, context: silentLoadingContext() })
        .pipe(timeout(30000))))   // a hung logout must not hold the lock for every other tab
      .then(() => undefined, () => undefined);
    return from(done);
  }

  /**
   * The user's unfinished bookings hold guest details, so signing out removes them from this browser. Only signing out:
   * after an expired session the user can log in again and go on with the draft. Other users' drafts stay.
   */
  private removeBookingDrafts(userId: number): void {
    if (!this.isBrowser || !userId) return;
    Object.keys(localStorage)
      .filter(key => key.startsWith(bookingDraftPrefix(userId)))
      .forEach(key => localStorage.removeItem(key));
  }

  public isSignedIn() : boolean {
    return getAccessToken() != null;
  }

  /** "Bearer <access token>" for the Authorization header, or null when signed out. */
  public getUserToken() {
    const token = getAccessToken();
    return token ? `Bearer ${token}` : null;
  }

  public isGuestUser(): boolean {
    const payload = this.tokenPayload();
    return payload?.role === 'Guest';
  }

  public getUserId(): number | null {
    const sub = this.tokenPayload()?.sub;
    return sub ? parseInt(sub, 10) : null;
  }

  private tokenPayload(): any | null {
    const payload = getAccessToken()?.split('.')[1];
    if (!payload) return null;
    try {
      return JSON.parse(atob(payload.replace(/-/g, '+').replace(/_/g, '/')));
    } catch (error) {
      console.error('Error decoding JWT token:', error);
      return null;
    }
  }

  /** Browser tabs share the refresh cookie, so refresh, login and logout run one at a time across all of them. */
  private async withSessionLock<T>(work: () => Promise<T>): Promise<T> {
    if (!navigator.locks) return work();
    return (await navigator.locks.request('property-master-session', work)) as T;
  }
}
