import { TestBed } from '@angular/core/testing';
import { HttpClient, provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, TestRequest, provideHttpClientTesting } from '@angular/common/http/testing';
import { Router } from '@angular/router';

import { authInterceptor } from './auth.interceptor';
import { AuthService } from './auth.service';
import { getAccessToken, setAccessToken } from '../token-store';
import { environment } from '../../../environments/environment';

const REFRESH_URL = `${environment.apiUrl}/auth/refresh`;
const sleep = (ms: number) => new Promise(resolve => setTimeout(resolve, ms));

const session = (accessToken: string) =>
  ({ accessToken, tokenType: 'Bearer', expiresIn: 900, username: 'owner', email: 'owner@example.com' });

describe('authInterceptor', () => {
  let http: HttpClient;
  let backend: HttpTestingController;
  let router: jasmine.SpyObj<Router>;
  let auth: AuthService;

  beforeEach(() => {
    router = jasmine.createSpyObj<Router>('Router', ['navigate']);
    router.navigate.and.resolveTo(true);
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(withInterceptors([authInterceptor])),
        provideHttpClientTesting(),
        { provide: Router, useValue: router }
      ]
    });
    http = TestBed.inject(HttpClient);
    backend = TestBed.inject(HttpTestingController);
    auth = TestBed.inject(AuthService);
    setAccessToken('old-token');
    sessionStorage.clear();
  });

  afterEach(async () => {
    // The cross-tab lock is held until a request is answered: answer anything a test left open
    for (const open of backend.match(() => true)) open.error(new ProgressEvent('error'));
    await sleep(20);
    setAccessToken(null);
    sessionStorage.clear();
  });

  /** The refresh call goes out once the tabs' lock is free, so it appears a moment after the 401s. */
  async function refreshRequests(): Promise<TestRequest[]> {
    for (let i = 0; i < 200; i++) {
      const found = backend.match(REFRESH_URL);
      if (found.length) return found;
      await sleep(5);
    }
    throw new Error('no refresh request was made');
  }

  /** Waits long enough for any extra refresh to show up, then returns how many there were. */
  async function extraRefreshRequests(): Promise<number> {
    await sleep(100);
    return backend.match(REFRESH_URL).length;
  }

  it('adds the access token to API requests', () => {
    http.get('https://api.test/data').subscribe();

    const req = backend.expectOne('https://api.test/data');
    expect(req.request.headers.get('Authorization')).toBe('Bearer old-token');
    req.flush({});
  });

  it('several requests failing with 401 at once cause exactly ONE refresh, and all are retried with the new token', async () => {
    const results: Record<string, unknown> = {};
    for (const name of ['a', 'b', 'c']) {
      http.get(`https://api.test/${name}`).subscribe(body => results[name] = body);
    }
    for (const name of ['a', 'b', 'c']) {
      backend.expectOne(`https://api.test/${name}`).flush('expired', { status: 401, statusText: 'Unauthorized' });
    }

    const refreshes = await refreshRequests();
    expect(refreshes.length).toBe(1);
    expect(refreshes[0].request.method).toBe('POST');
    expect(refreshes[0].request.withCredentials).toBeTrue();
    expect(refreshes[0].request.headers.has('Authorization')).toBeFalse();   // the refresh cookie identifies the caller
    refreshes[0].flush(session('new-token'));

    for (const name of ['a', 'b', 'c']) {
      const retry = await retried(`https://api.test/${name}`);
      expect(retry.request.headers.get('Authorization')).toBe('Bearer new-token');
      retry.flush({ from: name });
    }
    expect(results).toEqual({ a: { from: 'a' }, b: { from: 'b' }, c: { from: 'c' } });
    expect(await extraRefreshRequests()).toBe(0);
    backend.verify();
  });

  async function retried(url: string): Promise<TestRequest> {
    for (let i = 0; i < 200; i++) {
      const found = backend.match(url);
      if (found.length) return found[0];
      await sleep(5);
    }
    throw new Error(`${url} was not retried`);
  }

  it('a request that fails after another one already refreshed is retried without a second refresh', async () => {
    let body: unknown;
    http.get('https://api.test/late').subscribe(b => body = b);
    const late = backend.expectOne('https://api.test/late');

    setAccessToken('already-refreshed');   // what the other request's refresh did meanwhile
    late.flush('expired', { status: 401, statusText: 'Unauthorized' });

    const retry = await retried('https://api.test/late');
    expect(retry.request.headers.get('Authorization')).toBe('Bearer already-refreshed');
    retry.flush('ok');
    expect(body).toBe('ok');
    expect(await extraRefreshRequests()).toBe(0);
  });

  it('a failed refresh signs the user out and redirects to login ONCE, and the requests fail', async () => {
    const errors: number[] = [];
    for (const name of ['a', 'b']) {
      http.get(`https://api.test/${name}`).subscribe({ error: e => errors.push(e.status) });
    }
    for (const name of ['a', 'b']) {
      backend.expectOne(`https://api.test/${name}`).flush('expired', { status: 401, statusText: 'Unauthorized' });
    }

    const refreshes = await refreshRequests();
    expect(refreshes.length).toBe(1);
    refreshes[0].flush('', { status: 401, statusText: 'Unauthorized' });
    await sleep(20);

    expect(getAccessToken()).toBeNull();
    expect(auth.isSignedIn()).toBeFalse();
    expect(router.navigate).toHaveBeenCalledOnceWith(['/']);
    expect(sessionStorage.getItem('logout_message')).toContain('expired');
    expect(errors).toEqual([401, 401]);
    expect(await extraRefreshRequests()).toBe(0);
  });

  it('never tries to refresh the refresh call itself', async () => {
    let result: boolean | undefined;
    auth.refresh().subscribe(ok => result = ok);

    (await refreshRequests())[0].flush('', { status: 401, statusText: 'Unauthorized' });
    await sleep(20);

    expect(result).toBeFalse();
    expect(await extraRefreshRequests()).toBe(0);
  });

  it('a wrong password (401 from login) is not a reason to refresh', async () => {
    let status = 0;
    auth.authenticate('someone@example.com', 'wrong').subscribe({ error: e => status = e.status });

    const login = await retried(`${environment.apiUrl}/account/login`);
    expect(login.request.withCredentials).toBeTrue();
    expect(login.request.headers.has('Authorization')).toBeFalse();
    login.flush('Username or password incorrect.', { status: 401, statusText: 'Unauthorized' });
    await sleep(20);

    expect(status).toBe(401);
    expect(await extraRefreshRequests()).toBe(0);
  });

  it('does nothing about a 401 when nobody is signed in', async () => {
    setAccessToken(null);
    let status = 0;
    http.get('https://api.test/data').subscribe({ error: e => status = e.status });

    const req = backend.expectOne('https://api.test/data');
    expect(req.request.headers.has('Authorization')).toBeFalse();
    req.flush('', { status: 401, statusText: 'Unauthorized' });

    expect(status).toBe(401);
    expect(await extraRefreshRequests()).toBe(0);
    expect(router.navigate).not.toHaveBeenCalled();
  });

  it('other errors pass through untouched', async () => {
    let status = 0;
    http.get('https://api.test/data').subscribe({ error: e => status = e.status });

    backend.expectOne('https://api.test/data').flush('', { status: 500, statusText: 'Server Error' });

    expect(status).toBe(500);
    expect(await extraRefreshRequests()).toBe(0);
  });
});
