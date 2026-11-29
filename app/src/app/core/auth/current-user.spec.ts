import { getCurrentUserId } from './current-user';

/** A JWT with the given payload (the signature part is not checked, so any text will do). */
function jwt(payload: object): string {
  const b64url = (o: object) => btoa(JSON.stringify(o)).replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '');
  return `${b64url({ alg: 'HS256', typ: 'JWT' })}.${b64url(payload)}.signature`;
}

describe('getCurrentUserId', () => {
  beforeEach(() => localStorage.clear());
  afterEach(() => localStorage.clear());

  it('reads the user id (the sub claim) from where the login stores the token', () => {
    localStorage.setItem('auth_tokenString', `Bearer ${jwt({ sub: '19', unique_name: 'neville' })}`);
    expect(getCurrentUserId()).toBe(19);
  });

  it('works without the "Bearer " prefix', () => {
    localStorage.setItem('auth_tokenString', jwt({ sub: '19' }));
    expect(getCurrentUserId()).toBe(19);
  });

  it('decodes a payload that needs base64url handling (characters like - and _)', () => {
    // Names with accented characters make the encoded text contain - and _ after the url-safe replacement
    const token = jwt({ sub: '19', name: '>>>???~~~' });
    expect(token.split('.')[1]).toMatch(/[-_]/);
    localStorage.setItem('auth_tokenString', `Bearer ${token}`);
    expect(getCurrentUserId()).toBe(19);
  });

  it('still reads the old "token" key when that is all there is', () => {
    localStorage.setItem('token', jwt({ sub: '7' }));
    expect(getCurrentUserId()).toBe(7);
  });

  it('prefers the login key over the old one', () => {
    localStorage.setItem('auth_tokenString', `Bearer ${jwt({ sub: '19' })}`);
    localStorage.setItem('token', jwt({ sub: '7' }));
    expect(getCurrentUserId()).toBe(19);
  });

  it('returns 0, not a made-up user, when there is no token', () => {
    expect(getCurrentUserId()).toBe(0);
  });

  it('returns 0 for a token it cannot read', () => {
    localStorage.setItem('auth_tokenString', 'Bearer not-a-jwt');
    expect(getCurrentUserId()).toBe(0);
    localStorage.setItem('auth_tokenString', `Bearer ${jwt({ no: 'subject' })}`);
    expect(getCurrentUserId()).toBe(0);
  });
});
