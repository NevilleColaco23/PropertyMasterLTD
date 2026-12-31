import { HttpErrorResponse } from '@angular/common/http';
import {
  Catalog, CatalogChoice, CatalogComparison, CatalogDataSet, CatalogField, ComparisonValues, QueryGroup, QueryRequest, QueryTotal, SavedChoices, SortDirection, Suggestion
} from './query-builder.service';

/** One condition row on the screen. The id stays with the row when others are removed. */
export interface ConditionChoice { id: number; field: string; comparison: string; values: string[]; }

/** What is chosen in "Group and total". The sort field is a group's field, "count" or a total such as "sum_price"; null is the usual order. */
export interface GroupChoices { by: QueryGroup[]; totals: QueryTotal[]; sortField: string | null; sortDirection: SortDirection; }

/** Everything the user has chosen. The choices of the mode that is not on screen are kept, but not run or saved. */
export interface QueryChoices {
  dataSet: string;
  columns: string[];
  match: 'all' | 'any';
  conditions: ConditionChoice[];
  sortField: string | null;
  sortDirection: SortDirection;
  /** "Show only the first", as typed. Empty or not there: everything. */
  limit?: string;
  grouped?: boolean;
  groups?: GroupChoices;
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
  if (query.groupBy?.length && query.totals?.length) {
    const { sortField, sortDirection } = query;
    return {
      ...suggestedChoices({ ...query, groupBy: null, totals: null, sortField: null, sortDirection: 'asc' }), grouped: true,
      groups: { by: query.groupBy.map(g => ({ ...g })), totals: query.totals.map(t => ({ ...t })), sortField, sortDirection }
    };
  }
  return {
    dataSet: query.dataSet,
    columns: [...query.columns],
    match: query.match,
    conditions: query.conditions.map(c => ({ id: ++lastId, field: c.field, comparison: c.comparison, values: [...c.values] })),
    sortField: query.sortField,
    sortDirection: query.sortDirection,
    ...(query.limit ? { limit: String(query.limit) } : {}),
  };
}

// ---------- groups and totals ----------

export interface GroupColumn { key: string; label: string; }

/** The groups and totals of the choices, or null when they are a list. */
export const groupsOf = (choices: QueryChoices): GroupChoices | null => choices.grouped && choices.groups ? choices.groups : null;

/** A field to group by; a date starts with its months. */
export const groupOn = (field: CatalogField): QueryGroup => ({ field: field.key, by: field.type === 'date' ? 'month' : null });

/** What a field is called in a group: "Property" where the field is "Properties". */
export const groupLabel = (field: CatalogField | undefined): string => field?.groupLabel ?? field?.label ?? '';

/** The key of a total's column, as the API names it. */
export const totalKey = (t: QueryTotal): string => t.field ? `${t.kind}_${t.field}` : t.kind;

/** The other mode. What was chosen in it before is still there. */
export function withMode(catalog: Catalog, choices: QueryChoices, grouped: boolean): QueryChoices {
  const dataSet = findDataSet(catalog, choices.dataSet);
  if (!dataSet) return choices;
  if (!grouped) return { ...choices, grouped, columns: choices.columns.length ? choices.columns : startingChoices(dataSet).columns };
  const first = dataSet.fields.find(f => f.canGroup);
  if (!first) return choices;
  return { ...choices, grouped, groups: choices.groups ?? { by: [groupOn(first)], totals: [{ kind: 'count', field: null }], sortField: null, sortDirection: 'asc' } };
}

/** The field the API keeps the money of this query apart by; none without a total of money. */
export function splitOf(catalog: Catalog, dataSet: string, totals: QueryTotal[]): CatalogField | undefined {
  return totals.some(t => findField(catalog, dataSet, t.field)?.type === 'currency')
    ? findField(catalog, dataSet, findDataSet(catalog, dataSet)?.splitField ?? null) : undefined;
}

/** The columns of the groups and totals, which are also what they can be sorted by. */
export function groupColumns(catalog: Catalog, choices: QueryChoices): GroupColumn[] {
  const groups = groupsOf(choices);
  if (!groups) return [];
  const label = (key: string | null) => groupLabel(findField(catalog, choices.dataSet, key));
  const split = splitOf(catalog, choices.dataSet, groups.totals);
  return [
    ...groups.by.map(g => ({ key: g.field, label: label(g.field) })),
    ...(split && groups.by.every(g => g.field !== split.key) ? [{ key: split.key, label: split.label }] : []),
    ...groups.totals.map(t => ({ key: totalKey(t), label: describeTotal(catalog, choices.dataSet, t) }))
  ];
}

