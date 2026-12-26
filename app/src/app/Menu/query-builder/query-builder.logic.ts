import { HttpErrorResponse } from '@angular/common/http';
import {
  Catalog, CatalogChoice, CatalogComparison, CatalogDataSet, CatalogField, ComparisonValues, QueryRequest, SavedChoices, SortDirection, Suggestion
} from './query-builder.service';

/** One condition row on the screen. The id stays with the row when others are removed. */
export interface ConditionChoice { id: number; field: string; comparison: string; values: string[]; }

/** Everything the user has chosen. */
export interface QueryChoices {
  dataSet: string;
  columns: string[];
  match: 'all' | 'any';
  conditions: ConditionChoice[];
  sortField: string | null;
  sortDirection: SortDirection;
}

let lastId = 0;

export const findDataSet = (catalog: Catalog, key: string): CatalogDataSet | undefined => catalog.dataSets.find(s => s.key === key);

export const findField = (catalog: Catalog, dataSet: string, key: string | null): CatalogField | undefined =>
  findDataSet(catalog, dataSet)?.fields.find(f => f.key === key);

export const comparisonsOf = (catalog: Catalog, field: CatalogField | undefined): CatalogComparison[] =>
  field ? catalog.comparisons[field.type] ?? [] : [];

/** Empty boxes for what a comparison needs. */
export function emptyValues(needs: ComparisonValues | undefined): string[] {
  switch (needs) {
    case 'one': case 'days': return [''];
    case 'two': return ['', ''];
    default: return [];
  }
}

/** What a data set starts with, as the API says. */
export function startingChoices(dataSet: CatalogDataSet): QueryChoices {
  const d = dataSet.defaults;
  const columns = d.columns.length ? d.columns : dataSet.fields.slice(0, 1).map(f => f.key);
  return suggestedChoices({ ...d, dataSet: dataSet.key, columns, match: 'all' });
}

/** The choices the user would have made by hand for this query. */
export function suggestedChoices(query: Suggestion['query']): QueryChoices {
  return {
    dataSet: query.dataSet,
    columns: [...query.columns],
    match: query.match,
    conditions: query.conditions.map(c => ({ id: ++lastId, field: c.field, comparison: c.comparison, values: [...c.values] })),
    sortField: query.sortField,
    sortDirection: query.sortDirection,
  };
}

/** The hotels a condition asks for that are not selected in the app, where the query finds nothing. No selection means all hotels. */
export function hotelsNotSelected(catalog: Catalog, dataSet: string, condition: ConditionChoice, selectedPropertyIds: number[]): CatalogChoice[] {
  const field = findField(catalog, dataSet, condition.field);
  if (!field?.isProperty || selectedPropertyIds.length === 0) return [];
  if (comparisonsOf(catalog, field).find(c => c.key === condition.comparison)?.excludes) return [];
  return field.choices.filter(x => condition.values.includes(x.key) && !selectedPropertyIds.includes(Number(x.key)));
}

/** A condition on the given field, with that field's first comparison and nothing filled in. */
export function conditionOn(catalog: Catalog, field: CatalogField, id = ++lastId): ConditionChoice {
  const comparison = comparisonsOf(catalog, field)[0];
  return { id, field: field.key, comparison: comparison?.key ?? '', values: emptyValues(comparison?.values) };
}

/** The condition with another comparison. What was typed stays when the new one needs the same kind of value. */
export function withComparison(catalog: Catalog, dataSet: string, condition: ConditionChoice, key: string): ConditionChoice {
  const all = comparisonsOf(catalog, findField(catalog, dataSet, condition.field));
  const before = all.find(c => c.key === condition.comparison)?.values;
  const after = all.find(c => c.key === key)?.values;
  return { ...condition, comparison: key, values: before === after ? condition.values : emptyValues(after) };
}

export function buildRequest(catalog: Catalog, choices: QueryChoices, propertyIds: number[], localDate: string, pageSize: number): QueryRequest {
  return {
    dataSet: choices.dataSet,
    columns: [...choices.columns],
    match: choices.conditions.length > 1 ? choices.match : 'all',
    conditions: choices.conditions.map(c => {
      const field = findField(catalog, choices.dataSet, c.field);
      const needs = comparisonsOf(catalog, field).find(x => x.key === c.comparison)?.values;
      const isNumber = needs === 'days' || field?.type === 'number' || field?.type === 'currency';
      // An empty box goes as it is: the API answers with a message for that condition
      return { field: c.field, comparison: c.comparison, values: c.values.map(v => isNumber && v !== '' && isFinite(Number(v)) ? Number(v) : v) };
    }),
    sortField: choices.sortField,
    sortDirection: choices.sortDirection,
    page: 1,
    pageSize,
    propertyIds,
    localDate,
  };
}

/** Whether two requests ask for the same rows in the same order, whatever the page. */
export function sameQuery(a: QueryRequest, b: QueryRequest): boolean {
  const key = (r: QueryRequest) => JSON.stringify({ ...r, page: 0, pageSize: 0, localDate: '', propertyIds: [...r.propertyIds].sort((x, y) => x - y) });
  return key(a) === key(b);
}

/** What is saved of the choices. */
export function savedChoices(catalog: Catalog, choices: QueryChoices): SavedChoices {
  const { dataSet, columns, match, conditions, sortField, sortDirection } = buildRequest(catalog, choices, [], '', 1);
  return { dataSet, columns, match, conditions, sortField, sortDirection };
}

/** Whether both would be saved as the same query. The API stores text without spaces around it. */
export function sameChoices(catalog: Catalog, a: QueryChoices, b: QueryChoices): boolean {
  const key = (choices: QueryChoices) => {
    const saved = savedChoices(catalog, choices);
    return JSON.stringify({
      ...saved, sortDirection: saved.sortField ? saved.sortDirection : 'asc',
      conditions: saved.conditions.map(c => ({ ...c, values: c.values.map(v => String(v).trim()) }))
    });
  };
  return key(a) === key(b);
}

