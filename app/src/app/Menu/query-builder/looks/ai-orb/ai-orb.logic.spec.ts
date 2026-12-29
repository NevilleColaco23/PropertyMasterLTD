import { QueryColumn, QueryRow } from '../../query-builder.service';
import { PictureGrouping, PictureInput } from '../look-picture';
import { MAX_MARKS, Ring, ringOf } from './ai-orb.logic';

const col = (key: string, label: string, format: QueryColumn['format'] = 'text'): QueryColumn => ({ key, label, format });
const ROOM = col('room', 'Room'), WHO = col('who', 'Guest name'), DAY = col('checkIn', 'Check-in', 'date'), OWED = col('owed', 'Unpaid balance', 'currency');

function input(over: Partial<PictureInput>): PictureInput {
  return {
    state: 'result', play: 'sequence', page: null, total: 0, noun: 'bookings', counted: 'bookings', grouped: false, groups: null, grouping: null, hotels: [{ id: 5, name: 'Sea View' }], canSeeRooms: true,
    roomColumn: 'room', currencyKey: 'money', dayColumn: 'checkIn', selected: [], rowAt: () => null, ...over
  };
}
const list = (rows: QueryRow[], columns = [ROOM, WHO, DAY, OWED], over: Partial<PictureInput> = {}): Ring => {
  const page = { columns, rows };
  return ringOf(input({ page, total: rows.length, ...over }), page)!;
};
const day = (d: number) => new Date(Date.UTC(2030, 0, d)).toISOString().slice(0, 10);
const booking = (i: number, over: QueryRow = {}): QueryRow => ({ room: String(101 + i), who: 'Ann', checkIn: day(1), owed: 100, money: 'EUR', ...over });

describe('AI orb: a list', () => {
  it('is by day when the check-ins cover 14 days, and a plain ring with 15', () => {
    const upTo = (last: number) => list([booking(0, { checkIn: day(last) }), booking(1), booking(2, { checkIn: day(3) })]);
    expect([upTo(14).kind, upTo(14).days.length]).toEqual(['days', 14]);
    expect([upTo(15).kind, upTo(15).days.length]).toEqual(['ring', 0]);
  });

  it('is a plain ring without check-in, or when a row has none', () => {
    expect(list([booking(0)], [ROOM, OWED]).kind).toBe('ring');
    expect(list([booking(0), booking(1, { checkIn: null })]).kind).toBe('ring');
  });

  it('has each mark in its own day, and wider days for more marks', () => {
    const { days, marks } = list([0, 0, 0, 2].map((d, i) => booking(i, { checkIn: day(1 + d) })));
    expect(days.map(d => d.busy)).toEqual([true, false, true]);
    expect(days[0].to - days[0].from).toBeCloseTo(3 / 5);
    expect(days[2].to).toBeCloseTo(1);
    marks.forEach((m, i) => { const d = days[i < 3 ? 0 : 2]; expect(m.from > d.from && m.from < d.to).toBeTrue(); });
    expect(new Set(marks.map(m => m.from)).size).toBe(4);
  });

  it('has 24 marks at most, in the order of the table, and says so', () => {
    const rows = Array.from({ length: 25 }, (_, i) => booking(i));
    expect(list(rows.slice(0, 24)).note).toBe('');
    const ring = list(rows, undefined, { total: 312 });
    expect(ring.marks.map(m => m.row)).toEqual(rows.slice(0, MAX_MARKS));
    expect(ring.note).toBe('24 of 312 shown.');
    expect(ring.middle).toEqual({ number: '312', text: 'bookings' });
    expect(ring.about(rows[24])).withContext('a row without a mark').toEqual({ number: '€100.00', text: 'Unpaid balance · Room 125' });
  });

  it('compares lengths only within one currency', () => {
    const one = list([booking(0, { owed: 50 }), booking(1, { owed: -100 }), booking(2, { owed: null })]);
    expect(one.marks.map(m => [m.size, m.negative])).toEqual([[0.5, false], [1, true], [0, false]]);
    const two = list([booking(0, { owed: 50 }), booking(1, { money: 'USD' })]);
    expect(two.marks.map(m => m.size)).toEqual([0.5, 0.5]);
    expect(two.marks.map(m => m.middle.number)).toEqual(['€50.00', '$100.00']);
    expect(two.note).toContain('Different currencies');
  });

  it('says when an amount has no currency, and does not compare those of two hotels', () => {
    const rows = [booking(0, { owed: 50, money: null }), booking(1, { money: null })];
    expect(list(rows).marks.map(m => m.size)).toEqual([0.5, 1]);
    expect(list(rows).marks[0].middle).toEqual({ number: '50.00', text: 'Unpaid balance, no currency · Room 101' });
    expect(list(rows, undefined, { hotels: [{ id: 5, name: 'A' }, { id: 7, name: 'B' }] }).marks.map(m => m.size)).toEqual([0.5, 0.5]);
  });

  it('works without rooms and without money', () => {
    const ring = list([{ who: 'Ann Lee' }], [WHO]);
    expect(ring.marks[0].middle).toEqual({ number: 'Ann Lee', text: '' });
  });

  it('has nothing around it when nothing was found', () => {
    expect(list([])).toEqual(jasmine.objectContaining({ marks: [], days: [], note: '', middle: { number: '0', text: 'bookings' } }));
  });
});

