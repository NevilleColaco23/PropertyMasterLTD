import { ChangeDetectorRef, Component, Input, OnInit } from '@angular/core';
import { DatePipe } from '@angular/common';
import { Router } from '@angular/router';
import { MatIconModule } from '@angular/material/icon';
import { MatButtonModule } from '@angular/material/button';
import { MatTooltipModule } from '@angular/material/tooltip';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { ActivityService } from '../../services/activity.service';
import { ActivityWidgetDTO, getActivityColor, getActivityIcon } from '../../models/activity.models';

/** One day's rows in the log. */
export interface ActivityDay {
  label: string;
  items: ActivityWidgetDTO[];
}

/**
 * The signed-in user's own last 50 actions, newest first, grouped by day. Loads its own data from the activity API,
 * which only ever returns the caller's own activity.
 */
@Component({
  selector: 'app-activity-log-widget',
  standalone: true,
  imports: [DatePipe, MatIconModule, MatButtonModule, MatTooltipModule, MatProgressSpinnerModule],
  template: `
    <div class="al-widget">
      <header class="al-header">
        <span class="al-badge"><mat-icon>receipt_long</mat-icon></span>
        <div class="al-title">
          <span class="al-name">My activity log</span>
          <span class="al-sub">
            @if (loading && !count) { Loading... }
            @else if (!count) { No activity yet }
            @else { Your last {{ count }} {{ count === 1 ? 'action' : 'actions' }} }
          </span>
        </div>
        <button mat-icon-button class="al-refresh" matTooltip="Refresh" (click)="load()" [disabled]="loading">
          <mat-icon>refresh</mat-icon>
        </button>
      </header>

      <div class="al-body">
        @if (error) {
          <div class="al-empty">
            <mat-icon>error_outline</mat-icon>
            <p>Couldn't load your activity.</p>
            <button mat-stroked-button (click)="load()">Try again</button>
          </div>
        } @else if (loading && !count) {
          <div class="al-empty"><mat-spinner diameter="28"></mat-spinner></div>
        } @else if (!count) {
          <div class="al-empty">
            <mat-icon>history_toggle_off</mat-icon>
            <p>Nothing logged yet. Bookings, changes, exports and sign-ins will appear here.</p>
          </div>
        } @else {
          @for (day of days; track day.label) {
            <section class="al-day">
              <h3 class="al-day-label">{{ day.label }}</h3>
              <ul class="al-list">
                @for (a of day.items; track $index) {
                  <li class="al-row" [class.failed]="a.isSuccess === false" [class.linked]="!!bookingId(a)"
                      [attr.role]="bookingId(a) ? 'button' : null" [attr.tabindex]="bookingId(a) ? 0 : null"
                      [matTooltip]="bookingId(a) ? 'Open this booking' : ''" matTooltipPosition="above"
                      (click)="open(a)" (keydown.enter)="open(a)">
                    <span class="al-icon" [style.color]="color(a)" [style.background]="color(a) + '1a'">
                      <mat-icon>{{ icon(a) }}</mat-icon>
                    </span>
                    <div class="al-main">
                      <span class="al-message">{{ message(a) }}</span>
                      @if (a.isSuccess === false && a.errorMessage) {
                        <span class="al-reason"><mat-icon>info</mat-icon>{{ a.errorMessage }}</span>
                      }
                      @if (changeList(a).length) {
                        <ul class="al-changes">
                          @for (c of changeList(a); track $index) {
                            <li>
                              @if (c.field) { <span class="al-field">{{ c.field }}</span> }
                              @if (c.from !== null) {
                                <span class="al-old">{{ c.from }}</span>
                                <mat-icon class="al-arrow">arrow_forward</mat-icon>
                                <span class="al-new">{{ c.to }}</span>
                              } @else {
                                <span>{{ c.to }}</span>
                              }
                            </li>
                          }
                        </ul>
                      }
                      <span class="al-meta">
                        <span [matTooltip]="(a.timestamp | date:'EEEE d MMMM y, HH:mm:ss') ?? ''">{{ a.timestamp | date:'HH:mm' }}</span>
                        @if (a.module) { · {{ a.module }} }
                      </span>
                    </div>
                    @if (a.isSuccess === false) {
                      <span class="al-failed">Failed</span>
                    }
                    @if (bookingId(a)) {
                      <mat-icon class="al-go">chevron_right</mat-icon>
                    }
                  </li>
                }
              </ul>
            </section>
          }
        }
      </div>
    </div>
  `,
  styles: [`
    :host { display: block; height: 100%; width: 100%; }

    /* The dashboard wraps every widget in its own white card, so this stays flat and transparent. */
    .al-widget { height: 100%; display: flex; flex-direction: column; box-sizing: border-box; text-align: left; }

    .al-header { display: flex; align-items: center; gap: 12px; padding: 18px 20px 10px; }
    .al-badge {
      display: inline-flex; align-items: center; justify-content: center;
      width: 40px; height: 40px; border-radius: 10px; flex-shrink: 0;
      background: #e8f5e9;
    }
    .al-badge mat-icon { color: #2e7d32; font-size: 22px; width: 22px; height: 22px; }
    .al-title { flex: 1; min-width: 0; display: flex; flex-direction: column; }
    .al-name { font-size: 15px; font-weight: 700; color: #101828; line-height: 1.3; }
    .al-sub { font-size: 12px; font-weight: 500; color: #667085; margin-top: 2px; }
    .al-refresh { width: 32px; height: 32px; padding: 4px; color: #667085; opacity: 0.55; transition: opacity 0.15s ease; }
    .al-widget:hover .al-refresh { opacity: 1; }
    .al-refresh mat-icon { font-size: 18px; width: 18px; height: 18px; }

    .al-body { flex: 1; min-height: 0; overflow-y: auto; padding: 0 12px 12px; }

    .al-day + .al-day { margin-top: 8px; }
    .al-day-label {
      position: sticky; top: 0; z-index: 1; margin: 0; padding: 6px 8px;
      background: #fff; font-size: 11px; font-weight: 700; letter-spacing: 0.04em; text-transform: uppercase; color: #98a2b3;
    }
    .al-list { list-style: none; margin: 0; padding: 0; }
    .al-row {
      display: flex; align-items: flex-start; gap: 10px;
      padding: 8px; border-radius: 10px; border-top: 1px solid #f2f4f7;
    }
    .al-row:first-child { border-top: none; }
    .al-row:hover { background: #f9fafb; }
    .al-icon {
      display: inline-flex; align-items: center; justify-content: center;
      width: 30px; height: 30px; border-radius: 8px; flex-shrink: 0;
    }
    .al-icon mat-icon { font-size: 17px; width: 17px; height: 17px; }
    .al-main { flex: 1; min-width: 0; display: flex; flex-direction: column; }
    .al-message { font-size: 13px; font-weight: 500; color: #101828; line-height: 1.4; overflow-wrap: anywhere; }
    .al-row.linked { cursor: pointer; }
    .al-row.linked:focus-visible { background: #f9fafb; outline: none; }
    .al-go { color: #98a2b3; font-size: 20px; width: 20px; height: 20px; flex-shrink: 0; align-self: center; }

    /* What changed: one "Field  old → new" per line */
    .al-changes { list-style: none; margin: 4px 0 2px; padding: 6px 8px; border-radius: 8px; background: #f9fafb; border: 1px solid #f2f4f7; }
    .al-changes li { display: flex; flex-wrap: wrap; align-items: center; gap: 4px 6px; font-size: 12px; line-height: 1.5; color: #344054; }
    .al-field { font-weight: 600; color: #475467; }
    .al-field::after { content: ":"; }
    .al-old { color: #98a2b3; text-decoration: line-through; overflow-wrap: anywhere; }
    .al-new { color: #067647; font-weight: 600; overflow-wrap: anywhere; }
    .al-arrow { font-size: 13px; width: 13px; height: 13px; color: #98a2b3; }
    .al-meta { font-size: 12px; color: #667085; }
    .al-reason { display: flex; align-items: flex-start; gap: 4px; margin: 2px 0; font-size: 12px; line-height: 1.4; color: #b42318; overflow-wrap: anywhere; }
    .al-reason mat-icon { font-size: 14px; width: 14px; height: 14px; margin-top: 1px; flex-shrink: 0; }
    .al-failed {
      flex-shrink: 0; padding: 2px 10px; border-radius: 999px;
      font-size: 12px; font-weight: 600; color: #b42318; background: #fef3f2;
    }

    .al-empty {
      height: 100%; min-height: 120px; display: flex; flex-direction: column;
      align-items: center; justify-content: center; gap: 6px; text-align: center; color: #667085; padding: 0 16px;
    }
    .al-empty mat-icon { font-size: 32px; width: 32px; height: 32px; color: #98a2b3; }
    .al-empty p { margin: 0; font-size: 14px; }
  `]
})
export class ActivityLogWidgetComponent implements OnInit {
  /** How many of the user's latest actions the widget shows. */
  static readonly LIMIT = 50;