// ---------- the sentence ----------

const inSentence = (label: string) => label.charAt(0).toLowerCase() + label.slice(1);

function describeCondition(catalog: Catalog, dataSet: string, condition: ConditionChoice): string {
  const field = findField(catalog, dataSet, condition.field);
  const comparison = comparisonsOf(catalog, field).find(c => c.key === condition.comparison);
  if (!field || !comparison) return '';

  const shown = condition.values.map(v => {
    if (v === '') return '…';
    if (comparison.values === 'days') return v;
    switch (field.type) {
      case 'choice': return field.choices.find(c => c.key === v)?.label ?? '…';
      case 'date': return formatValue(v, 'date', null);
      case 'number': case 'currency': return isFinite(Number(v)) ? Number(v).toLocaleString() : v;
      default: return `“${v}”`;
    }
  });
  const values = comparison.values === 'list' ? [shown.join(' or ') || '…'] : shown;
  // One pass, so a typed "{1}" is not filled in again
  let text = comparison.sentence.replace(/\{(\d)\}/g, (_, i) => values[Number(i)] ?? '…');
  if (comparison.values === 'days' && Number(condition.values[0]) === 1) text = text.replace(/ 1 days$/, ' 1 day');
  return `${inSentence(field.label)} ${text}`;
}

/** The query in plain words: "Bookings where status is Booked and nights is more than 2, sorted by check-in". */
export function describeQuery(catalog: Catalog, choices: QueryChoices): string {
  const dataSet = findDataSet(catalog, choices.dataSet);
  if (!dataSet) return '';

  const conditions = choices.conditions.map(c => describeCondition(catalog, choices.dataSet, c)).filter(Boolean);
  let text = dataSet.label;
  if (conditions.length > 1 && choices.match === 'any') text += ` where any of these is true: ${conditions.join('; ')}`;
  else if (conditions.length) text += ` where ${conditions.join(' and ')}`;

  const sort = findField(catalog, choices.dataSet, choices.sortField);
  if (sort) text += `, sorted by ${inSentence(sort.label)}${choices.sortDirection === 'desc' ? ' (descending)' : ''}`;
  return text;
}

// ---------- display ----------

/** The same formatting as the reports (report-view). Money without a currency is a plain number. */
export function formatValue(value: unknown, format: string, currency: string | null): string {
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
    case 'date': {
      const [y, m, d] = String(value).split('-').map(Number);
      return y && m && d ? new Date(y, m - 1, d).toLocaleDateString(undefined, { day: 'numeric', month: 'short', year: 'numeric' }) : String(value);
    }
    default: return String(value);
  }
}

/** The browser's own date as yyyy-MM-dd (not UTC: near midnight that is another day). */
export function localToday(now = new Date()): string {
  return `${now.getFullYear()}-${String(now.getMonth() + 1).padStart(2, '0')}-${String(now.getDate()).padStart(2, '0')}`;
}

// ---------- errors ----------

/** What went wrong: messages for conditions (by their number, starting at 1) and one for the query as a whole. */
export interface QueryProblem { conditions: Record<number, string>; message: string; }

/** Why a sentence could not be turned into a query. */
export interface AskProblem {
  message: string;
  /** Today's assistant messages are used up. The 429 of too many requests is something else. */
  limitReached: boolean;
}

export function readAskProblem(error: unknown): AskProblem {
  const failed = error instanceof HttpErrorResponse ? error : null;
  const reason = failed?.error?.reason;
  const said = failed?.error?.message;
  return {
    message: typeof said === 'string' && said ? said
      : failed?.status === 429 ? 'Too many requests in a short time. Wait a minute and try again.'
      : 'Your question could not be read right now. Please try again or change by hand.',
    limitReached: failed?.status === 429 && (reason === 'limitReached' || reason === 'guestLimitReached')
  };
}

/** @param failure What to say when the API gives no reason. */
export function readProblem(error: unknown, failure = 'The query could not be run. Please try again.'): QueryProblem {
  const failed = error instanceof HttpErrorResponse ? error : null;
  const body = failed?.error;
  const conditions: Record<number, string> = {};
  const other: string[] = [];

  if (failed?.status === 400 && body?.errors) {
    for (const [key, messages] of Object.entries(body.errors as Record<string, string[]>)) {
      const number = /^conditions\[(\d+)\]$/.exec(key)?.[1];
      if (number) conditions[Number(number)] = messages.join(' ');
      else other.push(...messages);
    }
    return { conditions, message: other.join(' ') || 'Check the marked condition and try again.' };
  }

  if (failed?.status === 429) {
    const seconds = Number(failed.headers.get('Retry-After'));
    return { conditions, message: `Too many queries in a short time. Wait ${seconds > 0 ? `${seconds} seconds` : 'a minute'} and run it again.` };
  }
  if (failed?.status === 403) return { conditions, message: body?.message ?? 'You do not have access to this data.' };
  if (failed?.status === 400 && body?.message) return { conditions, message: body.message };
  if (failed?.status === 0) return { conditions, message: 'The server could not be reached. Check your connection and try again.' };
  return { conditions, message: failure };
}

/** The error of a file download, whose reason arrives as a file too. */
export async function readFileError(error: unknown): Promise<unknown> {
  if (!(error instanceof HttpErrorResponse) || !(error.error instanceof Blob)) return error;
  let body: unknown = null;
  try { body = JSON.parse(await error.error.text()); } catch { /* no reason given */ }
  return new HttpErrorResponse({ error: body, status: error.status, statusText: error.statusText, headers: error.headers });
}
