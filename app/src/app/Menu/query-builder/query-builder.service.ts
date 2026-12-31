import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable, map } from 'rxjs';
import { APP_CONFIG, AppConfig } from '../../configuration/app.config.token';
import { silentLoadingContext } from '../../core/interceptors/loading.interceptor';

export type FieldType = 'text' | 'number' | 'currency' | 'date' | 'choice' | 'boolean' | 'availability';
export type SortDirection = 'asc' | 'desc';

export interface CatalogChoice { key: string; label: string; }
export interface CatalogField {
  key: string;
  label: string;
  type: FieldType;
  canFilter: boolean;
  canSort: boolean;
  /** False: only for conditions, never a column. */
  canShow?: boolean;
  /** Rows can be put together by this field. */
  canGroup: boolean;
  /** Its sum, average, minimum and maximum can be asked for. */
  canTotal: boolean;
  /** The choices are the user's hotels, with the property id as key. */
  isProperty: boolean;
  choices: CatalogChoice[];
  /** What to tell the user about groups by this field: one row counts in more than one of them. */
  groupNote?: string | null;
  /** How the field is called in a group, where that is not its label: a group of "Properties" has one property. */
  groupLabel?: string | null;
}
export interface CatalogDataSet {
  key: string;
  label: string;
  fields: CatalogField[];
  /** Rows hold their currency under this key when they have a money column. Null: the data has no currency. */
  currencyField: string | null;
  /** The API always keeps totals of money apart by this field. */
  splitField: string | null;
  /** What to tell the user about that; null when it needs no explanation. */
  splitNote: string | null;
  /** The condition that leaves out cancelled bookings or removed room blocks; null when there are none. */
  withoutCancelled: { field: string; comparison: string; values: string[] } | null;
  /** What that condition leaves out: "Cancelled bookings". */
  leftOutRows?: string | null;
  /** What to tell the user when the data covers the whole system and the selected hotels do not narrow it. */
  scopeNote?: string | null;
  /** The date that always has a condition: the API adds one when there is none. Its days are UTC days. */
  periodField?: string | null;
  defaults: {
    columns: string[];
    conditions: { field: string; comparison: string; values: string[] }[];
    sortField: string | null;
    sortDirection: SortDirection;
  };
  /** Sentences to offer for the plain English box. */
  examples: string[];
}
/** What a comparison needs: no value, one, two, a number of days, or a list of choices. */
export type ComparisonValues = 'none' | 'one' | 'two' | 'days' | 'list';
export interface CatalogComparison {
  key: string;
  label: string;
  values: ComparisonValues;
  /** How it reads after the field's label, for example "is between {0} and {1}". With type availability: {from}, {to} and {nights}. */
  sentence: string;
  /** The chosen values are left out, not asked for. */
  excludes: boolean;
  /** What the rows are that it finds: "free rooms". Null where that has no name. */
  finds?: string | null;
}
export interface Catalog {
  dataSets: CatalogDataSet[];
  /** Without availability for users who do not have it. */
  comparisons: Record<Exclude<FieldType, 'availability'>, CatalogComparison[]> & { availability?: CatalogComparison[] };
  /** The kinds of totals; "count" needs no field. */
  totals: CatalogChoice[];
  /** What a date can be grouped by: day, week, month. */
  periods: CatalogChoice[];
  limits: { maxGroupFields: number; maxTotals: number; maxGroups: number; maxColumns: number; maxConditions: number; maxListValues: number; maxTextLength: number; maxPageSize: number; maxLimit: number };
}

/** A field to put rows together by. A date has a period. */
export interface QueryGroup { field: string; by: string | null; }
/** A count has no field. */
export interface QueryTotal { kind: string; field: string | null; }

export interface QueryRequest {
  dataSet: string;
  /** Empty with groups. */
  columns: string[];
  /** With totals: groups in place of a list. */
  groupBy?: QueryGroup[];
  totals?: QueryTotal[];
  match: 'all' | 'any';
  conditions: { field: string; comparison: string; values: (string | number)[] }[];
  sortField: string | null;
  sortDirection: SortDirection;
  /** Only the first rows or groups; not there for all of them. What is not a number goes as it was typed, and the API says what is wrong. */
  limit?: number | string;
  page: number;
  pageSize: number;
  propertyIds: number[];
  localDate: string;
}

