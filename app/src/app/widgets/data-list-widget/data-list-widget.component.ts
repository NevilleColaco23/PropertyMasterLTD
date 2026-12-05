import { ChangeDetectorRef, Component, Input, OnInit } from '@angular/core';
import { CommonModule, formatDate, formatNumber } from '@angular/common';
import { Router } from '@angular/router';
import { MatIconModule } from '@angular/material/icon';
import { MatButtonModule } from '@angular/material/button';
import { MatTooltipModule } from '@angular/material/tooltip';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { DashboardService } from '../../services/dashboard.service';
import { DataListDisplay } from '../../models/dashboard.models';

type Row = Record<string, any>;

/**
 * A list widget drawn entirely from its widget-library entry: the DataSource picks the rows and the Display block says
 * how to show them (see scripts/mongo/seed/Seed-WidgetLibrary.js). A new list widget therefore needs only a seed entry
 * with WidgetType "data-list", not a new component.
 */
@Component({
  selector: 'app-data-list-widget',
  standalone: true,
  imports: [CommonModule, MatIconModule, MatButtonModule, MatTooltipModule, MatProgressSpinnerModule],
  template: `
    <div class="dl">
      <header class="dl-header">
        <span class="dl-badge" [style.color]="color" [style.background]="tint"><mat-icon>{{ icon || 'list' }}</mat-icon></span>
        <div class="dl-title">
          <span class="dl-name">{{ name || 'Widget' }}</span>
          <span class="dl-sub">{{ subtitle() }}</span>
        </div>
        @if (display?.link; as link) {
          <button mat-icon-button class="dl-icon-btn" [matTooltip]="link.label" (click)="openLink()" [attr.aria-label]="link.label">
            <mat-icon>open_in_new</mat-icon>
          </button>
        }
        <button mat-icon-button class="dl-icon-btn" matTooltip="Refresh" (click)="load()" [disabled]="loading" aria-label="Refresh">
          <mat-icon>refresh</mat-icon>
        </button>
      </header>

      <div class="dl-body">
        @if (error) {
          <div class="dl-empty">
            <mat-icon>error_outline</mat-icon>
            <p>Couldn't load this widget.</p>
            <button mat-stroked-button (click)="load()">Try again</button>
          </div>
        } @else if (loading && !items.length) {
          <div class="dl-empty"><mat-spinner diameter="28"></mat-spinner></div>
        } @else if (!items.length) {
          <div class="dl-empty">
            <mat-icon class="ok">{{ display?.emptyIcon || 'task_alt' }}</mat-icon>
            <p>{{ display?.empty || 'Nothing to show.' }}</p>
          </div>
        } @else {
          <ul class="dl-list">
            @for (row of items; track $index) {
              @let route = rowRoute(row);
              <li class="dl-row" [class.clickable]="!!route" [attr.tabindex]="route ? 0 : null" [attr.role]="route ? 'button' : null"
                  (click)="open(route)" (keydown.enter)="open(route)">
                <div class="dl-main">
                  <span class="dl-row-title">{{ fill(display?.title || '', row) || '—' }}</span>
                  @for (line of display?.lines ?? []; track $index) {
                    @let text = joinLine(line, row);
                    @if (text) { <span class="dl-meta" [matTooltip]="text" matTooltipShowDelay="700">{{ text }}</span> }
                  }
                </div>
                @let b = badge(row);
                @if (b) { <span class="dl-when" [class.overdue]="b.alert" [style.color]="b.alert ? null : color" [style.background]="b.alert ? null : tint">{{ b.text }}</span> }
                @if (route) { <mat-icon class="dl-go">chevron_right</mat-icon> }
              </li>
            }
          </ul>
          @if (total > items.length) {
            <p class="dl-more">Showing {{ items.length }} of {{ total }}.</p>
          }
        }
      </div>
    </div>
  `,
  styles: [`
    :host { display: block; height: 100%; width: 100%; }
    .dl { height: 100%; display: flex; flex-direction: column; box-sizing: border-box; color: #101828; }
    .dl-header { display: flex; align-items: center; gap: 10px; padding: 18px 16px 10px 20px; }
    .dl-badge { display: inline-flex; align-items: center; justify-content: center; width: 40px; height: 40px; border-radius: 10px; flex-shrink: 0; }
    .dl-badge mat-icon { font-size: 22px; width: 22px; height: 22px; }
    .dl-title { flex: 1; min-width: 0; display: flex; flex-direction: column; }
    .dl-name { font-size: 15px; font-weight: 700; line-height: 1.3; }
    .dl-sub { font-size: 12px; font-weight: 500; color: #667085; margin-top: 2px; }
    .dl-icon-btn { width: 32px; height: 32px; padding: 4px; color: #667085; opacity: .55; transition: opacity .15s ease; }
    .dl:hover .dl-icon-btn { opacity: 1; }
    .dl-icon-btn mat-icon { font-size: 18px; width: 18px; height: 18px; }

    .dl-body { flex: 1; min-height: 0; overflow-y: auto; padding: 0 12px 12px; }
    .dl-list { list-style: none; margin: 0; padding: 0; }
    .dl-row { display: flex; align-items: center; gap: 10px; padding: 10px 8px; border-radius: 10px; border-top: 1px solid #f2f4f7; }
    .dl-row:first-child { border-top: none; }
    .dl-row.clickable { cursor: pointer; }
    .dl-row.clickable:hover, .dl-row.clickable:focus-visible { background: #f9fafb; outline: none; }
    .dl-main { flex: 1; min-width: 0; display: flex; flex-direction: column; }
    .dl-row-title { font-size: 14px; font-weight: 600; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
    .dl-meta { font-size: 12px; color: #667085; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
    .dl-when { flex-shrink: 0; padding: 2px 10px; border-radius: 999px; font-size: 12px; font-weight: 600; }
    .dl-when.overdue { color: #b42318; background: #fef3f2; }
    .dl-go { color: #98a2b3; font-size: 20px; width: 20px; height: 20px; flex-shrink: 0; }
    .dl-more { margin: 8px 8px 0; font-size: 12px; color: #98a2b3; }

    .dl-empty { height: 100%; min-height: 120px; display: flex; flex-direction: column; align-items: center; justify-content: center;
                gap: 6px; text-align: center; color: #667085; }
    .dl-empty mat-icon { font-size: 32px; width: 32px; height: 32px; color: #98a2b3; }
    .dl-empty mat-icon.ok { color: #12b76a; }
    .dl-empty p { margin: 0; font-size: 14px; }
  `]
})
export class DataListWidgetComponent implements OnInit {
  @Input({ required: true }) widgetId!: string;
  @Input() settings: any = {};

