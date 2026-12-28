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
import { HOTEL_RENDERER } from '../hotel-3d/hotel-renderer';
import { LOOKS, lookKey } from '../looks';
import { REST_AFTER } from '../webgl';
import { Mark, Ring } from './ai-orb.logic';
import { OrbDrawing, OrbStep } from './orb-drawing';
import { ORB_RENDERER, OrbFrame, createOrbRenderer } from './orb-renderer';

/** The page with the AI orb, as the look and as the replacement. The graphics card is made up, and so is the time. */
describe('Query Builder look: AI orb', () => {
  const realStorage = localStorage.getItem('selectedPropertyIds');
  const RealObserver = window.IntersectionObserver;
  let fixture: ComponentFixture<QueryBuilderComponent>;
  let backend: HttpTestingController;
  let drawing: OrbDrawing | null;
  let shown: jasmine.Spy;
  let orb: { size: jasmine.Spy; draw: jasmine.Spy; free: jasmine.Spy };
  let canDraw: boolean;
  /** WebGL contexts that are alive, and the most at the same time. */
  let contexts: { orb: number; hotel: number; most: number };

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
  const middle = () => [get('.number').textContent, get('.text').textContent];
  const ring = () => shown.calls.mostRecent().args[0] as Ring;
  const note = () => Array.from(page().querySelectorAll('.picture-note'), n => n.textContent);
  const picture = () => get('app-look-stage').hidden ? 'none' : get('app-ai-orb, [ng-version] .view .middle') ? 'orb' : get('app-look-stage .labels') ? 'hotel' : 'none';

  beforeEach(() => {
    localStorage.setItem('selectedPropertyIds', '[5]');
    localStorage.setItem(lookKey(), 'ai-orb');
    canDraw = true;
    drawing = null;
    time = 1000;
    frames = new Map();
    let id = 0;
    contexts = { orb: 0, hotel: 0, most: 0 };
    const born = (kind: 'orb' | 'hotel') => { contexts[kind]++; contexts.most = Math.max(contexts.most, contexts.orb + contexts.hotel); };
    orb = jasmine.createSpyObj('orb', ['size', 'draw', 'free']);
    orb.free.and.callFake(() => contexts.orb--);
    const hotel = jasmine.createSpyObj('hotel', ['render', 'setSize', 'setPixelRatio', 'dispose', 'forceContextLoss']);
    hotel.forceContextLoss.and.callFake(() => contexts.hotel--);
    spyOn(performance, 'now').and.callFake(() => time);
    spyOn(window, 'requestAnimationFrame').and.callFake(f => { frames.set(++id, f); return id; });
    spyOn(window, 'cancelAnimationFrame').and.callFake(i => { frames.delete(i); });
    window.IntersectionObserver = class { observe(): void { /* always on screen */ } disconnect(): void { /* nothing to stop */ } } as never;
    const step = OrbDrawing.prototype.step;
    spyOn(OrbDrawing.prototype, 'step').and.callFake(function (this: OrbDrawing, seconds: number, options: OrbStep) { drawing = this; return step.call(this, seconds, options); });
    shown = spyOn(OrbDrawing.prototype, 'show').and.callThrough();
    TestBed.configureTestingModule({
      providers: [
        { provide: AssistantService, useValue: { available: signal(true), checked: signal(true), whyNot: signal<string | null>(null), remainingToday: signal<number | null>(5), refreshStatus: () => undefined } },
        { provide: AuthService, useValue: { isGuestUser: () => false } },
        { provide: ORB_RENDERER, useValue: () => { if (!canDraw) return null; born('orb'); return orb; } }, { provide: HOTEL_RENDERER, useValue: () => { born('hotel'); return hotel; } },
        provideHttpClient(), provideHttpClientTesting(), provideRouter([]), { provide: APP_CONFIG, useValue: { apiUrl: '/api' } }
      ]
    });
    backend = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    backend.verify();
    fixture?.destroy();
    window.IntersectionObserver = RealObserver;
    localStorage.removeItem(lookKey());
    if (realStorage === null) localStorage.removeItem('selectedPropertyIds'); else localStorage.setItem('selectedPropertyIds', realStorage);
  });

  const HOUSE = ['101', '102', '103', '201', '202', '203'];
  async function settle(): Promise<void> { await Promise.all(LOOKS.map(l => l.picture?.().catch(() => null))); await new Promise(r => setTimeout(r)); detect(); }
  async function open(catalog = testCatalog()): Promise<void> {
    fixture = TestBed.createComponent(QueryBuilderComponent);
    detect();
    backend.expectOne('/api/DataQueries/catalog').flush(catalog);
    detect();
    await settle();
  }
  async function giveRooms(rooms: string[] | null = HOUSE): Promise<void> {
    const request = backend.expectOne(r => r.url === '/api/RoomsMaster');
    if (rooms) request.flush({ rooms: rooms.map(roomCode => ({ roomCode })) }); else request.flush({}, { status: 500, statusText: 'no' });
    detect();
    await settle();
  }
  /** The start look, with the orb as its replacement. */
  async function openHotel(look = 'hotel-3d'): Promise<void> { localStorage.setItem(lookKey(), look); await open(); await giveRooms(); }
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
  const bookings = (rooms: string[], withRoom = true): QueryResult => ({
    columns: [...(withRoom ? [{ key: 'room', label: 'Room', format: 'text' as const }] : []), { key: 'who', label: 'Guest name', format: 'text' }, { key: 'checkIn', label: 'Check-in', format: 'date' }, { key: 'owed', label: 'Unpaid balance', format: 'currency' }],
    rows: rooms.map((room, i) => ({ room, who: `Guest ${i}`, checkIn: '2030-03-10', owed: 80.5 + i, money: 'EUR' })), total: rooms.length, page: 1, pageSize: 25
  });
  const found = (...rooms: string[]) => { ask(); answer(bookings(rooms)); };
  const BY_STATE = { columns: [], groupBy: [{ field: 'state', by: null }], totals: [{ kind: 'sum', field: 'owed' }] };
  const BY_TWO = { ...BY_STATE, groupBy: [{ field: 'state', by: null }, { field: 'nights', by: null }] };
  const byState = (count = 3): QueryResult => ({
    columns: [{ key: 'state', label: 'Status', format: 'text' }, { key: 'money', label: 'Currency', format: 'text' }, { key: 'sum_owed', label: 'Sum of unpaid balance', format: 'currency' }],
    rows: Array.from({ length: count }, (_, i) => ({ state: `S${i}`, money: 'EUR', sum_owed: 10 * (i + 1) })), total: count, page: 1, pageSize: 1000
  });
  const byTwo = (): QueryResult => ({ ...byState(), columns: [...byState().columns, { key: 'nights', label: 'Nights', format: 'number' }], rows: byState().rows.map(r => ({ ...r, nights: 2 })) });
  function pointer(type: string, x: number, y: number): void {
    const box = get('.view').getBoundingClientRect();
    get('.view').dispatchEvent(new PointerEvent(type, { pointerId: 1, isPrimary: true, button: 0, clientX: box.left - 1 + x, clientY: box.top - 1 + y }));
    detect();
  }
  function tap(mark: Mark): void { const { x, y } = drawing!.whereIs(mark); pointer('pointerdown', x, y); pointer('pointerup', x, y); }

  // ----- the look -----

  it('is in the menu, and 3D hotel stays the start look', () => {
    expect(LOOKS.map(l => l.key)).toEqual(['hotel-3d', 'hotel-windows', 'ai-orb', 'points-of-light', 'key-cards', 'none']);
  });

  it('gets the rows of the page, 24 at most, and never asks for rooms', async () => {
    localStorage.setItem('selectedPropertyIds', '[5,7]');
    await open();
    const rooms = Array.from({ length: 25 }, (_, i) => String(101 + i));
    ask();
    answer({ ...bookings(rooms), total: 312 });
    pass(1000);
    expect(ring().marks.map(m => m.label)).toEqual(rooms.slice(0, 24));
    expect(ring().kind).toBe('days');
    expect(shown.calls.mostRecent().args[1]).withContext('with the sequence').toBeTrue();
    expect(get('.top').textContent).toContain('24 of 312 shown');
    expect(middle()).toEqual(['312', 'bookings']);
    expect([rows().length, picture(), note()]).toEqual([25, 'orb', []]);
  });

  it('a tap on a mark selects its row and a click on a row its mark', async () => {
    await open();
    found(...Array.from({ length: 25 }, (_, i) => String(101 + i)));
    pass(1500);
    const select = spyOn(OrbDrawing.prototype, 'select').and.callThrough();
    const scroll = spyOn(Element.prototype, 'scrollIntoView');
    tap(ring().marks[3]);
    expect(pickedRows()).toEqual([3]);
    expect(middle()).toEqual(['€83.50', 'Unpaid balance · Room 104']);

    rows()[7].click();
    detect();
    expect(select.calls.mostRecent().args[0]).toBe(ring().marks[7]);
    expect(middle()[1]).toContain('Room 108');
    rows()[24].click();
    detect();
    expect(select.calls.mostRecent().args[0]).withContext('has no mark').toBeNull();
    expect(middle()[1]).toContain('Room 125');

    pointer('pointerdown', 3, 3);
    pointer('pointerup', 3, 3);
    expect(pickedRows()).toEqual([]);
    expect(middle()).toEqual(['25', 'bookings']);
    expect(scroll).not.toHaveBeenCalled();
  });

  it('dragging turns the ring and selects nothing', async () => {
    await open();
    found('101', '102');
    pass(1500);
    const before = drawing!.whereIs(ring().marks[0]);
    pointer('pointerdown', before.x, before.y);
    pointer('pointermove', before.x + 100, before.y);
    pointer('pointerup', before.x + 100, before.y);
    pass(100);
    const after = drawing!.whereIs(ring().marks[0]);
    expect(Math.hypot(after.x - before.x, after.y - before.y)).toBeGreaterThan(20);
    expect(pickedRows()).toEqual([]);
    tap(ring().marks[1]);
    expect(pickedRows()).withContext('also when it is turned').toEqual([1]);
  });

  it('groups can be selected in both directions, also one that is not on this page of the table', async () => {
    await open();
    ask();
    answer(byState(30), BY_STATE);
    pass(1500);
    expect(ring().kind).toBe('shares');
    expect(rows().length).toBe(25);
    rows()[9].click();
    detect();
    expect(pickedRows()).toEqual([9]);
    expect(middle()[0]).toBe('€100.00');

    const own = (state: string) => ring().marks.find(m => m.row?.['state'] === state)!;
    tap(own('S20'));
    expect(pickedRows()).toEqual([20]);
    tap(own('S29'));
    expect(pickedRows()).toEqual([]);
    expect(middle()).toEqual(['€300.00', 'S29 · 6%']);
    tap(ring().marks[23]);
    expect(middle()[1]).toContain('7 others');
    tap(ring().marks[23]);
    expect(middle()[0]).toBe('€4,650.00');
  });

  it('is calm without marks when nothing was found, and both the middle and the text say 0', async () => {
    await open();
    ask();
    answer(bookings([]));
    pass(1000);
    expect(ring().marks).toEqual([]);
    expect(middle()).toEqual(['0', 'bookings']);
    expect(get('.ask-status').textContent!.trim()).toBe('0 bookings found');
    expect((orb.draw.calls.mostRecent().args[0] as OrbFrame).energy).toBeLessThan(0.02);
    pass(REST_AFTER + 2000);
    expect(frames.size).toBe(0);
  });

  it('swirls while the question is read, and an error ends that', async () => {
    await open();
    const energy = () => (orb.draw.calls.mostRecent().args[0] as OrbFrame).energy;
    ask();
    pass(1500);
    expect(energy()).toBeGreaterThan(0.7);
    backend.expectOne('/api/DataQueries/suggest').flush({}, { status: 503, statusText: 'busy' });
    detect();
    pass(2500);
    expect(energy()).toBeLessThan(0.02);
  });

  it('rests after 20 seconds, and draws nothing in a hidden tab', async () => {
    await open();
    found('101');
    pass(REST_AFTER - 500);
    expect(frames.size).toBe(1);
    pass(3000);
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
    found('101', '102');
    pass(16);
    const first = orb.draw.calls.mostRecent().args[0] as OrbFrame;
    expect(middle()[0]).toBe('2');
    pass(200);
    expect(orb.draw.calls.mostRecent().args[0]).toEqual(first);
    expect(frames.size).toBe(0);
  });

  it('lowers its resolution twice on a slow device, then there is only the table', async () => {
    await open();
    found('101');
    orb.size.calls.reset();
    for (let i = 0; i < 2; i++) pass(2200, 60);
    const widths = orb.size.calls.allArgs().map(a => a[0] as number);
    expect(widths.length).toBe(2);
    expect(widths[1]).toBeLessThan(widths[0]);
    pass(2200, 60);
    detect();
    expect([picture(), note(), contexts.orb, frames.size]).toEqual(['none', ['This device is too slow for the picture, so there is only the table.'], 0, 0]);
  });

  it('leaving the page stops the loop and gives everything back', async () => {
    await open();
    found('101', '102');
    pass(300);
    const canvases = Array.from(page().querySelectorAll('canvas'));
    expect(canvases.length).toBe(2);
    fixture.destroy();
    expect([frames.size, contexts.orb, orb.free.calls.count()]).toEqual([0, 0, 1]);
    expect(canvases.map(c => [c.isConnected, c.width])).toEqual([[false, 0], [false, 0]]);
    document.dispatchEvent(new Event('visibilitychange'));
    expect(frames.size).toBe(0);
  });

  it('frees its shaders, buffer and context', () => {
    const calls: string[] = [];
    const gl = new Proxy({}, {
      get: (_, name: string) => name === 'getParameter' ? () => 'NVIDIA' : name === 'getProgramParameter' ? () => true
        : name === 'getExtension' ? (e: string) => e === 'WEBGL_lose_context' ? { loseContext: () => calls.push('loseContext') } : null
          : /^[A-Z_]+$/.test(name) ? name : () => { calls.push(name); return {}; }
    });
    const renderer = createOrbRenderer({ getContext: () => gl, width: 1, height: 1 } as unknown as HTMLCanvasElement)!;
    expect(calls.filter(c => c.startsWith('delete') || c === 'loseContext')).toEqual([]);
    renderer.free();
    expect(calls.filter(c => c.startsWith('delete') || c === 'loseContext')).toEqual(['deleteShader', 'deleteShader', 'deleteProgram', 'deleteBuffer', 'loseContext']);
    expect(createOrbRenderer({ getContext: () => null } as unknown as HTMLCanvasElement)).toBeNull();
  });

  // ----- the replacement -----

  const many = Array.from({ length: 81 }, (_, i) => String(100 * (1 + Math.floor(i / 20)) + i % 20));
  for (const [look, name] of [['hotel-3d', '3D hotel'], ['hotel-windows', 'Hotel windows']]) {
    it(`replaces ${name} when it has no hotel to show`, async () => {
      localStorage.setItem(lookKey(), look);
      const check = (reason: string) => {
        expect(picture()).withContext(reason).toBe('orb');
        expect(note()).toEqual([`${reason} The AI orb is shown instead.`]);
        fixture.destroy();
      };
      localStorage.setItem('selectedPropertyIds', '[5,7]');
      await open();
      check(`${name} can show only one hotel.`);
      localStorage.setItem('selectedPropertyIds', '[5]');
      const catalog = testCatalog();
      await open({ ...catalog, dataSets: catalog.dataSets.filter(s => s.key !== 'rooms') });
      check(`${name} needs access to Rooms Master.`);
      for (const [rooms, reason] of [[many, `${name} can show at most 80 rooms, and this hotel has 81.`], [[], 'This hotel has no rooms yet.'], [null, 'The rooms could not be loaded.']] as const) {
        await open();
        await giveRooms(rooms as string[] | null);
        check(reason);
      }
    });

    it(`replaces ${name} for results that it cannot show, and goes away again`, async () => {
      await openHotel(look);
      const own = () => !get('.middle') && !get('app-look-stage').hidden;
      ask();
      answer(bookings(['101', '102'], false));
      await settle();
      expect([picture(), note()]).toEqual(['orb', [`${name} can show only results with rooms. The AI orb is shown instead.`]]);
      expect(ring().marks.length).toBe(2);
      expect(shown.calls.mostRecent().args[1]).withContext('shown, not played').toBeFalse();
      expect(rows().length).toBe(2);
      rows()[1].click();
      detect();
      expect(middle()[0]).toBe('€81.50');

      ask();
      answer(byTwo(), BY_TWO);
      await settle();
      expect(note()).toEqual([`${name} cannot draw these groups. The AI orb is shown instead.`]);
      expect(ring().title).toContain('by status and nights');
      found('101');
      await settle();
      expect(own()).toBeTrue();
      expect(note()).toEqual([]);
    });
  }

  it('does not switch while a question is read: the picture that is there shows its own search', async () => {
    await openHotel();
    ask();
    pass(300);
    expect(picture()).toBe('hotel');
    backend.expectOne('/api/DataQueries/suggest').flush(testSuggestion(BY_TWO));
    detect();
    await settle();
    expect(picture()).withContext('the query is still running').toBe('hotel');
    backend.expectOne('/api/DataQueries/run').flush(byTwo());
    detect();
    await settle();
    expect(picture()).toBe('orb');

    ask();
    pass(1000);
    await settle();
    expect([picture(), note().length]).toEqual(['orb', 1]);
    expect((orb.draw.calls.mostRecent().args[0] as OrbFrame).energy).toBeGreaterThan(0.6);
    answer(bookings(['101']));
    await settle();
    expect(picture()).toBe('hotel');

    ask();
    backend.expectOne('/api/DataQueries/suggest').flush({}, { status: 503, statusText: 'busy' });
    detect();
    await settle();
    expect(picture()).toBe('hotel');
  });

  it('switches at once when the selected hotels change, also while a question is read', async () => {
    await openHotel();
    const select = async (ids: string) => { localStorage.setItem('selectedPropertyIds', ids); window.dispatchEvent(new Event('focus')); detect(); await settle(); };
    await select('[5,7]');
    expect(picture()).toBe('orb');
    await select('[5]');
    expect(picture()).toBe('hotel');
    ask();
    await select('[5,7]');
    expect(picture()).toBe('orb');
    backend.expectOne('/api/DataQueries/suggest').flush({}, { status: 503, statusText: 'busy' });
    detect();
  });

  it('has one WebGL context at a time, and ten switches leave nothing behind', async () => {
    await openHotel();
    const listeners = spyOn(document, 'addEventListener').and.callThrough(), removed = spyOn(document, 'removeEventListener').and.callThrough();
    const visibility = (spy: jasmine.Spy) => spy.calls.allArgs().filter(a => a[0] === 'visibilitychange').length;
    for (let i = 0; i < 10; i++) {
      ask();
      answer(bookings(['101'], i % 2 === 1));
      await settle();
      pass(1000);
      expect(picture()).toBe(i % 2 ? 'hotel' : 'orb');
      expect([contexts.orb + contexts.hotel, frames.size, page().querySelectorAll('canvas').length]).toEqual([1, 1, i % 2 ? 1 : 2]);
    }
    expect(contexts.most).withContext('also during a switch').toBe(1);
    expect(visibility(removed)).toBe(visibility(listeners));
    fixture.destroy();
    expect([contexts.orb, contexts.hotel, frames.size]).toEqual([0, 0, 0]);
  });

  it('a switch that is not finished when the next one comes leaves nothing behind', async () => {
    await openHotel();
    const select = (ids: string) => { localStorage.setItem('selectedPropertyIds', ids); window.dispatchEvent(new Event('focus')); detect(); };
    for (const ids of ['[5,7]', '[5]', '[5,7]', '[5]', '[5,7]']) select(ids);
    await settle();
    expect([picture(), contexts.orb, contexts.hotel, contexts.most]).toEqual(['orb', 1, 0, 1]);
  });

  it('without the orb there is only the table, with one short line', async () => {
    canDraw = false;
    localStorage.setItem('selectedPropertyIds', '[5,7]');
    localStorage.setItem(lookKey(), 'hotel-3d');
    await open();
    expect([picture(), note()]).toEqual(['none', ['3D hotel can show only one hotel. Only the table is shown.']]);
    fixture.destroy();

    canDraw = true;
    spyOn(LOOKS[2], 'picture' as never).and.returnValue(Promise.reject(new Error('offline')) as never);
    await open();
    expect([picture(), note()]).toEqual(['none', ['3D hotel can show only one hotel. Only the table is shown.']]);
    found('101');
    expect([rows().length, note().length]).toEqual([1, 1]);
  });

  it('amounts in different currencies are left to the table', async () => {
    await open();
    ask();
    answer({ ...byState(2), columns: byState().columns.slice(1), rows: [{ money: 'EUR', sum_owed: 5 }, { money: 'USD', sum_owed: 6 }] }, { ...BY_STATE, groupBy: [{ field: 'money', by: null }] });
    await settle();
    expect(note()).toEqual(['These amounts are in different currencies, so there is only the table.']);
    expect(picture()).toBe('none');
    found('101');
    await settle();
    expect([picture(), note()]).toEqual(['orb', []]);
  });

  it('the line about the replacement is normal text, and screen readers do not get it again with every question', async () => {
    localStorage.setItem('selectedPropertyIds', '[5,7]');
    localStorage.setItem(lookKey(), 'hotel-3d');
    await open();
    const line = get('.picture-note');
    expect(getComputedStyle(line).color).toBe('rgb(219, 229, 247)');
    expect(line.closest('[role=status], [role=alert], [aria-live]')).toBeNull();
    found('101');
    ask();
    expect(get('.picture-note')).withContext('the same line stays').toBe(line);
    answer(bookings(['102']));
    expect(get('.picture-note')).toBe(line);
  });
});
