import { formatGroup, formatValue } from '../../query-builder.logic';
import { QueryColumn, QueryRow } from '../../query-builder.service';
import { PictureInput, PicturePage } from '../look-picture';

export const MAX_CARDS = 12;
/** Fields next to the name and the amount. */
const MAX_LINES = 2;

export interface CardLine { label: string; value: string; }

/** What is on the front of a card. Everything on it is also in the table. */
export interface CardFace {
  label: string;
  name: string;
  lines: CardLine[];
  /** The amount, or the count of a group. Null when the table has none. */
  main: CardLine | null;
  /** Below the amount: "no currency", or its share of the whole. */
  note: string;
  /** The length of the bar, 0 to 1. Null when these amounts cannot be compared. */
  part: number | null;
}
export interface Deck { faces: CardFace[]; note: string; }

const NO_CURRENCY = 'no currency';
const percent = (part: number): string => part > 0 && part < 0.01 ? '<1%' : `${Math.round(part * 100)}%`;

/** The cards for the first rows or groups of the table's page. */
export function deckOf(input: PictureInput, page: PicturePage): Deck {
  const { grouping, grouped, total } = input, rows = page.rows.slice(0, MAX_CARDS);
  const faces = grouped && grouping ? groupFaces(input, rows) : listFaces(input, page, rows);
  return { faces, note: total > faces.length && faces.length ? `${faces.length} of ${grouping?.hasMore ? 'more than ' : ''}${total.toLocaleString()} shown` : '' };
}

const currencyOf = ({ currencyKey }: PictureInput, row: QueryRow): string | null => currencyKey ? String(row[currencyKey] ?? '') || null : null;

/**
 * The amounts, when each row has one and they can be compared: none is below 0 and they have the same currency.
 * Without a currency, two hotels can mean different ones.
 */
function comparable(input: PictureInput, rows: QueryRow[], column: QueryColumn): number[] | null {
  const values = rows.map(r => r[column.key]);
  if (!values.every((v): v is number => typeof v === 'number' && v >= 0)) return null;
  if (column.format === 'currency') {
    const currencies = new Set(rows.map(r => currencyOf(input, r)));
    if (currencies.size > 1 || (currencies.has(null) && input.hotels.length !== 1)) return null;
  }
  return values;
}

/** A value as text. Money never stands alone. */
function valueOf(input: PictureInput, row: QueryRow, column: QueryColumn): { value: string; missing: string } {
  const currency = currencyOf(input, row), value = formatValue(row[column.key], column.format, currency);
  return { value: value || '–', missing: value && column.format === 'currency' && !currency ? NO_CURRENCY : '' };
}

function lineOf(input: PictureInput, row: QueryRow, column: QueryColumn): CardLine {
  const { value, missing } = valueOf(input, row, column);
  return { label: column.label, value: missing ? `${value} ${missing}` : value };
}

function partsOf(input: PictureInput, rows: QueryRow[], column: QueryColumn | undefined): number[] | null {
  const values = column ? comparable(input, rows, column) : null, highest = Math.max(0, ...values ?? []);
  return values && highest > 0 ? values.map(v => v / highest) : null;
}

function listFaces(input: PictureInput, { columns }: PicturePage, rows: QueryRow[]): CardFace[] {
  const money = columns.find(c => c.format === 'currency'), others = columns.filter(c => c.format !== 'currency' && c.key !== input.currencyKey);
  const text = (row: QueryRow, column: QueryColumn) => formatValue(row[column.key], column.format, null);
  const parts = partsOf(input, rows, money);
  return rows.map((row, i): CardFace => {
    const filled = others.filter(c => text(row, c)), title = filled.find(c => c.key === input.roomColumn) ?? filled[0];
    const main = money && valueOf(input, row, money);
    return {
      label: title?.label ?? '', name: title ? text(row, title) : '',
      lines: filled.filter(c => c !== title).slice(0, MAX_LINES).map(c => ({ label: c.label, value: text(row, c) })),
      main: main ? { label: money.label, value: main.value } : null, note: main?.missing ?? '', part: parts?.[i] ?? null
    };
  });
}

function groupFaces(input: PictureInput, rows: QueryRow[]): CardFace[] {
  const { rows: all, by, totals, split, hasMore, noShares } = input.grouping!;
  const main = totals.find(t => t.column.format === 'currency') ?? totals[0];
  // Shares need every group, and parts that make a whole
  const values = main && !hasMore && !noShares && (main.kind === 'count' || main.kind === 'sum') ? comparable(input, all, main.column) : null;
  const whole = values?.reduce((sum, v) => sum + v, 0) ?? 0, parts = partsOf(input, rows, main?.column);
  // Groups that are divided by hotel say which one
  const divider = split && split.key !== input.currencyKey && !by.some(c => c.key === split.key) ? split : null;
  return rows.map((row, i): CardFace => {
    const shown = main && valueOf(input, row, main.column), share = whole > 0 ? (row[main!.column.key] as number) / whole : null;
    return {
      label: by.map(c => c.label).join(', '), name: by.map(c => formatGroup(row[c.key], c.format)).join(', '),
      lines: [
        ...(divider ? [{ label: divider.label, value: formatGroup(row[divider.key], divider.format) }] : []),
        ...totals.filter(t => t !== main).map(t => lineOf(input, row, t.column))
      ].slice(0, MAX_LINES),
      main: shown ? { label: main.column.label, value: shown.value } : null,
      note: [shown?.missing, share !== null && `${percent(share)} of the total`].filter(Boolean).join(' · '),
      part: share ?? parts?.[i] ?? null
    };
  });
}
