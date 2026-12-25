import { Component, DestroyRef, OnInit, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { HttpClient, HttpParams } from '@angular/common/http';
import { ActivatedRoute, Router } from '@angular/router';
import { MatIconModule } from '@angular/material/icon';
import { MatButtonModule } from '@angular/material/button';
import { MatTooltipModule } from '@angular/material/tooltip';
import { MatProgressBarModule } from '@angular/material/progress-bar';

import { APP_CONFIG, AppConfig } from '../../../configuration/app.config.token';
import { ErrorHandlingService } from '../../../core/system/service/error-handling-service.service';
import { PropertySelectionComponent } from '../../../property/property-selection/property-selection.component';
import { HelpButtonComponent } from '../../../shared/help-button/help-button.component';
import { reportHelpFor } from '../../../shared/page-help/bookings-help.content';

export interface ReportMetric {
  label: string;
  value: number | string | null;
  format: 'number' | 'currency' | 'percent' | 'text';
  previous?: number | string | null;
  better?: 'higher' | 'lower';
}
export interface ReportColumn { key: string; label: string; format: 'text' | 'number' | 'currency' | 'percent' | 'date'; total?: boolean; }
export interface ReportResult {
  key: string;
  title: string;
  description: string;
  currency: string | null;
  summary: ReportMetric[];
  columns: ReportColumn[];
  rows: Record<string, any>[];
}

/** How a figure moved against the previous period, ready to show. */
export interface MetricChange { text: string; tone: 'good' | 'bad' | 'flat'; title: string; }

/** Which columns a user shows, and in what order. Remembered per report in this browser. */
interface ColumnPrefs { order: string[]; hidden: string[]; }

type RangePreset = 'today' | 'next7' | 'last7' | 'last30' | 'thisMonth' | 'lastMonth' | 'thisYear';

/** The report keys the API knows, with the range each opens on. */
const DEFAULT_RANGE: Record<string, RangePreset> = {
  'revenue': 'thisMonth',
  'occupancy': 'thisMonth',
  'arrivals-departures': 'next7',
  'outstanding-payments': 'last30',
  'cancellations': 'last30',
};

/** One screen for every report: the API returns summary numbers, columns and rows, and this just shows them. */
@Component({
  selector: 'app-report-view',
  standalone: true,
  imports: [HelpButtonComponent, MatIconModule, MatButtonModule, MatTooltipModule, MatProgressBarModule],
  templateUrl: './report-view.component.html',
  styleUrl: './report-view.component.css'
})
export class ReportViewComponent implements OnInit {
  /** The text of the Help button. */
  get help() { return reportHelpFor(this.reportKey); }

  private http = inject(HttpClient);
  private route = inject(ActivatedRoute);
  private router = inject(Router);
  private errors = inject(ErrorHandlingService);
  private destroyRef = inject(DestroyRef);
  private apiUrl = inject<AppConfig>(APP_CONFIG).apiUrl;

  readonly presets: { id: RangePreset; label: string }[] = [
    { id: 'today', label: 'Today' },
    { id: 'next7', label: 'Next 7 days' },
    { id: 'last7', label: 'Last 7 days' },
    { id: 'last30', label: 'Last 30 days' },
    { id: 'thisMonth', label: 'This month' },
    { id: 'lastMonth', label: 'Last month' },
    { id: 'thisYear', label: 'This year' },
  ];
  readonly pageSizes = [25, 50, 100];

  reportKey = '';
  from = '';
  to = '';
  groupBy: 'day' | 'week' | 'month' = 'day';
  activePreset: RangePreset | null = null;

  readonly isLoading = signal(false);
  readonly report = signal<ReportResult | null>(null);

  // Table view state
  readonly search = signal('');
  readonly sortKey = signal<string | null>(null);
  readonly sortDir = signal<'asc' | 'desc'>('asc');
  readonly pageIndex = signal(0);
  readonly pageSize = signal(25);
  readonly showColumnPicker = signal(false);
  private readonly prefs = signal<ColumnPrefs>({ order: [], hidden: [] });

  /** All columns in the user's order (used by the column picker). */
  readonly orderedColumns = computed<ReportColumn[]>(() => {
    const cols = this.report()?.columns ?? [];
    const order = this.prefs().order;
    const rank = (c: ReportColumn) => { const i = order.indexOf(c.key); return i === -1 ? order.length + cols.indexOf(c) : i; };
    return [...cols].sort((a, b) => rank(a) - rank(b));
  });

  readonly visibleColumns = computed(() => this.orderedColumns().filter(c => !this.prefs().hidden.includes(c.key)));
  readonly hasCustomColumns = computed(() => this.prefs().hidden.length > 0 || this.prefs().order.length > 0);

  /** Rows after the search box and sorting. */
  readonly rows = computed(() => {
    const r = this.report();
    if (!r) return [];
    const term = this.search().trim().toLowerCase();
    let rows = r.rows;
    if (term) {
      rows = rows.filter(row => r.columns.some(c => this.format(row[c.key], c.format, row['currency'] || r.currency).toLowerCase().includes(term)));
    }
    const key = this.sortKey();
    if (key) {
      const dir = this.sortDir() === 'asc' ? 1 : -1;
      rows = [...rows].sort((a, b) => this.compare(a[key], b[key]) * dir);
    }
    return rows;
  });

  readonly pageRows = computed(() => {
    const start = this.pageIndex() * this.pageSize();
    return this.rows().slice(start, start + this.pageSize());
  });

  readonly pageCount = computed(() => Math.max(1, Math.ceil(this.rows().length / this.pageSize())));

  /** Footer sums over every row that matches the search (not just the current page). */
  readonly totals = computed<Record<string, number>>(() => {
    const r = this.report();
    const out: Record<string, number> = {};
    if (!r) return out;
    for (const c of r.columns) {
      if (c.total) out[c.key] = this.rows().reduce((sum, row) => sum + (Number(row[c.key]) || 0), 0);
    }
    return out;
  });

  /** Money totals are meaningless when the rows mix currencies, so those columns get no sum. */
  readonly showTotals = computed(() => this.rows().length > 0 && this.visibleColumns().some(c => this.canTotal(c)));

  ngOnInit(): void {
    this.route.paramMap.pipe(takeUntilDestroyed(this.destroyRef)).subscribe(params => {
      this.reportKey = params.get('reportKey') ?? '';
      this.report.set(null);
      this.groupBy = 'day';
      this.search.set('');
      this.sortKey.set(null);
      this.pageIndex.set(0);
      this.showColumnPicker.set(false);
      this.prefs.set(this.loadPrefs());
      this.applyPreset(DEFAULT_RANGE[this.reportKey] ?? 'last30');
    });
  }

  get isRevenue(): boolean { return this.reportKey === 'revenue'; }

  applyPreset(preset: RangePreset): void {
    const today = new Date();
    const y = today.getFullYear();
    const m = today.getMonth();
    const day = (d: Date, offset = 0) => new Date(d.getFullYear(), d.getMonth(), d.getDate() + offset);

    let start = day(today), end = day(today);
    switch (preset) {
      case 'next7': end = day(today, 6); break;
      case 'last7': start = day(today, -6); break;
      case 'last30': start = day(today, -29); break;
      case 'thisMonth': start = new Date(y, m, 1); end = new Date(y, m + 1, 0); break;
      case 'lastMonth': start = new Date(y, m - 1, 1); end = new Date(y, m, 0); break;
      case 'thisYear': start = new Date(y, 0, 1); end = new Date(y, 11, 31); break;
    }
    this.from = this.toIso(start);
    this.to = this.toIso(end);
    this.activePreset = preset;
    this.load();
  }

  onDateChange(which: 'from' | 'to', event: Event): void {
    const value = (event.target as HTMLInputElement).value;
    if (!value) return;
    if (which === 'from') this.from = value; else this.to = value;
    this.activePreset = null;
    this.load();
  }

  onGroupByChange(event: Event): void {
    this.groupBy = (event.target as HTMLSelectElement).value as 'day' | 'week' | 'month';
    this.load();
  }

  load(): void {
    if (!this.reportKey || !this.from || !this.to) return;

    let params = new HttpParams().set('From', this.from).set('To', this.to);
    if (this.isRevenue) params = params.set('GroupBy', this.groupBy);
    PropertySelectionComponent.getSelectedPropertyIds().forEach(id => { params = params.append('PropertyIds', id.toString()); });

    const key = this.reportKey;
    this.isLoading.set(true);
    this.http.get<ReportResult>(`${this.apiUrl}/Reports/${encodeURIComponent(key)}`, { params })
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: result => {
          if (key !== this.reportKey) return; // the user already moved to another report
          this.report.set(result);
          this.pageIndex.set(0);
          this.isLoading.set(false);
        },
        error: err => {
          this.isLoading.set(false);
          this.errors.handleError(err);
        }
      });
  }

  // ---------- search, sort, paging ----------

  onSearch(event: Event): void {
    this.search.set((event.target as HTMLInputElement).value);
    this.pageIndex.set(0);
  }

  sortBy(col: ReportColumn): void {
    if (this.sortKey() === col.key) {
      this.sortDir.set(this.sortDir() === 'asc' ? 'desc' : 'asc');
    } else {
      this.sortKey.set(col.key);
      // Numbers and dates are most useful biggest/latest first; text A-Z
      this.sortDir.set(col.format === 'text' ? 'asc' : 'desc');
    }
    this.pageIndex.set(0);
  }

  ariaSort(col: ReportColumn): 'ascending' | 'descending' | 'none' {
    return this.sortKey() === col.key ? (this.sortDir() === 'asc' ? 'ascending' : 'descending') : 'none';
  }

  setPageSize(event: Event): void {
    this.pageSize.set(Number((event.target as HTMLSelectElement).value));
    this.pageIndex.set(0);
  }

  goToPage(index: number): void {
    this.pageIndex.set(Math.min(Math.max(0, index), this.pageCount() - 1));
  }

  private compare(a: any, b: any): number {
    const aEmpty = a === null || a === undefined || a === '';
    const bEmpty = b === null || b === undefined || b === '';
    if (aEmpty || bEmpty) return aEmpty === bEmpty ? 0 : aEmpty ? 1 : -1; // blanks last
    if (typeof a === 'number' && typeof b === 'number') return a - b;
    return String(a).localeCompare(String(b), undefined, { numeric: true, sensitivity: 'base' });
  }

  // ---------- column chooser ----------

  isHidden(col: ReportColumn): boolean { return this.prefs().hidden.includes(col.key); }

  toggleColumn(col: ReportColumn): void {
    const p = this.prefs();
    // Keep at least one column on screen
    if (!this.isHidden(col) && this.visibleColumns().length === 1) return;
    const hidden = this.isHidden(col) ? p.hidden.filter(k => k !== col.key) : [...p.hidden, col.key];
    this.savePrefs({ ...p, hidden });
  }

  moveColumn(col: ReportColumn, delta: -1 | 1): void {
    const order = this.orderedColumns().map(c => c.key);
    const i = order.indexOf(col.key);
    const j = i + delta;
    if (j < 0 || j >= order.length) return;
    [order[i], order[j]] = [order[j], order[i]];
    this.savePrefs({ ...this.prefs(), order });
  }

  resetColumns(): void {
    this.savePrefs({ order: [], hidden: [] });
  }

  private prefsKey(): string { return `reportColumns:${this.reportKey}`; }

  private loadPrefs(): ColumnPrefs {
    try {
      const raw = JSON.parse(localStorage.getItem(this.prefsKey()) ?? 'null');
      if (raw && Array.isArray(raw.order) && Array.isArray(raw.hidden)) return { order: raw.order, hidden: raw.hidden };
    } catch { /* storage unavailable or corrupt: use the defaults */ }
    return { order: [], hidden: [] };
  }

  private savePrefs(prefs: ColumnPrefs): void {
    this.prefs.set(prefs);
    try { localStorage.setItem(this.prefsKey(), JSON.stringify(prefs)); } catch { /* not remembered */ }
  }

  // ---------- display ----------

  formatMetric(m: ReportMetric): string {
    return this.format(m.value, m.format, this.report()?.currency ?? null);
  }

  formatCell(row: Record<string, any>, col: ReportColumn): string {
    return this.format(row[col.key], col.format, row['currency'] || this.report()?.currency || null);
  }

  formatTotal(col: ReportColumn): string {
    return this.canTotal(col) ? this.format(this.totals()[col.key], col.format, this.report()?.currency ?? null) : '';
  }

  canTotal(col: ReportColumn): boolean {
    return !!col.total && (col.format !== 'currency' || !!this.report()?.currency);
  }

  isNumeric(col: ReportColumn): boolean {
    return col.format === 'number' || col.format === 'currency' || col.format === 'percent';
  }

  /** How this figure moved against the previous period, or null when there is nothing to compare. */
  change(m: ReportMetric): MetricChange | null {
    const now = Number(m.value);
    const before = Number(m.previous);
    if (m.previous === null || m.previous === undefined || m.format === 'text' || isNaN(now) || isNaN(before)) return null;

    const title = `Previous period: ${this.format(m.previous, m.format, this.report()?.currency ?? null)}`;
    const diff = now - before;
    if (Math.abs(diff) < 0.005) return { text: 'No change', tone: 'flat', title };

    const arrow = diff > 0 ? '▲' : '▼';
    const good = (diff > 0) === ((m.better ?? 'higher') === 'higher');
    let text: string;
    if (m.format === 'percent') text = `${arrow} ${Math.abs(diff).toFixed(1)} pts`;
    else if (before === 0) text = `${arrow} new`;
    else text = `${arrow} ${Math.abs(diff / before * 100).toFixed(1)}%`;
    return { text, tone: good ? 'good' : 'bad', title };
  }

  private format(value: any, format: string, currency: string | null): string {
    if (value === null || value === undefined || value === '') return '';
    switch (format) {
      case 'currency': {
        if (!currency) return Number(value).toLocaleString(undefined, { minimumFractionDigits: 2, maximumFractionDigits: 2 });
        try {
          return new Intl.NumberFormat(undefined, { style: 'currency', currency }).format(Number(value));
        } catch {
          return `${currency} ${Number(value).toFixed(2)}`;
        }
      }
      case 'number': return Number(value).toLocaleString();
      case 'percent': return `${Number(value).toLocaleString(undefined, { maximumFractionDigits: 1 })}%`;
      case 'date': {
        const [y, m, d] = String(value).split('-').map(Number);
        return y && m && d ? new Date(y, m - 1, d).toLocaleDateString(undefined, { day: 'numeric', month: 'short', year: 'numeric' }) : String(value);
      }
      default: return String(value);
    }
  }

  // ---------- export ----------

  /** Exports what you are looking at: the visible columns, in your order, for every row that matches the search, sorted as shown. */
  exportCsv(): void {
    const r = this.report();
    if (!r) return;

    const cols = this.visibleColumns();
    const cell = (v: string) => /[",\r\n]/.test(v) ? `"${v.replace(/"/g, '""')}"` : v;
    // Raw values (not the on-screen formatting) so the numbers stay numbers in a spreadsheet
    const lines = [
      cols.map(c => cell(c.label)).join(','),
      ...this.rows().map(row => cols.map(c => cell(row[c.key] === null || row[c.key] === undefined ? '' : String(row[c.key]))).join(',')),
      '',
      ...r.summary.map(m => `${cell(m.label)},${cell(m.value === null ? '' : String(m.value))}`),
    ];

    const blob = new Blob(['﻿' + lines.join('\r\n')], { type: 'text/csv;charset=utf-8' });
    const url = URL.createObjectURL(blob);
    const link = document.createElement('a');
    link.href = url;
    link.download = `${r.key}_${this.from}_to_${this.to}.csv`;
    link.click();
    URL.revokeObjectURL(url);
  }

  goBackToDashboard(): void {
    this.router.navigate(['/propertyLanding/dashboard1']);
  }

  private toIso(d: Date): string {
    const mm = String(d.getMonth() + 1).padStart(2, '0');
    const dd = String(d.getDate()).padStart(2, '0');
    return `${d.getFullYear()}-${mm}-${dd}`;
  }
}
