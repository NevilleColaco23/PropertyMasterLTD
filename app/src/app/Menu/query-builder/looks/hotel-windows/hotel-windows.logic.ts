import { formatGroup, formatValue } from '../../query-builder.logic';
import { ChartValue } from '../../group-chart/group-chart.logic';
import { PictureGroups } from '../look-picture';

export const MAX_ROOMS = 80;
export const MAX_BARS = 12;
/** Windows on a floor when the codes do not say which floor it is. */
const SPREAD = 8;

export interface Floor { label: string; rooms: string[]; }

/** Room codes are compared as Rooms Master does: without spaces around them and without a difference in capitals. */
export const roomKey = (code: unknown): string => String(code ?? '').trim().toUpperCase();

const byNumber = (a: string, b: string) => a.localeCompare(b, undefined, { numeric: true });

/**
 * The building, top floor first. 204 is on floor 2 and 1203 on floor 12; other codes share one extra row. When those are
 * more than half of the rooms, the codes say nothing about floors, and the rooms fill floors without a number.
 */
export function floorsOf(codes: string[]): Floor[] {
  const rooms = [...new Set(codes.map(roomKey))].filter(Boolean).sort(byNumber);
  const fits = (code: string) => /^\d{3,4}$/.test(code);
  const others = rooms.filter(r => !fits(r));

  if (others.length > rooms.length / 2) {
    const floors: Floor[] = [];
    for (let i = 0; i < rooms.length; i += SPREAD) floors.unshift({ label: '', rooms: rooms.slice(i, i + SPREAD) });
    return floors;
  }

  const floors = new Map<number, string[]>();
  for (const room of rooms.filter(fits)) {
    const floor = Math.floor(Number(room) / 100);
    floors.set(floor, [...(floors.get(floor) ?? []), room]);
  }
  const numbered = [...floors].sort(([a], [b]) => b - a).map(([floor, on]) => ({ label: String(floor), rooms: on }));
  return others.length ? [...numbered, { label: '', rooms: others }] : numbered;
}

export interface Bar { label: string; amount: string; /** 0 to 1 */ part: number; }
export interface Bars { title: string; note: string; bars: Bar[]; }

/** The highest groups of the first total, in one currency. Dates and numbers keep their own order. */
export function barsOf(groups: PictureGroups): Bars {
  const { rows, group, totals: [total], split, currencyKey } = groups;
  const splits = split ? [...new Set(rows.map(r => String(r[split.key] ?? '')))] : [];
  const chosen = splits.find(s => s) ?? '';
  const values = rows.filter(r => !split || String(r[split.key] ?? '') === chosen)
    .map(r => ({ group: r[group.key] as ChartValue ?? null, value: r[total.key] as number | null ?? null }))
    .filter((p): p is { group: ChartValue; value: number } => p.value !== null).sort((a, b) => b.value - a.value);
  const top = values.slice(0, MAX_BARS);
  if (group.format !== 'text') top.sort((a, b) => a.group === null ? -1 : b.group === null ? 1 : byNumber(String(a.group), String(b.group)));

  const highest = Math.max(...top.map(p => p.value), 0);
  const currency = split && split.key === currencyKey ? chosen || null : null;
  const notes = [
    values.length > top.length ? `The ${top.length} highest of ${values.length.toLocaleString()}.` : '',
    splits.length > 1 ? `${split!.label}: only ${formatGroup(chosen, 'text')} here.` : ''
  ];
  return {
    title: `${total.label}${split ? ` (${chosen || 'blank'})` : ''} by ${group.label.replace(/^./, c => c.toLowerCase())}`,
    note: notes.filter(Boolean).join(' '),
    bars: top.map(p => ({ label: formatGroup(p.group, group.format), amount: formatValue(p.value, total.format, currency), part: highest > 0 ? Math.max(0, p.value) / highest : 0 }))
  };
}
