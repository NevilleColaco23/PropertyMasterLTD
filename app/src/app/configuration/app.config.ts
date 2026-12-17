//This is a INTERFACE for application configuration

import { ApplicationConfig, inject, provideAppInitializer } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { AuthService } from '../core/auth/services/auth.service';
import { provideRouter } from '@angular/router';
import { routes } from '../app.routes';
import { APP_CONFIG } from '../configuration/app.config.token';
import { provideHttpClient, withInterceptors } from '@angular/common/http';
import { authInterceptor } from '../core/auth/services/auth.interceptor';
import { propertyContextInterceptor } from '../core/interceptors/property-context.interceptor';
import { activityMessageInterceptor } from '../core/interceptors/activity-message.interceptor';
import { loadingInterceptor } from '../core/interceptors/loading.interceptor';
import { environment } from '../environments/environment';
import { provideNativeDateAdapter } from '@angular/material/core';

// Import Chart.js configuration
import './chart.config';

export const appConfig: ApplicationConfig = {
  providers: [
    provideRouter(routes),
    provideHttpClient(withInterceptors([
      loadingInterceptor,
      authInterceptor,
      propertyContextInterceptor,// Add property context tracking
      activityMessageInterceptor // ⭐ Allow services to send activity messages
    ])),
    provideNativeDateAdapter(),
    // The access token is kept in memory, so a page load has none: pick the session up again from the refresh cookie
    // before the first route (and its guards) is evaluated. Being signed out is a normal answer, not an error.
    provideAppInitializer(() => firstValueFrom(inject(AuthService).refresh())),
    {
      provide: APP_CONFIG,
      useValue: {
        apiUrl: environment.apiUrl
      }
    }
  ]
};
