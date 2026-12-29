import { QueryColumn, QueryRow } from '../../query-builder.service';
import { PictureGrouping, PictureInput } from '../look-picture';
import { MAX_CARDS, deckOf } from './key-cards.logic';

const col = (key: string, label: string, format: QueryColumn['format'] = 'text'): QueryColumn => ({ key, label, format });
const ROOM = col('room', 'Room'), WHO = col('who', 'Guest name'), NIGHTS = col('nights', 'Nights', 'number'), OWED = col('owed', 'Unpaid balance', 'currency'), MONEY = col('money', 'Currency');
const STATE = col('state', 'Status'), COUNT = col('count', 'Count', 'number'), SUM = col('sum', 'Sum of unpaid balance', 'currency'), HOTEL = col('hotel', 'Property');
const ONE = [{ id: 5, name: 'Sea View' }], TWO = [...ONE, { id: 7, name: 'Alpine Lodge' }];

const input = (over: Partial<PictureInput>): PictureInput => ({
  state: 'result', play: 'sequence', page: null, total: 0, noun: 'bookings', counted: 'bookings', grouped: false, groups: null, grouping: null, hotels: ONE, canSeeRooms: true,
  roomColumn: 'room', currencyKey: 'money', dayColumn: 'checkIn', selected: [], rowAt: () => null, ...over
});
const list = (rows: QueryRow[], columns = [ROOM, WHO, NIGHTS, OWED], over: Partial<PictureInput> = {}) => deckOf(input({ total: rows.length, ...over }), { columns, rows });
const groups = (rows: QueryRow[], over: Partial<PictureGrouping> = {}, more: Partial<PictureInput> = {}) => {
  const grouping: PictureGrouping = { rows, by: [STATE], totals: [{ column: SUM, kind: 'sum' }], split: MONEY, hasMore: false, ...over };
  return deckOf(input({ grouped: true, grouping, total: rows.length, ...more }), { columns: [], rows: rows.slice(0, 25) });
};
const booking = (over: QueryRow = {}): QueryRow => ({ room: '101', who: 'Ann Lee', nights: 3, owed: 100, money: 'EUR', ...over });
const parts = (deck: ReturnType<typeof deckOf>) => deck.faces.map(f => f.part);

describe('Key cards: what is on them', () => {
  it('has the first 12 rows in the order of the table, and says so', () => {
    const rows = Array.from({ length: 25 }, (_, i) => booking({ room: String(101 + i) })), deck = list(rows, undefined, { total: 312 });
    expect(deck.faces.map(f => f.name)).toEqual(rows.slice(0, MAX_CARDS).map(r => r['room'] as string));
    expect(deck.note).toBe('12 of 312 shown');
    expect(list(rows.slice(0, 12)).note).toBe('');
    expect(list([])).toEqual({ faces: [], note: '' });
  });

  it('shows only columns of the table', () => {
    expect(list([booking()]).faces[0]).toEqual({
      label: 'Room', name: '101', lines: [{ label: 'Guest name', value: 'Ann Lee' }, { label: 'Nights', value: '3' }], main: { label: 'Unpaid balance', value: '€100.00' }, note: '', part: 1
    });
    expect(list([booking()], [WHO]).faces[0]).toEqual({ label: 'Guest name', name: 'Ann Lee', lines: [], main: null, note: '', part: null });
  });

  it('money has its currency or "no currency", and a missing amount is not 0', () => {
    const [unknown, missing] = list([booking({ money: null }), booking({ owed: null })]).faces;
    expect([unknown.main!.value, unknown.note]).toEqual(['100.00', 'no currency']);
    expect([missing.main!.value, missing.note]).toEqual(['–', '']);
  });

  it('compares amounts only in one currency', () => {
    expect(parts(list([booking(), booking({ owed: 50 })]))).toEqual([1, 0.5]);
    expect(parts(list([booking(), booking({ money: 'USD' })]))).toEqual([null, null]);
    expect(parts(list([booking(), booking({ money: null })]))).toEqual([null, null]);
    expect(parts(list([booking({ money: null })], undefined, { hotels: TWO }))).toEqual([null]);
    expect(parts(list([booking(), booking({ owed: -5 })]))).toEqual([null, null]);
  });

  it('a group shows its share of everything, only when that can be added up', () => {
    const rows = [{ state: 'Booked', money: 'EUR', sum: 75 }, { state: null, money: 'EUR', sum: 25 }];
    expect(groups(rows).faces.map(f => [f.name, f.main!.value, f.note, f.part])).toEqual([['Booked', '€75.00', '75% of the total', 0.75], ['(blank)', '€25.00', '25% of the total', 0.25]]);
    const apart = groups([rows[0], { state: 'Booked', money: 'USD', sum: 25 }]);
    expect(apart.faces.map(f => [f.main!.value, f.note, f.part])).toEqual([['€75.00', '', null], ['$25.00', '', null]]);
    expect(groups(rows, { totals: [{ column: SUM, kind: 'average' }] }).faces[1].note).toBe('');
    const first = groups(rows, { noShares: true });
    expect([first.faces[0].main!.value, first.faces[0].note, first.note]).withContext('the first ones are not the whole').toEqual(['€75.00', '', '']);
    const more = groups(rows, { hasMore: true }, { total: 1000 });
    expect([more.faces[0].note, more.note]).toEqual(['', '2 of more than 1,000 shown']);
  });

  it('a share counts the groups without a card too, and there are 12 cards at most', () => {
    const deck = groups(Array.from({ length: 20 }, (_, i) => ({ state: `S${i}`, count: 5 })), { totals: [{ column: COUNT, kind: 'count' }], split: null });
    expect([deck.faces.length, deck.note, deck.faces[0].note]).toEqual([12, '12 of 20 shown', '5% of the total']);
  });

  it('groups that are divided by hotel say which one, and are not added up without a currency', () => {
    const rows = [{ state: 'A', hotel: 'Sea View', sum: 10 }, { state: 'A', hotel: 'Alpine Lodge', sum: 30 }];
    const [face] = groups(rows, { split: HOTEL }, { currencyKey: null, hotels: TWO }).faces;
    expect(face).toEqual({ label: 'Status', name: 'A', lines: [{ label: 'Property', value: 'Sea View' }], main: { label: 'Sum of unpaid balance', value: '10.00' }, note: 'no currency', part: null });
  });
});
