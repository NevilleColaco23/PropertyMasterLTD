import { ChangeDetectorRef, Component, Input, OnInit } from '@angular/core';
import { CommonModule, DatePipe } from '@angular/common';
import { MatDialog } from '@angular/material/dialog';
import { MatIconModule } from '@angular/material/icon';
import { MatButtonModule } from '@angular/material/button';
import { MatTooltipModule } from '@angular/material/tooltip';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { DashboardService } from '../../services/dashboard.service';
import { NotificationService } from '../../services/notification.service';
import { CheckOutDialogComponent, CheckOutDialogData } from '../../bookings/check-out-dialog/check-out-dialog.component';

interface DepartureItem {
  bookingId: string;
  roomNumber: string;
  checkInDate: string;
  checkOutDate: string;
  guestName: string;
  nights: number;
  /** 0 = leaves today, negative = should already have left */
  daysUntilCheckOut: number;
}

/**
 * Guests in the house who are due to leave today, plus anyone still in after their check-out date.
 * A row opens the Check out form. Loads its own data, like the arrivals widget.
 */
@Component({
  selector: 'app-departures-today-widget',
  standalone: true,
  imports: [CommonModule, DatePipe, MatIconModule, MatButtonModule, MatTooltipModule, MatProgressSpinnerModule],
  template: `
    <div class="dp-widget">
      <header class="dp-header">
        <span class="dp-badge"><mat-icon>logout</mat-icon></span>
        <div class="dp-title">
          <span class="dp-name">Departures today</span>
          <span class="dp-sub">
            @if (loading && !items.length) { Loading... }
            @else if (total === 0) { Nobody waiting to check out }
            @else { {{ total }} {{ total === 1 ? 'guest' : 'guests' }} to check out }
          </span>
        </div>
        <button mat-icon-button class="dp-refresh" matTooltip="Refresh" (click)="load()" [disabled]="loading">
          <mat-icon>refresh</mat-icon>
        </button>
      </header>

      <div class="dp-body">
        @if (error) {
          <div class="dp-empty">
            <mat-icon>error_outline</mat-icon>
            <p>Couldn't load departures.</p>
            <button mat-stroked-button (click)="load()">Try again</button>
          </div>
        } @else if (loading && !items.length) {
          <div class="dp-empty"><mat-spinner diameter="28"></mat-spinner></div>
        } @else if (!items.length) {
          <div class="dp-empty">
            <mat-icon class="ok">task_alt</mat-icon>
            <p>Everyone due to leave has checked out.</p>
          </div>
        } @else {
          <ul class="dp-list">
            @for (b of items; track b.bookingId) {
              <li class="dp-row" (click)="checkOut(b)" (keydown.enter)="checkOut(b)" tabindex="0" role="button">
                <div class="dp-main">
                  <span class="dp-guest">{{ b.guestName || 'Guest' }}</span>
                  <span class="dp-meta">
                    Room {{ b.roomNumber }} · arrived {{ b.checkInDate | date:'d MMM':'UTC' }}
                    ({{ b.nights }} {{ b.nights === 1 ? 'night' : 'nights' }})
                  </span>
                </div>
                <span class="dp-when" [class.overdue]="b.daysUntilCheckOut < 0">{{ whenLabel(b) }}</span>
                <mat-icon class="dp-go">chevron_right</mat-icon>
              </li>
            }
          </ul>
        }
      </div>
    </div>
  `,
  styles: [`
    :host { display: block; height: 100%; width: 100%; }
    .dp-widget { height: 100%; display: flex; flex-direction: column; box-sizing: border-box; }

    .dp-header { display: flex; align-items: center; gap: 12px; padding: 18px 20px 10px; }
    .dp-badge {
      display: inline-flex; align-items: center; justify-content: center;
      width: 40px; height: 40px; border-radius: 10px; flex-shrink: 0; background: #fef3c7;
    }
    .dp-badge mat-icon { color: #d97706; font-size: 22px; width: 22px; height: 22px; }
    .dp-title { flex: 1; min-width: 0; display: flex; flex-direction: column; }
    .dp-name { font-size: 15px; font-weight: 700; color: #101828; line-height: 1.3; }
    .dp-sub { font-size: 12px; font-weight: 500; color: #667085; margin-top: 2px; }
    .dp-refresh { width: 32px; height: 32px; padding: 4px; color: #667085; opacity: .55; transition: opacity .15s ease; }
    .dp-widget:hover .dp-refresh { opacity: 1; }
    .dp-refresh mat-icon { font-size: 18px; width: 18px; height: 18px; }

    .dp-body { flex: 1; min-height: 0; overflow-y: auto; padding: 0 12px 12px; }
    .dp-list { list-style: none; margin: 0; padding: 0; }
    .dp-row {
      display: flex; align-items: center; gap: 10px; padding: 10px 8px; border-radius: 10px;
      cursor: pointer; border-top: 1px solid #f2f4f7;
    }
    .dp-row:first-child { border-top: none; }
    .dp-row:hover, .dp-row:focus-visible { background: #f9fafb; outline: none; }
    .dp-main { flex: 1; min-width: 0; display: flex; flex-direction: column; }
    .dp-guest { font-size: 14px; font-weight: 600; color: #101828; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
    .dp-meta { font-size: 12px; color: #667085; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
    .dp-when { flex-shrink: 0; padding: 2px 10px; border-radius: 999px; font-size: 12px; font-weight: 600; color: #92400e; background: #fef3c7; }
    .dp-when.overdue { color: #b42318; background: #fef3f2; }
    .dp-go { color: #98a2b3; font-size: 20px; width: 20px; height: 20px; flex-shrink: 0; }

    .dp-empty {
      height: 100%; min-height: 120px; display: flex; flex-direction: column;
      align-items: center; justify-content: center; gap: 6px; text-align: center; color: #667085;
    }
    .dp-empty mat-icon { font-size: 32px; width: 32px; height: 32px; color: #98a2b3; }
    .dp-empty mat-icon.ok { color: #12b76a; }
    .dp-empty p { margin: 0; font-size: 14px; }
  `]
})
export class DeparturesTodayWidgetComponent implements OnInit {
  @Input() settings: any = {};

  items: DepartureItem[] = [];
  total = 0;
  loading = false;
  error = false;

  constructor(
    private dashboardService: DashboardService,
    private dialog: MatDialog,
    private notifications: NotificationService,
    private cdr: ChangeDetectorRef
  ) {}

  ngOnInit(): void {
    this.load();
  }

  load(): void {
    this.loading = true;
    this.error = false;
    const limit = Number(this.settings?.limit) || 8;

    this.dashboardService.getWidgetData<DepartureItem>('departures-today', limit, this.selectedPropertyIds()).subscribe({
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

  checkOut(b: DepartureItem): void {
    this.dialog.open(CheckOutDialogComponent, {
      width: '640px',
      maxWidth: '96vw',
      data: { bookingId: b.bookingId } as CheckOutDialogData
    }).afterClosed().subscribe(res => {
      if (res?.checkedOut) {
        this.notifications.success(`${b.guestName || 'Guest'} checked out`);
        this.load();
      }
    });
  }

  whenLabel(b: DepartureItem): string {
    const d = b.daysUntilCheckOut;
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