  @Input() settings: any = {};

  days: ActivityDay[] = [];
  count = 0;
  loading = false;
  error = false;

  /** Each row's changes, parsed once when the list loads rather than on every change detection. */
  private changes = new Map<ActivityWidgetDTO, ActivityChange[]>();

  constructor(private activityService: ActivityService, private router: Router, private cdr: ChangeDetectorRef) {}

  ngOnInit(): void {
    this.load();
  }

  load(): void {
    this.loading = true;
    this.error = false;
    this.activityService.getWidgetData(ActivityLogWidgetComponent.LIMIT).subscribe({
      next: items => {
        // The API already sorts newest first and caps the count; both are kept here in case that ever changes
        const latest = [...(items ?? [])]
          .sort((a, b) => new Date(b.timestamp).getTime() - new Date(a.timestamp).getTime())
          .slice(0, ActivityLogWidgetComponent.LIMIT);
        this.count = latest.length;
        this.changes = new Map(latest.map(a => [a, parseChanges(a.changes)]));
        this.days = groupByDay(latest, new Date());
        this.loading = false;
        this.cdr.detectChanges();
      },
      error: () => {
        this.error = true;
        this.loading = false;
        this.cdr.detectChanges();
      }
    });
  }

  message(a: ActivityWidgetDTO): string {
    return (a.displayMessage || a.action || 'Activity').trim();
  }

