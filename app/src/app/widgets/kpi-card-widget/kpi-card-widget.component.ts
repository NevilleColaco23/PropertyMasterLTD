import { Component, Input, OnInit, Output, EventEmitter } from '@angular/core';
import { CommonModule } from '@angular/common';
import { MatCardModule } from '@angular/material/card';
import { MatIconModule } from '@angular/material/icon';
import { MatButtonModule } from '@angular/material/button';
import { MatTooltipModule } from '@angular/material/tooltip';

export interface KpiCardData {
  title: string;
  value: number | string;
  icon: string;
  color?: string;
  showTrend?: boolean;
  trendValue?: number;
  trendDirection?: 'up' | 'down';
}

@Component({
  selector: 'app-kpi-card-widget',
  standalone: true,
  imports: [CommonModule, MatCardModule, MatIconModule, MatButtonModule, MatTooltipModule],
  template: `
    <mat-card class="kpi-card">
      <mat-card-content>
        <div class="kpi-header">
          <span class="kpi-icon-badge" [style.background]="(data.color || '#1976d2') + '1a'">
            <mat-icon [style.color]="data.color || '#1976d2'">{{ data.icon }}</mat-icon>
          </span>
          <span class="kpi-title">{{ data.title }}</span>
          <span class="kpi-actions">
            <button mat-icon-button (click)="onRefresh()" class="kpi-action" matTooltip="Refresh">
              <mat-icon>refresh</mat-icon>
            </button>
            <button mat-icon-button (click)="onMoreDetails()" class="kpi-action" matTooltip="More Details">
              <mat-icon>open_in_new</mat-icon>
            </button>
          </span>
        </div>

        <div class="kpi-body">
          <div class="kpi-value">{{ data.value }}</div>
          @if (data.showTrend && data.trendValue !== undefined) {
            <span class="kpi-trend"
                  [class.trend-up]="data.trendDirection === 'up'"
                  [class.trend-down]="data.trendDirection === 'down'">
              <mat-icon>{{ data.trendDirection === 'up' ? 'trending_up' : 'trending_down' }}</mat-icon>
              {{ data.trendValue }}%
            </span>
          }
        </div>
      </mat-card-content>
    </mat-card>
  `,
  styles: [`
    :host {
      display: block;
      height: 100%;
      width: 100%;
    }

    /* The dashboard wraps every widget in its own white card, so this one stays flat and transparent. */
    .kpi-card {
      height: 100%;
      background: transparent;
      border-radius: 0;
      box-shadow: none !important;
    }

    /* Header and value stacked and centred, so tall cards don't leave a big empty gap between them. */
    mat-card-content {
      padding: 18px 20px !important;
      display: flex;
      flex-direction: column;
      justify-content: center;
      gap: 18px;
      height: 100%;
      box-sizing: border-box;
    }

    .kpi-header {
      display: flex;
      align-items: center;
      gap: 12px;
    }

    .kpi-icon-badge {
      display: inline-flex;
      align-items: center;
      justify-content: center;
      width: 40px;
      height: 40px;
      border-radius: 10px;
      flex-shrink: 0;
    }

    .kpi-icon-badge mat-icon {
      font-size: 22px;
      width: 22px;
      height: 22px;
    }

    .kpi-title {
      flex: 1;
      min-width: 0;
      font-size: 12px;
      font-weight: 600;
      color: #667085;
      text-transform: uppercase;
      letter-spacing: 0.6px;
      overflow: hidden;
      text-overflow: ellipsis;
      white-space: nowrap;
    }

    .kpi-actions {
      display: inline-flex;
      opacity: 0.55;
      transition: opacity 0.15s ease;
    }

    .kpi-card:hover .kpi-actions,
    .kpi-actions:focus-within {
      opacity: 1;
    }

    .kpi-action {
      width: 32px;
      height: 32px;
      padding: 4px;
    }

    .kpi-action mat-icon {
      font-size: 18px;
      width: 18px;
      height: 18px;
      color: #667085;
    }

    .kpi-action:hover mat-icon {
      color: #101828;
    }

    .kpi-body {
      display: flex;
      align-items: flex-end;
      justify-content: space-between;
      gap: 12px;
    }

    .kpi-value {
      font-size: 34px;
      font-weight: 700;
      color: #101828;
      line-height: 1.05;
      letter-spacing: -0.5px;
    }

    .kpi-trend {
      display: inline-flex;
      align-items: center;
      gap: 4px;
      padding: 3px 10px 3px 6px;
      border-radius: 999px;
      font-size: 13px;
      font-weight: 600;
      margin-bottom: 4px;
    }

    .kpi-trend mat-icon {
      font-size: 16px;
      width: 16px;
      height: 16px;
    }

    .trend-up {
      color: #067647;
      background: #ecfdf3;
    }

    .trend-down {
      color: #b42318;
      background: #fef3f2;
    }
  `]
})
export class KpiCardWidgetComponent implements OnInit {
  @Input() data!: KpiCardData;
  @Input() settings: any = {};
  @Output() refresh = new EventEmitter<{ timestamp: Date }>();
  @Output() moreDetails = new EventEmitter<void>();

  ngOnInit(): void {
    console.log('🎯 KPI Widget initialized with data:', this.data);
    // Merge settings with data
    if (this.settings) {
      this.data = {
        title: this.settings.title || this.data?.title || 'KPI',
        value: this.data?.value || 0,
        icon: this.settings.icon || this.data?.icon || 'analytics',
        color: this.settings.color || this.data?.color || '#1976d2',
        showTrend: this.settings.showTrend || this.data?.showTrend || false,
        trendValue: this.data?.trendValue,
        trendDirection: this.data?.trendDirection
      };
      console.log('🎯 KPI Widget after settings merge:', this.data);
    }
  }

  onRefresh(): void {
    console.log('🔄 KPI Widget Refresh clicked!');
    this.refresh.emit({ timestamp: new Date() });
  }

  onMoreDetails(): void {
    console.log('📋 KPI Widget More Details clicked!');
    this.moreDetails.emit();
  }
}
