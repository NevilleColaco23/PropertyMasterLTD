import { ChangeDetectorRef, Component, Input, OnInit } from '@angular/core';
import { CommonModule, DatePipe } from '@angular/common';
import { Router } from '@angular/router';
import { MatIconModule } from '@angular/material/icon';
import { MatButtonModule } from '@angular/material/button';
import { MatTooltipModule } from '@angular/material/tooltip';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { DashboardService } from '../../services/dashboard.service';
import { UnconfirmedBookingItem } from '../../models/dashboard.models';

/**
 * Bookings saved without being confirmed (quick bookings from the Room Planner) that staff still need to
 * complete. Soonest check-in first; overdue ones are flagged. Loads its own data, like the activity stream.
 */
@Component({
  selector: 'app-needs-confirmation-widget',
  standalone: true,
  imports: [CommonModule, DatePipe, MatIconModule, MatButtonModule, MatTooltipModule, MatProgressSpinnerModule],
  template: `
    <div class="nc-widget">
      <header class="nc-header">
        <span class="nc-badge"><mat-icon>pending_actions</mat-icon></span>
        <div class="nc-title">
          <span class="nc-name">Needs confirmation</span>
          <span class="nc-sub">
            @if (loading && !items.length) { Loading... }
            @else if (total === 0) { Nothing waiting }
            @else { {{ total }} unconfirmed {{ total === 1 ? 'booking' : 'bookings' }} }
          </span>
        </div>
        <button mat-icon-button class="nc-refresh" matTooltip="Refresh" (click)="load()" [disabled]="loading">
          <mat-icon>refresh</mat-icon>
        </button>
      </header>

      <div class="nc-body">
        @if (error) {
          <div class="nc-empty">
            <mat-icon>error_outline</mat-icon>
            <p>Couldn't load bookings.</p>
            <button mat-stroked-button (click)="load()">Try again</button>
          </div>
        } @else if (loading && !items.length) {
          <div class="nc-empty"><mat-spinner diameter="28"></mat-spinner></div>
        } @else if (!items.length) {
          <div class="nc-empty">
            <mat-icon class="ok">task_alt</mat-icon>
            <p>All caught up. Every booking is confirmed.</p>
          </div>
        } @else {
          <ul class="nc-list">
            @for (b of items; track b.bookingId) {
              <li class="nc-row" (click)="open(b)" (keydown.enter)="open(b)" tabindex="0" role="button">
                <div class="nc-main">
                  <span class="nc-guest">{{ b.guestName || 'Guest' }}</span>
                  <span class="nc-meta">
                    Room {{ b.roomNumber }} · {{ b.checkInDate | date:'d MMM':'UTC' }} – {{ b.checkOutDate | date:'d MMM':'UTC' }}
                    ({{ b.nights }} {{ b.nights === 1 ? 'night' : 'nights' }})
                  </span>
                </div>
                <span class="nc-when" [class.overdue]="b.daysUntilCheckIn < 0" [class.soon]="b.daysUntilCheckIn >= 0 && b.daysUntilCheckIn <= 1">
                  {{ whenLabel(b) }}
                </span>
                <mat-icon class="nc-go">chevron_right</mat-icon>
              </li>
            }
          </ul>
          <button type="button" class="nc-viewall" (click)="viewAll()">
            {{ total > items.length ? 'View all ' + total : 'View in report' }}
            <mat-icon>arrow_forward</mat-icon>
          </button>
        }
      </div>
    </div>
  `,
  styles: [`
    :host { display: block; height: 100%; width: 100%; }

    /* The dashboard wraps every widget in its own white card, so this stays flat and transparent. */
    .nc-widget { height: 100%; display: flex; flex-direction: column; box-sizing: border-box; }

    .nc-header { display: flex; align-items: center; gap: 12px; padding: 18px 20px 10px; }
    .nc-badge {
      display: inline-flex; align-items: center; justify-content: center;
      width: 40px; height: 40px; border-radius: 10px; flex-shrink: 0;
      background: #fffaeb;
    }
    .nc-badge mat-icon { color: #f79009; font-size: 22px; width: 22px; height: 22px; }
    .nc-title { flex: 1; min-width: 0; display: flex; flex-direction: column; }
    .nc-name { font-size: 15px; font-weight: 700; color: #101828; line-height: 1.3; }
    .nc-sub { font-size: 12px; font-weight: 500; color: #667085; margin-top: 2px; }
    .nc-refresh { width: 32px; height: 32px; padding: 4px; color: #667085; opacity: 0.55; transition: opacity 0.15s ease; }
    .nc-widget:hover .nc-refresh { opacity: 1; }
    .nc-refresh mat-icon { font-size: 18px; width: 18px; height: 18px; }

    .nc-body { flex: 1; min-height: 0; overflow-y: auto; padding: 0 12px 12px; }

    .nc-list { list-style: none; margin: 0; padding: 0; }
    .nc-row {
      display: flex; align-items: center; gap: 10px;
      padding: 10px 8px; border-radius: 10px; cursor: pointer;
      border-top: 1px solid #f2f4f7;
    }
    .nc-row:first-child { border-top: none; }
    .nc-row:hover, .nc-row:focus-visible { background: #f9fafb; outline: none; }
    .nc-main { flex: 1; min-width: 0; display: flex; flex-direction: column; }
    .nc-guest { font-size: 14px; font-weight: 600; color: #101828; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
    .nc-meta { font-size: 12px; color: #667085; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }

    .nc-when {
      flex-shrink: 0; padding: 2px 10px; border-radius: 999px;
      font-size: 12px; font-weight: 600; color: #475467; background: #f2f4f7;
    }
    .nc-when.soon { color: #93370d; background: #fffaeb; }
    .nc-when.overdue { color: #b42318; background: #fef3f2; }
    .nc-go { color: #98a2b3; font-size: 20px; width: 20px; height: 20px; flex-shrink: 0; }

    .nc-viewall {
      display: inline-flex; align-items: center; gap: 4px; margin: 6px 8px 0; padding: 4px 0;
      border: none; background: none; cursor: pointer; font: inherit; font-size: 13px; font-weight: 600; color: #1d4ed8;
    }
    .nc-viewall:hover { text-decoration: underline; }
    .nc-viewall mat-icon { font-size: 16px; width: 16px; height: 16px; }

    .nc-empty {
      height: 100%; min-height: 120px; display: flex; flex-direction: column;
      align-items: center; justify-content: center; gap: 6px; text-align: center; color: #667085;
    }
    .nc-empty mat-icon { font-size: 32px; width: 32px; height: 32px; color: #98a2b3; }
    .nc-empty mat-icon.ok { color: #12b76a; }
    .nc-empty p { margin: 0; font-size: 14px; }
  `]
})
export class NeedsConfirmationWidgetComponent implements OnInit {
  @Input() settings: any = {};

