import { Injectable, Inject } from '@angular/core';
import { HttpClient, HttpParams } from '@angular/common/http';
import { Observable } from 'rxjs';
import { ActivitySummaryDTO, ActivityWidgetDTO } from '../models/activity.models';
import { APP_CONFIG, AppConfig } from '../configuration/app.config.token';
import { silentLoadingContext } from '../core/interceptors/loading.interceptor';

/**
 * The signed-in user's own activity. The API decides whose activity it is from the login token,
 * so these calls never take a user or username.
 */
@Injectable({
  providedIn: 'root'
})
export class ActivityService {
  private readonly apiUrl: string;

  constructor(
    private http: HttpClient,
    @Inject(APP_CONFIG) private config: AppConfig
  ) {
    this.apiUrl = `${this.config.apiUrl}/activity`;
  }

  /**
   * Get the signed-in user's activity summary for the dashboard widget
   * Returns today/yesterday/month counts and recent activities
   * @param recentCount Number of recent activities to include (the API returns at most 100)
   */
  getActivitySummary(recentCount: number = 10, silent = false): Observable<ActivitySummaryDTO> {
    const params = new HttpParams().set('recentCount', recentCount.toString());
    return this.http.get<ActivitySummaryDTO>(`${this.apiUrl}/summary`, silent ? { params, context: silentLoadingContext() } : { params });
  }

  /**
   * Get the signed-in user's recent activity for lightweight widgets
   * Returns only DisplayMessage, Timestamp, and Action
   */
  getWidgetData(count: number = 15, silent = false): Observable<ActivityWidgetDTO[]> {
    const params = new HttpParams().set('count', count.toString());
    return this.http.get<ActivityWidgetDTO[]>(`${this.apiUrl}/widget`, silent ? { params, context: silentLoadingContext() } : { params });
  }
}
