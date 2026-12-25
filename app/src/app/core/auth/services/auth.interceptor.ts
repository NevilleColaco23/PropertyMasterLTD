import { inject } from '@angular/core';
import { HttpInterceptorFn, HttpErrorResponse } from '@angular/common/http';
import { AuthService } from './auth.service';
import { catchError, switchMap } from 'rxjs/operators';
import { of, throwError } from 'rxjs';

/** The calls that create or end a session. They carry no access token and a 401 from them never triggers a refresh. */
const SESSION_ENDPOINT = /\/(auth\/(refresh|logout)|account\/(login(\/two-factor)?|guest-login|loginExternal))(\?|$)/i;

export const authInterceptor: HttpInterceptorFn = (req, next) => {
  const authService = inject(AuthService);

  // Skip adding auth header for Cloudinary requests
  if (req.url.includes('cloudinary.com') || SESSION_ENDPOINT.test(req.url)) {
    return next(req);
  }

  const send = (token: string | null) =>
    next(token ? req.clone({ setHeaders: { Authorization: token } }) : req);

  const usedToken = authService.getUserToken();

  return send(usedToken).pipe(
    catchError((error: unknown) => {
      if (!(error instanceof HttpErrorResponse) || error.status !== 401 || !usedToken) {
        return throwError(() => error);
      }

      // The access token (15 minutes) ran out. Several requests can fail together: they all wait for the same single
      // refresh, and one that fails after another request already refreshed just retries with the new token.
      const current = authService.getUserToken();
      const refreshed$ = current && current !== usedToken ? of(true) : authService.refresh();

      return refreshed$.pipe(
        // A failed refresh has already signed the user out and sent them to the login page
        switchMap(ok => ok ? send(authService.getUserToken()) : throwError(() => error))
      );
    })
  );
};
