import { ApplicationRef, NgZone, signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, TestRequest, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import { APP_CONFIG } from '../../../configuration/app.config.token';
import { AssistantService } from '../../../core/assistant/assistant.service';
import { AuthService } from '../../../core/auth/services/auth.service';
import { setAccessToken } from '../../../core/auth/token-store';
import { QueryBuilderComponent } from '../query-builder.component';
import { QueryRow, SavedQuery } from '../query-builder.service';
import { testCatalog, testCatalogWithMore, testResult, testSuggestion } from '../query-builder.testing';
import { ANIMATED_ROWS, LookPicture, PictureInput, ROW_TIMES } from './look-picture';
import { ORB_RENDERER } from './ai-orb/orb-renderer';
import { LOOKS, LookColors, ORB, lookKey, rememberLook, rememberedLook } from './looks';

const signIn = (id: number) => setAccessToken(`x.${btoa(JSON.stringify({ sub: String(id) }))}.x`);
const WINDOWS = LOOKS.find(l => l.key === 'hotel-windows')!, NONE = LOOKS.find(l => l.key === 'none')!;
const wait = (ms: number) => new Promise(r => setTimeout(r, ms));

describe('Query Builder looks', () => {
  const realStorage = localStorage.getItem('selectedPropertyIds');
  let fixture: ComponentFixture<QueryBuilderComponent>;
  let backend: HttpTestingController;
  let assistant: { available: ReturnType<typeof signal<boolean>> };

  const page = () => fixture.nativeElement as HTMLElement;
  const get = <T extends HTMLElement>(selector: string) => page().querySelector<T>(selector)!;
  const all = (selector: string) => Array.from(page().querySelectorAll<HTMLElement>(selector));
  const detect = () => fixture.detectChanges();
  const click = (selector: string) => { get(selector).click(); detect(); };
  const lit = () => all('.win.on').map(w => w.dataset['room']);
  const picked = () => all('.win.pick').map(w => w.dataset['room']);
  const pickedRows = () => all('.results tbody tr').flatMap((r, i) => r.classList.contains('pick') ? [i] : []);
  const status = () => get('.ask-status').textContent!.trim();
  const moving = () => page().getAnimations({ subtree: true }).filter(a => a.playState !== 'finished' && !(a instanceof CSSTransition || a instanceof CSSAnimation));   // Angular Material has its own
  const beam = () => moving().filter(a => (a.effect as KeyframeEffect).target === get('.beam')).length > 0;
  const calls = (path: string) => backend.match(r => r.url === path);

  beforeEach(() => {
    signIn(7);
    localStorage.setItem('selectedPropertyIds', '[5]');
    localStorage.setItem(lookKey(), 'hotel-windows');
    const service = {
      available: signal(true), checked: signal(true), whyNot: signal<string | null>(null), remainingToday: signal<number | null>(5), refreshStatus: () => undefined
    };
    assistant = service;
    TestBed.configureTestingModule({
      providers: [{ provide: AssistantService, useValue: service }, { provide: AuthService, useValue: { isGuestUser: () => false } },
        { provide: ORB_RENDERER, useValue: () => null },   // the replacement has its own specs
        provideHttpClient(), provideHttpClientTesting(), provideRouter([]), { provide: APP_CONFIG, useValue: { apiUrl: '/api' } }]
    });
    backend = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    backend.verify();
    fixture?.destroy();
    localStorage.removeItem(lookKey());
    setAccessToken(null);
    if (realStorage === null) localStorage.removeItem('selectedPropertyIds'); else localStorage.setItem('selectedPropertyIds', realStorage);
  });

  async function settle(): Promise<void> { await Promise.all([WINDOWS, ORB].map(l => l.picture!().catch(() => null))); await wait(0); detect(); }
  /** The page with the picture loaded, and the hotel's rooms when it asks for them. */
  async function open(rooms: string[] | null = ['101', '102', '201', '202'], catalog = testCatalog()): Promise<void> {
    fixture = TestBed.createComponent(QueryBuilderComponent);
    detect();
    backend.expectOne('/api/DataQueries/catalog').flush(catalog);
    detect();
    await settle();
    if (rooms) { backend.expectOne(r => r.url === '/api/RoomsMaster' && r.params.get('propertyId') === '5').flush({ rooms: rooms.map(roomCode => ({ roomCode })) }); detect(); await settle(); }
  }
  it('every look shows the limited result, and none calls a part of it a share of the total', async () => {
    for (const look of LOOKS) {
      localStorage.setItem(lookKey(), look.key);
      fixture = TestBed.createComponent(QueryBuilderComponent);
      detect();
      backend.expectOne('/api/DataQueries/catalog').flush(testCatalog());
      detect();
      await look.picture?.().catch(() => null);
      await settle();
      backend.match(r => r.url === '/api/RoomsMaster').forEach(r => r.flush({ rooms: [{ roomCode: '101' }, { roomCode: '102' }] }));
      detect();
      const show = async (query: object, result: object) => {
        fixture.componentInstance.text.set('the first ones');
        fixture.componentInstance.ask();
        backend.expectOne('/api/DataQueries/suggest').flush(testSuggestion(query));
        backend.expectOne('/api/DataQueries/run').flush(testResult(result));
        detect();
        await settle();
        backend.match(r => r.url === '/api/RoomsMaster').forEach(r => r.flush({ rooms: [{ roomCode: '101' }, { roomCode: '102' }] }));
        await settle();
      };

      await show({ limit: 2 }, { total: 2, matching: 57 });
      expect(fixture.componentInstance.pictureInput().total).withContext(look.key).toBe(2);
      expect(get('.limited-count').textContent).withContext(look.key).toBe('2 of 57 bookings');
      expect(all('.results tbody tr').length).withContext(look.key).toBe(2);

      await show({ columns: [], groupBy: [{ field: 'state', by: null }], totals: [{ kind: 'count', field: null }], limit: 2 }, {
        columns: [{ key: 'state', label: 'Status', format: 'text' }, { key: 'count', label: 'Count', format: 'number' }],
        rows: [{ state: 'Booked', count: 3 }, { state: 'Checked in', count: 1 }], total: 2, matching: 3
      });
      expect(get('.limited-count').textContent).withContext(look.key).toBe('2 of 3 groups');
      expect(page().textContent).withContext(look.key).not.toMatch(/\d%|of the total|More than/);
      fixture.destroy();
    }
  });

  it('every look works with staff, room blocks and properties, and groups that share people have no shares', async () => {
    const text = (key: string, label: string) => ({ key, label, format: 'text' }), number = (key: string, label: string) => ({ key, label, format: 'number' });
    const count = { groupBy: [{ field: 'hotel', by: null }], totals: [{ kind: 'count', field: null }], columns: [], conditions: [] };
    for (const look of LOOKS) {
      localStorage.setItem(lookKey(), look.key);
      fixture = TestBed.createComponent(QueryBuilderComponent);
      detect();
      backend.expectOne('/api/DataQueries/catalog').flush(testCatalogWithMore());
      detect();
      await look.picture?.().catch(() => null);
      await settle();
      const rooms = () => backend.match(r => r.url === '/api/RoomsMaster').forEach(r => r.flush({ rooms: [{ roomCode: '101' }, { roomCode: '102' }] }));
      rooms();
      const show = async (query: object, result: object) => {
        fixture.componentInstance.text.set('something new');
        fixture.componentInstance.ask();
        backend.expectOne('/api/DataQueries/suggest').flush(testSuggestion({ conditions: [], ...query }));
        backend.expectOne('/api/DataQueries/run').flush(testResult(result));
        detect(); await settle(); rooms(); detect(); await settle();
        expect(get('.results tbody tr')).withContext(look.key).not.toBeNull();
      };
      const oneHotel = look.key === 'hotel-windows' || look.key === 'hotel-3d';

      await show({ dataSet: 'staff', columns: ['name', 'team', 'hotel'] }, {
        columns: [text('name', 'First name'), text('team', 'Department'), text('hotel', 'Properties')], rows: [{ name: 'Ann', team: 'Kitchen', hotel: 'Alpine Lodge, Sea View' }], total: 1
      });
      if (oneHotel) expect(fixture.componentInstance.stage().note).withContext(`${look.key}: staff have no room`).toContain('can show only results with rooms');

      await show({ dataSet: 'staff', ...count }, { columns: [text('hotel', 'Properties'), number('count', 'Count')], rows: [{ hotel: 'Alpine Lodge', count: 2 }, { hotel: 'Sea View', count: 3 }], total: 2 });
      expect(get('.group-note').textContent).withContext(look.key).toContain('counted in each of them');
      expect(page().textContent).withContext(look.key).not.toMatch(/\d%|of the total/);

      await show({ dataSet: 'roomBlocks', columns: ['room', 'start'] }, {
        columns: [text('room', 'Room'), { key: 'start', label: 'Start', format: 'date' }], rows: [{ room: '101', start: '2026-03-01' }], total: 1
      });
      if (look.key === 'hotel-windows') expect([fixture.componentInstance.stage().replaced, lit()]).toEqual([false, ['101']]);

      await show({ dataSet: 'properties', columns: ['hotel', 'rooms'] }, { columns: [text('hotel', 'Name'), number('rooms', 'Rooms')], rows: [{ hotel: 'Sea View', rooms: 12 }], total: 1 });
      if (look.key === 'hotel-windows') expect(fixture.componentInstance.stage().note).withContext(`${look.key}: a hotel is not a room`).toContain('can show only results with rooms');
      expect(fixture.componentInstance.found()).toBe('1 property found');
      fixture.destroy();
    }
  });

  const reduce = () => {
    const real = window.matchMedia.bind(window);
    spyOn(window, 'matchMedia').and.callFake(q => q.includes('reduced-motion') ? { matches: true } as MediaQueryList : real(q));
  };
  function ask(text = 'late payers'): TestRequest {
    const box = get<HTMLTextAreaElement>('textarea');
    box.value = text;
    box.dispatchEvent(new Event('input'));
    detect();
    click('.show-btn');
    return backend.expectOne('/api/DataQueries/suggest');
  }
  const run = () => backend.expectOne('/api/DataQueries/run');
  const rowsOf = (...rooms: (string | null)[]): QueryRow[] => rooms.map((room, i) => ({ room, who: `Guest ${i}`, arrival: '2026-03-10', owed: 10, money: 'EUR' }));
  function answer(r: TestRequest, rooms: (string | null)[], over = {}): void { r.flush(testResult({ rows: rowsOf(...rooms), total: rooms.length, ...over })); detect(); }
  /** A question with its rows on screen. */
  function found(...rooms: string[]): void { ask().flush(testSuggestion()); detect(); answer(run(), rooms); }

  // ----- the look and its colours -----

  it('has the colours before anything is loaded, and only on the page itself', () => {
    fixture = TestBed.createComponent(QueryBuilderComponent);
    detect();
    expect(page().style.getPropertyValue('--qb-page')).toBe('#050b1d');
    expect(getComputedStyle(page()).backgroundColor).toBe('rgb(5, 11, 29)');
    for (const element of [document.documentElement, document.body]) expect(element.style.getPropertyValue('--qb-page')).toBe('');
    calls('/api/DataQueries/catalog');
    // They go away with the page's own element
    expect(Array.from(document.querySelectorAll('.has-look'))).toEqual([page()]);
  });

  it('remembers the look for each user', () => {
    rememberLook(NONE);
    expect(rememberedLook().key).toBe('none');
    signIn(8);
    expect(rememberedLook()).withContext('has not chosen').toBe(LOOKS[0]);
    expect(LOOKS[0].key).toBe('hotel-3d');
    signIn(7);
    expect(rememberedLook().key).toBe('none');
  });

  it('uses the start look when the remembered one does not exist or the browser stores nothing', () => {
    localStorage.setItem(lookKey(), 'gone');
    expect(rememberedLook()).toBe(LOOKS[0]);
    localStorage.setItem(lookKey(), 'none');
    spyOn(Storage.prototype, 'getItem').and.throwError('blocked');
    spyOn(Storage.prototype, 'setItem').and.throwError('blocked');
    expect(rememberedLook()).toBe(LOOKS[0]);
    expect(() => rememberLook(NONE)).not.toThrow();
  });

  it('text has a contrast of at least 4.5 on everything it stands on', () => {
    const light = (hex: string) => [1, 3, 5].map(i => parseInt(hex.slice(i, i + 2), 16) / 255).map(c => c <= 0.04045 ? c / 12.92 : ((c + 0.055) / 1.055) ** 2.4)
      .reduce((sum, c, i) => sum + c * [0.2126, 0.7152, 0.0722][i], 0);
    const contrast = (a: string, b: string) => { const [x, y] = [light(a), light(b)].sort((m, n) => n - m); return (x + 0.05) / (y + 0.05); };
    for (const look of LOOKS.filter(l => l.colors)) {
      const c = look.colors as LookColors;
      for (const ink of ['ink', 'text', 'dim', 'accent', 'error', 'warn'] as const)
        for (const on of ['page', 'panel', 'field', 'head', 'hover', 'accent-soft'] as const) expect(contrast(c[ink], c[on])).withContext(`${look.key}: ${ink} on ${on}`).toBeGreaterThanOrEqual(4.5);
      expect(contrast(c['on-accent'], c.accent)).toBeGreaterThanOrEqual(4.5);
      expect(contrast(c.border, c.panel)).withContext('edge of a box').toBeGreaterThanOrEqual(3);
    }
  });

  it('switching keeps the question and the result and calls nothing, also back again', async () => {
    await open();
    found('101', '202');
    const rows = get('.results tbody').textContent;

    get('.look-btn').click();
    detect();
    const items = Array.from(document.querySelectorAll<HTMLElement>('[role=menuitemradio]'));
    expect(items.map(i => i.getAttribute('aria-checked'))).toEqual(['false', 'true', 'false', 'false', 'false', 'false']);
    items[5].click();
    detect();
    expect(get('app-look-stage')).toBeNull();
    expect(page().style.getPropertyValue('--qb-page')).toBe('');
    expect(rememberedLook().key).toBe('none');
    expect(get('.results tbody').textContent).toBe(rows);
    expect(get<HTMLTextAreaElement>('textarea').value).toBe('late payers');

    fixture.componentInstance.onLook(WINDOWS);
    detect();
    await settle();
    expect(lit()).toEqual(['202', '101']);
    expect(all('.dot').length).withContext('shown, not played again').toBe(0);
    expect(moving().every(a => a.effect!.getComputedTiming().endTime === 150)).toBeTrue();
    backend.verify();   // no question, no query and no rooms
  });

  // ----- a question -----

  it('the beam runs until the rows are there, then their windows light up', async () => {
    await open();
    expect(beam()).toBeFalse();
    const asked = ask();
    expect(status()).toBe('Searching');
    expect(beam()).toBeTrue();
    asked.flush(testSuggestion());
    detect();
    expect(beam()).withContext('the query is still running').toBeTrue();
    answer(run(), ['101', '202', '101', '999', null]);

    expect(beam()).toBeFalse();
    expect(lit()).toEqual(['202', '101']);
    expect(all('.dot').length).withContext('from a window to each of its rows').toBe(3);
    expect(status()).toBe('5 bookings found');
  });

  it('the beam ends on an error, a timeout and the daily limit', async () => {
    await open();
    for (const [code, reason] of [[500, ''], [504, ''], [429, 'limitReached']] as const) {
      const asked = ask();
      expect(beam()).toBeTrue();
      asked.flush({ message: 'no', reason }, { status: code, statusText: 'no' });
      detect();
      expect(beam()).withContext(String(code)).toBeFalse();
      expect(status()).toBe('');
    }
    expect(assistant.available()).toBeFalse();
  });

  it('the beam ends when the query fails', async () => {
    await open();
    ask().flush(testSuggestion());
    detect();
    run().flush({ message: 'no' }, { status: 500, statusText: 'no' });
    detect();
    expect(beam()).toBeFalse();
    expect(lit()).toEqual([]);
  });

  it('says that it is still working after 10 seconds, and the beam goes on', async () => {
    await open();
    jasmine.clock().install();
    try {
      const asked = ask();
      jasmine.clock().tick(9_900);
      detect();
      expect(status()).toBe('Searching');
      jasmine.clock().tick(200);
      detect();
      expect(status()).toBe('Still working on it');
      expect(beam()).toBeTrue();
      asked.flush(testSuggestion());
      detect();
      answer(run(), ['101']);
      expect(status()).toBe('1 booking found');
    } finally { jasmine.clock().uninstall(); }
  });

  it('a new question ends the old animation at once and nothing old is left', async () => {
    await open();
    found('101', '102');
    expect(moving().length).toBeGreaterThan(3);
    const old = moving();

    const asked = ask('others');
    expect(old.every(a => a.playState === 'idle')).toBeTrue();
    expect([lit().length, all('.dot').length]).toEqual([0, 0]);
    asked.flush(testSuggestion());
    detect();
    expect(all('.results tbody tr').length).toBe(0);
    answer(run(), ['201']);
    expect(lit()).toEqual(['201']);
    expect(all('.results tbody tr').length).toBe(1);
  });

  it('a question that fails leaves the old result and its windows, without playing it again', async () => {
    await open();
    found('101');
    ask('others').flush({}, { status: 503, statusText: 'busy' });
    detect();
    expect(lit()).toEqual(['101']);
    expect(all('.dot').length).toBe(0);
    expect(all('.results tbody tr').length).toBe(1);
  });

  it('animates 12 rows at most, all within a second, and every row is there at once', async () => {
    await open();
    found(...Array.from({ length: 25 }, (_, i) => ['101', '102', '201', '202'][i % 4]));
    const rows = all('.results tbody tr');
    expect(rows.length).toBe(25);
    expect(rows.filter(r => r.getAnimations().length).length).toBe(ANIMATED_ROWS);
    expect(all('.dot').length).toBe(ANIMATED_ROWS);
    for (const a of moving()) expect(a.effect!.getComputedTiming().endTime).toBeLessThanOrEqual(1000);
    expect((ANIMATED_ROWS - 1) * ROW_TIMES.step + ROW_TIMES.delay + ROW_TIMES.time).toBeLessThanOrEqual(1000);
    await wait(1000);
    expect(moving()).toEqual([]);
    expect(all('.dot').length).toBe(0);
    expect(get('.number').textContent).toBe('25');
  });

  it('without movement the same result is there directly', async () => {
    reduce();
    await open();
    const asked = ask();
    expect(moving()).toEqual([]);
    asked.flush(testSuggestion());
    detect();
    answer(run(), ['101', '202']);
    expect(moving()).toEqual([]);
    expect(lit()).toEqual(['202', '101']);
    expect(get('.number').textContent).toBe('2');
    expect(all('.dot').length).toBe(0);
  });

  it('sorting only fades, and a saved query plays the full sequence', async () => {
    await open();
    found('101', '102');
    click('th .sort-btn');
    expect(beam()).toBeFalse();
    answer(run(), ['102', '101']);
    expect(all('.dot').length).toBe(0);
    expect(moving().length).toBe(2);   // the rows and the building
    expect(moving().every(a => a.effect!.getComputedTiming().endTime === 150)).toBeTrue();

    fixture.componentInstance.openSaved({ id: '1', name: 'Mine', query: testSuggestion().query, removed: [] } as SavedQuery);
    detect();
    expect(beam()).toBeTrue();
    answer(run(), ['201']);
    expect(all('.dot').length).toBe(1);
  });

  it('shakes the box once when a part was not understood, and the picture stays calm', async () => {
    await open();
    ask().flush(testSuggestion({}, ['“VIP” is not known.']));
    detect();
    expect(moving().map(a => (a.effect as KeyframeEffect).target)).toEqual([get('app-query-sentence')]);
    expect(moving()[0].effect!.getTiming().iterations).toBe(1);
    expect(get('.not-understood')).not.toBeNull();
    click('.show-anyway');
    expect(beam()).toBeTrue();
    answer(run(), ['101']);
  });

  it('the animation does not start change detection, and ends with the page', async () => {
    await open();
    ask();
    let checks = 0;
    const sub = TestBed.inject(NgZone).onMicrotaskEmpty.subscribe(() => checks++);
    const tick = spyOn(TestBed.inject(ApplicationRef), 'tick').and.callThrough();
    await TestBed.inject(NgZone).runOutsideAngular(() => wait(200));
    expect([checks, tick.calls.count()]).toEqual([0, 0]);
    sub.unsubscribe();
    const running = moving();
    expect(running.length).toBeGreaterThan(1);
    fixture.destroy();
    expect(running.every(a => a.playState === 'idle')).toBeTrue();
  });

  it('stands still while the tab is hidden', async () => {
    await open();
    ask();
    const hidden = spyOnProperty(document, 'hidden').and.returnValue(true);
    document.dispatchEvent(new Event('visibilitychange'));
    expect(moving().every(a => a.playState === 'paused')).toBeTrue();
    hidden.and.returnValue(false);
    document.dispatchEvent(new Event('visibilitychange'));
    expect(moving().some(a => a.playState === 'paused')).toBeFalse();
  });

  // ----- rows and windows -----

  it('clicking a row highlights its window, and a window its rows', async () => {
    await open();
    found('101', '202', '101');
    all('.results tbody tr')[1].click();
    detect();
    expect(picked()).toEqual(['202']);
    expect(pickedRows()).toEqual([1]);

    all('.win.on').find(w => w.dataset['room'] === '101')!.click();
    detect();
    expect(picked()).toEqual(['101']);
    expect(pickedRows()).toEqual([0, 2]);

    all('.win:not(.on)')[0].click();
    detect();
    expect(picked()).withContext('a dark window does nothing').toEqual(['101']);
    all('.results tbody tr')[1].click();
    detect();
    all('.results tbody tr')[1].click();
    detect();
    expect(picked()).toEqual([]);
  });

  it('without a room in the result there is another picture or only the table', async () => {
    await open();
    ask().flush(testSuggestion());
    detect();
    run().flush({ ...testResult(), columns: testResult().columns.slice(1) });
    detect();
    await settle();
    noPicture('results with rooms');
    expect(all('.results tbody tr').length).toBe(2);
  });

  it('groups become bars, and the next question brings the building back', async () => {
    await open();
    ask().flush(testSuggestion({ columns: [], groupBy: [{ field: 'state', by: null }], totals: [{ kind: 'count', field: null }] }));
    detect();
    run().flush({ columns: [{ key: 'state', label: 'Status', format: 'text' }, { key: 'count', label: 'Count', format: 'number' }],
      rows: [{ state: 'Booked', count: 4 }, { state: 'Checked in', count: 2 }], total: 2, page: 1, pageSize: 1000 });
    detect();
    expect(all('.building .bar').map(b => b.textContent!.trim())).toEqual(['Booked4', 'Checked in2']);
    expect(status()).toBe('2 groups found');
    expect(all('.win').length).toBe(0);
    ask();
    expect(all('.building .bar').length).toBe(0);
    expect(all('.win').length).toBe(4);
  });

  it('the picture is not for screen readers or the keyboard', async () => {
    await open();
    found('101');
    expect(get('app-look-stage').getAttribute('aria-hidden')).toBe('true');
    expect(all('app-look-stage :is(button, a, input, [tabindex])').length).toBe(0);
  });

  // ----- when there is no picture -----

  const noPicture = (reason: string) => {
    expect(get('app-look-stage').hidden).toBeTrue();
    expect(all('.picture-note').length).toBe(1);
    expect(get('.picture-note').textContent).toContain(reason);
    expect(get('.picture-note').textContent).toMatch(/only the table\.$|Only the table is shown\.$/);
  };

  it('needs one hotel', async () => {
    localStorage.setItem('selectedPropertyIds', '[5,7]');
    await open(null);
    noPicture('only one hotel');
    found('101');
    expect(all('.results tbody tr').length).toBe(1);
    expect(all('.results tbody tr')[0].getAnimations()).toEqual([]);
  });

  it('needs access to the rooms, and does not ask for them without it', async () => {
    const catalog = testCatalog();
    await open(null, { ...catalog, dataSets: catalog.dataSets.filter(s => s.key !== 'rooms') });
    noPicture('Rooms Master');
  });

  it('shows 80 rooms, but not 81', async () => {
    const rooms = (count: number) => Array.from({ length: count }, (_, i) => String(100 * (1 + Math.floor(i / 20)) + i % 20));
    await open(rooms(80));
    expect(all('.win').length).toBe(80);
    expect(get('.picture-note')).toBeNull();
    fixture.destroy();
    await open(rooms(81));
    noPicture('has 81');
  });

  it('results do not wait for the rooms, and go on when these cannot be loaded', async () => {
    await open(null);
    found('101');
    expect(all('.results tbody tr').length).toBe(1);
    calls('/api/RoomsMaster')[0].flush({}, { status: 500, statusText: 'no' });
    detect();
    await settle();
    noPicture('could not be loaded');
    expect(all('.results tbody tr').length).toBe(1);
  });

  it('goes on without a picture when its file cannot be loaded', async () => {
    spyOn(WINDOWS, 'picture' as never).and.returnValue(Promise.reject(new Error('offline')) as never);
    await open();
    noPicture('Hotel windows could not be loaded');
    found('101');
    expect(all('.results tbody tr').length).toBe(1);
  });

  it('goes on without a picture when it breaks', async () => {
    const type = await WINDOWS.picture!();
    const show = spyOn(type.prototype as LookPicture, 'show').and.callFake((input: PictureInput) => { if (input.state === 'result') throw new Error('broken'); });
    await open();
    found('101');
    detect();
    noPicture('Hotel windows could not be loaded');
    expect(all('.results tbody tr').length).toBe(1);
    expect(get('app-look-stage').childElementCount).toBe(0);
    const before = show.calls.count();
    found('102');
    expect(show.calls.count()).toBe(before);
    expect(all('.results tbody tr').length).toBe(1);
  });
});
