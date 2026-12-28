import { QueryColumn, QueryRow } from '../../query-builder.service';
import { PictureGrouping, PictureInput } from '../look-picture';
import { stepFor } from './light-drawing';
import { Chart, MAX_GROUPS, MAX_POINTS, chartOf, pointsFor } from './points-of-light.logic';

const col = (key: string, label: string, format: QueryColumn['format'] = 'text'): QueryColumn => ({ key, label, format });
const ROOM = col('room', 'Room'), WHO = col('who', 'Guest name'), DAY = col('checkIn', 'Check-in', 'date'), OWED = col('owed', 'Unpaid balance', 'currency');
const sum = (all: number[]) => all.reduce((a, b) => a + b, 0);

function input(over: Partial<PictureInput>): PictureInput {
  return {
    state: 'result', play: 'sequence', page: null, total: 0, noun: 'bookings', counted: 'bookings', grouped: false, groups: null, grouping: null, hotels: [{ id: 5, name: 'Sea View' }], canSeeRooms: true,
    roomColumn: 'room', currencyKey: 'money', dayColumn: 'checkIn', selected: [], rowAt: () => null, ...over
  };
}
const list = (rows: QueryRow[], columns = [ROOM, WHO, DAY, OWED], over: Partial<PictureInput> = {}): Chart => {
  const page = { columns, rows };
  return chartOf(input({ page, total: rows.length, ...over }), page)!;
};
const day = (d: number) => new Date(Date.UTC(2030, 0, d)).toISOString().slice(0, 10);
const booking = (i: number, over: QueryRow = {}): QueryRow => ({ room: String(101 + i), who: 'Ann', checkIn: day(1), owed: 100, money: 'EUR', ...over });

describe('Points of light: a list', () => {
  it('has one point for each row, by day when the check-ins cover 62 days', () => {
    const upTo = (last: number) => list([booking(0, { checkIn: day(last) }), booking(1), booking(2, { checkIn: day(3) })]);
    expect([upTo(62).kind, upTo(62).slots.length, upTo(62).title]).toEqual(['days', 62, 'Unpaid balance by check-in']);
    expect(upTo(62).marks.map(m => [m.slot, m.points])).toEqual([[61, 1], [0, 1], [2, 1]]);
    expect([upTo(63).kind, upTo(63).title]).toEqual(['rows', 'Unpaid balance']);
    expect(upTo(63).slots.map(s => s.label)).toEqual(['101', '102', '103']);
    expect(list([booking(0), booking(1, { checkIn: null })]).kind).toBe('rows');
  });

  it('says how many of the matches are shown, and has 300 points at most', () => {
    const rows = Array.from({ length: 301 }, (_, i) => booking(i));
    expect(list(rows.slice(0, 25), undefined, { total: 312 }).note).toBe('25 of 312 shown.');
    expect(list(rows.slice(0, 300)).note).toBe('');
    const all = list(rows);
    expect([all.marks.length, all.note]).toEqual([MAX_POINTS, '300 of 301 shown.']);
    expect(all.headline).toEqual({ number: '301', text: 'bookings' });
  });

  it('does not draw a row without an amount as 0, and says how many there are', () => {
    const rows = [booking(0, { owed: 0 }), booking(1, { owed: null }), booking(2, { owed: -20 }), booking(3, { owed: undefined })], chart = list(rows);
    expect(chart.marks.map(m => [m.row, m.amount, m.value])).toEqual([[rows[0], 0, '€0.00'], [rows[2], -20, '-€20.00']]);
    expect(chart.note).toBe('2 of 4 shown. 2 have no unpaid balance.');
    expect(chart.about(rows[1])).toEqual({ number: 'Room 102', text: 'no unpaid balance' });
    expect(list(rows.slice(0, 2)).note).toContain('1 has no unpaid balance.');
  });

  it('never compares different currencies: the points are only stacked', () => {
    const chart = list([booking(0, { owed: 50 }), booking(1, { money: 'USD' }), booking(2, { owed: null })]);
    expect([chart.stacked, chart.marks.length]).toEqual([true, 3]);
    expect(chart.marks.every(m => m.amount === null && m.value === '')).toBeTrue();
    expect(chart.marks.slice(0, 2).map(m => m.headline.number)).toEqual(['€50.00', '$100.00']);
    expect(chart.note).toBe('1 has no unpaid balance. Different currencies, so the height does not show the amount.');
  });

  it('says when amounts have no currency, and does not compare those of two hotels', () => {
    const rows = [booking(0, { owed: 50, money: null }), booking(1, { money: null })], one = list(rows);
    expect([one.stacked, one.title]).toEqual([false, 'Unpaid balance (no currency) by check-in']);
    expect(one.marks[0].headline).toEqual({ number: '50.00', text: 'Unpaid balance, no currency · Room 101' });
    const two = list(rows, undefined, { hotels: [{ id: 5, name: 'A' }, { id: 7, name: 'B' }] });
    expect(two.stacked).toBeTrue();
    expect(two.note).toContain('without a currency');
  });

  it('works without rooms, days and money', () => {
    const chart = list([{ who: 'Ann Lee' }, { who: 'Bo Diaz' }], [WHO]);
    expect([chart.stacked, chart.slots.length, chart.marks.length, chart.title, chart.note]).toEqual([true, 1, 2, '', '']);
    expect(chart.marks[0].headline).toEqual({ number: 'Ann Lee', text: '' });
  });

  it('has no points when nothing was found, and says 0', () => {
    expect(list([])).toEqual(jasmine.objectContaining({ marks: [], slots: [], title: '', note: '', headline: { number: '0', text: 'bookings' } }));
  });
});

