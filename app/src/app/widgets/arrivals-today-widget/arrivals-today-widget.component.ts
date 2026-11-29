import { ChangeDetectorRef, Component, Input, OnInit } from '@angular/core';
import { CommonModule, DatePipe } from '@angular/common';
import { Router } from '@angular/router';
import { MatDialog } from '@angular/material/dialog';
import { MatIconModule } from '@angular/material/icon';
import { MatButtonModule } from '@angular/material/button';
import { MatTooltipModule } from '@angular/material/tooltip';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { DashboardService } from '../../services/dashboard.service';
import { NotificationService } from '../../services/notification.service';
import { CheckInDialogComponent, CheckInDialogData } from '../../bookings/check-in-dialog/check-in-dialog.component';

interface ArrivalItem {
  bookingId: string;
  roomNumber: string;
  checkInDate: string;
  checkOutDate: string;
  guestName: string;
  nights: number;
  isConfirmed: boolean;
  /** 0 = due today, negative = should already have arrived */
  daysUntilCheckIn: number;
}

/**
 * Guests due to check in today, plus anyone who should already have arrived. A row opens the Check in form.
 * Loads its own data, like the needs-confirmation widget.
 */
@Component({
  selector: 'app-arrivals-today-widget',
  standalone: true,
  imports: [CommonModule, DatePipe, MatIconModule, MatButtonModule, MatTooltipModule, MatProgressSpinnerModule],
  template: `
    <div class="ar-widget">
      <header class="ar-header">
        <span class="ar-badge"><mat-icon>login</mat-icon></span>
        <div class="ar-title">
          <span class="ar-name">Arrivals today</span>
          <span class="ar-sub">
            @if (loading && !items.length) { Loading... }
            @else if (total === 0) { Nobody waiting to check in }
            @else { {{ total }} {{ total === 1 ? 'guest' : 'guests' }} to check in }
          </span>
        </div>
        <button mat-icon-button class="ar-refresh" matTooltip="Refresh" (click)="load()" [disabled]="loading">
          <mat-icon>refresh</mat-icon>
        </button>
      </header>

      <div class="ar-body">
        @if (error) {
          <div class="ar-empty">
            <mat-icon>error_outline</mat-icon>
            <p>Couldn't load arrivals.</p>
            <button mat-stroked-button (click)="load()">Try again</button>
          </div>
        } @else if (loading && !items.length) {
          <div class="ar-empty"><mat-spinner diameter="28"></mat-spinner></div>
        } @else if (!items.length) {
          <div class="ar-empty">
            <mat-icon class="ok">task_alt</mat-icon>
            <p>Everyone due today has checked in.</p>
          </div>
        } @else {
          <ul class="ar-list">
            @for (b of items; track b.bookingId) {
              <li class="ar-row" (click)="checkIn(b)" (keydown.enter)="checkIn(b)" tabindex="0" role="button">
                <div class="ar-main">
                  <span class="ar-guest">{{ b.guestName || 'Guest' }}</span>
                  <span class="ar-meta">
                    Room {{ b.roomNumber }} · until {{ b.checkOutDate | date:'d MMM':'UTC' }}
                    ({{ b.nights }} {{ b.nights === 1 ? 'night' : 'nights' }})
                    @if (!b.isConfirmed) { · <span class="ar-unconfirmed">unconfirmed</span> }
                  </span>
                </div>
                <span class="ar-when" [class.overdue]="b.daysUntilCheckIn < 0">{{ whenLabel(b) }}</span>
                <mat-icon class="ar-go">chevron_right</mat-icon>
              </li>
            }
          </ul>
        }
      </div>
    </div>
  `,
  styles: [`
    :host { display: block; height: 100%; width: 100%; }
    .ar-widget { height: 100%; display: flex; flex-direction: column; box-sizing: border-box; }

    .ar-header { display: flex; align-items: center; gap: 12px; padding: 18px 20px 10px; }
    .ar-badge {
      display: inline-flex; align-items: center; justify-content: center;
      width: 40px; height: 40px; border-radius: 10px; flex-shrink: 0; background: #dbeafe;
    }
    .ar-badge mat-icon { color: #2563eb; font-size: 22px; width: 22px; height: 22px; }
    .ar-title { flex: 1; min-width: 0; display: flex; flex-direction: column; }
    .ar-name { font-size: 15px; font-weight: 700; color: #101828; line-height: 1.3; }
    .ar-sub { font-size: 12px; font-weight: 500; color: #667085; margin-top: 2px; }
    .ar-refresh { width: 32px; height: 32px; padding: 4px; color: #667085; opacity: .55; transition: opacity .15s ease; }
    .ar-widget:hover .ar-refresh { opacity: 1; }
    .ar-refresh mat-icon { font-size: 18px; width: 18px; height: 18px; }

    .ar-body { flex: 1; min-height: 0; overflow-y: auto; padding: 0 12px 12px; }
    .ar-list { list-style: none; margin: 0; padding: 0; }
    .ar-row {
      display: flex; align-items: center; gap: 10px; padding: 10px 8px; border-radius: 10px;
      cursor: pointer; border-top: 1px solid #f2f4f7;
    }
    .ar-row:first-child { border-top: none; }
    .ar-row:hover, .ar-row:focus-visible { background: #f9fafb; outline: none; }
    .ar-main { flex: 1; min-width: 0; display: flex; flex-direction: column; }
    .ar-guest { font-size: 14px; font-weight: 600; color: #101828; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
    .ar-meta { font-size: 12px; color: #667085; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
    .ar-unconfirmed { color: #7e22ce; font-weight: 600; }
    .ar-when { flex-shrink: 0; padding: 2px 10px; border-radius: 999px; font-size: 12px; font-weight: 600; color: #1e40af; background: #dbeafe; }
    .ar-when.overdue { color: #b42318; background: #fef3f2; }
    .ar-go { color: #98a2b3; font-size: 20px; width: 20px; height: 20px; flex-shrink: 0; }

    .ar-empty {
      height: 100%; min-height: 120px; display: flex; flex-direction: column;
      align-items: center; justify-content: center; gap: 6px; text-align: center; color: #667085;
    }
    .ar-empty mat-icon { font-size: 32px; width: 32px; height: 32px; color: #98a2b3; }
    .ar-empty mat-icon.ok { color: #12b76a; }
    .ar-empty p { margin: 0; font-size: 14px; }
  `]
})
export class ArrivalsTodayWidgetComponent implements OnInit {
  @Input() settings: any = {};

  items: ArrivalItem[] = [];
  total = 0;
  loading = false;
  error = false;

  constructor(
    private dashboardService: DashboardService,
    private dialog: MatDialog,
    private notifications: NotificationService,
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

    this.dashboardService.getWidgetData<ArrivalItem>('arrivals-today', limit, this.selectedPropertyIds()).subscribe({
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

  checkIn(b: ArrivalItem): void {
    this.dialog.open(CheckInDialogComponent, {
      width: '720px',
      maxWidth: '96vw',
      data: { bookingId: b.bookingId } as CheckInDialogData
    }).afterClosed().subscribe(res => {
      if (res?.checkedIn) {
        this.notifications.success(`${b.guestName || 'Guest'} checked in`);
        this.load();
      }
    });
  }

  whenLabel(b: ArrivalItem): string {
    const d = b.daysUntilCheckIn;
    return d < 0 ? `Overdue ${-d}d` : 'Today';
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