describe('AI orb: groups', () => {
  const STATE = col('state', 'Status'), MONEY = col('money', 'Currency'), SUM = col('sum', 'Sum of price', 'currency'), COUNT = col('count', 'Count', 'number');
  const groups = (rows: QueryRow[], over: Partial<PictureGrouping> = {}): Ring | null => {
    const grouping: PictureGrouping = { rows, by: [STATE], totals: [{ column: SUM, kind: 'sum' }], split: MONEY, hasMore: false, ...over };
    const page = { columns: [], rows: rows.slice(0, 25) };
    return ringOf(input({ page, grouped: true, grouping, total: rows.length, noun: 'groups' }), page);
  };
  const eur = (state: string | number | null, sum: number | null, money: string | null = 'EUR'): QueryRow => ({ state, sum, money });
  const many = (n: number) => Array.from({ length: n }, (_, i) => eur(`S${i}`, (i + 1) * 10));

  it('are shares of the ring for a sum or a count, the largest first', () => {
    const ring = groups([eur('A', 25), eur('B', 75)])!;
    expect(ring.kind).toBe('shares');
    expect(ring.marks.map(m => [m.label, m.value, m.from, m.to])).toEqual([['B', '75%', 0, 0.75], ['A', '25%', 0.75, 1]]);
    expect(ring.middle).toEqual({ number: '€100.00', text: 'Sum of price' });
    expect(ring.marks[0].middle).toEqual({ number: '€75.00', text: 'B · 75%' });
    expect(groups([{ state: 'A', count: 3 }], { totals: [{ column: COUNT, kind: 'count' }], split: null })!.kind).toBe('shares');
  });

  it('are marks with values for average, minimum and maximum, with negative values, and when groups are missing', () => {
    const rows = [eur('A', 25), eur('B', 75)];
    for (const kind of ['average', 'min', 'max', 'minimum', 'maximum']) expect(groups(rows, { totals: [{ column: SUM, kind }] })!.kind).withContext(kind).toBe('values');
    expect(groups(rows, { hasMore: true })!.kind).toBe('values');
    const first = groups(rows, { noShares: true })!;
    expect(first.kind).withContext('the first ones are not the whole').toBe('values');
    expect(first.marks.map(m => `${m.value} ${m.middle.text}`).join()).not.toContain('%');
    const ring = groups([eur('A', -25), eur('B', 50)])!;
    expect(ring.kind).toBe('values');
    expect(ring.marks.map(m => [m.value, m.size, m.negative])).toEqual([['€50.00', 1, false], ['-€25.00', 0.5, true]]);
    expect(groups([eur('A', 0)])!.kind).withContext('nothing to share').toBe('values');
  });

  it('keep the shares right with more than 24 groups', () => {
    expect(groups(many(24))!.marks.length).toBe(24);
    const ring = groups(many(30))!, rest = ring.marks[23];
    expect(ring.marks.length).toBe(MAX_MARKS);
    expect([rest.row, rest.label, rest.to]).toEqual([null, '7 others', jasmine.any(Number)]);
    expect(rest.to).toBeCloseTo(1);
    expect(rest.middle.number).toBe('€280.00');
    expect(ring.middle.number).toBe('€4,650.00');
    expect(ring.note).toBe('The 23 largest of 30, and the others together.');
    const values = groups(many(30), { totals: [{ column: SUM, kind: 'average' }] })!;
    expect([values.marks.length, values.note]).toEqual([24, 'The 24 largest of 30.']);
  });

  it('keep dates and numbers in their own order', () => {
    const rows = [10, 9, 2, null].map((n, i) => eur(n, i + 1));
    expect(groups(rows, { by: [col('state', 'Nights', 'number')] })!.marks.map(m => m.label)).toEqual(['(blank)', '2', '9', '10']);
  });

  it('never put different currencies in one ring', () => {
    const ring = groups([eur('A', 900, null), eur('A', 10), eur('B', 30), eur('A', 5000, 'INR')])!;
    expect(ring.marks.map(m => m.middle.number)).toEqual(['€30.00', '€10.00']);
    expect(ring.note).toBe('Currency: only EUR here.');
    expect(ring.about(eur('A', 5000, 'INR')).number).toContain('5,000');
  });

  it('by currency use a total that can be compared, or are not shown', () => {
    const rows = [{ money: 'EUR', sum: 5, count: 1 }, { money: 'INR', sum: 900, count: 3 }];
    expect(groups(rows, { by: [MONEY] })).toBeNull();
    const ring = groups(rows, { by: [MONEY], totals: [{ column: SUM, kind: 'sum' }, { column: COUNT, kind: 'count' }] })!;
    expect(ring.marks.map(m => [m.label, m.value])).toEqual([['INR', '75%'], ['EUR', '25%']]);
    expect(groups(rows.slice(0, 1), { by: [MONEY] })!.middle.number).toBe('€5.00');
  });

  it('say in the title when the amounts have no currency', () => {
    expect(groups([eur('A', 5, null)])!.title).toBe('Sum of price (no currency) by status');
    expect(groups([eur('A', 5, null)], { totals: [{ column: SUM, kind: 'average' }] })!.title).toBe('Sum of price (no currency) by status');
    expect(groups([eur('A', 5)])!.title).toBe('Sum of price by status');
    expect(groups([{ state: 'A', count: 3 }], { totals: [{ column: COUNT, kind: 'count' }], split: null })!.title).withContext('not money').toBe('Count by status');
  });

  it('can have two fields', () => {
    const ring = groups([{ state: 'Booked', source: 'OTA', sum: 5, money: 'EUR' }], { by: [STATE, col('source', 'Source')] })!;
    expect(ring.title).toBe('Sum of price by status and source');
    expect(ring.marks[0].label).toBe('Booked, OTA');
  });
});