/** "Sum of total price", or "Count". */
export function describeTotal(catalog: Catalog, dataSet: string, total: QueryTotal): string {
  const kind = catalog.totals.find(t => t.key === total.kind)?.label ?? total.kind;
  const field = findField(catalog, dataSet, total.field);
  return field ? `${kind} of ${inSentence(field.label)}` : kind;
}

/** What the results are sorted by: the chosen order, or for groups the API's usual one. */
export function sortOf(catalog: Catalog, choices: QueryChoices): { field: string | null; direction: SortDirection } {
  const groups = groupsOf(choices);
  if (!groups) return { field: choices.sortField, direction: choices.sortDirection };
  if (groups.sortField) return { field: groups.sortField, direction: groups.sortDirection };
  if (findField(catalog, choices.dataSet, groups.by[0]?.field)?.type === 'date') return { field: groups.by[0].field, direction: 'asc' };
  return { field: groups.totals.length ? totalKey(groups.totals[0]) : null, direction: 'desc' };
}

export function withSort(choices: QueryChoices, sortField: string | null, sortDirection: SortDirection): QueryChoices {
  const groups = groupsOf(choices);
  return groups ? { ...choices, groups: { ...groups, sortField, sortDirection } } : { ...choices, sortField, sortDirection };
}

// ---------- only the first N ----------

/**
 * The field the API counts the limit for each value of: amounts of different currencies are never ranked against each
 * other. The same rule as the API's LimitSplit; the result then says whether there is more than one of them.
 */
export function limitSplitOf(catalog: Catalog, choices: QueryChoices): CatalogField | undefined {
  if (!choices.limit?.trim()) return undefined;
  const groups = groupsOf(choices), by = sortOf(catalog, choices).field;
  if (!groups) return findField(catalog, choices.dataSet, by)?.type === 'currency'
    ? findField(catalog, choices.dataSet, findDataSet(catalog, choices.dataSet)?.splitField ?? null) : undefined;
  const split = splitOf(catalog, choices.dataSet, groups.totals);
  const byAmount = findField(catalog, choices.dataSet, groups.totals.find(t => totalKey(t) === by)?.field ?? null)?.type === 'currency';
  return split && (byAmount || groups.by.every(g => g.field !== split.key)) ? split : undefined;
}

/** "first", "first 3" or, for each currency (or hotel), "first 3 for each currency". */
export function describeLimit(limit: string, noun: string, per?: CatalogField): string {
  const typed = limit.trim(), number = /^\d+$/.test(typed) ? Number(typed) : null;
  const first = number === 1 ? 'first' : `first ${number === null ? '…' : number.toLocaleString()}`;
  return first + (noun ? ` ${noun}` : '') + (per ? ` for each ${per.isProperty ? 'hotel' : inSentence(per.label)}` : '');
}

/** "booking" for one, "bookings" for any other number; "property" and "properties". */
export const countedAs = (plural: string, count: number): string => count === 1 ? plural.replace(/ies$/, 'y').replace(/s$/, '') : plural;

/** What the rows of the data are: "bookings". Only labels that cannot be counted have a word of their own. */
export const rowsOf = (dataSet: CatalogDataSet | undefined): string =>
  ({ menuAccess: 'menu permissions', activity: 'activity records' } as Record<string, string>)[dataSet?.key ?? ''] ?? (dataSet?.label ?? 'rows').toLowerCase();

// ---------- the period ----------

/** The choices with one more condition at the end, for example the period the API added. */
export const withCondition = (choices: QueryChoices, added: { field: string; comparison: string; values: string[] }): QueryChoices =>
  ({ ...choices, conditions: [...choices.conditions, { ...added, id: ++lastId, values: [...added.values] }] });

/** The choices with the period the API would add. Unchanged when they have one or the data needs none. */
function withPeriod(catalog: Catalog, choices: QueryChoices): QueryChoices {
  const dataSet = findDataSet(catalog, choices.dataSet), field = dataSet?.periodField;
  const usual = dataSet?.defaults.conditions.find(c => c.field === field);
  return !field || !usual || choices.conditions.some(c => c.field === field) ? choices : withCondition(choices, usual);
}

/** Whether both show the same columns of groups, or are both lists: then one can take over the order of the other. */
export function sameShape(a: QueryChoices, b: QueryChoices): boolean {
  const key = (c: QueryChoices) => JSON.stringify([c.dataSet, groupsOf(c)?.by.map(g => [g.field, g.by]), groupsOf(c)?.totals.map(totalKey)]);
  return key(a) === key(b);
}

/** Cancelled rows are in the totals of this query, because no condition says anything about them. */
export function includesCancelled(catalog: Catalog, choices: QueryChoices): boolean {
  const without = findDataSet(catalog, choices.dataSet)?.withoutCancelled;
  return !!without && !!groupsOf(choices) && choices.conditions.every(c => c.field !== without.field);
}