/** What the AI made of a sentence, checked by the API. The query was not run. */
export interface Suggestion {
  query: {
    dataSet: string;
    columns: string[];
    /** Null for a list. */
    groupBy?: QueryGroup[] | null;
    totals?: QueryTotal[] | null;
    match: 'all' | 'any';
    conditions: { field: string; comparison: string; values: string[] }[];
    sortField: string | null;
    sortDirection: SortDirection;
    /** Only the first rows or groups. Null: all of them. */
    limit?: number | string | null;
  };
  /** Parts of the sentence that are not in the query. */
  notUnderstood: string[];
  remainingToday: number;
}

/** The choices of a query as they are saved: no hotel selection, page or date. */
export type SavedChoices = Omit<QueryRequest, 'page' | 'pageSize' | 'propertyIds' | 'localDate'>;

export interface SavedQuery {
  id: string;
  name: string;
  /** What this user can open today. Null when they no longer have access to its data. */
  query: Suggestion['query'] | null;
  /** What had to be left out of it, in words. */
  removed: string[];
}

/** The rows of a query as a CSV file. With a limit, the file has only that many of them. */
export interface ExportedFile { file: Blob; limit: number | null; }

export interface QueryColumn { key: string; label: string; format: 'text' | 'number' | 'currency' | 'date' | 'month' | 'datetime'; }
export type QueryRow = Record<string, string | number | null | undefined>;
export interface QueryResult { columns: QueryColumn[]; rows: QueryRow[]; total: number; page: number; pageSize: number;
  /** There are more groups than the API gives. */
  hasMore?: boolean;
  /** Only with a limit: how many there are without it. */
  matching?: number | null;
  /** The field the limit counts for each value of, when the result has more than one of them. */
  limitedPer?: string | null;
  /** The days that were read, for data with a period. The last one is before the first when no day is left. */
  days?: { from: string; to: string } | null;
  /** The condition the API added because the query had no period. */
  addedCondition?: { field: string; comparison: string; values: string[] } | null;
}

/** The Query Builder's API. The page shows its own progress, so the full-screen loader stays away. */
@Injectable({ providedIn: 'root' })
export class QueryBuilderService {
  private http = inject(HttpClient);
  private url = `${inject<AppConfig>(APP_CONFIG).apiUrl}/DataQueries`;

  catalog(): Observable<Catalog> {
    return this.http.get<Catalog>(`${this.url}/catalog`, { context: silentLoadingContext() });
  }

  suggest(text: string, localDate: string): Observable<Suggestion> {
    return this.http.post<Suggestion>(`${this.url}/suggest`, { text, localDate }, { context: silentLoadingContext() });
  }

  run(request: QueryRequest): Observable<QueryResult> {
    return this.http.post<QueryResult>(`${this.url}/run`, request, { context: silentLoadingContext() });
  }

  export(request: QueryRequest): Observable<ExportedFile> {
    return this.http.post(`${this.url}/export`, request, { context: silentLoadingContext(), responseType: 'blob', observe: 'response' })
      .pipe(map(answer => ({ file: answer.body!, limit: Number(answer.headers.get('X-Export-Limited')) || null })));
  }

  // ---------- saved queries: the API knows only the signed-in user's own ----------

  saved(): Observable<SavedQuery[]> {
    return this.http.get<SavedQuery[]>(`${this.url}/saved`, { context: silentLoadingContext() });
  }

  createSaved(query: { name: string; query: SavedChoices }): Observable<SavedQuery> {
    return this.http.post<SavedQuery>(`${this.url}/saved`, query, { context: silentLoadingContext() });
  }

  /** What is left out stays as it is. */
  updateSaved(id: string, change: { name?: string; query?: SavedChoices }): Observable<SavedQuery> {
    return this.http.put<SavedQuery>(`${this.url}/saved/${id}`, change, { context: silentLoadingContext() });
  }

  deleteSaved(id: string): Observable<null> {
    return this.http.delete<null>(`${this.url}/saved/${id}`, { context: silentLoadingContext() });
  }
}
