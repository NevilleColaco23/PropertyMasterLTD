import { Injectable, inject } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import { Observable } from 'rxjs';
import { environment } from '../../../environments/environment';
import { silentLoadingContext } from '../../interceptors/loading.interceptor';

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
  /** 'bool' is an on/off switch (read value); 'int' is a whole number (read intValue, between min and max). */
  kind: 'bool' | 'int';
  intValue: number;
  intDefault: number;
  min: number;
  max: number;
}

/** Whether backups can be made, and the Google client id for the Google Drive choice (empty: not set up). */
export interface BackupStatus { configured: boolean; googleClientId: string; }

/** Admin Settings (master admin only; the API refuses everyone else). */
@Injectable({ providedIn: 'root' })
export class AdminSettingsService {
  private http = inject(HttpClient);
  private url = `${environment.apiUrl}/AdminSettings`;

  list(): Observable<AppSetting[]> { return this.http.get<AppSetting[]>(this.url); }

  setNumber(key: string, intValue: number): Observable<{ message: string }> {
    return this.http.put<{ message: string }>(`${this.url}/${encodeURIComponent(key)}`, { value: false, intValue });
  }

  backupStatus(): Observable<BackupStatus> { return this.http.get<BackupStatus>(`${this.url}/Backup`); }

  /** The encrypted backup file. The page shows its own progress, so no full-screen loader. */
  createBackup(password: string): Observable<Blob> {
    return this.http.post(`${this.url}/Backup`, { password }, { responseType: 'blob', context: silentLoadingContext() });
  }

  set(key: string, value: boolean): Observable<{ message: string }> {
    return this.http.put<{ message: string }>(`${this.url}/${encodeURIComponent(key)}`, { value });
  }
}
