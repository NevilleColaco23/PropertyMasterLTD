import { Injectable, inject } from '@angular/core';
import { HttpClient, HttpParams } from '@angular/common/http';
import { Observable } from 'rxjs';
import { environment } from '../../../environments/environment';

/** One activity-log record. */
export interface AccessReportRow {
  id: number;
  timestamp: string;
  userId: number;
  username: string;
  propertyId: number | null;
  propertyName: string | null;
  module: string | null;
  activityType: string;
  action: string | null;
  displayMessage: string | null;
  entityType: string | null;
  entityRef: string | null;
  isSuccess: boolean;
  errorMessage: string | null;
  /** What changed, old → new, e.g. "Price: (none) → 3000; Payment status: Pending → Paid". */
  changes: string | null;
  ipAddress: string | null;
  /** Short browser and system, e.g. "Chrome on Windows". */
  device: string | null;
  userAgent: string | null;
  durationMs: number | null;
}

/** Counts over everything the filters match, not just the page shown. */
export interface AccessReportTotals {
  actions: number;
  users: number;
  failed: number;
  changes: number;
}

export interface AccessReportPage {
  rows: AccessReportRow[];
  total: number;
  page: number;
  pageSize: number;
  from: string;
  to: string;
  totals: AccessReportTotals;
}

export interface AccessReportOptions {
  users: { id: number; name: string }[];
  properties: { id: number; name: string }[];
  modules: string[];
  activityTypes: string[];
}

export interface AccessReportFilters {
  /** ISO date-time, start of the period (inclusive). */
  from: string;
  /** ISO date-time, end of the period (exclusive). */
  to: string;
  userId: number | null;
  propertyId: number | null;
  module: string;
  activityType: string;
  outcome: '' | 'success' | 'failed';
  search: string;
}

/** Access Report (system admins only; the API refuses everyone else). */
@Injectable({ providedIn: 'root' })
export class AccessReportService {
  private http = inject(HttpClient);
  private url = `${environment.apiUrl}/AccessReport`;

  page(filters: AccessReportFilters, page: number, pageSize: number): Observable<AccessReportPage> {
    let params = new HttpParams()
      .set('from', filters.from)
      .set('to', filters.to)
      .set('page', page)
      .set('pageSize', pageSize);
    if (filters.userId) params = params.set('userId', filters.userId);
    if (filters.propertyId) params = params.set('propertyId', filters.propertyId);
    if (filters.module) params = params.set('module', filters.module);
    if (filters.activityType) params = params.set('activityType', filters.activityType);
    if (filters.outcome) params = params.set('outcome', filters.outcome);
    if (filters.search.trim()) params = params.set('search', filters.search.trim());
    return this.http.get<AccessReportPage>(this.url, { params });
  }

  options(): Observable<AccessReportOptions> {
    return this.http.get<AccessReportOptions>(`${this.url}/options`);
  }
}
