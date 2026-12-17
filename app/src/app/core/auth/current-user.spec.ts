import { getCurrentUserId } from './current-user';
import { setAccessToken } from './token-store';

function jwt(payload: object): string {
  const b64url = (o: object) => btoa(JSON.stringify(o)).replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '');
  return `${b64url({ alg: 'HS256', typ: 'JWT' })}.${b64url(payload)}.signature`;
}

describe('getCurrentUserId', () => {
  beforeEach(() => setAccessToken(null));
  afterEach(() => setAccessToken(null));

  it('reads the user id (sub) from the in-memory access token', () => {
    setAccessToken(jwt({ sub: '19', unique_name: 'neville' }));
    expect(getCurrentUserId()).toBe(19);
  });

  it('reads a token whose payload has characters that need base64url', () => {
    const token = jwt({ sub: '19', name: '>>>???~~~' });
    expect(token.split('.')[1]).toMatch(/[-_]/);   // really base64url, not plain base64
    setAccessToken(token);
    expect(getCurrentUserId()).toBe(19);
  });

  it('does not read anything from localStorage', () => {
    localStorage.setItem('auth_tokenString', `Bearer ${jwt({ sub: '19' })}`);
    localStorage.setItem('token', jwt({ sub: '7' }));
    try {
      expect(getCurrentUserId()).toBe(0);
    } finally {
      localStorage.clear();
    }
  });

  it('is 0 (not a guessed user) when there is no token, or it cannot be read', () => {
    expect(getCurrentUserId()).toBe(0);
    setAccessToken('not-a-jwt');
    expect(getCurrentUserId()).toBe(0);
    setAccessToken(jwt({ no: 'subject' }));
    expect(getCurrentUserId()).toBe(0);
  });
});