/** The choices without cancelled rows. Null when one more condition cannot do that: with "any" it would add rows. */
export function leaveOutCancelled(catalog: Catalog, choices: QueryChoices): QueryChoices | null {
  const without = findDataSet(catalog, choices.dataSet)?.withoutCancelled;
  if (!without || choices.conditions.length >= catalog.limits.maxConditions || (choices.conditions.length > 1 && choices.match === 'any')) return null;
  return { ...choices, match: 'all', conditions: [...choices.conditions, { ...without, id: ++lastId, values: [...without.values] }] };
}

/** The hotels a condition asks for that are not selected in the app, where the query finds nothing. No selection means all hotels. */
export function hotelsNotSelected(catalog: Catalog, dataSet: string, condition: ConditionChoice, selectedPropertyIds: number[]): CatalogChoice[] {
  const field = findField(catalog, dataSet, condition.field);
  if (!field?.isProperty || selectedPropertyIds.length === 0 || findDataSet(catalog, dataSet)?.scopeNote) return [];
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
  const groups = groupsOf(choices), limit = choices.limit?.trim();
  return {
    dataSet: choices.dataSet,
    columns: groups ? [] : [...choices.columns],
    ...(groups ? { groupBy: groups.by.map(g => ({ ...g })), totals: groups.totals.map(t => ({ ...t })) } : {}),
    match: choices.conditions.length > 1 ? choices.match : 'all',
    conditions: choices.conditions.map(c => {
      const field = findField(catalog, choices.dataSet, c.field);
      const needs = comparisonsOf(catalog, field).find(x => x.key === c.comparison)?.values;
      const isNumber = needs === 'days' || field?.type === 'number' || field?.type === 'currency';
      // An empty box goes as it is: the API answers with a message for that condition
      return { field: c.field, comparison: c.comparison, values: c.values.map(v => isNumber && v !== '' && isFinite(Number(v)) ? Number(v) : v) };
    }),
    sortField: (groups ?? choices).sortField,
    sortDirection: (groups ?? choices).sortDirection,
    ...(limit ? { limit: /^\d+$/.test(limit) ? Number(limit) : limit } : {}),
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
  const { page, pageSize, propertyIds, localDate, ...saved } = buildRequest(catalog, withPeriod(catalog, choices), [], '', 1);
  return saved;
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

function inSentence(label: string): string { return label.charAt(0).toLowerCase() + label.slice(1); }

/** "by source and month of check-in, with count and sum of total price, separately for each currency". */
function describeGroups(catalog: Catalog, dataSet: string, groups: GroupChoices, saysApart: boolean): string {
  const and = (parts: string[]) => parts.length < 2 ? parts.join('') : `${parts.slice(0, -1).join(', ')} and ${parts[parts.length - 1]}`;
  const by = groups.by.map(g => {
    const field = inSentence(groupLabel(findField(catalog, dataSet, g.field)) || '…');
    const period = catalog.periods.find(p => p.key === g.by)?.label;
    return period ? `${inSentence(period)} of ${field}` : field;
  });
  const split = splitOf(catalog, dataSet, groups.totals);
  return ` by ${and(by)}, with ${and(groups.totals.map(t => inSentence(describeTotal(catalog, dataSet, t))))}`
    + (saysApart && split && groups.by.every(g => g.field !== split.key) ? `, separately for each ${inSentence(split.label)}` : '');
}

/** A day without its year, unless that could be misread: more than half a year from today. */
function shortDay(day: string, today: string): string {
  const date = dateOf(day), far = Math.abs(date.getTime() - dateOf(today).getTime()) > 183 * 86_400_000;
  return date.toLocaleDateString(undefined, { day: 'numeric', month: 'short', timeZone: 'UTC', ...(far ? { year: 'numeric' } : {}) });
}
const dateOf = (day: string): Date => new Date(day + 'T00:00:00Z');
const isDay = (day: string): boolean => /^\d{4}-\d{2}-\d{2}$/.test(day) && !isNaN(dateOf(day).getTime());

/** "the room is free from 3 Jan to 6 Jan (3 nights)". The last day is the day of check-out. */
function describeNights(comparison: CatalogComparison, values: string[], today: string): string {
  const typed = Number(values[0]), after = (count: number) => {
    const day = new Date(dateOf(today).getTime() + count * 86_400_000);
    return isNaN(day.getTime()) ? '' : day.toISOString().slice(0, 10);
  };
  let from = today, to = after(1);
  if (comparison.values === 'two') [from, to] = values;
  else if (comparison.values === 'days') to = values[0] !== '' && Number.isInteger(typed) && typed > 0 ? after(typed) : '';
  const count = comparison.values === 'days' ? (to ? typed : NaN) : isDay(from) && isDay(to) ? Math.round((dateOf(to).getTime() - dateOf(from).getTime()) / 86_400_000) : NaN;
  const said: Record<string, string> = {
    from: isDay(from) ? shortDay(from, today) : '…', to: isDay(to) ? shortDay(to, today) : '…',
    nights: count > 0 ? `${count.toLocaleString()} ${count === 1 ? 'night' : 'nights'}` : '… nights'
  };
  return comparison.sentence.replace(/\{(\w+)\}/g, (_, name) => said[name] ?? '…');
}

/** What the rows are that a condition of this query finds: "free rooms". Empty when no condition has a name for them, or with "any". */
export function foundRows(catalog: Catalog, choices: QueryChoices): string {
  if (choices.match === 'any' && choices.conditions.length > 1) return '';
  return choices.conditions.map(c => comparisonsOf(catalog, findField(catalog, choices.dataSet, c.field)).find(x => x.key === c.comparison)?.finds).find(Boolean) ?? '';
}

function describeCondition(catalog: Catalog, dataSet: string, condition: ConditionChoice, today: string): string {
  const field = findField(catalog, dataSet, condition.field);
  const comparison = comparisonsOf(catalog, field).find(c => c.key === condition.comparison);
  if (!field || !comparison) return '';
  if (field.type === 'availability') return describeNights(comparison, condition.values, today);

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

/**
 * The query in plain words: "Bookings where status is Booked and nights is more than 2, sorted by check-in". With a
 * limit: "The first 2 bookings where ...", or "The first 3 groups for each currency: bookings by source, ...".
 * @param today The date "tonight" is about: that of the request, once it was sent.
 * @param limitedPer What the result says about that, once there is one: null when it has only one currency or hotel.
 */
export function describeQuery(catalog: Catalog, choices: QueryChoices, limitedPer?: string | null, today = localToday()): string {
  const dataSet = findDataSet(catalog, choices.dataSet);
  if (!dataSet) return '';

  const described = (of: ConditionChoice[]) => of.map(c => describeCondition(catalog, choices.dataSet, c, today)).filter(Boolean);
  const conditions = described(choices.conditions);
  // The period always applies, also with "any"
  const isPeriod = (c: ConditionChoice) => c.field === dataSet.periodField;
  const period = described(choices.conditions.filter(isPeriod)), others = described(choices.conditions.filter(c => !isPeriod(c)));
  const groups = groupsOf(choices);
  const limit = choices.limit?.trim() ?? '', per = limitedPer === null ? undefined : limitSplitOf(catalog, choices);
  const describedGroups = groups ? describeGroups(catalog, choices.dataSet, groups, !limit) : '';
  let text = dataSet.label + describedGroups;
  if (limit) {
    const noun = groups ? 'groups' : rowsOf(dataSet), one = Number(limit) === 1;
    text = `The ${describeLimit(limit, countedAs(noun, one ? 1 : 2), per)}` + (groups ? `: ${dataSet.label.toLowerCase()}${describedGroups}` : '');
  }
  if (groups && conditions.length) text += ',';
  if (others.length > 1 && choices.match === 'any') text += ` where ${period.map(p => `${p} and `).join('')}any of these is true: ${others.join('; ')}`;
  else if (conditions.length) text += ` where ${conditions.join(' and ')}`;

  // The first ones mean nothing without their order, so with a limit the usual order is said too
  const { field, direction } = limit ? sortOf(catalog, choices) : { field: (groups ?? choices).sortField, direction: (groups ?? choices).sortDirection };
  const sort = groups ? groupColumns(catalog, choices).find(c => c.key === field) : findField(catalog, choices.dataSet, field);
  if (sort) text += `, sorted by ${inSentence(sort.label)}${direction === 'desc' ? ' (descending)' : ''}`;
  else if (limit && !groups) text += ', newest first';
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
    case 'month': {
      const [y, m] = String(value).split('-').map(Number);
      return new Date(y, m - 1, 1).toLocaleDateString(undefined, { month: 'short', year: 'numeric' });
    }
    case 'date': {
      const [y, m, d] = String(value).split('-').map(Number);
      return y && m && d ? new Date(y, m - 1, d).toLocaleDateString(undefined, { day: 'numeric', month: 'short', year: 'numeric' }) : String(value);
    }
    case 'datetime': {
      // As the API says it, never moved to the browser's time zone
      const [date, time] = String(value).split(' ');
      return time ? `${formatValue(date, 'date', null)}, ${time}` : formatValue(date, 'date', null);
    }
    default: return String(value);
  }
}

/** The name of a group; rows without a value are a group too. */
export const formatGroup = (value: unknown, format: string): string => formatValue(value, format, null) || '(blank)';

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
