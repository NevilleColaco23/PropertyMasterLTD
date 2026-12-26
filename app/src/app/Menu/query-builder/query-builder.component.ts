import { Component, DestroyRef, OnInit, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { HttpErrorResponse } from '@angular/common/http';
import { Router } from '@angular/router';
import { MatButtonModule } from '@angular/material/button';
import { MatIconModule } from '@angular/material/icon';
import { MatProgressBarModule } from '@angular/material/progress-bar';
import { MatTooltipModule } from '@angular/material/tooltip';
import { Subject, catchError, map, of, switchMap } from 'rxjs';

import { PropertySelectionComponent } from '../../property/property-selection/property-selection.component';
import { HelpButtonComponent } from '../../shared/help-button/help-button.component';
import { QUERY_BUILDER_HELP } from '../../shared/page-help/bookings-help.content';
import { Catalog, QueryBuilderService, QueryColumn, QueryRequest, QueryResult, QueryRow, SortDirection } from './query-builder.service';
import {
  QueryChoices, QueryProblem, buildRequest, describeQuery, findDataSet, findField, formatValue, localToday, readProblem, sameQuery, startingChoices
} from './query-builder.logic';
import { QueryChoicesComponent } from './query-choices/query-choices.component';

/** A query that was sent, with the choices it was made from. */
interface SentQuery { request: QueryRequest; choices: QueryChoices; }
interface ShownQuery extends SentQuery { result: QueryResult; }

/**
 * Query Builder: the user chooses a data set, conditions and columns from the API's catalog, and the API runs it.
 * Sorting and paging are the API's too: they repeat the last query, with the same properties and the same local date.
 */
@Component({
  selector: 'app-query-builder',
  standalone: true,
  imports: [HelpButtonComponent, QueryChoicesComponent, MatButtonModule, MatIconModule, MatProgressBarModule, MatTooltipModule],
  templateUrl: './query-builder.component.html',
  styleUrl: './query-builder.component.css',
  host: { '(window:focus)': 'readSelection()', '(window:storage)': 'readSelection()' }
})
export class QueryBuilderComponent implements OnInit {
  readonly help = QUERY_BUILDER_HELP;

  private service = inject(QueryBuilderService);
  private router = inject(Router);
  private destroyRef = inject(DestroyRef);

  // ---------- the page ----------
  readonly state = signal<'loading' | 'ready' | 'denied' | 'failed'>('loading');
  readonly catalog = signal<Catalog | null>(null);
  readonly choices = signal<QueryChoices | null>(null);
  readonly choicesOpen = signal(true);
  /** The hotels selected in the app, read again whenever the user does something here. */
  readonly propertyIds = signal<number[]>([], { equal: (a, b) => a.join() === b.join() });

  // ---------- the query ----------
  private readonly runs = new Subject<SentQuery | null>();
  readonly pending = signal<SentQuery | null>(null);
  readonly shown = signal<ShownQuery | null>(null);
  readonly problem = signal<string>('');
  /** The API's message for a condition, by the condition's id. */
  readonly conditionErrors = signal<Record<number, string>>({});
  private pageSize = 25;

  readonly pageSizes = computed(() => [25, 50, 100].filter(n => n <= (this.catalog()?.limits.maxPageSize ?? 25)));

  /** With results on screen: what they show. Before that: what Run would do. */
  readonly sentence = computed(() => {
    const catalog = this.catalog();
    const choices = this.shown()?.choices ?? this.choices();
    return catalog && choices ? describeQuery(catalog, choices) : '';
  });

  /** The choices or the selected hotels are no longer those of the results. */
  readonly changed = computed(() => {
    const catalog = this.catalog(), choices = this.choices(), shown = this.shown();
    return !!catalog && !!choices && !!shown && !sameQuery(buildRequest(catalog, choices, this.propertyIds(), '', this.pageSize), shown.request);
  });

  readonly pageCount = computed(() => {
    const result = this.shown()?.result;
    return result ? Math.max(1, Math.ceil(result.total / result.pageSize)) : 1;
  });

  readonly range = computed(() => {
    const r = this.shown()?.result;
    if (!r) return '';
    if (!r.rows.length) return `0 of ${r.total.toLocaleString()}`;
    const first = (r.page - 1) * r.pageSize + 1;
    return `${first.toLocaleString()}–${(first + r.rows.length - 1).toLocaleString()} of ${r.total.toLocaleString()}`;
  });

  ngOnInit(): void {
    // switchMap: a newer run cancels the one before it, so an old answer can never replace a newer one
    this.runs.pipe(
      switchMap(query => query === null ? of(null) : this.service.run(query.request).pipe(
        map(result => ({ query, result, problem: null as QueryProblem | null })),
        catchError((error: unknown) => of({ query, result: null, problem: readProblem(error) as QueryProblem | null }))
      )),
      takeUntilDestroyed(this.destroyRef)
    ).subscribe(answer => {
      this.pending.set(null);
      if (answer?.result) this.shown.set({ ...answer.query, result: answer.result });
      else if (answer?.problem) this.showProblem(answer.problem, answer.query);
    });

    this.load();
  }

  load(): void {
    this.state.set('loading');
    this.readSelection();
    this.service.catalog().pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: catalog => {
        this.catalog.set(catalog);
        this.choices.set(catalog.dataSets.length ? startingChoices(catalog.dataSets[0]) : null);
        this.state.set('ready');
      },
      error: (error: unknown) => this.state.set(error instanceof HttpErrorResponse && error.status === 403 ? 'denied' : 'failed')
    });
  }

  readSelection(): void { this.propertyIds.set(PropertySelectionComponent.getSelectedPropertyIds()); }

  // ---------- choices ----------

  onChoices(next: QueryChoices): void {
    const before = this.choices();
    this.readSelection();
    this.choices.set(next);

    // A message goes away once its condition is changed
    const same = new Set(next.conditions.filter(c => before?.conditions.includes(c)).map(c => c.id));
    this.conditionErrors.update(errors => Object.fromEntries(Object.entries(errors).filter(([id]) => same.has(Number(id)))));

    if (before && before.dataSet === next.dataSet && (before.sortField !== next.sortField || before.sortDirection !== next.sortDirection)) this.repeatSorted();
  }

  clear(): void {
    const catalog = this.catalog();
    if (!catalog?.dataSets.length) return;
    this.runs.next(null);   // cancels a run that is still going
    this.readSelection();
    this.choices.set(startingChoices(catalog.dataSets[0]));
    this.shown.set(null);
    this.problem.set('');
    this.conditionErrors.set({});
  }

  // ---------- running ----------

  /** Runs the choices as they are now. */
  run(): void {
    const catalog = this.catalog(), choices = this.choices();
    if (!catalog || !choices) return;
    this.readSelection();
    this.send({ request: buildRequest(catalog, choices, this.propertyIds(), localToday(), this.pageSize), choices });
  }

  private send(query: SentQuery): void {
    this.problem.set('');
    this.conditionErrors.set({});
    this.pending.set(query);
    this.runs.next(query);
  }

  /** Repeats the last query in the chosen order. Other choices that were not run yet stay out of it. */
  private repeatSorted(): void {
    const last = this.pending() ?? this.shown();
    const choices = this.choices();
    if (!last || !choices || last.request.dataSet !== choices.dataSet) return;
    const { sortField, sortDirection } = choices;
    this.send({ request: { ...last.request, sortField, sortDirection, page: 1 }, choices: { ...last.choices, sortField, sortDirection } });
  }

  goToPage(page: number): void {
    const shown = this.shown();
    if (!shown || this.pending() || page < 1 || page > this.pageCount()) return;
    this.send({ request: { ...shown.request, page }, choices: shown.choices });
  }

  setPageSize(value: string): void {
    this.pageSize = Number(value);
    const last = this.pending() ?? this.shown();
    if (last) this.send({ request: { ...last.request, page: 1, pageSize: this.pageSize }, choices: last.choices });
  }

  private showProblem(problem: QueryProblem, query: SentQuery): void {
    this.problem.set(problem.message);
    // The API counts the conditions of the request; the rows may have changed since
    const now = this.choices()?.conditions ?? [];
    const errors: Record<number, string> = {};
    for (const [number, message] of Object.entries(problem.conditions)) {
      const sent = query.choices.conditions[Number(number) - 1];
      if (sent && now.includes(sent)) errors[sent.id] = message;
    }
    this.conditionErrors.set(errors);
    if (Object.keys(errors).length) this.choicesOpen.set(true);
    else if (Object.keys(problem.conditions).length) this.problem.set(Object.values(problem.conditions).join(' '));
  }

  // ---------- table ----------

  canSort(column: QueryColumn): boolean {
    const shown = this.shown(), catalog = this.catalog();
    return !!shown && !!catalog && shown.request.dataSet === this.choices()?.dataSet
      && !!findField(catalog, shown.request.dataSet, column.key)?.canSort;
  }

  sortBy(column: QueryColumn): void {
    const choices = this.choices(), shown = this.shown();
    if (!choices || !shown || !this.canSort(column)) return;
    const { sortField, sortDirection } = shown.request;
    // As in the reports: numbers and dates start with the biggest or latest, text with A
    const direction: SortDirection = sortField === column.key ? (sortDirection === 'asc' ? 'desc' : 'asc') : column.format === 'text' ? 'asc' : 'desc';
    this.choices.set({ ...choices, sortField: column.key, sortDirection: direction });
    this.repeatSorted();
  }

  sortedBy(column: QueryColumn): SortDirection | null {
    const request = this.shown()?.request;
    return request?.sortField === column.key ? request.sortDirection : null;
  }

  ariaSort(column: QueryColumn): 'ascending' | 'descending' | 'none' {
    const direction = this.sortedBy(column);
    return direction ? (direction === 'asc' ? 'ascending' : 'descending') : 'none';
  }

  isNumeric(column: QueryColumn): boolean { return column.format === 'number' || column.format === 'currency'; }

  /** Money shows the currency of its own row. */
  formatCell(row: QueryRow, column: QueryColumn): string {
    const catalog = this.catalog(), shown = this.shown();
    const key = catalog && shown ? findDataSet(catalog, shown.request.dataSet)?.currencyField : null;
    return formatValue(row[column.key], column.format, key ? String(row[key] ?? '') || null : null);
  }

  goBackToDashboard(): void { this.router.navigate(['/propertyLanding/dashboard1']); }
}