  changeList(a: ActivityWidgetDTO): ActivityChange[] {
    return this.changes.get(a) ?? [];
  }

  /** The booking a row is about, when it is about one (older records say "Bookings"). */
  bookingId(a: ActivityWidgetDTO): string | null {
    return a.entityRef && /^bookings?$/i.test(a.entityType ?? '') ? a.entityRef : null;
  }

  open(a: ActivityWidgetDTO): void {
    const id = this.bookingId(a);
    if (id) this.router.navigate(['/propertyLanding/bookingsReport/edit', id]);
  }

  icon(a: ActivityWidgetDTO): string {
    return a.isSuccess === false ? 'error_outline' : getActivityIcon(a.activityType ?? '');
  }

  color(a: ActivityWidgetDTO): string {
    return a.isSuccess === false ? '#d92d20' : getActivityColor(a.activityType ?? '');
  }
}

/** Splits rows (newest first) into days: "Today", "Yesterday", then e.g. "Tue 8 Dec", in the browser's time zone. */
export function groupByDay(items: ActivityWidgetDTO[], now: Date): ActivityDay[] {
  const dayKey = (d: Date) => `${d.getFullYear()}-${d.getMonth()}-${d.getDate()}`;
  const today = dayKey(now);
  const yesterday = dayKey(new Date(now.getFullYear(), now.getMonth(), now.getDate() - 1));
  const days: ActivityDay[] = [];
  let currentKey = '';

  for (const item of items) {
    const when = new Date(item.timestamp);
    const key = dayKey(when);
    if (key !== currentKey) {
      currentKey = key;
      const label = key === today ? 'Today'
        : key === yesterday ? 'Yesterday'
        : when.toLocaleDateString('en-GB', {
            weekday: 'short', day: 'numeric', month: 'short',
            ...(when.getFullYear() !== now.getFullYear() ? { year: 'numeric' } : {})
          });
      days.push({ label, items: [] });
    }
    days[days.length - 1].items.push(item);
  }
  return days;
}

/** One changed field: "Price", "(none)" → "3000". A note with no field (e.g. "early check-out") has only `to`. */
export interface ActivityChange {
  field: string | null;
  from: string | null;
  to: string;
}

/**
 * Splits the server's change text ("Price: (none) → 3000; Payment status: Pending → Paid; early check-out, stay
 * shortened") into one entry per change, so each can be shown on its own line.
 */
export function parseChanges(text: string | null | undefined): ActivityChange[] {
  if (!text?.trim() || text.trim() === 'no changes') return [];
  return text.split('; ').map(part => part.trim()).filter(Boolean).map(part => {
    const colon = part.indexOf(': ');
    const field = colon > 0 ? part.slice(0, colon) : null;
    const value = colon > 0 ? part.slice(colon + 2) : part;
    const arrow = value.indexOf(' → ');
    return arrow >= 0
      ? { field, from: value.slice(0, arrow), to: value.slice(arrow + 3) }
      : { field, from: null, to: value };
  });
}
