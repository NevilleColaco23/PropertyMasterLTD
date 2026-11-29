/** The signed-in user's id from the JWT (the same lookup the planner uses), or 1 when there is no usable token. */
export function getCurrentUserId(): number {
  const token = localStorage.getItem('token');
  if (token) {
    try {
      const payload = JSON.parse(atob(token.split('.')[1]));
      return parseInt(payload.UserId || payload.sub || '1');
    } catch { /* fall through */ }
  }
  return 1;
}
