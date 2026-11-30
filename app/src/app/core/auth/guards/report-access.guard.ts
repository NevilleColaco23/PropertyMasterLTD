import { inject } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import { Router, CanActivateFn } from '@angular/router';
import { catchError, map, of } from 'rxjs';

import { APP_CONFIG, AppConfig } from '../../../configuration/app.config.token';
import { NotificationService } from '../../../services/notification.service';

/**
 * Report Access Guard — a report opens only if the user's Menu Access Mapping gives them that report's menu.
 * The API makes the same check on the data itself, so this is about not showing a screen that would only fail.
 * If the check can't be made (network or server error) access is refused.
 */
export const reportAccessGuard: CanActivateFn = (route) => {
  const http = inject(HttpClient);
  const router = inject(Router);
  const notifications = inject(NotificationService);
  const apiUrl = inject<AppConfig>(APP_CONFIG).apiUrl;

  const reportKey = route.paramMap.get('reportKey') ?? '';
  const deny = () => {
    notifications.warning('You do not have access to this report.');
    return router.createUrlTree(['/propertyLanding/dashboard1']);
  };

  return http.get<string[]>(`${apiUrl}/Reports/Access`).pipe(
    map(allowed => (allowed ?? []).includes(reportKey) ? true : deny()),
    catchError(() => of(deny()))
  );
};
