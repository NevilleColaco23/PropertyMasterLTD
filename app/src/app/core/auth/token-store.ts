/**
 * The access token, kept in memory only. It is never written to localStorage or sessionStorage, so a script that
 * gets onto the page cannot read it back later, and a reload starts without it (AuthService.refresh() restores the
 * session from the refresh cookie). Only AuthService writes it.
 */
let accessToken: string | null = null;

export function getAccessToken(): string | null {
  return accessToken;
}

export function setAccessToken(token: string | null): void {
  accessToken = token;
}
