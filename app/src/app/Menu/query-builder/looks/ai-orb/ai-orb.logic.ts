import { formatGroup, formatValue, localToday } from '../../query-builder.logic';
import { QueryColumn, QueryRow } from '../../query-builder.service';
import { PictureGrouping, PictureInput, PicturePage } from '../look-picture';

export const MAX_MARKS = 24;
/** More days than this are not shown as days. */
export const MAX_DAYS = 14;
const DAY = 86_400_000;

/** What the middle says. */
export interface Middle { number: string; text: string; }

export interface Mark {
  /** The row it stands for; null for the rest of the groups. */
  row: QueryRow | null;
  label: string;
  /** Its value next to the label, when the picture shows values. */
  value: string;
  middle: Middle;
  /** Where it is on the ring, from 0 to 1. A share goes from one to the other; a mark is in the middle of them. */
  from: number;
  to: number;
  /** The length of a mark, 0 to 1. */
  size: number;
  negative: boolean;
}
export interface Day { label: string; from: number; to: number; busy: boolean; }

export interface Ring {
  kind: 'ring' | 'days' | 'shares' | 'values';
  title: string;
  note: string;
  middle: Middle;
  marks: Mark[];
  days: Day[];
  /** The middle for a row, also for one without a mark. */
  about: (row: QueryRow) => Middle;
}

const lower = (text: string) => text.replace(/^./, c => c.toLowerCase());
const sentence = (...parts: (string | false)[]) => parts.filter(Boolean).join(' ');

/** A value, and "no currency" for an amount without one: money never stands alone. */
function amount(value: unknown, column: QueryColumn, currency: string | null): { value: string; missing: string } {
  return { value: formatValue(value, column.format, currency), missing: column.format === 'currency' && !currency ? ', no currency' : '' };
}

// ---------- a list ----------

/** The days from the first to the last check-in of the page; null when a row has none or there are too many. */
function daysOf(page: PicturePage, dayColumn: string): string[] | null {
  if (!page.columns.some(c => c.key === dayColumn)) return null;
  const dates = page.rows.map(r => String(r[dayColumn] ?? '').slice(0, 10)).sort();
  const first = Date.parse(dates[0]), count = (Date.parse(dates[dates.length - 1]) - first) / DAY + 1;
  if (!(count <= MAX_DAYS)) return null;
  return Array.from({ length: count }, (_, i) => new Date(first + i * DAY).toISOString().slice(0, 10));
}

function dayLabel(day: string): string {
  if (day === localToday()) return 'Today';
  const [y, m, d] = day.split('-').map(Number);
  return new Date(y, m - 1, d).toLocaleDateString(undefined, { day: 'numeric', month: 'short' });
}

function listRing(input: PictureInput, page: PicturePage): Ring {
  const { columns, rows } = page, { currencyKey, roomColumn, dayColumn, hotels, total, noun } = input;
  const money = columns.find(c => c.format === 'currency'), hasRoom = columns.some(c => c.key === roomColumn);
  const currency = (row: QueryRow) => currencyKey ? String(row[currencyKey] ?? '') || null : null;
  const name = (row: QueryRow) => {
    if (hasRoom && row[roomColumn]) return `Room ${row[roomColumn]}`;
    const first = columns.find(c => c.format !== 'currency' && formatValue(row[c.key], c.format, null));
    return first ? formatValue(row[first.key], first.format, null) : '';
  };
  const about = (row: QueryRow): Middle => {
    const value = money && row[money.key];
    if (!money || value === null || value === undefined) return { number: name(row), text: '' };
    const shown = amount(value, money, currency(row));
    return { number: shown.value, text: sentence(`${money.label}${shown.missing}`, name(row) && `· ${name(row)}`) };
  };

  const shown = rows.slice(0, MAX_MARKS), days = shown.length ? daysOf(page, dayColumn) : null;
  // Lengths are compared, so they need amounts of one currency. Without a currency, two hotels can mean different ones
  const paid = money ? shown.filter(r => typeof r[money.key] === 'number') : [], currencies = new Set(paid.map(currency));
  const comparable = paid.length > 0 && currencies.size === 1 && (!currencies.has(null) || hotels.length === 1);
  const highest = comparable ? Math.max(...paid.map(r => Math.abs(r[money!.key] as number))) : 0;

  const places = days ? inDays(shown, days, dayColumn) : null;
  return {
    kind: days ? 'days' : 'ring', title: '', days: places?.days ?? [], about,
    note: sentence(total > shown.length && `${shown.length} of ${total.toLocaleString()} shown.`, currencies.size > 1 && 'Different currencies, so all marks have the same length.'),
    middle: { number: total.toLocaleString(), text: noun },
    marks: shown.map((row, i) => {
      const value = money ? row[money.key] : null;
      return {
        row, label: name(row).replace(/^Room /, ''), value: '', middle: about(row), from: places ? places.at[i] : i / shown.length, to: places ? places.at[i] : i / shown.length,
        size: !comparable ? 0.5 : highest > 0 && typeof value === 'number' ? Math.abs(value) / highest : 0, negative: typeof value === 'number' && value < 0
      };
    })
  };
}

