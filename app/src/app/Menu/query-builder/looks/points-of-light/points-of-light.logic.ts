import { countedAs, formatGroup, formatValue, localToday } from '../../query-builder.logic';
import { QueryColumn, QueryRow } from '../../query-builder.service';
import { PictureGrouping, PictureInput, PicturePage } from '../look-picture';

/** Points that stand for something. The dim ones in the background are not counted. */
export const MAX_POINTS = 300;
export const MAX_GROUPS = 24;
/** More days than this are not shown as days. */
export const MAX_DAYS = 62;
const DAY = 86_400_000;

/** The line at the top: the whole result, or what is selected. */
export interface Headline { number: string; text: string; }

/** A row or a group. */
export interface Mark {
  row: QueryRow;
  /** Its place from left to right. */
  slot: number;
  /** How many points it has. Only a group with a count has more than one, or none. */
  points: number;
  /** What its height shows; null when the points are only stacked. */
  amount: number | null;
  /** The amount as text next to its point. */
  value: string;
  headline: Headline;
}
/** What is below a place: a name, and for a block of points its exact number. */
export interface Slot { label: string; count: string; }

export interface Chart {
  kind: 'rows' | 'days' | 'blocks' | 'values';
  /** The places are days, or groups by date. */
  dates: boolean;
  /** The points only lie on each other: their height is no amount. */
  stacked: boolean;
  title: string;
  note: string;
  headline: Headline;
  slots: Slot[];
  marks: Mark[];
  /** The text at the zero line. */
  zero: string;
  /** The headline for a row, also for one without a point. */
  about: (row: QueryRow) => Headline;
}

const lower = (text: string) => text.replace(/^./, c => c.toLowerCase());
const upper = (text: string) => text.replace(/^./, c => c.toUpperCase());
const sentence = (...parts: (string | false)[]) => parts.filter(Boolean).join(' ');
const missingNote = (count: number, column: QueryColumn) => count > 0 && `${count.toLocaleString()} ${count === 1 ? 'has' : 'have'} no ${lower(column.label)}.`;
/** Money never stands alone. */
const lacksCurrency = (column: QueryColumn, currency: string | null) => column.format === 'currency' && !currency;

// ---------- a list ----------

/** The days from the first to the last check-in; null when a row has none or there are too many. */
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

function listChart(input: PictureInput, page: PicturePage): Chart {
  const { columns, rows } = page, { currencyKey, roomColumn, dayColumn, hotels, total, noun } = input;
  const money = columns.find(c => c.format === 'currency'), hasRoom = columns.some(c => c.key === roomColumn);
  const currency = (row: QueryRow) => currencyKey ? String(row[currencyKey] ?? '') || null : null;
  const name = (row: QueryRow) => {
    if (hasRoom && row[roomColumn]) return `Room ${row[roomColumn]}`;
    const first = columns.find(c => c.format !== 'currency' && formatValue(row[c.key], c.format, null));
    return first ? formatValue(row[first.key], first.format, null) : '';
  };
  const about = (row: QueryRow): Headline => {
    const value = money && row[money.key];
    if (!money || value === null || value === undefined) return { number: name(row), text: money ? `no ${lower(money.label)}` : '' };
    return { number: formatValue(value, 'currency', currency(row)), text: sentence(`${money.label}${currency(row) ? '' : ', no currency'}`, name(row) && `· ${name(row)}`) };
  };

  // Heights are compared, so they need amounts of one currency. Without a currency, two hotels can mean different ones
  const paid = money ? rows.filter(r => typeof r[money.key] === 'number') : [], currencies = new Set(paid.map(currency));
  const comparable = paid.length > 0 && currencies.size === 1 && (!currencies.has(null) || hotels.length === 1);
  const one = comparable ? currency(paid[0]) : null;
  const shown = (comparable ? paid : rows).slice(0, MAX_POINTS), days = daysOf(page, dayColumn);
  const slots = days ? days.map(dayLabel) : comparable ? shown.map(r => name(r).replace(/^Room /, '')) : [''];
  const byDay = days ? `by ${lower(columns.find(c => c.key === dayColumn)!.label)}` : '';

  return {
    kind: days ? 'days' : 'rows', dates: !!days, stacked: !comparable, about,
    title: comparable ? sentence(money!.label, lacksCurrency(money!, one) && '(no currency)', byDay) : upper(byDay),
    note: sentence(
      total > shown.length && `${shown.length.toLocaleString()} of ${total.toLocaleString()} shown.`,
      !!money && missingNote(rows.length - paid.length, money),
      paid.length > 0 && !comparable && `${currencies.size > 1 ? 'Different currencies' : 'Amounts of several hotels without a currency'}, so the height does not show the amount.`),
    headline: { number: total.toLocaleString(), text: noun },
    slots: slots.map(label => ({ label, count: '' })),
    zero: comparable ? formatValue(0, 'currency', one) : '',
    marks: shown.map((row, i) => ({
      row, slot: days ? days.indexOf(String(row[dayColumn]).slice(0, 10)) : comparable ? i : 0, points: 1,
      amount: comparable ? row[money!.key] as number : null, value: comparable ? formatValue(row[money!.key], 'currency', one) : '', headline: about(row)
    }))
  };
}

