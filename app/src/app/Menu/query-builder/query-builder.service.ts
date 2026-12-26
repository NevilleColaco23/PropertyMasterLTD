import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { APP_CONFIG, AppConfig } from '../../configuration/app.config.token';
import { silentLoadingContext } from '../../core/interceptors/loading.interceptor';

export type FieldType = 'text' | 'number' | 'currency' | 'date' | 'choice' | 'boolean';
export type SortDirection = 'asc' | 'desc';

export interface CatalogChoice { key: string; label: string; }
export interface CatalogField {
  key: string;
  label: string;
  type: FieldType;
  canFilter: boolean;
  canSort: boolean;
  /** The choices are the user's hotels, with the property id as key. */
  isProperty: boolean;
  choices: CatalogChoice[];
}
export interface CatalogDataSet {
  key: string;
  label: string;
  fields: CatalogField[];
  /** Rows hold their currency under this key when they have a money column. Null: the data has no currency. */
  currencyField: string | null;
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
  /** How it reads after the field's label, for example "is between {0} and {1}". */
  sentence: string;
  /** The chosen values are left out, not asked for. */
  excludes: boolean;
}
export interface Catalog {
  dataSets: CatalogDataSet[];
  comparisons: Record<FieldType, CatalogComparison[]>;
  limits: { maxColumns: number; maxConditions: number; maxListValues: number; maxTextLength: number; maxPageSize: number };
}

export interface QueryRequest {
  dataSet: string;
  columns: string[];
  match: 'all' | 'any';
  conditions: { field: string; comparison: string; values: (string | number)[] }[];
  sortField: string | null;
  sortDirection: SortDirection;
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
    match: 'all' | 'any';
    conditions: { field: string; comparison: string; values: string[] }[];
    sortField: string | null;
    sortDirection: SortDirection;
  };
  /** Parts of the sentence that are not in the query. */
  notUnderstood: string[];
  remainingToday: number;
}

export interface QueryColumn { key: string; label: string; format: 'text' | 'number' | 'currency' | 'date'; }
export type QueryRow = Record<string, string | number | null | undefined>;
export interface QueryResult { columns: QueryColumn[]; rows: QueryRow[]; total: number; page: number; pageSize: number; }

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
}
