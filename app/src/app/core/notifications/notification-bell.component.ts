import { Component, OnDestroy, OnInit, inject, viewChild } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatIconModule } from '@angular/material/icon';
import { MatMenuModule, MatMenuTrigger } from '@angular/material/menu';
import { MatTooltipModule } from '@angular/material/tooltip';
import { DatePipe } from '@angular/common';
import { AppNotification, NotificationsService } from './notifications.service';

/**
 * The bell in the top bar: how many notifications are unread, and a list of the latest ones. Clicking one opens its
 * post in the Team Feed (switching property if it is from another one).
 */
@Component({
  selector: 'app-notification-bell',
  standalone: true,
  imports: [MatButtonModule, MatIconModule, MatMenuModule, MatTooltipModule, DatePipe],
  templateUrl: './notification-bell.component.html',
  styleUrl: './notification-bell.component.css'
})
export class NotificationBellComponent implements OnInit, OnDestroy {
  readonly notifications = inject(NotificationsService);
  private readonly trigger = viewChild.required(MatMenuTrigger);

  ngOnInit(): void { this.notifications.start(); }

  ngOnDestroy(): void { this.notifications.stop(); }

  /** The panel keeps clicks inside it (so "Mark all as read" leaves it open): opening an item closes it explicitly. */
  openItem(n: AppNotification): void {
    this.trigger().closeMenu();
    this.notifications.open(n);
  }

  actor(n: AppNotification): string { return n.actorFullName || n.actorName || 'Someone'; }

  initial(n: AppNotification): string { return this.actor(n).charAt(0).toUpperCase(); }

  what(n: AppNotification): string { return n.kind === 'mention-comment' ? 'mentioned you in a comment' : 'mentioned you in a post'; }

  /** "Just now", "5 min ago", "3 hr ago", "2 days ago", then the date. */
  timeAgo(value: string): string {
    const d = new Date(value);
    const sec = Math.floor((Date.now() - d.getTime()) / 1000);
    if (isNaN(sec)) return '';
    if (sec < 60) return 'Just now';
    const min = Math.floor(sec / 60);
    if (min < 60) return `${min} min ago`;
    const hr = Math.floor(min / 60);
    if (hr < 24) return `${hr} hr ago`;
    const days = Math.floor(hr / 24);
    if (days < 7) return `${days} day${days === 1 ? '' : 's'} ago`;
    return d.toLocaleDateString(undefined, { month: 'short', day: 'numeric' });
  }

  /** Same colour per person as the Team Feed's avatars. */
  avatarColors(name: string): Record<string, string> {
    let hash = 0;
    for (let i = 0; i < name.length; i++) hash = (hash * 31 + name.charCodeAt(i)) % 360;
    return { background: `hsl(${hash} 80% 93%)`, color: `hsl(${hash} 60% 32%)` };
  }
}
