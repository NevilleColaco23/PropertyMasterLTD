import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, TestRequest, provideHttpClientTesting } from '@angular/common/http/testing';
import { Router } from '@angular/router';

import { AuthService } from './auth.service';
import { getAccessToken, setAccessToken } from '../token-store';
import { environment } from '../../../environments/environment';

const sleep = (ms: number) => new Promise(resolve => setTimeout(resolve, ms));
const session = (accessToken: string) =>
  ({ accessToken, tokenType: 'Bearer', expiresIn: 900, username: 'owner', email: 'owner@example.com' });

describe('AuthService (refresh-token sign-in)', () => {
  let auth: AuthService;
  let backend: HttpTestingController;
  let router: jasmine.SpyObj<Router>;

  beforeEach(() => {
    localStorage.clear();
    router = jasmine.createSpyObj<Router>('Router', ['navigate']);
    router.navigate.and.resolveTo(true);
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting(), { provide: Router, useValue: router }]
    });
    backend = TestBed.inject(HttpTestingController);
    setAccessToken(null);
  });

  afterEach(async () => {
    // The cross-tab lock is held until a request is answered: answer anything a test left open, or later tests wait
    for (const open of backend.match(() => true)) open.error(new ProgressEvent('error'));
    await sleep(20);
    setAccessToken(null);
    localStorage.clear();
  });

  async function request(url: string): Promise<TestRequest> {
    for (let i = 0; i < 200; i++) {
      const found = backend.match(`${environment.apiUrl}${url}`);
      if (found.length) return found[0];
      await sleep(5);
    }
    throw new Error(`no request to ${url}`);
  }

  it('keeps the access token in memory only, never in web storage', async () => {
    auth = TestBed.inject(AuthService);
    auth.authenticate('owner@example.com', 'secret').subscribe();
    (await request('/account/login')).flush(session('header.payload.sig'));
    await sleep(20);

    expect(auth.isSignedIn()).toBeTrue();
    expect(getAccessToken()).toBe('header.payload.sig');
    expect(auth.getUserToken()).toBe('Bearer header.payload.sig');
    expect(JSON.stringify({ ...localStorage })).not.toContain('header.payload.sig');
    expect(JSON.stringify({ ...sessionStorage })).not.toContain('header.payload.sig');
  });

  it('is not signed in while a two-step code is needed, and is after the code', async () => {
    auth = TestBed.inject(AuthService);
    auth.authenticate('owner@example.com', 'secret').subscribe();
    (await request('/account/login')).flush({ twoFactorRequired: true, ticket: 't' });
    await sleep(20);
    expect(auth.isSignedIn()).toBeFalse();

    auth.authenticateWithCode('t', '123456').subscribe();
    const second = await request('/account/login/two-factor');
    expect(second.request.body).toEqual({ ticket: 't', code: '123456' });
    expect(second.request.withCredentials).toBeTrue();
    second.flush(session('header.payload.sig'));
    await sleep(20);
    expect(auth.isSignedIn()).toBeTrue();
    expect(JSON.stringify({ ...localStorage, ...sessionStorage })).not.toContain('"t"');
  });

  it('removes the token an earlier version left in localStorage', () => {
    localStorage.setItem('auth_tokenString', 'Bearer old');
    localStorage.setItem('auth_userData', '{}');

    auth = TestBed.inject(AuthService);

    expect(localStorage.getItem('auth_tokenString')).toBeNull();
    expect(localStorage.getItem('auth_userData')).toBeNull();
  });

  it('restores the session at start-up from the refresh cookie, without redirecting if there is none', async () => {
    auth = TestBed.inject(AuthService);
    let ok: boolean | undefined;
    auth.refresh().subscribe(r => ok = r);
    (await request('/auth/refresh')).flush('', { status: 401, statusText: 'Unauthorized' });
    await sleep(20);

    expect(ok).toBeFalse();
    expect(auth.isSignedIn()).toBeFalse();
    expect(router.navigate).not.toHaveBeenCalled();   // a visitor who was never signed in just sees the login page
  });

  it('signs in from a successful refresh', async () => {
    auth = TestBed.inject(AuthService);
    let ok: boolean | undefined;
    auth.refresh().subscribe(r => ok = r);
    (await request('/auth/refresh')).flush(session('restored'));
    await sleep(20);

    expect(ok).toBeTrue();
    expect(auth.getUserToken()).toBe('Bearer restored');
    expect(auth.currentUser?.username).toBe('owner');
  });

  it('sign-out calls the API logout endpoint with the cookie, and forgets everything', async () => {
    auth = TestBed.inject(AuthService);
    setAccessToken('some-token');

    let done = false;
    auth.signOut().subscribe(() => done = true);

    expect(auth.isSignedIn()).toBeFalse();   // at once, before the API has answered
    const logout = await request('/auth/logout');
    expect(logout.request.method).toBe('POST');
    expect(logout.request.withCredentials).toBeTrue();
    logout.flush(null, { status: 204, statusText: 'No Content' });
    await sleep(20);
    expect(done).toBeTrue();
  });

  describe('booking drafts', () => {
    const token = (sub: string) => `h.${btoa(JSON.stringify({ sub }))}.s`;
    const drafts = () => Object.keys(localStorage).filter(k => k.startsWith('bookingDraft:')).sort();

    beforeEach(() => {
      for (const key of ['bookingDraft:7:1', 'bookingDraft:7:-1', 'bookingDraft:70:1', 'bookingDraft:8:1', 'other'])
        localStorage.setItem(key, '{}');
      auth = TestBed.inject(AuthService);
      setAccessToken(token('7'));
    });

    it('signing out removes the drafts of that user only', async () => {
      auth.signOut().subscribe();
      (await request('/auth/logout')).flush({});

      expect(drafts()).toEqual(['bookingDraft:70:1', 'bookingDraft:8:1']);
      expect(localStorage.getItem('other')).toBe('{}');
    });

    it('an expired session keeps them', async () => {
      auth.refresh().subscribe();
      (await request('/auth/refresh')).flush(null, { status: 401, statusText: 'Unauthorized' });
      await sleep(20);

      expect(auth.isSignedIn()).toBeFalse();
      expect(drafts().length).toBe(4);
    });

    it('a session the API has ended (changed password) keeps them', () => {
      auth.endSession();
      expect(drafts().length).toBe(4);
    });
  });

  it('ending a session the API has already ended signs out here, without calling the API', async () => {
    auth = TestBed.inject(AuthService);
    setAccessToken('some-token');

    auth.endSession();

    expect(auth.isSignedIn()).toBeFalse();
    expect(router.navigate).toHaveBeenCalledWith(['/']);
    backend.expectNone(`${environment.apiUrl}/auth/logout`);
  });

  it('sign-out still completes when the API cannot be reached', async () => {
    auth = TestBed.inject(AuthService);
    setAccessToken('some-token');

    let done = false;
    auth.signOut().subscribe(() => done = true);
    (await request('/auth/logout')).error(new ProgressEvent('error'));
    await sleep(20);

    expect(done).toBeTrue();
    expect(auth.isSignedIn()).toBeFalse();
  });

  it('a refresh that is still on its way when the user signs out cannot sign them back in', async () => {
    auth = TestBed.inject(AuthService);
    setAccessToken('some-token');
    auth.refresh().subscribe();
    const refresh = await request('/auth/refresh');

    auth.signOut().subscribe();
    refresh.flush(session('late'));
    (await request('/auth/logout')).flush(null, { status: 204, statusText: 'No Content' });
    await sleep(20);

    expect(auth.isSignedIn()).toBeFalse();
  });
});
