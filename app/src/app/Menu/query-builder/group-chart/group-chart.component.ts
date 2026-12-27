import { Component, computed, input, linkedSignal } from '@angular/core';
import { ChartConfiguration } from 'chart.js';
import { BaseChartDirective } from 'ng2-charts';

import '../../../configuration/chart.config';
import { formatGroup, formatValue } from '../query-builder.logic';
import { QueryColumn, QueryRow } from '../query-builder.service';
import type { LookColors } from '../looks/looks';
import { MAX_BARS, barPoints, linePoints } from './group-chart.logic';

/**
 * One total of the groups as a chart: a line for dates, bars for everything else. Amounts of different currencies (or
 * hotels) are never in one chart. The same points are in a plain table for screen readers.
 */
@Component({
  selector: 'app-group-chart',
  standalone: true,
  imports: [BaseChartDirective],
  templateUrl: './group-chart.component.html',
  styleUrl: './group-chart.component.css'
})
export class GroupChartComponent {
  readonly rows = input.required<QueryRow[]>();
  readonly group = input.required<QueryColumn>();
  readonly totals = input.required<QueryColumn[]>();
  /** What money is kept apart by; null without a total of money. */
  readonly split = input<QueryColumn | null>(null);
  /** The key of the rows' currency; null when the amounts have none. */
  readonly currencyKey = input<string | null>(null);
  /** day, week or month for a date, otherwise null. */
  readonly period = input<string | null>(null);
  /** The API gave only the first groups. */
  readonly hasMore = input(false);

  /** The look's colours; null for the app's own. */
  readonly colors = input<LookColors | null>(null);

  readonly maxBars = MAX_BARS;

  /** The total on screen. It stays when new results have it too. */
  readonly total = linkedSignal<QueryColumn[], QueryColumn>({
    source: this.totals, computation: (totals, before) => totals.find(t => t.key === before?.value.key) ?? totals[0]
  });
  /** The currencies or hotels in the results. Blank is '' and comes last, so the chart starts with a real one. */
  readonly splits = computed(() => {
    const split = this.split();
    const all = split ? [...new Set(this.rows().map(r => String(r[split.key] ?? '')))] : [];
    return [...all.filter(s => s), ...all.filter(s => !s)];
  });
  readonly chosenSplit = linkedSignal<string[], string>({
    source: this.splits, computation: (splits, before) => before && splits.includes(before.value) ? before.value : splits[0] ?? ''
  });

  readonly isLine = computed(() => !!this.period());
  readonly chart = computed(() => {
    const split = this.split(), all = this.rows();
    const rows = split ? all.filter(r => String(r[split.key] ?? '') === this.chosenSplit()) : all;
    return this.period() ? linePoints(rows, all, this.group(), this.total(), this.period()!, this.hasMore()) : barPoints(rows, this.group(), this.total());
  });

  /** "Sum of total price (EUR)", or "Sum of total price (blank)": that name has its own brackets. */
  readonly title = computed(() => {
    if (!this.split()) return this.total().label;
    const chosen = this.chosenSplit();
    return `${this.total().label} ${chosen ? `(${chosen})` : this.splitLabel(chosen)}`;
  });
  readonly summary = computed(() => `${this.isLine() ? 'Line' : 'Bar'} chart: ${this.title()} by ${this.group().label}. The same values are in the table after it.`);
  /** Bars need room for their names; a line keeps its height. */
  readonly height = computed(() => this.isLine() ? 320 : Math.max(140, this.chart().points.length * 30 + 50));

  splitLabel(value: string): string { return formatGroup(value, 'text'); }
  label(value: string | number | null): string { return formatGroup(value, this.group().format); }
  amount(value: number | null): string {
    const currency = this.currencyKey() && this.split()?.key === this.currencyKey() ? this.chosenSplit() || null : null;
    return formatValue(value, this.total().format, currency);
  }

  onTotal(key: string): void { this.total.set(this.totals().find(t => t.key === key)!); }

  readonly config = computed((): ChartConfiguration<'line' | 'bar'> => {
    const points = this.chart().points, line = this.isLine(), colors = this.colors();
    const BLUE = colors?.accent ?? '#1d4ed8', INK = colors?.dim ?? '#475467', GRID = colors?.line ?? '#e4e7ec';
    const values = {
      title: { display: true, text: this.title(), color: INK }, beginAtZero: true, grid: { color: GRID }, border: { display: false },
      ticks: { color: INK, maxTicksLimit: 7, ...(this.total().key === 'count' ? { precision: 0 } : {}) }
    };
    const groups = { grid: { display: false }, border: { color: GRID }, ticks: { color: INK, autoSkip: line, maxRotation: 0 } };
    return {
      type: line ? 'line' : 'bar',
      data: {
        labels: points.map(p => this.label(p.group)),
        datasets: [line
          ? { label: this.title(), data: points.map(p => p.value), borderColor: BLUE, backgroundColor: BLUE, borderWidth: 2, pointRadius: points.length > 60 ? 1.5 : 4, pointHitRadius: 12, pointHoverRadius: 6, spanGaps: false }
          : { label: this.title(), data: points.map(p => p.value), backgroundColor: BLUE, borderRadius: 4, maxBarThickness: 20 }]
      },
      options: {
        responsive: true, maintainAspectRatio: false, animation: false,
        indexAxis: line ? 'x' : 'y',
        interaction: { mode: 'index', axis: line ? 'x' : 'y', intersect: false },
        scales: line ? { x: groups, y: values } : { x: values, y: groups },
        plugins: { legend: { display: false }, tooltip: { displayColors: false, callbacks: { label: item => this.amount(points[item.dataIndex].value) } } }
      }
    };
  });
}