  items: Row[] = [];
  total = 0;
  name = '';
  icon = '';
  display: DataListDisplay | null = null;
  loading = false;
  error = false;

  constructor(private dashboardService: DashboardService, private router: Router, private cdr: ChangeDetectorRef) {}

  get color(): string { return this.display?.color || '#2563eb'; }
  get tint(): string { return `color-mix(in srgb, ${this.color} 14%, white)`; }

  ngOnInit(): void {
    this.load();
  }

  load(): void {
    this.loading = true;
    this.error = false;
    const limit = Number(this.settings?.limit) || 8;
    this.dashboardService.getWidgetData<Row>(this.widgetId, limit, this.selectedPropertyIds()).subscribe({
      next: res => {
        this.items = res?.items ?? [];
        this.total = res?.total ?? 0;
        this.name = res?.name ?? '';
        this.icon = res?.icon ?? '';
        this.display = res?.display ?? null;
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

  subtitle(): string {
    if (this.loading && !this.items.length) return 'Loading...';
    const s = this.display?.summary;
    if (!s) return this.total ? `${this.total}` : '';
    return `${this.total} ${this.total === 1 ? s.one : s.many}`;
  }

  /** "Room {roomNumber}" with the row's values; '' when a field it uses is empty (so the part is left out). */
  fill(template: string, row: Row): string {
    let missing = false;
    const text = template.replace(/\{(\w+)(?:\|(\w+))?\}/g, (_, field: string, format?: string) => {
      const value = this.format(row[field], format);
      if (value === '') missing = true;
      return value;
    });
    return missing ? '' : text.trim();
  }

  joinLine(parts: string[], row: Row): string {
    return parts.map(p => this.fill(p, row)).filter(Boolean).join(' · ');
  }

  badge(row: Row): { text: string; alert: boolean } | null {
    const b = this.display?.badge;
    if (!b) return null;
    const value = row[b.field];
    if (value === null || value === undefined || value === '') return null;
    if (b.kind === 'text') return { text: String(value), alert: false };

    const days = this.daysFromToday(value);
    if (days === null) return null;
    if (b.kind === 'since') return { text: days === 0 ? 'Today' : `${-days}d ago`, alert: false };
    if (days === 0) return { text: 'Today', alert: false };
    return days > 0 ? { text: days === 1 ? 'Tomorrow' : `In ${days}d`, alert: false } : { text: `Overdue ${-days}d`, alert: true };
  }

  rowRoute(row: Row): string {
    return this.display?.rowRoute ? this.fill(this.display.rowRoute, row) : '';
  }

  open(route: string): void {
    if (route) this.router.navigateByUrl(route);
  }

  openLink(): void {
    const link = this.display?.link;
    if (link) this.router.navigate([link.route], { queryParams: link.queryParams ?? {} });
  }

  private format(value: any, format?: string): string {
    if (value === null || value === undefined) return '';
    try {
      switch (format) {
        case 'date': return formatDate(value, 'd MMM', 'en-US', 'UTC');
        case 'datetime': return formatDate(value, 'd MMM, HH:mm', 'en-US');
        case 'money': return formatNumber(Number(value), 'en-US', '1.2-2');
        case 'number': return formatNumber(Number(value), 'en-US', '1.0-2');
        case 'list': return Array.isArray(value) ? value.filter(v => v !== null && v !== '').join(', ') : String(value);
        default: return Array.isArray(value) ? value.join(', ') : String(value);
      }
    } catch {
      return String(value);
    }
  }

  /** Whole days from today (UTC) to the date: negative = in the past; null when it isn't a date. */
  private daysFromToday(value: any): number | null {
    const d = new Date(value);
    if (isNaN(d.getTime())) return null;
    const now = new Date();
    const today = Date.UTC(now.getUTCFullYear(), now.getUTCMonth(), now.getUTCDate());
    const day = Date.UTC(d.getUTCFullYear(), d.getUTCMonth(), d.getUTCDate());
    return Math.round((day - today) / 86400000);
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