/** Each day has a part of the ring, wider when it has more marks. */
function inDays(rows: QueryRow[], days: string[], dayColumn: string): { days: Day[]; at: number[] } {
  const of = rows.map(r => days.indexOf(String(r[dayColumn]).slice(0, 10))), counts = days.map((_, d) => of.filter(x => x === d).length);
  const whole = counts.reduce((sum, c) => sum + Math.max(1, c), 0), used = days.map(() => 0);
  let from = 0;
  const parts = days.map((day, d): Day => ({ label: dayLabel(day), from, to: from += Math.max(1, counts[d]) / whole, busy: counts[d] > 0 }));
  return { days: parts, at: of.map(d => parts[d].from + (used[d]++ + 0.5) / counts[d] * (parts[d].to - parts[d].from)) };
}

// ---------- groups ----------

function groupRing(input: PictureInput, grouping: PictureGrouping): Ring | null {
  const { rows, by, totals, split, hasMore, noShares } = grouping, { currencyKey } = input;
  const splitValue = (row: QueryRow) => split ? String(row[split.key] ?? '') : '';
  const own = !!split && by.some(c => c.key === split.key);
  const splits = split ? [...new Set(rows.map(splitValue))] : [];
  // One group for each currency: their amounts cannot be compared with each other, a count can
  const total = totals.find(t => t.column.format !== 'currency' || !(own && by.length === 1 && splits.length > 1));
  if (!total) return null;

  // One currency at a time, a real one first. A count of groups that are not divided by currency has nothing to choose
  const divided = !!split && (!own || total.column.format === 'currency'), chosen = splits.find(s => s) ?? '';
  const currency = (row: QueryRow) => split && split.key === currencyKey ? splitValue(row) || null : null;
  const name = (row: QueryRow) => by.map(c => formatGroup(row[c.key], c.format)).join(', ');
  const about = (row: QueryRow): Middle => {
    const shown = amount(row[total.column.key], total.column, currency(row));
    return { number: shown.value || '–', text: name(row) + shown.missing };
  };

  const values = rows.filter(r => !divided || splitValue(r) === chosen)
    .flatMap(row => typeof row[total.column.key] === 'number' ? [{ row, value: row[total.column.key] as number }] : []).sort((a, b) => b.value - a.value);
  const whole = values.reduce((sum, v) => sum + v.value, 0);
  const shares = (total.kind === 'count' || total.kind === 'sum') && !hasMore && !noShares && whole > 0 && values.every(v => v.value >= 0);
  const top = values.slice(0, shares && values.length > MAX_MARKS ? MAX_MARKS - 1 : MAX_MARKS), rest = values.length - top.length;
  if (by[0].format !== 'text') {
    const order = ({ row }: { row: QueryRow }) => by.map(c => String(row[c.key] ?? '')).join('\n');
    top.sort((a, b) => a.row[by[0].key] === null ? -1 : b.row[by[0].key] === null ? 1 : order(a).localeCompare(order(b), undefined, { numeric: true }));
  }

  const one = values[0]?.row ?? null;
  const unknown = !!one && total.column.format === 'currency' && !currency(one) ? ' (no currency)' : '';
  const base = {
    title: `${total.column.label}${unknown} by ${by.map(c => lower(c.label)).join(' and ')}`, about, days: [],
    note: sentence(
      rest > 0 && (shares ? `The ${top.length} largest of ${values.length.toLocaleString()}, and the others together.` : `The ${top.length} largest of ${hasMore ? 'the first ' : ''}${values.length.toLocaleString()}.`),
      divided && splits.length > 1 && `${split!.label}: only ${formatGroup(chosen, 'text')} here.`)
  };
  if (!shares) {
    const highest = Math.max(0, ...top.map(v => Math.abs(v.value)));
    return {
      ...base, kind: 'values', middle: { number: input.total.toLocaleString(), text: input.noun },
      marks: top.map(({ row, value }, i) => ({
        row, label: name(row), value: about(row).number, middle: about(row), from: i / top.length, to: i / top.length, size: highest > 0 ? Math.abs(value) / highest : 0, negative: value < 0
      }))
    };
  }

  const all = amount(whole, total.column, one && currency(one));
  let from = 0;
  const share = (row: QueryRow | null, label: string, value: number, middle: Middle): Mark =>
    ({ row, label, value: percent(value / whole), middle: { ...middle, text: `${middle.text} · ${percent(value / whole)}` }, from, to: from += value / whole, size: 1, negative: false });
  const marks = top.map(({ row, value }) => share(row, name(row), value, about(row)));
  if (rest > 0) {
    const others = values.slice(top.length).length, left = whole - top.reduce((sum, v) => sum + v.value, 0), shown = amount(left, total.column, one && currency(one));
    marks.push(share(null, `${others.toLocaleString()} others`, left, { number: shown.value, text: `${others.toLocaleString()} others${shown.missing}` }));
  }
  return { ...base, kind: 'shares', middle: { number: all.value, text: total.column.label + all.missing }, marks };
}

const percent = (part: number): string => part > 0 && part < 0.01 ? '<1%' : `${Math.round(part * 100)}%`;

/** What the orb has around it; null when the amounts of these groups cannot be compared. Without results it has nothing. */
export function ringOf(input: PictureInput, page: PicturePage): Ring | null {
  const { grouped, grouping, total, noun } = input;
  if (!page.rows.length && !(grouping?.rows.length)) return { kind: 'ring', title: '', note: '', middle: { number: total.toLocaleString(), text: noun }, marks: [], days: [], about: () => ({ number: '', text: '' }) };
  if (!grouped) return listRing(input, page);
  return grouping?.by.length ? groupRing(input, grouping) : null;
}

/** A label that has to fit in a small place. */
export const short = (text: string, longest: number): string => text.length > longest ? `${text.slice(0, longest - 1).trimEnd()}…` : text;
