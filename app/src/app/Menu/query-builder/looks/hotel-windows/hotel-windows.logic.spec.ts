import { PictureGroups } from '../look-picture';
import { barsOf, floorsOf } from './hotel-windows.logic';

describe('Hotel windows: the building', () => {
  const plain = (codes: string[]) => floorsOf(codes).map(f => `${f.label}: ${f.rooms.join(' ')}`);

  it('takes the floor from the room code, top floor first', () => {
    expect(plain(['204', '101', '1203', '102', '201'])).toEqual(['12: 1203', '2: 201 204', '1: 101 102']);
  });

  it('puts codes without a floor in one extra row, and counts a room once', () => {
    expect(plain(['101', '102', ' g01', 'G01', '7', '103'])).toEqual(['1: 101 102 103', ': 7 G01']);
    expect(plain(['101', '7'])).withContext('exactly half').toEqual(['1: 101', ': 7']);
  });

  it('spreads the rooms over floors of 8 without numbers when most codes have no floor, 2 before 10', () => {
    const codes = Array.from({ length: 12 }, (_, i) => String(i + 1)).reverse();
    expect(plain(codes)).toEqual([': 9 10 11 12', ': 1 2 3 4 5 6 7 8']);
    expect(plain(['10', '2', '101'])).toEqual([': 2 10 101']);
  });
});

describe('Hotel windows: the bars', () => {
  const groups = (rows: PictureGroups['rows'], over: Partial<PictureGroups> = {}): PictureGroups => ({
    rows, group: { key: 'kind', label: 'Source', format: 'text' }, totals: [{ key: 'sum', label: 'Sum of price', format: 'currency' }],
    split: { key: 'money', label: 'Currency', format: 'text' }, currencyKey: 'money', ...over
  });

  it('shows one real currency and says that there are others', () => {
    const { title, note, bars } = barsOf(groups([{ kind: 'A', money: null, sum: 9 }, { kind: 'B', money: 'EUR', sum: 50 }, { kind: null, money: 'EUR', sum: 100 }]));
    expect(title).toBe('Sum of price (EUR) by source');
    expect(note).toBe('Currency: only EUR here.');
    expect(bars.map(b => [b.label, b.part])).toEqual([['(blank)', 1], ['B', 0.5]]);
  });

  it('draws at most 12, the highest ones, and dates in their order', () => {
    const rows = Array.from({ length: 14 }, (_, i) => ({ kind: `2026-01-${String(14 - i).padStart(2, '0')}`, sum: i + 1 }));
    const { note, bars } = barsOf(groups(rows, { split: null, currencyKey: null, group: { key: 'kind', label: 'Check-in', format: 'date' } }));
    expect(note).toBe('The 12 highest of 14.');
    expect(bars.map(b => b.part)).toEqual([...bars.map(b => b.part)].sort((a, b) => b - a));   // the first date is the highest here
  });

  it('has no negative bars', () => {
    expect(barsOf(groups([{ kind: 'A', money: 'EUR', sum: -5 }])).bars[0].part).toBe(0);
  });
});
