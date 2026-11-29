import { DatePipe } from '@angular/common';
import { HttpClient } from '@angular/common/http';
import { Component, inject } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { catchError, map, of } from 'rxjs';

import { environment } from '../../../environments/environment';
import { versionInfo } from '../../../environments/version';
import { silentLoadingContext } from '../../interceptors/loading.interceptor';

/** Deployed frontend and API versions, with a short change log on click. */
@Component({
  selector: 'app-version',
  standalone: true,
  imports: [DatePipe],
  template: `
    <details class="app-version">
      <summary>
        Web {{ info.version }} · API {{ apiVersion() }}
        @if (info.builtAt) {
          <div>Last updated: {{ info.builtAt | date: 'd MMM y, HH:mm' }}</div>
        }
      </summary>
      @if (info.commit) {
        <div>Build {{ info.commit }}</div>
      }
      @for (change of info.changes; track change.version) {
        <div><strong>{{ change.version }}</strong> {{ change.date }} – {{ change.text }}</div>
      }
    </details>
  `,
  styles: `
    .app-version { padding: 8px 16px 12px; font-size: 12px; color: #757575; overflow-wrap: anywhere; }
    summary { text-align: center; cursor: pointer; }
    div { margin-top: 4px; }
  `,
})
export class AppVersionComponent {
  readonly info = versionInfo;

  readonly apiVersion = toSignal(
    inject(HttpClient)
      .get<{ version: string }>(`${environment.apiUrl}/version`, { context: silentLoadingContext() })
      .pipe(
        map(response => response.version),
        catchError(() => of('unavailable')),
      ),
    { initialValue: '…' },
  );
}
