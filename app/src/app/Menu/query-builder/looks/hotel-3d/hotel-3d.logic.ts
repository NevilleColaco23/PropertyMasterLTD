import { ChartValue } from '../../group-chart/group-chart.logic';
import { formatGroup, formatValue } from '../../query-builder.logic';
import { Floor, roomKey } from '../hotel-windows/hotel-windows.logic';
import { PictureGroups, PictureInput } from '../look-picture';

export const MAX_TOWERS = 8;
/** Rooms with a label. More would cover each other. */
export const MAX_LABELS = 12;
/** Rooms next to each other, along the front and round the corner. A longer floor gets another row. */
const LONGEST_ROW = 24;
export const ROOM_HEIGHT = 0.94, GROUND_HEIGHT = 1.2;

export interface Place { room: string; x: number; y: number; z: number; side: boolean; }
/** The hotel's measures; a room is 1 wide. */
export interface Building { width: number; depth: number; height: number; places: Place[]; }

/** Two thirds of a floor are along the front, the rest is round the corner. */
export function buildingOf(floors: Floor[]): Building {
  const rows: string[][] = [];
  for (const floor of [...floors].reverse())   // from the ground up
    for (let i = 0; i < floor.rooms.length; i += LONGEST_ROW) rows.push(floor.rooms.slice(i, i + LONGEST_ROW));

  const longest = Math.max(0, ...rows.map(r => r.length));
  const front = longest <= 3 ? longest : Math.ceil(longest * 2 / 3);
  const width = Math.max(3, front), depth = Math.max(3, longest - front);
  const places = rows.flatMap((rooms, row) => rooms.map((room, i): Place => {
    const y = GROUND_HEIGHT + (row + 0.5) * ROOM_HEIGHT;
    return i < front ? { room, x: i + 0.5 - front / 2, y, z: depth / 2, side: false } : { room, x: width / 2, y, z: depth / 2 - 0.5 - (i - front), side: true };
  }));
  return { width, depth, height: GROUND_HEIGHT + rows.length * ROOM_HEIGHT, places };
}

const noCurrency = 'no currency';
/** Longer names of groups are cut in the picture; the table has them whole. */
const short = (name: string) => name.length > 18 ? `${name.slice(0, 17).trimEnd()}…` : name;

export interface Tower { label: string; /** 0 to 1 */ part: number; }
export interface Towers { title: string; note: string; towers: Tower[]; }

/** The largest groups of the first total, in one currency. Dates and numbers keep their own order. */
export function towersOf(groups: PictureGroups): Towers {
  const { rows, group, totals: [total], split, currencyKey } = groups;
  const splits = split ? [...new Set(rows.map(r => String(r[split.key] ?? '')))] : [];
  const chosen = splits.find(s => s) ?? '';
  const values = rows.filter(r => !split || String(r[split.key] ?? '') === chosen)
    .map(r => ({ group: r[group.key] as ChartValue ?? null, value: r[total.key] as number | null ?? null }))
    .filter((p): p is { group: ChartValue; value: number } => p.value !== null).sort((a, b) => b.value - a.value);
  const top = values.slice(0, MAX_TOWERS);
  if (group.format !== 'text') top.sort((a, b) => a.group === null ? -1 : b.group === null ? 1 : String(a.group).localeCompare(String(b.group), undefined, { numeric: true }));

  const highest = Math.max(0, ...top.map(p => p.value));
  const currency = split && split.key === currencyKey ? chosen || null : null;
  const money = total.format === 'currency' ? ` (${currency ?? noCurrency})` : '';
  const notes = [
    values.length > top.length ? `The ${top.length} largest of ${values.length.toLocaleString()}.` : '',
    splits.length > 1 ? `${split!.label}: only ${formatGroup(chosen, 'text')} here.` : ''
  ];
  return {
    title: `${total.label}${money} by ${group.label.replace(/^./, c => c.toLowerCase())}`,
    note: notes.filter(Boolean).join(' '),
    towers: top.map(p => ({ label: `${short(formatGroup(p.group, group.format))}  ${formatValue(p.value, total.format, currency)}`, part: highest > 0 ? Math.max(0, p.value) / highest : 0 }))
  };
}

/** The label of the selected room: the first amount of its row, or how many rows it has. */
export function selectedLabel(input: Pick<PictureInput, 'page' | 'selected' | 'roomColumn' | 'currencyKey' | 'noun'>): string {
  const { page, selected, roomColumn, currencyKey, noun } = input;
  const row = page?.rows[selected[0]];
  if (!page || !row) return '';
  const room = `Room ${roomKey(row[roomColumn])}`;
  if (selected.length > 1) return `${room}  ${selected.length} ${noun}`;
  const money = page.columns.find(c => c.format === 'currency'), value = money && row[money.key];
  if (!money || value === null || value === undefined) return room;
  const currency = currencyKey ? String(row[currencyKey] ?? '') || null : null;
  return `${room}  ${formatValue(value, 'currency', currency)}${currency ? '' : ` (${noCurrency})`}`;
}

/** Tells when the picture has been slower than about 30 frames per second for 2 seconds. */
export class Pace {
  private from = 0;
  private last = 0;
  private frames = 0;

  reset(): void { this.from = 0; }

  tooSlow(now: number): boolean {
    // A new start, or a long break: the computer slept, or the browser had something else to do
    if (!this.from || now - this.last > 1000) { this.from = this.last = now; this.frames = 0; return false; }
    this.last = now;
    this.frames++;
    if (now - this.from < 2000) return false;
    const perSecond = this.frames * 1000 / (now - this.from);
    this.from = now;
    this.frames = 0;
    return perSecond < 28;   // a browser that saves power draws exactly 30
  }
}
