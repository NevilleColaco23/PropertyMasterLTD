/**
 * The signed-in user's id, read the way AuthService does: the login stores "Bearer <jwt>" under
 * `auth_tokenString`, and the user id is the token's `sub` claim.
 *
 * Returns 0 when there is no usable token. It never guesses a user: the API takes the acting user from the signed-in
 * request anyway, and this id is only a fallback for it, so an unknown user must not look like a real one.
 */
export function getCurrentUserId(): number {
  try {
    const stored = localStorage.getItem('auth_tokenString') ?? localStorage.getItem('token');   // 'token' is the old key
    const payload = stored?.replace(/^Bearer\s+/i, '').split('.')[1];
    if (!payload) return 0;

    // A JWT payload is base64url (- and _ instead of + and /, no padding), which atob() doesn't accept directly
    const base64 = payload.replace(/-/g, '+').replace(/_/g, '/').padEnd(Math.ceil(payload.length / 4) * 4, '=');
    const claims = JSON.parse(atob(base64));

    const id = parseInt(claims.sub ?? claims.UserId ?? '', 10);
    return Number.isFinite(id) ? id : 0;
  } catch {
    return 0;
  }
}
