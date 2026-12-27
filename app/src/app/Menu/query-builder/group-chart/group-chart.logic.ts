import { QueryColumn, QueryRow } from '../query-builder.service';

export const MAX_BARS = 20;
/** More periods than this are not filled in: one wrong year in a booking would make a line of a million days. */
const MAX_PERIODS = 2000;

export type ChartValue = string | number | null;

export interface ChartPoint { group: ChartValue; value: number | null; }

export interface ChartPoints {
  points: ChartPoint[];
  /** How many groups with a value there are, also those that did not get a bar. */
  groups: number;
  /** Rows without a date have no place on a line. */
  withoutDate: boolean;
  /** Periods without data could not be filled in. */
  gapsHidden: boolean;
}

/** The first day of every period from the first to the last, as the API gives them. */
function periods(first: string, last: string, by: string): string[] | null {
  const [y, m, d] = first.split('-').map(Number);
  const days: string[] = [];
  for (let i = 0; ; i++) {
    if (i > MAX_PERIODS) return null;
    const at = new Date(by === 'month' ? Date.UTC(y, m - 1 + i, 1) : Date.UTC(y, m - 1, d + i * (by === 'week' ? 7 : 1))).toISOString().slice(0, 10);
    if (at > last) return days;
    days.push(at);
  }
}

/**
 * The points of a line in the order of time. A period without data is 0 for a count or a sum, and a gap for the others.
 * When the API did not give every group, it is a gap too: nobody knows whether it is empty.
 * @param all The rows of every currency, so the line has the same dates for each.
 */
export function linePoints(rows: QueryRow[], all: QueryRow[], group: QueryColumn, total: QueryColumn, by: string, hasMore: boolean): ChartPoints {
  const value = (row: QueryRow) => row[total.key] as number | null ?? null;
  const dated = rows.filter(r => r[group.key]).sort((a, b) => String(a[group.key]).localeCompare(String(b[group.key])));
  const withoutDate = dated.length < rows.length;
  const dates = all.map(r => r[group.key]).filter(Boolean).map(String).sort();
  const whole = dates.length ? periods(dates[0], dates[dates.length - 1], by) : [];
  if (!whole) return { points: dated.map(r => ({ group: String(r[group.key]), value: value(r) })), groups: dated.length, withoutDate, gapsHidden: true };

  const empty = !hasMore && /^(count$|sum_)/.test(total.key) ? 0 : null;
  const known = new Map(dated.map(r => [String(r[group.key]), value(r)]));
  return { points: whole.map(day => ({ group: day, value: known.has(day) ? known.get(day)! : empty })), groups: dated.length, withoutDate, gapsHidden: false };
}

/** The highest bars first. Groups that are numbers, such as nights, keep their own order. A group without a value has no bar. */
export function barPoints(rows: QueryRow[], group: QueryColumn, total: QueryColumn): ChartPoints {
  const points = rows.map(r => ({ group: r[group.key] ?? null, value: r[total.key] as number | null ?? null }))
    .filter(p => p.value !== null).sort((a, b) => b.value! - a.value!);
  const top = points.slice(0, MAX_BARS);
  if (group.format === 'number') top.sort((a, b) => (a.group === null ? -1 : b.group === null ? 1 : Number(a.group) - Number(b.group)));
  return { points: top, groups: points.length, withoutDate: false, gapsHidden: false };
}
