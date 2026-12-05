import { Injectable, inject, signal } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import { Router } from '@angular/router';
import { environment } from '../../environments/environment';
import { silentLoadingContext } from '../interceptors/loading.interceptor';
import { PropertySelectionComponent } from '../../property/property-selection/property-selection.component';

/** One in-app notification: someone @mentioned the user in a Team Feed post or comment. */
export interface AppNotification {
  id: string;
  kind: 'mention-post' | 'mention-comment' | string;
  propertyId: number;
  propertyName: string;
  postId: number;
  commentId: number | null;
  actorUserId: number;
  actorName: string;
  /** The real name from the actor's staff record, if linked. */
  actorFullName: string | null;
  snippet: string;
  createdAt: string;
  isRead: boolean;
}

interface NotificationsResponse { unreadCount: number; items: AppNotification[]; }

/** How often the bell checks for new notifications. */
const POLL_MS = 30_000;

/**
 * The signed-in user's notifications (the bell in the top bar), from every property they can access. Checked every
 * half minute while the app shell is open, and again whenever the tab comes back into view. The app is zoneless, so
 * state is kept in signals.
 */
@Injectable({ providedIn: 'root' })
export class NotificationsService {
  private http = inject(HttpClient);
  private router = inject(Router);
  private url = `${environment.apiUrl}/notifications`;

  readonly items = signal<AppNotification[]>([]);
  readonly unreadCount = signal(0);
  readonly loaded = signal(false);

  private timer: ReturnType<typeof setInterval> | null = null;
  private onVisible = () => { if (document.visibilityState === 'visible') this.refresh(); };

  start(): void {
    if (this.timer) return;
    this.refresh();
    this.timer = setInterval(() => this.refresh(), POLL_MS);
    document.addEventListener('visibilitychange', this.onVisible);
  }

  stop(): void {
    if (this.timer) clearInterval(this.timer);
    this.timer = null;
    document.removeEventListener('visibilitychange', this.onVisible);
  }

  refresh(): void {
    // Not worth asking while the tab is hidden; the visibility listener catches up when it is shown again
    if (document.visibilityState === 'hidden') return;
    this.http.get<NotificationsResponse>(this.url, { context: silentLoadingContext() }).subscribe({
      next: res => {
        this.items.set(res.items ?? []);
        this.unreadCount.set(res.unreadCount ?? 0);
        this.loaded.set(true);
      },
      error: () => { /* keep what is shown; the next check tries again */ }
    });
  }

  markAllRead(): void {
    this.items.update(list => list.map(n => ({ ...n, isRead: true })));
    this.unreadCount.set(0);
    this.http.post(`${this.url}/read-all`, null, { context: silentLoadingContext() }).subscribe({ error: () => this.refresh() });
  }

  /**
   * Marks the notification read and shows its post in the Team Feed. A notification from another property first
   * switches the app to that property; that is a full page load, so every page and service starts on the new property.
   */
  open(notification: AppNotification): void {
    if (!notification.isRead) {
      this.items.update(list => list.map(n => n.id === notification.id ? { ...n, isRead: true } : n));
      this.unreadCount.update(c => Math.max(0, c - 1));
      this.http.post(`${this.url}/${encodeURIComponent(notification.id)}/read`, null, { context: silentLoadingContext() }).subscribe({ error: () => {} });
    }

    const queryParams: Record<string, string | number> = { tab: 'team-feed', post: notification.postId };
    if (notification.commentId != null) queryParams['comment'] = notification.commentId;
    const target = this.router.createUrlTree(['/propertyLanding/dashboard1'], { queryParams });

    const selected = PropertySelectionComponent.getSelectedPropertyIds();
    if (selected?.[0] === notification.propertyId) {
      this.router.navigateByUrl(target);
    } else {
      localStorage.setItem('selectedPropertyIds', JSON.stringify([notification.propertyId]));
      window.location.assign(this.router.serializeUrl(target));
    }
  }
}
