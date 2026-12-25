import { Injectable, Signal, inject } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { HttpClient } from '@angular/common/http';
import { catchError, map, of } from 'rxjs';
import { environment } from '../../environments/environment';

/** Shown where a booking screen has no change buttons for the user. */
export const BOOKINGS_VIEW_ONLY_TEXT =
  'You can view bookings but not change them. Ask an administrator for write access to the Bookings Report.';

/** Whether the signed-in user may change bookings (write access to the Bookings Report). The API checks it again on every change. */
@Injectable({ providedIn: 'root' })
export class BookingAccessService {
  private http = inject(HttpClient);

  /**
   * Asks the API once, for the component that calls it (in a field initialiser). Undefined until the answer is there.
   * If it can't be asked, the buttons are shown: a change without access is still refused, with the reason.
   */
  canChange(): Signal<boolean | undefined> {
    return toSignal(this.http.get<{ canChange: boolean }>(`${environment.apiUrl}/Bookings/access`).pipe(
      map(access => access.canChange),
      catchError(() => of(true))
    ));
  }
}
