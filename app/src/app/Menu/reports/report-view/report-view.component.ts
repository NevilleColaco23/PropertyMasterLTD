import { Component, DestroyRef, OnInit, inject, signal } from '@angular/core';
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

export interface ReportMetric { label: string; value: number | string | null; format: 'number' | 'currency' | 'percent' | 'text'; }
export interface ReportColumn { key: string; label: string; format: 'text' | 'number' | 'currency' | 'percent' | 'date'; }
export interface ReportResult {
  key: string;
  title: string;
  description: string;
  currency: string | null;
  summary: ReportMetric[];
  columns: ReportColumn[];
  rows: Record<string, any>[];
}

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
  imports: [MatIconModule, MatButtonModule, MatTooltipModule, MatProgressBarModule],
  templateUrl: './report-view.component.html',
  styleUrl: './report-view.component.css'
})
export class ReportViewComponent implements OnInit {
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

  reportKey = '';
  from = '';
  to = '';
  groupBy: 'day' | 'week' | 'month' = 'day';
  activePreset: RangePreset | null = null;

  readonly isLoading = signal(false);
  readonly report = signal<ReportResult | null>(null);

  ngOnInit(): void {
    this.route.paramMap.pipe(takeUntilDestroyed(this.destroyRef)).subscribe(params => {
      this.reportKey = params.get('reportKey') ?? '';
      this.report.set(null);
      this.groupBy = 'day';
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
          this.isLoading.set(false);
        },
        error: err => {
          this.isLoading.set(false);
          this.errors.handleError(err);
        }
      });
  }

  // ---------- display ----------

  formatMetric(m: ReportMetric): string {
    return this.format(m.value, m.format, this.report()?.currency ?? null);
  }

  formatCell(row: Record<string, any>, col: ReportColumn): string {
    return this.format(row[col.key], col.format, row['currency'] || this.report()?.currency || null);
  }

  isNumeric(col: ReportColumn): boolean {
    return col.format === 'number' || col.format === 'currency' || col.format === 'percent';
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

  exportCsv(): void {
    const r = this.report();
    if (!r) return;

    const cell = (v: string) => /[",\r\n]/.test(v) ? `"${v.replace(/"/g, '""')}"` : v;
    // Raw values (not the on-screen formatting) so the numbers stay numbers in a spreadsheet
    const lines = [
      r.columns.map(c => cell(c.label)).join(','),
      ...r.rows.map(row => r.columns.map(c => cell(row[c.key] === null || row[c.key] === undefined ? '' : String(row[c.key]))).join(',')),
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