describe('Points of light: groups', () => {
  const STATE = col('state', 'Status'), MONEY = col('money', 'Currency'), SUM = col('sum', 'Sum of price', 'currency'), COUNT = col('count', 'Count', 'number');
  const BY_SUM = { column: SUM, kind: 'sum' }, BY_COUNT = { column: COUNT, kind: 'count' };
  const groups = (rows: QueryRow[], over: Partial<PictureGrouping> = {}, more: Partial<PictureInput> = {}): Chart | null => {
    const grouping: PictureGrouping = { rows, by: [STATE], totals: [BY_SUM], split: MONEY, hasMore: false, ...over };
    const page = { columns: [], rows: rows.slice(0, 25) };
    return chartOf(input({ page, grouped: true, grouping, total: rows.length, noun: 'groups', ...more }), page);
  };
  const eur = (state: string | number | null, sum: number | null, money: string | null = 'EUR'): QueryRow => ({ state, sum, money });
  const counted = (...counts: (number | null)[]) => groups(counts.map((count, i) => ({ state: `S${i}`, count })), { totals: [BY_COUNT], split: null })!;

  it('the first total decides: a count gives blocks, anything else one point for each group', () => {
    const rows = [{ state: 'A', count: 3, sum: 90, money: 'EUR' }, { state: 'B', count: 5, sum: 10, money: 'EUR' }];
    const blocks = groups(rows, { totals: [BY_COUNT, BY_SUM] })!, values = groups(rows, { totals: [BY_SUM, BY_COUNT] })!;
    expect([blocks.kind, blocks.title]).toEqual(['blocks', 'Bookings by status']);
    expect(blocks.marks.map(m => [m.row['state'], m.points])).toEqual([['B', 5], ['A', 3]]);
    expect(blocks.slots).toEqual([{ label: 'B', count: '5' }, { label: 'A', count: '3' }]);
    expect([values.kind, values.title]).toEqual(['values', 'Sum of price by status']);
    expect(values.marks.map(m => [m.points, m.amount, m.value])).toEqual([[1, 90, '€90.00'], [1, 10, '€10.00']]);
    for (const kind of ['average', 'min', 'max']) expect(groups(rows, { totals: [{ column: SUM, kind }] })!.kind).withContext(kind).toBe('values');
  });

  it('share 300 points in proportion, with at least one for each group that has something', () => {
    expect(pointsFor([200, 100])).toEqual([200, 100]);
    expect(pointsFor([800, 400])).toEqual([200, 100]);
    const many = pointsFor([100_000, ...Array.from({ length: 22 }, () => 1), 0]);
    expect(sum(many)).toBe(MAX_POINTS);
    expect(many.slice(1)).toEqual([...Array.from({ length: 22 }, () => 1), 0]);
  });

  it('say what one point stands for, and the number below a block is the exact one', () => {
    const chart = counted(801, 399, 1);
    expect(sum(chart.marks.map(m => m.points))).toBeLessThanOrEqual(MAX_POINTS);
    expect(chart.note).toBe('1 point is about 4 bookings.');
    expect(chart.slots.map(s => s.count)).toEqual(['801', '399', '1']);
    expect(chart.marks.map(m => m.headline)).toEqual([{ number: '801', text: 'bookings · S0' }, { number: '399', text: 'bookings · S1' }, { number: '1', text: 'booking · S2' }]);
    expect(counted(200, 100).note).toBe('');
    expect(counted(450).note).toBe('1 point is about 1.5 bookings.');
    expect(counted(301).note).withContext('not "about 1"').toBe('300 points for 301 bookings.');
  });

  it('are the 24 largest at most, and say how many there are', () => {
    const many = (n: number) => Array.from({ length: n }, (_, i) => eur(`S${i}`, i + 1));
    expect([groups(many(24))!.marks.length, groups(many(24))!.note]).toEqual([24, '']);
    const chart = groups(many(30))!;
    expect([chart.marks.length, chart.marks[0].amount, chart.marks[23].amount]).toEqual([MAX_GROUPS, 30, 7]);
    expect(chart.note).toBe('The 24 largest of 30.');
    expect(groups(many(30), { hasMore: true })!.note).toBe('The 24 largest of the first 30.');
    expect(counted(...Array.from({ length: 25 }, () => 2)).note).toBe('The 24 largest of 25.');
  });

  it('without an amount are not drawn as 0, and the text says how many', () => {
    const chart = groups([eur('A', 25), eur('B', null), eur('C', 0), eur('D', -5)])!;
    expect(chart.marks.map(m => [m.row['state'], m.amount])).toEqual([['A', 25], ['C', 0], ['D', -5]]);
    expect(chart.note).toBe('1 has no sum of price.');
    expect(chart.about(eur('B', null))).toEqual({ number: '–', text: 'B' });
  });

  it('keep dates and numbers in their own order', () => {
    const rows = [10, 9, 2, null].map((n, i) => eur(n, i + 1));
    expect(groups(rows, { by: [col('state', 'Nights', 'number')] })!.slots.map(s => s.label)).toEqual(['(blank)', '2', '9', '10']);
  });

  it('show one currency at a time and say which', () => {
    const chart = groups([eur('A', 900, null), eur('A', 10), eur('B', 30), eur('A', 5000, 'INR')])!;
    expect(chart.marks.map(m => m.value)).toEqual(['€30.00', '€10.00']);
    expect(chart.note).toBe('Currency: only EUR here.');
    const none = groups([eur('A', 5, null)])!;
    expect([none.title, none.marks[0].headline.text]).toEqual(['Sum of price (no currency) by status', 'A, no currency']);
  });

  it('by currency use a total that can be compared, or are not shown', () => {
    const rows = [{ money: 'EUR', sum: 5, count: 1 }, { money: 'INR', sum: 900, count: 3 }];
    expect(groups(rows, { by: [MONEY] })).toBeNull();
    expect(groups(rows, { by: [MONEY], totals: [BY_SUM, BY_COUNT] })!.marks.map(m => [m.row['money'], m.points])).toEqual([['INR', 3], ['EUR', 1]]);
  });

  it('piles always fit in their place', () => {
    for (const [largest, width, height] of [[1, 900, 300], [100, 300, 180], [300, 300, 180], [64, 260, 250], [277, 10, 180]]) {
      const { step, across } = stepFor(largest, width, height);
      expect(across * step).withContext(`${largest} wide`).toBeLessThanOrEqual(width);
      expect(Math.ceil(largest / across) * step).withContext(`${largest} high`).toBeLessThanOrEqual(height);
    }
  });
});
