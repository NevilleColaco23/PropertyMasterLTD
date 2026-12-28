import { signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import { APP_CONFIG } from '../../../../configuration/app.config.token';
import { AssistantService } from '../../../../core/assistant/assistant.service';
import { AuthService } from '../../../../core/auth/services/auth.service';
import { QueryBuilderComponent } from '../../query-builder.component';
import { QueryResult } from '../../query-builder.service';
import { testCatalog, testSuggestion } from '../../query-builder.testing';
import { LOOKS, lookKey } from '../looks';
import { REST_AFTER } from '../webgl';
import { LightDrawing, LightStep } from './light-drawing';
import { Chart, Mark } from './points-of-light.logic';

/** The page with Points of light. The canvas is real, the time is made up. */
describe('Query Builder look: Points of light', () => {
  const realStorage = localStorage.getItem('selectedPropertyIds');
  const RealObserver = window.IntersectionObserver;
  let fixture: ComponentFixture<QueryBuilderComponent>;
  let backend: HttpTestingController;
  let drawing: LightDrawing;
  let shown: jasmine.Spy;
  let drawn: jasmine.Spy;
  let time: number;
  let frames: Map<number, FrameRequestCallback>;

  function pass(milliseconds: number, each = 16): void {
    for (const end = time + milliseconds; time < end;) {
      time += each;
      const now = [...frames.values()];
      frames.clear();
      now.forEach(f => f(time));
    }
  }
  const page = () => fixture.nativeElement as HTMLElement;
  const get = <T extends HTMLElement>(selector: string) => page().querySelector<T>(selector)!;
  const rows = () => Array.from(page().querySelectorAll<HTMLElement>('.results tbody tr'));
  const pickedRows = () => rows().flatMap((r, i) => r.classList.contains('pick') ? [i] : []);
  const detect = () => fixture.detectChanges();
  const headline = () => [get('.number').textContent, get('.text').textContent];
  const chart = () => shown.calls.mostRecent().args[0] as Chart;
  const note = () => Array.from(page().querySelectorAll('.picture-note'), n => n.textContent);
  const pointsOf = (mark: Mark) => drawing.bright.filter(p => p.mark === mark);

  beforeEach(() => {
    localStorage.setItem('selectedPropertyIds', '[5,7]');
    localStorage.setItem(lookKey(), 'points-of-light');
    time = 1000;
    frames = new Map();
    let id = 0;
    spyOn(performance, 'now').and.callFake(() => time);
    spyOn(window, 'requestAnimationFrame').and.callFake(f => { frames.set(++id, f); return id; });
    spyOn(window, 'cancelAnimationFrame').and.callFake(i => { frames.delete(i); });
    window.IntersectionObserver = class { observe(): void { /* always on screen */ } disconnect(): void { /* nothing to stop */ } } as never;
    const step = LightDrawing.prototype.step;
    spyOn(LightDrawing.prototype, 'step').and.callFake(function (this: LightDrawing, seconds: number, options: LightStep) { drawing = this; return step.call(this, seconds, options); });
    shown = spyOn(LightDrawing.prototype, 'show').and.callThrough();
    drawn = spyOn(LightDrawing.prototype, 'draw').and.callThrough();
    TestBed.configureTestingModule({
      providers: [
        { provide: AssistantService, useValue: { available: signal(true), checked: signal(true), whyNot: signal<string | null>(null), remainingToday: signal<number | null>(5), refreshStatus: () => undefined } },
        { provide: AuthService, useValue: { isGuestUser: () => false } },
        provideHttpClient(), provideHttpClientTesting(), provideRouter([]), { provide: APP_CONFIG, useValue: { apiUrl: '/api' } }
      ]
    });
    backend = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    backend.verify();   // no other rows and no rooms
    fixture?.destroy();
    window.IntersectionObserver = RealObserver;
    localStorage.removeItem(lookKey());
    if (realStorage === null) localStorage.removeItem('selectedPropertyIds'); else localStorage.setItem('selectedPropertyIds', realStorage);
  });

  async function open(): Promise<void> {
    fixture = TestBed.createComponent(QueryBuilderComponent);
    detect();
    backend.expectOne('/api/DataQueries/catalog').flush(testCatalog());
    detect();
    await LOOKS.find(l => l.key === 'points-of-light')!.picture!();
    await new Promise(r => setTimeout(r));
    detect();
  }
  function ask(): void {
    const box = get<HTMLTextAreaElement>('textarea');
    box.value = 'late payers';
    box.dispatchEvent(new Event('input'));
    detect();
    get('.show-btn').click();
    detect();
  }
  function answer(result: QueryResult, query = {}): void {
    backend.expectOne('/api/DataQueries/suggest').flush(testSuggestion(query));
    detect();
    backend.expectOne('/api/DataQueries/run').flush(result);
    detect();
  }
  const bookings = (owed: (number | null)[], total = owed.length): QueryResult => ({
    columns: [{ key: 'room', label: 'Room', format: 'text' }, { key: 'checkIn', label: 'Check-in', format: 'date' }, { key: 'owed', label: 'Unpaid balance', format: 'currency' }],
    rows: owed.map((o, i) => ({ room: String(101 + i), checkIn: `2030-03-${10 + i % 5}`, owed: o, money: 'EUR' })), total, page: 1, pageSize: 25
  });
  const found = (...owed: (number | null)[]) => { ask(); answer(bookings(owed)); };
  const upTo = (n: number) => Array.from({ length: n }, (_, i) => 80.5 + i);
  const BY_STATE = { columns: [], groupBy: [{ field: 'state', by: null }], totals: [{ kind: 'sum', field: 'owed' }] };
  const BY_COUNT = { ...BY_STATE, totals: [{ kind: 'count', field: null }] };
  const byState = (count: number): QueryResult => ({
    columns: [{ key: 'state', label: 'Status', format: 'text' }, { key: 'money', label: 'Currency', format: 'text' }, { key: 'sum_owed', label: 'Sum of unpaid balance', format: 'currency' }],
    rows: Array.from({ length: count }, (_, i) => ({ state: `S${i}`, money: 'EUR', sum_owed: 10 * (i + 1) })), total: count, page: 1, pageSize: 1000
  });
  const byCount = (...counts: number[]): QueryResult => ({
    columns: [{ key: 'state', label: 'Status', format: 'text' }, { key: 'count', label: 'Count', format: 'number' }],
    rows: counts.map((count, i) => ({ state: `S${i}`, count })), total: counts.length, page: 1, pageSize: 1000
  });
  function pointer(type: string, x: number, y: number): void {
    const box = get('.view canvas').getBoundingClientRect();
    get('.view').dispatchEvent(new PointerEvent(type, { pointerId: 1, isPrimary: true, button: 0, clientX: box.left + x, clientY: box.top + y }));
    detect();
  }
  const tapAt = (x: number, y: number) => { pointer('pointerdown', x, y); pointer('pointerup', x, y); };
  const tap = (mark: Mark) => { const [p] = pointsOf(mark); tapAt(p.x, p.y); };
  /** A place without a point in reach. */
  function emptyPlace(): { x: number; y: number } {
    for (let y = 5; y < get('.view').clientHeight; y += 10)
      for (let x = 5; x < get('.view').clientWidth; x += 10) if (drawing.bright.every(p => Math.hypot(p.x - x, p.y - y) > 40)) return { x, y };
    throw new Error('no empty place');
  }

  // ----- rows -----

  it('gets the rows of the page, for any number of hotels, and loads nothing else', async () => {
    await open();
    ask();
    answer(bookings(upTo(25), 312));
    pass(1300);
    expect(chart().marks.map(m => m.row['room'])).toEqual(Array.from({ length: 25 }, (_, i) => String(101 + i)));
    expect(drawing.bright.length).toBe(25);
    expect(shown.calls.mostRecent().args[2]).withContext('with the sequence').toBeTrue();
    expect(get('.top').textContent).toContain('25 of 312 shown.');
    expect(headline()).toEqual(['312', 'bookings']);
    expect([rows().length, note()]).toEqual([25, []]);
  });

  it('all points fly together and are there after about a second', async () => {
    await open();
    pass(100);
    found(...upTo(25));
    pass(200);
    expect(drawing.bright.every(p => Math.hypot(p.vx, p.vy) > 0)).toBeTrue();
    pass(1000);
    expect(drawing.bright.every(p => p.x === p.toX && p.y === p.toY)).toBeTrue();
  });

  it('has a space between the number and the word', async () => {
    await open();
    found(...upTo(25));
    pass(1300);
    expect(get('.headline').textContent).toBe('25 bookings');
  });

  /** The places with a name below the chart, from left to right. */
  const named = () => {
    const { labels, base } = drawing as unknown as { labels: { text: string; x: number; y: number }[]; base: number };
    const slots = chart().slots.map(s => s.label);
    return labels.filter(l => l.y > base && slots.includes(l.text)).sort((a, b) => a.x - b.x).map(l => slots.indexOf(l.text));
  };
  const even = (places: number[]) => new Set(places.slice(1).map((p, i) => p - places[i])).size === 1;

  it('writes the days at even distances when not all of them fit, and always the selected one', async () => {
    await open();
    ask();
    const days = Array.from({ length: 60 }, (_, i) => new Date(Date.UTC(2030, 2, 1 + i)).toISOString().slice(0, 10));
    answer({ ...bookings(upTo(60)), rows: days.map((checkIn, i) => ({ room: String(101 + i), checkIn, owed: 50, money: 'EUR' })) });
    pass(1300);
    expect(named().length).toBeGreaterThan(2);
    expect(named().length).toBeLessThan(60);
    expect(even(named())).toBeTrue();
    for (const row of [0, 1, 17, 30, 58, 59]) {
      rows()[row].click();
      detect();
      expect(named()).withContext(String(row)).toContain(row);
      expect(even(named())).withContext(String(row)).toBeTrue();
    }
  });

  it('writes every day when all of them fit, and groups by day at even distances too', async () => {
    await open();
    found(...upTo(5));
    pass(1300);
    expect(named()).toEqual([0, 1, 2, 3, 4]);
    ask();
    answer({
      columns: [{ key: 'arrival', label: 'Check-in', format: 'date' }, { key: 'count', label: 'Count', format: 'number' }],
      rows: Array.from({ length: 24 }, (_, i) => ({ arrival: `2030-03-${String(i + 1).padStart(2, '0')}`, count: 2 })), total: 24, page: 1, pageSize: 1000
    }, { columns: [], groupBy: [{ field: 'arrival', by: 'day' }], totals: [{ kind: 'count', field: null }] });
    pass(1300);
    expect(named().length).toBeLessThan(24);
    expect(even(named())).toBeTrue();
  });

  it('negative amounts are below the zero line, and a missing one is not there', async () => {
    await open();
    found(100, -40, null, 0);
    pass(1300);
    const zero = (drawing as unknown as { zeroAt: number }).zeroAt, [plus, minus, nothing] = drawing.bright;
    expect(drawing.bright.length).toBe(3);
    expect(plus.y).toBeLessThan(zero);
    expect(minus.y).toBeGreaterThan(zero);
    expect(nothing.y).toBeCloseTo(zero);
    expect(get('.top').textContent).toContain('1 has no unpaid balance.');
    const labels = (drawing as unknown as { labels: { text: string }[] }).labels.map(l => l.text);
    expect(labels).toContain('€0.00');
    expect(labels).toContain('-€40.00');
  });

  // ----- selecting -----

  it('a tap on a point selects its row and a click on a row its point', async () => {
    await open();
    found(...upTo(25));
    pass(1300);
    const select = spyOn(LightDrawing.prototype, 'select').and.callThrough();
    tap(chart().marks[3]);
    expect(pickedRows()).toEqual([3]);
    expect(headline()).toEqual(['€83.50', 'Unpaid balance · Room 104']);
    rows()[7].click();
    detect();
    expect(select.calls.mostRecent().args[0]).toBe(chart().marks[7]);
    expect(headline()[1]).toContain('Room 108');
    tap(chart().marks[7]);
    expect(pickedRows()).withContext('the same one again').toEqual([]);
    expect(headline()).toEqual(['25', 'bookings']);
  });

  it('a tap selects the nearest point within reach, also where points are close together', async () => {
    await open();
    found(...upTo(10));
    pass(1300);
    const [a, b] = drawing.bright;
    Object.assign(a, { x: 200, y: 200 });
    Object.assign(b, { x: 206, y: 200 });
    drawing.bright.slice(2).forEach(p => Object.assign(p, { x: 20, y: 20 }));
    expect(drawing.markAt(202, 201)).toBe(a.mark);
    expect(drawing.markAt(204, 201)).toBe(b.mark);
    expect(drawing.markAt(226, 200)).withContext('within reach').toBe(b.mark);
    expect(drawing.markAt(236, 200)).withContext('too far').toBeNull();
  });

  it('a drag selects nothing', async () => {
    await open();
    found(1, 2);
    pass(1300);
    const [p] = drawing.bright;
    pointer('pointerdown', p.x, p.y);
    pointer('pointermove', p.x + 40, p.y);
    pointer('pointerup', p.x, p.y);
    expect(pickedRows()).toEqual([]);
  });

  it('groups can be selected in both directions, and one from another page is only in the picture', async () => {
    await open();
    ask();
    answer(byState(30), BY_STATE);
    pass(1300);
    expect([chart().kind, drawing.bright.length, rows().length]).toEqual(['values', 24, 25]);
    expect(get('.top').textContent).toContain('The 24 largest of 30.');
    rows()[9].click();
    detect();
    expect(headline()).toEqual(['€100.00', 'S9']);
    const own = (state: string) => chart().marks.find(m => m.row['state'] === state)!;
    tap(own('S20'));
    expect(pickedRows()).toEqual([20]);
    tap(own('S29'));
    expect(pickedRows()).toEqual([]);
    expect(headline()).toEqual(['€300.00', 'S29']);
    tap(own('S29'));
    expect(headline()).toEqual(['30', 'groups']);
  });

  it('a count gives a block with a point for each booking, and any of them selects the group', async () => {
    await open();
    ask();
    answer(byCount(40, 9, 1), BY_COUNT);
    pass(1300);
    expect(chart().marks.map(m => pointsOf(m).length)).toEqual([40, 9, 1]);
    expect(get('.title').textContent).toBe('Bookings by status');
    for (const p of pointsOf(chart().marks[1]).filter((_, i) => i % 4 === 0)) {
      tapAt(p.x, p.y);
      expect(pickedRows()).toEqual([1]);
      tapAt(p.x, p.y);
      expect(pickedRows()).toEqual([]);
    }
    rows()[0].click();
    detect();
    expect(headline()).toEqual(['40', 'bookings · S0']);
  });

  it('never has more than 300 points, and says what one stands for', async () => {
    await open();
    ask();
    answer(byCount(900, 299, 1), BY_COUNT);
    pass(1300);
    expect(drawing.bright.length).toBeLessThanOrEqual(300);
    expect(chart().marks.every(m => pointsOf(m).length > 0)).toBeTrue();
    expect(get('.more').textContent).toBe('1 point is about 4 bookings.');
    const height = get('.view').clientHeight, width = get('.view').clientWidth;
    expect(drawing.bright.every(p => p.x > 0 && p.x < width && p.y > get('.top').offsetHeight && p.y < height)).toBeTrue();
  });

  // ----- the background -----

  it('the background is dim and small next to the results, and cannot be selected', async () => {
    await open();
    found(10, 20, 30);
    pass(2500);
    expect(Math.max(...drawing.dim.map(p => p.o))).toBeLessThan(0.3);
    expect(Math.min(...drawing.bright.map(p => p.o))).toBeGreaterThan(0.9);
    expect(Math.max(...drawing.dim.map(p => p.r))).toBeLessThan(Math.min(...drawing.bright.map(p => p.r)) / 2);
    const place = emptyPlace();
    Object.assign(drawing.dim[0], place);
    tapAt(place.x, place.y);
    expect(pickedRows()).toEqual([]);
    expect(get('.top').textContent).not.toContain('140');
  });

  it('is alone when nothing was found, and the text says 0', async () => {
    await open();
    found();
    pass(1000);
    expect([drawing.bright.length, drawing.dim.length > 0]).toEqual([0, true]);
    expect(headline()).toEqual(['0', 'bookings']);
    expect(get('.ask-status').textContent!.trim()).toBe('0 bookings found');
    tapAt(drawing.dim[0].x, drawing.dim[0].y);
    expect(headline()).toEqual(['0', 'bookings']);
  });

  // ----- the loop -----

  it('swarms while the question is read, and an error ends that', async () => {
    await open();
    const wide = () => Math.max(...drawing.dim.map(p => p.x)) - Math.min(...drawing.dim.map(p => p.x));
    pass(1500);
    const calm = wide();
    ask();
    pass(1500);
    expect(wide()).toBeLessThan(calm * 0.7);
    expect(headline()).toEqual(['', '']);
    backend.expectOne('/api/DataQueries/suggest').flush({}, { status: 503, statusText: 'busy' });
    detect();
    pass(2500);
    expect(wide()).toBeGreaterThan(calm * 0.85);
  });

  it('a new question leaves nothing of the old result', async () => {
    await open();
    found(1, 2, 3);
    pass(500);
    ask();
    expect(drawing.bright).toEqual([]);
    expect(get('.top').textContent!.trim()).toBe('');
    answer(bookings([5]));
    expect(drawing.bright.length).toBe(1);
  });

  it('rests after 20 seconds, and draws nothing in a hidden tab', async () => {
    await open();
    found(1);
    pass(REST_AFTER - 500);
    expect(frames.size).toBe(1);
    pass(6000);
    expect(frames.size).toBe(0);
    pointer('pointermove', 20, 20);
    expect(frames.size).toBe(1);
    spyOnProperty(document, 'hidden').and.returnValue(true);
    document.dispatchEvent(new Event('visibilitychange'));
    expect(frames.size).toBe(0);
  });

  it('without movement the result is there with the first drawing', async () => {
    const real = window.matchMedia.bind(window);
    spyOn(window, 'matchMedia').and.callFake(q => q.includes('reduced-motion') ? { matches: true } as MediaQueryList : real(q));
    await open();
    found(1, 2);
    pass(16);
    expect(headline()[0]).toBe('2');
    expect(drawing.bright.every(p => p.x === p.toX && p.y === p.toY)).toBeTrue();
    pass(100);
    expect(frames.size).toBe(0);
  });

  it('lowers its resolution twice on a slow device, then there is only the table', async () => {
    await open();
    found(1);
    drawn.calls.reset();
    for (let i = 0; i < 2; i++) pass(2200, 60);
    const scales = [...new Set(drawn.calls.allArgs().map(a => a[0] as number))];
    expect(scales.length).toBe(3);
    expect(scales[2]).toBeLessThan(scales[0]);
    pass(2200, 60);
    detect();
    expect([get('app-look-stage').hidden, note(), frames.size]).toEqual([true, ['This device is too slow for the picture, so there is only the table.'], 0]);
    expect(rows().length).toBe(1);
  });

  it('leaving the page stops the loop and frees the canvas', async () => {
    const added = spyOn(document, 'addEventListener').and.callThrough(), removed = spyOn(document, 'removeEventListener').and.callThrough();
    const visibility = (spy: jasmine.Spy) => spy.calls.allArgs().filter(a => a[0] === 'visibilitychange').length;
    await open();
    found(1, 2);
    pass(300);
    expect(frames.size).toBeGreaterThan(0);
    const canvas = get<HTMLCanvasElement>('.view canvas');
    expect(canvas.width).toBeGreaterThan(0);
    fixture.destroy();
    expect([frames.size, canvas.isConnected, canvas.width, canvas.height]).toEqual([0, false, 0, 0]);
    expect(visibility(removed)).toBe(visibility(added));
    document.dispatchEvent(new Event('visibilitychange'));
    expect(frames.size).toBe(0);
  });

  it('another look stops it too, and leaves nothing behind', async () => {
    await open();
    found(1, 2);
    pass(300);
    const canvas = get<HTMLCanvasElement>('.view canvas');
    fixture.componentInstance.onLook(LOOKS.find(l => l.key === 'none')!);
    detect();
    expect([frames.size, canvas.width, page().querySelectorAll('canvas').length, rows().length]).toEqual([0, 0, 0, 2]);
  });
});
