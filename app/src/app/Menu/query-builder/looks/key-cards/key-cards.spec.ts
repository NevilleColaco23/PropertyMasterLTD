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
import { CardDeck, DeckStep } from './card-deck';

/** The page with Key cards. The time is made up. */
describe('Query Builder look: Key cards', () => {
  const realStorage = localStorage.getItem('selectedPropertyIds');
  const RealObserver = window.IntersectionObserver;
  const CARDS = LOOKS.find(l => l.key === 'key-cards')!, NONE = LOOKS.find(l => l.key === 'none')!;
  let fixture: ComponentFixture<QueryBuilderComponent>;
  let backend: HttpTestingController;
  let deck: CardDeck;
  let time: number;
  let frames: Map<number, FrameRequestCallback>;

  function pass(milliseconds: number, each = 16): void {
    for (const end = time + milliseconds; time < end;) {
      time += each;
      const now = [...frames.values()];
      frames.clear();
      now.forEach(f => f(time));
    }
    detect();   // a picture can mark a row after the page was drawn
  }
  const page = () => fixture.nativeElement as HTMLElement;
  const get = <T extends HTMLElement>(selector: string) => page().querySelector<T>(selector)!;
  const all = (selector: string) => Array.from(page().querySelectorAll<HTMLElement>(selector));
  const rows = () => all('.results tbody tr');
  const pickedRows = () => rows().flatMap((r, i) => r.classList.contains('pick') ? [i] : []);
  const detect = () => fixture.detectChanges();
  const clickRow = (i: number) => { rows()[i].click(); detect(); };
  const names = () => all('.card .name').map(n => n.textContent);
  const which = () => get('.which').textContent;
  /** The card nearest to the eye, when it is in front and shows its face. */
  function inFront(): number {
    const near = [...deck.cards].sort((a, b) => b.z - a.z)[0];
    return near.z > 80 && Math.abs(Math.cos(near.turn * Math.PI / 180) + 1) < 0.01 ? deck.cards.indexOf(near) : -1;
  }

  beforeEach(() => {
    localStorage.setItem('selectedPropertyIds', '[5,7]');
    localStorage.setItem(lookKey(), 'key-cards');
    time = 1000;
    frames = new Map();
    let id = 0;
    spyOn(performance, 'now').and.callFake(() => time);
    spyOn(window, 'requestAnimationFrame').and.callFake(f => { frames.set(++id, f); return id; });
    spyOn(window, 'cancelAnimationFrame').and.callFake(i => { frames.delete(i); });
    window.IntersectionObserver = class { observe(): void { /* always on screen */ } disconnect(): void { /* nothing to stop */ } } as never;
    const step = CardDeck.prototype.step;
    spyOn(CardDeck.prototype, 'step').and.callFake(function (this: CardDeck, seconds: number, options: DeckStep) { deck = this; return step.call(this, seconds, options); });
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

  async function loaded(): Promise<void> {
    await CARDS.picture!();
    await new Promise(r => setTimeout(r));
    detect();
  }
  async function open(): Promise<void> {
    fixture = TestBed.createComponent(QueryBuilderComponent);
    detect();
    backend.expectOne('/api/DataQueries/catalog').flush(testCatalog());
    detect();
    await loaded();
  }
  function ask(): void {
    const box = get<HTMLTextAreaElement>('textarea');
    box.value = 'late payers';
    box.dispatchEvent(new Event('input'));
    detect();
    get('.show-btn').click();
    detect();
  }
  const run = (result: QueryResult) => { backend.expectOne('/api/DataQueries/run').flush(result); detect(); };
  function answer(result: QueryResult, query = {}): void {
    backend.expectOne('/api/DataQueries/suggest').flush(testSuggestion(query));
    detect();
    run(result);
  }
  const bookings = (count: number, total = count, first = 101): QueryResult => ({
    columns: [{ key: 'room', label: 'Room', format: 'text' }, { key: 'who', label: 'Guest name', format: 'text' }, { key: 'owed', label: 'Unpaid balance', format: 'currency' }],
    rows: Array.from({ length: count }, (_, i) => ({ room: String(first + i), who: 'Ann Lee', owed: 80 + i, money: 'EUR' })), total, page: 1, pageSize: 25
  });
  const found = (count: number, total = count) => { ask(); answer(bookings(count, total)); pass(2500); };
  function byState(count: number): void {
    ask();
    answer({
      columns: [{ key: 'state', label: 'Status', format: 'text' }, { key: 'count', label: 'Count', format: 'number' }],
      rows: Array.from({ length: count }, (_, i) => ({ state: `S${i}`, count: 5 })), total: count, page: 1, pageSize: 1000
    }, { columns: [], groupBy: [{ field: 'state', by: null }], totals: [{ kind: 'count', field: null }] });
    pass(2500);
  }
  function pointer(type: string, x: number, y = 0): void {
    const box = get('.view').getBoundingClientRect();
    get('.view').dispatchEvent(new PointerEvent(type, { pointerId: 1, isPrimary: true, button: 0, clientX: box.left + x, clientY: box.top + y }));
    detect();
  }
  function swipe(by: number): void {
    pointer('pointerdown', 200);
    pointer('pointermove', 200 + by / 2);
    pointer('pointermove', 200 + by);
    pointer('pointerup', 200 + by);
    pass(1500);
  }
  /** Taps the middle of a card, where it is on the screen. */
  function tap(card: number): void {
    const { x, y, z } = deck.cards[card], size = 1100 / (1100 - z), box = get('.view').getBoundingClientRect();
    const middle = parseFloat(get('.scene').style.getPropertyValue('--middle'));
    pointer('pointerdown', box.width / 2 + x * size, middle + y * size);
    pointer('pointerup', box.width / 2 + x * size, middle + y * size);
    pass(1500);
  }

  // ----- the cards -----

  it('gets the first 12 rows of the page, for any number of hotels, and loads nothing else', async () => {
    await open();
    found(25, 312);
    expect(names()).toEqual(Array.from({ length: 12 }, (_, i) => String(101 + i)));
    expect(get('.headline').textContent).toBe('312 bookings');
    expect(get('.more').textContent).toBe('12 of 312 shown');
    expect([which(), inFront(), pickedRows()]).toEqual(['1 of 12', 0, [0]]);
    expect(rows().length).toBe(25);
  });

  it('spins while the question is read, and the cards come forward one after another', async () => {
    await open();
    const turned = (ms: number) => { const from = deck.cards[0].turn; pass(ms); return Math.abs(deck.cards[0].turn - from); };
    pass(1000);
    const calm = turned(300);
    ask();
    pass(300);
    expect(turned(300)).toBeGreaterThan(calm * 5);
    expect([get('.headline').textContent!.trim(), names(), which()]).toEqual(['', [], '']);
    answer(bookings(12));
    pass(100);
    expect(deck.cards[0].z).toBeGreaterThan(deck.cards[11].z);
    pass(2000);
    expect(inFront()).toBe(0);
  });

  it('no card comes forward when nothing was found, and the text says 0', async () => {
    await open();
    found(0);
    expect([get('.headline').textContent, names(), which(), inFront()]).toEqual(['0 bookings', [], '', -1]);
    swipe(-200);
    expect(inFront()).toBe(-1);
  });

  it('a group has one card, 12 at most, and belongs to its row', async () => {
    await open();
    byState(20);
    expect(names()).toEqual(Array.from({ length: 12 }, (_, i) => `S${i}`));
    expect([get('.headline').textContent, get('.more').textContent]).toEqual(['20 groups', '12 of 20 shown']);
    swipe(-110);
    expect(pickedRows()).toEqual([1]);
    clickRow(4);
    pass(1500);
    expect(inFront()).toBe(4);
    clickRow(15);
    expect(which()).toContain('This group has no card.');
  });

  it('long names and amounts stay on the card', async () => {
    await open();
    ask();
    const long = bookings(1);
    long.rows[0] = { room: 'The Presidential Honeymoon Suite with a view', who: 'Bartholomew Featherstonehaugh-Cholmondeley', owed: 123456789012.5, money: 'EUR' };
    answer(long);
    const face = get('.face'), name = get('.face .name');
    expect(name.scrollWidth).toBeGreaterThan(name.clientWidth);
    expect(getComputedStyle(name).textOverflow).toBe('ellipsis');
    expect(face.scrollWidth).toBe(face.clientWidth);
    expect(face.scrollHeight).toBeLessThanOrEqual(face.clientHeight);
    const amount = get('.face .amount');
    expect(amount.scrollWidth).withContext('an amount is never cut').toBeLessThanOrEqual(amount.clientWidth);
  });

  // ----- the card in front and the selected row -----

  it('a swipe marks the row of the card in front, a tap too, and a click on a row brings its card', async () => {
    await open();
    found(25);
    swipe(-220);
    expect([inFront(), pickedRows(), which()]).toEqual([2, [2], '3 of 12']);
    swipe(110);
    expect([inFront(), pickedRows()]).toEqual([1, [1]]);
    swipe(-40);
    expect(inFront()).withContext('a short swipe').toBe(2);
    tap(3);
    expect([inFront(), pickedRows()]).toEqual([3, [3]]);
    clickRow(7);
    pass(1500);
    expect([inFront(), which()]).toEqual([7, '8 of 12']);
    clickRow(7);
    pass(16);
    expect(pickedRows()).withContext('a card is always in front').toEqual([7]);
  });

  it('a swipe stops at the first and the last card', async () => {
    await open();
    found(3);
    swipe(300);
    expect([inFront(), pickedRows(), which()]).toEqual([0, [0], '1 of 3']);
    swipe(-2000);
    expect([inFront(), pickedRows(), which()]).toEqual([2, [2], '3 of 3']);
  });

  it('steps back for a row without a card, and a swipe or a tap brings the cards forward again', async () => {
    await open();
    found(25);
    for (const forward of [() => swipe(-110), () => tap(1)]) {
      clickRow(0);
      clickRow(14);
      pass(1500);
      expect([inFront(), pickedRows(), which()]).toEqual([-1, [14], 'This row has no card. Only the first 12 have one.']);
      forward();
      expect([inFront(), pickedRows(), which()]).toEqual([1, [1], '2 of 12']);
    }
  });

  it('scrolling the page changes nothing', async () => {
    await open();
    found(25);
    clickRow(14);
    pointer('pointerdown', 200);
    pointer('pointermove', 170);
    pointer('pointercancel', 170);
    pass(1500);
    expect([inFront(), pickedRows()]).toEqual([-1, [14]]);
    expect(getComputedStyle(get('.view')).touchAction).toBe('pan-y');
  });

  it('starts with the card of the selected row when the look is chosen, and with the first one without a selection', async () => {
    await open();
    found(25);
    clickRow(5);
    const choose = async (look: typeof NONE) => { fixture.componentInstance.onLook(look); detect(); await loaded(); pass(1500); };
    await choose(NONE);
    await choose(CARDS);
    expect([inFront(), pickedRows(), which()]).toEqual([5, [5], '6 of 12']);
    await choose(NONE);
    fixture.componentInstance.selected.set([]);
    await choose(CARDS);
    expect([inFront(), pickedRows()]).toEqual([0, [0]]);
  });

  it('a new result, another page and another order start with the first card', async () => {
    await open();
    found(25, 60);
    const again = (start: () => void, result: QueryResult) => {
      swipe(-330);
      expect(pickedRows()).toEqual([3]);
      start();
      detect();
      run(result);
      pass(2500);
      expect([inFront(), pickedRows(), which(), names()[0]]).toEqual([0, [0], '1 of 12', String(result.rows[0]['room'])]);
    };
    again(() => get('[aria-label="Next page"]').click(), { ...bookings(25, 60, 201), page: 2 });
    again(() => get('th .sort-btn').click(), bookings(25, 60, 301));
    swipe(-330);
    found(25, 60);
    expect([inFront(), pickedRows()]).toEqual([0, [0]]);
  });

  it('another page of groups starts with the first card too', async () => {
    await open();
    byState(30);
    swipe(-110);
    get('[aria-label="Next page"]').click();
    detect();
    pass(1500);
    expect([names(), inFront(), pickedRows()]).toEqual([['S25', 'S26', 'S27', 'S28', 'S29'], 0, [0]]);
  });

  it('a swipe changes only the mark: nothing is read out, focused or scrolled', async () => {
    await open();
    found(25);
    const live = () => all('[role=status], [role=alert], [aria-live]').map(e => e.textContent), before = live(), focus = document.activeElement, scroll = spyOn(Element.prototype, 'scrollIntoView');
    swipe(-110);
    expect(pickedRows()).toEqual([1]);
    expect(live()).toEqual(before);
    expect(document.activeElement).toBe(focus);
    expect(scroll).not.toHaveBeenCalled();
    expect(get('app-look-stage').getAttribute('aria-hidden')).toBe('true');
    expect(all('app-look-stage :is(button, a, input, [tabindex])').length).toBe(0);
  });

  // ----- the loop -----

  it('rests after 20 seconds, and does nothing in a hidden tab', async () => {
    await open();
    found(3);
    pass(REST_AFTER - 3000);
    expect(frames.size).toBe(1);
    pass(6000);
    expect(frames.size).toBe(0);
    pointer('pointermove', 20);
    expect(frames.size).toBe(1);
    spyOnProperty(document, 'hidden').and.returnValue(true);
    document.dispatchEvent(new Event('visibilitychange'));
    expect(frames.size).toBe(0);
  });

  it('without movement the cards are there at once', async () => {
    const real = window.matchMedia.bind(window);
    spyOn(window, 'matchMedia').and.callFake(q => q.includes('reduced-motion') ? { matches: true } as MediaQueryList : real(q));
    await open();
    ask();
    answer(bookings(3));
    pass(16);
    expect([inFront(), get('.number').textContent]).toEqual([0, '3']);
    pass(100);
    expect(frames.size).toBe(0);
  });

  it('a slow device gets no shimmer, then fewer cards, then only the table', async () => {
    await open();
    found(3);
    pass(2200, 60);
    expect(deck.shimmer).toBeFalse();
    pass(2200, 60);
    expect(all('.card:not([hidden])').length).toBe(12);
    pass(2200, 60);
    detect();
    expect([get('app-look-stage').hidden, frames.size, rows().length]).toEqual([true, 0, 3]);
    expect(get('.picture-note').textContent).toBe('This device is too slow for the picture, so there is only the table.');
  });

  it('leaving the page stops the movement and frees the cards', async () => {
    const added = spyOn(document, 'addEventListener').and.callThrough(), removed = spyOn(document, 'removeEventListener').and.callThrough();
    const sizes = spyOn(ResizeObserver.prototype, 'disconnect').and.callThrough();
    const visibility = (spy: jasmine.Spy) => spy.calls.allArgs().filter(a => a[0] === 'visibilitychange').length;
    await open();
    ask();
    answer(bookings(3));
    pass(100);
    expect(frames.size).toBeGreaterThan(0);
    const scene = get('.scene');
    fixture.destroy();
    expect([frames.size, scene.isConnected]).toEqual([0, false]);
    expect(sizes).toHaveBeenCalled();
    expect(visibility(removed)).toBe(visibility(added));
    document.dispatchEvent(new Event('visibilitychange'));
    expect(frames.size).toBe(0);
  });

  it('another look stops it too, and leaves nothing behind', async () => {
    await open();
    found(3);
    fixture.componentInstance.onLook(NONE);
    detect();
    expect([frames.size, all('.card').length, rows().length]).toEqual([0, 0, 3]);
  });
});
