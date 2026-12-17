import { Injectable, inject } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import { Observable } from 'rxjs';
import { environment } from '../../../environments/environment';

/** One on/off setting, with its current value. */
export interface AppSetting {
  key: string;
  group: string;
  label: string;
  description: string;
  defaultValue: boolean;
  value: boolean;
  updatedAt: string | null;
  updatedBy: number | null;
}

/** Admin Settings (master admin only; the API refuses everyone else). */
@Injectable({ providedIn: 'root' })
export class AdminSettingsService {
  private http = inject(HttpClient);
  private url = `${environment.apiUrl}/AdminSettings`;

  list(): Observable<AppSetting[]> { return this.http.get<AppSetting[]>(this.url); }

  set(key: string, value: boolean): Observable<{ message: string }> {
    return this.http.put<{ message: string }>(`${this.url}/${encodeURIComponent(key)}`, { value });
  }
}
