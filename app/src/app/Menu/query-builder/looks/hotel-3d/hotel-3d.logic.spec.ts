import { PictureGroups } from '../look-picture';
import { floorsOf } from '../hotel-windows/hotel-windows.logic';
import { Pace } from '../webgl';
import { MAX_TOWERS, buildingOf, selectedLabel, towersOf, turnSoftly } from './hotel-3d.logic';

describe('3D hotel: the building', () => {
  const hotel = (floors: number, rooms: number) => buildingOf(floorsOf(Array.from({ length: floors * rooms }, (_, i) => String((Math.floor(i / rooms) + 1) * 100 + i % rooms + 1))));

  it('has the rooms of a floor along the front and then round the corner', () => {
    const { places, width, depth } = hotel(4, 12);
    const first = places.filter(p => p.room.startsWith('1'));
    expect(first.map(p => p.side)).toEqual([...Array(8).fill(false), ...Array(4).fill(true)]);
    expect([width, depth]).toEqual([8, 4]);
    expect(first[0].x).toBeLessThan(first[7].x);
    expect(first[8].z).withContext('starts at the corner').toBeGreaterThan(first[11].z);
    expect(places.find(p => p.room === '401')!.y).toBeGreaterThan(places.find(p => p.room === '101')!.y);
  });

  it('gives every room its own place, whatever the hotel looks like', () => {
    for (const codes of [['101'], ['1', '2', '3'], Array.from({ length: 80 }, (_, i) => String(101 + i)), ['101', '102', 'G01', '1203']]) {
      const { places, width, depth, height } = buildingOf(floorsOf(codes));
      expect(places.length).toBe(codes.length);
      expect(new Set(places.map(p => `${p.x} ${p.y} ${p.z}`)).size).toBe(codes.length);
      expect(places.every(p => Math.abs(p.x) <= width / 2 && Math.abs(p.z) <= depth / 2 && p.y < height)).toBeTrue();
      expect(width + depth).toBeLessThanOrEqual(24);
    }
  });
});

describe('3D hotel: the towers', () => {
  const groups = (rows: PictureGroups['rows'], over: Partial<PictureGroups> = {}): PictureGroups => ({
    rows, group: { key: 'kind', label: 'Source', format: 'text' }, totals: [{ key: 'sum', label: 'Sum of price', format: 'currency' }],
    split: { key: 'money', label: 'Currency', format: 'text' }, currencyKey: 'money', ...over
  });
  const twelve = (kind: (i: number) => string | number) => Array.from({ length: 12 }, (_, i) => ({ kind: kind(i), money: 'EUR', sum: (i * 5 % 12 + 1) * 10 }));

  it('are the 8 largest groups, the largest first', () => {
    const { note, towers } = towersOf(groups(twelve(i => `S${i}`)));
    expect(towers.length).toBe(MAX_TOWERS);
    expect(towers.map(t => Math.round(t.part * 120))).toEqual([120, 110, 100, 90, 80, 70, 60, 50]);
    expect(note).toBe('The 8 largest of 12.');
  });

  it('are the 8 largest groups for dates and numbers too, but in the order of these', () => {
    const largest = twelve(i => i).filter(r => r.sum >= 50).map(r => r.kind as number).sort((a, b) => a - b);
    const nights = towersOf(groups(twelve(i => i), { group: { key: 'kind', label: 'Nights', format: 'number' } }));
    expect(nights.towers.map(t => Number(t.label.split(' ')[0]))).toEqual(largest);

    const day = (i: number) => `2026-01-${String(i + 1).padStart(2, '0')}`;
    const days = towersOf(groups(twelve(day), { group: { key: 'kind', label: 'Check-in', format: 'date' } }));
    expect(days.towers.map(t => t.part)).toEqual(nights.towers.map(t => t.part));
  });

  it('always say the currency, and never mix two', () => {
    const mixed = towersOf(groups([{ kind: 'A', money: null, sum: 9 }, { kind: 'B', money: 'EUR', sum: 50 }, { kind: 'C', money: 'INR', sum: 9000 }]));
    expect(mixed.title).toBe('Sum of price (EUR) by source');
    expect(mixed.note).toBe('Currency: only EUR here.');
    expect(mixed.towers.map(t => t.label)).toEqual(['B  €50.00']);
    expect(towersOf(groups([{ kind: 'A', money: '5', sum: 80 }], { currencyKey: null })).title).withContext('room rates').toBe('Sum of price (no currency) by source');
  });
});

describe('3D hotel: the label of the selected room', () => {
  const page = {
    columns: [{ key: 'room', label: 'Room', format: 'text' as const }, { key: 'owed', label: 'Unpaid', format: 'currency' as const }],
    rows: [{ room: '204', owed: 890.5, money: 'EUR' }, { room: '204', owed: 10, money: null }, { room: '101', owed: null, money: 'EUR' }]
  };
  const label = (...selected: number[]) => selectedLabel({ page, selected, roomColumn: 'room', currencyKey: 'money', noun: 'bookings' });

  it('has the amount with its currency, or the number of rows', () => {
    expect(label(0)).toBe('Room 204  €890.50');
    expect(label(1)).toBe('Room 204  10.00 (no currency)');
    expect(label(2)).toBe('Room 101');
    expect(label(0, 1)).toBe('Room 204  2 bookings');
    expect(label()).toBe('');
  });
});

describe('3D hotel: turning', () => {
  const turn = (angle: number, ...by: number[]) => by.reduce((a, b) => turnSoftly(a, b, -1, 1), angle);

  it('is free in the middle and gets slower towards both ends, without passing them', () => {
    expect(turn(0, 0.3)).toBeCloseTo(0.3);
    expect(turn(0, -0.3)).toBeCloseTo(-0.3);
    const steps = [0.5, 0.2, 0.2, 0.2, 0.2].reduce((all, by) => [...all, turn(all[all.length - 1], by)], [0]).map((a, i, all) => i ? a - all[i - 1] : 0).slice(1);
    for (let i = 2; i < steps.length; i++) expect(steps[i]).toBeLessThan(steps[i - 1]);
    expect(steps.every(s => s > 0)).toBeTrue();
    expect([turn(0, 50), turn(0, -50)]).toEqual([jasmine.any(Number), jasmine.any(Number)]);
    expect(turn(0, 50)).toBeCloseTo(1);
    expect(turn(0, 50)).toBeLessThanOrEqual(1);
    expect(turn(0, -50)).toBeCloseTo(-1);
    expect(turn(0, -50)).toBeGreaterThanOrEqual(-1);
  });
  it('does not depend on how many moves the browser reports', () => {
    expect(turn(0, ...Array(100).fill(0.012))).toBeCloseTo(turn(0, 1.2), 6);
  });
  it('follows at once on the way back from an end', () => {
    expect(turn(0, 50, -0.2)).toBeCloseTo(0.8);
    expect(turn(0, -50, 0.2)).toBeCloseTo(-0.8);
  });
});

describe('3D hotel: too slow', () => {
  const run = (perSecond: number, seconds: number) => {
    const pace = new Pace();
    let slow = 0;
    for (let i = 0; i <= perSecond * seconds; i++) if (pace.tooSlow(1000 + i * 1000 / perSecond)) slow++;
    return slow;
  };
  it('is below about 30 frames per second for 2 seconds', () => {
    expect([run(60, 5), run(30, 5), run(20, 1.9), run(20, 2.1), run(10, 6.1)]).toEqual([0, 0, 0, 1, 3]);
  });
  it('does not count a break', () => {
    const pace = new Pace();
    pace.tooSlow(1000);
    expect(pace.tooSlow(9000)).toBeFalse();
  });
});