// ---------- groups ----------

/** How many points each group gets: one for each booking, or a share of all points. A group that has something always has a point. */
export function pointsFor(counts: number[], most = MAX_POINTS): number[] {
  const whole = counts.reduce((sum, c) => sum + c, 0);
  if (whole <= most) return counts;
  const points = counts.map(c => c > 0 ? Math.max(1, Math.floor(c / whole * most)) : 0);
  // Small groups were rounded up, so the largest ones give some back
  for (let over = points.reduce((sum, p) => sum + p, 0) - most; over > 0; over--) points[points.indexOf(Math.max(...points))]--;
  return points;
}

/** "1 point is about 4 bookings." */
function scaleNote(whole: number, points: number, counted: string): string {
  if (whole <= points) return '';
  const each = whole / points, about = each < 10 ? Math.round(each * 10) / 10 : Math.round(each);
  return about > 1 ? `1 point is about ${about.toLocaleString()} ${counted}.` : `${points.toLocaleString()} points for ${whole.toLocaleString()} ${counted}.`;
}

function groupChart(input: PictureInput, grouping: PictureGrouping): Chart | null {
  const { rows, by, totals, split, hasMore } = grouping, { currencyKey, counted } = input;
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
  const blocks = total.kind === 'count', { column } = total;
  const about = (row: QueryRow): Headline => {
    const value = row[column.key], number = formatValue(value, column.format, currency(row)) || '–';
    if (blocks) return { number, text: `${countedAs(counted, value === 1 ? 1 : 2)} · ${name(row)}` };
    return { number, text: name(row) + (lacksCurrency(column, currency(row)) ? ', no currency' : '') };
  };

  const here = rows.filter(r => !divided || splitValue(r) === chosen);
  const values = here.flatMap(row => typeof row[column.key] === 'number' ? [{ row, value: row[column.key] as number }] : []).sort((a, b) => b.value - a.value);
  const top = values.slice(0, MAX_GROUPS), one = top.length ? currency(top[0].row) : null;
  // Dates and numbers keep their own order
  if (by[0].format !== 'text') {
    const order = ({ row }: { row: QueryRow }) => by.map(c => String(row[c.key] ?? '')).join('\n');
    top.sort((a, b) => a.row[by[0].key] === null ? -1 : b.row[by[0].key] === null ? 1 : order(a).localeCompare(order(b), undefined, { numeric: true }));
  }
  const points = blocks ? pointsFor(top.map(v => v.value)) : top.map(() => 1), sum = (all: number[]) => all.reduce((a, b) => a + b, 0);

  return {
    kind: blocks ? 'blocks' : 'values', dates: by.length === 1 && by[0].format === 'date', stacked: blocks, about,
    title: sentence(blocks ? upper(counted) : column.label, top.length > 0 && lacksCurrency(column, one) && '(no currency)', `by ${by.map(c => lower(c.label)).join(' and ')}`),
    note: sentence(
      values.length > top.length && `The ${top.length} largest of ${hasMore ? 'the first ' : ''}${here.length.toLocaleString()}.`,
      blocks && scaleNote(sum(top.map(v => v.value)), sum(points), counted),
      missingNote(here.length - values.length, column),
      divided && splits.length > 1 && `${split!.label}: only ${formatGroup(chosen, 'text')} here.`),
    headline: { number: `${hasMore ? 'More than ' : ''}${input.total.toLocaleString()}`, text: input.noun },
    slots: top.map(({ row }) => ({ label: name(row), count: blocks ? about(row).number : '' })),
    zero: formatValue(0, column.format, one),
    marks: top.map(({ row, value }, i) => ({ row, slot: i, points: points[i], amount: blocks ? null : value, value: blocks ? '' : about(row).number, headline: about(row) }))
  };
}

/** What the points become; null when the amounts of these groups cannot be compared. Without results there are none. */
export function chartOf(input: PictureInput, page: PicturePage): Chart | null {
  const { grouped, grouping, total, noun } = input;
  if (!page.rows.length && !grouping?.rows.length)
    return { kind: 'rows', dates: false, stacked: true, title: '', note: '', headline: { number: total.toLocaleString(), text: noun }, slots: [], marks: [], zero: '', about: () => ({ number: '', text: '' }) };
  if (!grouped) return listChart(input, page);
  return grouping?.by.length ? groupChart(input, grouping) : null;
}