  items: UnconfirmedBookingItem[] = [];
  total = 0;
  loading = false;
  error = false;

  constructor(
    private dashboardService: DashboardService,
    private router: Router,
    private cdr: ChangeDetectorRef
  ) {}

  ngOnInit(): void {
    this.load();
  }

  load(): void {
    this.loading = true;
    this.error = false;
    const limit = Number(this.settings?.limit) || 8;

    this.dashboardService.getWidgetData<UnconfirmedBookingItem>('needs-confirmation', limit, this.selectedPropertyIds()).subscribe({
      next: res => {
        this.items = res?.items ?? [];
        this.total = res?.total ?? 0;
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

  viewAll(): void {
    this.router.navigate(['/propertyLanding/bookingsReport'], { queryParams: { confirmation: 'unconfirmed' } });
  }

  open(b: UnconfirmedBookingItem): void {
    this.router.navigate(['/propertyLanding/bookingsReport/edit', b.bookingId]);
  }

  whenLabel(b: UnconfirmedBookingItem): string {
    const d = b.daysUntilCheckIn;
    if (d < 0) return `Overdue ${-d}d`;
    if (d === 0) return 'Today';
    if (d === 1) return 'Tomorrow';
    return `In ${d} days`;
  }

  private selectedPropertyIds(): number[] {
    try {
      const stored = localStorage.getItem('selectedPropertyIds');
      return stored ? (JSON.parse(stored) as number[]) : [];
    } catch {
      return [];
    }
  }
}
