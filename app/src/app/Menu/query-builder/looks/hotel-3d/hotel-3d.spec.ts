import { signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import { Box3, BufferGeometry, Material, Mesh, Scene, Texture, Vector3 } from 'three';
import { APP_CONFIG } from '../../../../configuration/app.config.token';
import { AssistantService } from '../../../../core/assistant/assistant.service';
import { AuthService } from '../../../../core/auth/services/auth.service';
import { QueryBuilderComponent } from '../../query-builder.component';
import { testCatalog, testResult, testSuggestion } from '../../query-builder.testing';
import { floorsOf } from '../hotel-windows/hotel-windows.logic';
import { ORB_RENDERER } from '../ai-orb/orb-renderer';
import { LOOKS, ORB, lookKey } from '../looks';
import { REST_AFTER } from '../webgl';
import { buildingOf } from './hotel-3d.logic';
import { HOTEL_RENDERER, createHotelRenderer } from './hotel-renderer';
import { HotelScene, StepOptions } from './hotel-scene';

/** The page with its start look. The graphics card is made up, and so is the time of the picture. */
describe('Query Builder look: 3D hotel', () => {
  const realStorage = localStorage.getItem('selectedPropertyIds');
  const RealObserver = window.IntersectionObserver;
  let fixture: ComponentFixture<QueryBuilderComponent>;
  let backend: HttpTestingController;
  let renderer: { [k in 'render' | 'setSize' | 'setPixelRatio' | 'dispose' | 'forceContextLoss']: jasmine.Spy };
  let canDraw: boolean;
  let scene: HotelScene | null;
  let light: jasmine.Spy;

  // ----- time -----
  let time: number;
  let frames: Map<number, FrameRequestCallback>;
  /** Lets the picture draw for a while. */
  function pass(milliseconds: number, each = 16): void {
    const end = time + milliseconds;
    while (time < end) {
      time += each;
      const now = [...frames.values()];
      frames.clear();
      now.forEach(f => f(time));
    }
  }
  let seeing: (visible: boolean) => void;

  const page = () => fixture.nativeElement as HTMLElement;
  const get = <T extends HTMLElement>(selector: string) => page().querySelector<T>(selector)!;
  const rows = () => Array.from(page().querySelectorAll<HTMLElement>('.results tbody tr'));
  const labels = () => Array.from(page().querySelectorAll('.labels span'), l => l.textContent);
  const detect = () => fixture.detectChanges();
  const drawings = () => renderer.render.calls.count();

  beforeEach(() => {
    localStorage.setItem('selectedPropertyIds', '[5]');
    localStorage.removeItem(lookKey());
    canDraw = true;
    scene = null;
    time = 1000;
    frames = new Map();
    let id = 0;
    renderer = jasmine.createSpyObj('renderer', ['render', 'setSize', 'setPixelRatio', 'dispose', 'forceContextLoss']);
    spyOn(performance, 'now').and.callFake(() => time);
    spyOn(window, 'requestAnimationFrame').and.callFake(f => { frames.set(++id, f); return id; });
    spyOn(window, 'cancelAnimationFrame').and.callFake(i => { frames.delete(i); });
    window.IntersectionObserver = class {
      constructor(callback: IntersectionObserverCallback) { seeing = visible => callback([{ isIntersecting: visible } as IntersectionObserverEntry], this as never); }
      observe(): void { /* told by the spec */ }
      disconnect(): void { /* nothing to stop */ }
    } as never;
    const step = HotelScene.prototype.step;
    spyOn(HotelScene.prototype, 'step').and.callFake(function (this: HotelScene, seconds: number, options: StepOptions) { scene = this; return step.call(this, seconds, options); });
    light = spyOn(HotelScene.prototype, 'light').and.callThrough();
    TestBed.configureTestingModule({
      providers: [
        { provide: AssistantService, useValue: { available: signal(true), checked: signal(true), whyNot: signal<string | null>(null), remainingToday: signal<number | null>(5), refreshStatus: () => undefined } },
        { provide: AuthService, useValue: { isGuestUser: () => false } }, { provide: HOTEL_RENDERER, useValue: () => canDraw ? renderer : null },
        { provide: ORB_RENDERER, useValue: () => null },   // the replacement has its own specs
        provideHttpClient(), provideHttpClientTesting(), provideRouter([]), { provide: APP_CONFIG, useValue: { apiUrl: '/api' } }
      ]
    });
    backend = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    backend.verify();
    fixture?.destroy();
    window.IntersectionObserver = RealObserver;
    if (realStorage === null) localStorage.removeItem('selectedPropertyIds'); else localStorage.setItem('selectedPropertyIds', realStorage);
  });

  const HOUSE = [1, 2, 3].flatMap(f => Array.from({ length: 6 }, (_, i) => String(f * 100 + i + 1)));
  async function settle(): Promise<void> { await Promise.all([LOOKS[0], ORB].map(l => l.picture!().catch(() => null))); await new Promise(r => setTimeout(r)); detect(); }
  async function open(rooms: string[] | null = HOUSE, catalog = testCatalog()): Promise<void> {
    fixture = TestBed.createComponent(QueryBuilderComponent);
    detect();
    backend.expectOne('/api/DataQueries/catalog').flush(catalog);
    detect();
    await settle();
    if (rooms) { giveRooms(rooms); await settle(); }
  }
  function giveRooms(rooms: string[]): void { backend.expectOne(r => r.url === '/api/RoomsMaster').flush({ rooms: rooms.map(roomCode => ({ roomCode })) }); detect(); }
  function ask(): void {
    const box = get<HTMLTextAreaElement>('textarea');
    box.value = 'late payers';
    box.dispatchEvent(new Event('input'));
    detect();
    get('.show-btn').click();
    detect();
  }
  function found(...rooms: string[]): void {
    ask();
    backend.expectOne('/api/DataQueries/suggest').flush(testSuggestion());
    detect();
    backend.expectOne('/api/DataQueries/run').flush(testResult({ rows: rooms.map(room => ({ room, who: 'Guest', arrival: '2026-03-10', owed: 80.5, money: 'EUR' })), total: rooms.length }));
    detect();
  }
  function pointer(type: string, x: number, y: number): void {
    const box = get('app-hotel-3d, .view').getBoundingClientRect();
    get('.view').dispatchEvent(new PointerEvent(type, { pointerId: 1, isPrimary: true, button: 0, clientX: box.left + x, clientY: box.top + y }));
    detect();
  }
  function tap(room: string): void { const { x, y } = scene!.whereIs(room)!; pointer('pointerdown', x, y); pointer('pointerup', x, y); }
  const noPicture = (reason: string) => {
    expect(get('app-look-stage').hidden).toBeTrue();
    expect(get('.picture-note').textContent).toContain(reason);
    expect(frames.size).withContext('nothing is drawn').toBe(0);
  };
  const pickedRows = () => rows().flatMap((r, i) => r.classList.contains('pick') ? [i] : []);

  // ----- rows and rooms -----

  it('is the start look, and lights the rooms of the rows', async () => {
    await open();
    expect(get('canvas')).not.toBeNull();
    found('204', '101', '204', '999');
    pass(1000);
    expect(scene!.litRooms).toEqual(['204', '101']);
    expect(light.calls.mostRecent().args[1]).withContext('with the sequence').toBeTrue();
    expect(labels()).toEqual(['204', '101']);
    expect(get('.number').textContent).toBe('4');
    expect(rows().length).toBe(4);
  });

  it('has all rooms out within a second', async () => {
    await open();
    found(...HOUSE);
    pass(1000);
    const out = scene!.scene.children.filter(c => c.type === 'Group').map(g => Math.max(g.position.x - 2, g.position.z - 1.5));
    expect(out.length).toBe(18);
    expect(labels().length).toBeLessThanOrEqual(12);
    expect(scene!.litRooms.length).toBe(18);
    expect(out.every(o => o > 0.5)).toBeTrue();
  });

  it('a click on a row flies to its room, a tap on a room selects its rows, and next to it takes that away', async () => {
    await open();
    found('102', '201', '102');
    pass(2000);
    const before = scene!.camera.position.clone(), scrolled = window.scrollY;
    const scroll = spyOn(Element.prototype, 'scrollIntoView'), focus = spyOn(HTMLElement.prototype, 'focus');
    rows()[1].click();
    detect();
    pass(3000);
    expect(labels()).toEqual(['Room 201  €80.50']);
    expect(scene!.camera.position.distanceTo(before)).toBeGreaterThan(2);
    expect([scroll.calls.count(), focus.calls.count(), window.scrollY]).withContext('the page stays where it is').toEqual([0, 0, scrolled]);

    tap('102');
    expect(pickedRows()).toEqual([0, 2]);
    pass(3000);
    expect(labels()).toEqual(['Room 102  2 bookings']);

    pointer('pointerdown', 3, 3);
    pointer('pointerup', 3, 3);
    expect(pickedRows()).toEqual([]);
    pass(3000);
    expect(labels()).toEqual(['102', '201']);
  });

  it('dragging turns the hotel and selects nothing, and a dark room cannot be selected', async () => {
    await open();
    found('102');
    pass(2000);
    const before = scene!.camera.position.x, { x, y } = scene!.whereIs('102')!;
    pointer('pointerdown', x, y);
    pointer('pointermove', x - 150, y);
    pass(500);
    pointer('pointerup', x - 150, y);
    expect(Math.abs(scene!.camera.position.x - before)).toBeGreaterThan(2);
    expect(pickedRows()).toEqual([]);
    pointer('pointermove', x + 300, y);
    tap('104');
    expect(pickedRows()).toEqual([]);
    expect(getComputedStyle(get('.view')).touchAction).withContext('up and down scrolls the page').toBe('pan-y');
  });

  /** Drags far further than the hotel can turn, and lets it come to rest. */
  function dragFar(way: 1 | -1): void {
    pointer('pointerdown', 200, 100);
    for (let i = 1; i <= 40; i++) pointer('pointermove', 200 + way * i * 50, 100);
    pass(3000);
  }
  /** The angle of the camera: 0 is in front of the hotel. */
  const angle = () => { const way = scene!.camera.getWorldDirection(new Vector3()); return Math.atan2(-way.x, -way.z); };

  it('cannot be turned to the empty back, whatever it shows', async () => {
    const eighty = Array.from({ length: 80 }, (_, i) => String(100 * (1 + Math.floor(i / 40)) + i % 40 + 1));
    for (const rooms of [['101', '102'], HOUSE, eighty]) {
      await open(rooms);
      found('101', '102');
      const front = buildingOf(floorsOf(rooms)).depth / 2;
      for (const selected of [false, true]) {
        if (selected) { rows()[1].click(); detect(); }
        pass(2000);
        for (const way of [1, -1] as const) {
          dragFar(way);
          // Also while it sways at the end
          for (let i = 0; i < 12; i++) {
            pointer('pointermove', 200 + way * (2000 + i), 100);
            pass(1500, 50);
            expect(scene!.camera.position.z).withContext(`${rooms.length} rooms, selected ${selected}, ${way}: in front of the name`).toBeGreaterThan(front);
            expect(angle()).toBeGreaterThan(-1.1);
            expect(angle()).toBeLessThan(rooms.length > 2 ? 1.4 : 1.1);
          }
          pointer('pointerup', 200 + way * 2011, 100);
        }
      }
      fixture.destroy();
    }
  });

  it('turns back at once after it was dragged past an end', async () => {
    await open();
    found('102');
    pass(2000);
    dragFar(-1);
    const end = angle();
    expect(end).withContext('the side with rooms').toBeGreaterThan(0.9);
    pointer('pointermove', 200 - 2000 + 60, 100);
    pass(1000);
    expect(angle()).toBeLessThan(end - 0.15);
    pointer('pointerup', 200 - 2000 + 60, 100);
  });

  it('shows towers from foot to top, also in front of a small hotel', () => {
    for (const rooms of [['1', '2', '3'], HOUSE]) for (const count of [1, 3, 8]) for (const [width, height] of [[1800, 420], [334, 505]]) {
      const small = new HotelScene(buildingOf(floorsOf(rooms)), 'Sea View', 'sans-serif');
      small.resize(width, height);
      small.raise(Array.from({ length: count }, (_, i) => ({ label: String(i), part: 1 })), false);
      for (const by of [0, 20, -40]) {
        small.step(0, { turn: small.turned(0, by), dragging: false, still: true, calm: true });
        const box = new Box3();
        small.scene.traverse(o => { if (o instanceof Mesh && o.material.opacity === 0.92) box.expandByObject(o); });
        for (const x of [box.min.x, box.max.x]) for (const y of [box.min.y, box.max.y]) for (const z of [box.min.z, box.max.z]) {
          const at = new Vector3(x, y, z).project(small.camera);
          expect(Math.max(Math.abs(at.x), Math.abs(at.y))).withContext(`${rooms.length} rooms, ${count} towers, ${width} wide, turned ${by}`).toBeLessThan(0.95);
        }
      }
      small.dispose();
    }
  });

  it('groups become towers with their amounts, and the next question takes them away', async () => {
    await open();
    ask();
    backend.expectOne('/api/DataQueries/suggest').flush(testSuggestion({ columns: [], groupBy: [{ field: 'state', by: null }], totals: [{ kind: 'sum', field: 'owed' }] }));
    detect();
    backend.expectOne('/api/DataQueries/run').flush({
      columns: [{ key: 'state', label: 'Status', format: 'text' }, { key: 'money', label: 'Currency', format: 'text' }, { key: 'sum_owed', label: 'Sum of unpaid balance', format: 'currency' }],
      rows: [{ state: 'Booked', money: 'EUR', sum_owed: 5 }, { state: 'Checked in', money: 'EUR', sum_owed: 20 }, { state: 'Booked', money: 'INR', sum_owed: 900 }], total: 3, page: 1, pageSize: 1000
    });
    detect();
    pass(1000);
    expect(labels()).toEqual(['Checked in  €20.00', 'Booked  €5.00']);
    expect(get('.title').textContent).toBe('Sum of unpaid balance (EUR) by status');
    ask();
    expect(get('.title')).toBeNull();
    pass(100);
    expect(labels()).toEqual([]);
    backend.expectOne('/api/DataQueries/suggest').flush({}, { status: 503, statusText: 'busy' });
    detect();
  });

  // ----- time -----

  it('stops moving 20 seconds after the last pointer, question or result, and then draws nothing', async () => {
    await open();
    found('101');
    pass(REST_AFTER - 500);
    expect(frames.size).withContext('still snowing').toBe(1);
    pass(3000);
    expect(frames.size).toBe(0);
    const drawn = drawings();
    pass(5000);
    expect(drawings()).toBe(drawn);

    pointer('pointermove', 20, 20);
    expect(frames.size).toBe(1);
    pass(REST_AFTER + 3000);
    expect(frames.size).toBe(0);
    ask();
    expect(frames.size).toBe(1);
    pass(REST_AFTER + 3000);
    expect(frames.size).withContext('a question that is still read').toBe(1);
    backend.expectOne('/api/DataQueries/suggest').flush({}, { status: 504, statusText: 'late' });
    detect();
    pass(REST_AFTER + 3000);
    expect(frames.size).toBe(0);
  });

  it('draws nothing while it is not on the screen or the tab is hidden', async () => {
    await open();
    seeing(false);
    expect(frames.size).toBe(0);
    found('101');
    expect(frames.size).toBeLessThanOrEqual(1);   // the counter
    seeing(true);
    pass(1500);
    expect(labels()).toEqual(['101']);
    spyOnProperty(document, 'hidden').and.returnValue(true);
    document.dispatchEvent(new Event('visibilitychange'));
    expect(frames.size).toBe(0);
  });

  it('without movement the result is there with the first drawing', async () => {
    const real = window.matchMedia.bind(window);
    spyOn(window, 'matchMedia').and.callFake(q => q.includes('reduced-motion') ? { matches: true } as MediaQueryList : real(q));
    await open();
    found('101', '204');
    pass(16);
    expect(labels()).toEqual(['101', '204']);
    pass(100);
    expect(frames.size).toBe(0);
    rows()[1].click();
    detect();
    pass(16);
    const there = scene!.camera.position.clone();
    pass(500);
    expect(scene!.camera.position.distanceTo(there)).toBe(0);
  });

  it('results do not wait for the picture, which then shows them without the sequence', async () => {
    const type = await LOOKS[0].picture!();
    let loaded!: () => void;
    spyOn(LOOKS[0], 'picture' as never).and.returnValue(new Promise(r => loaded = () => r(type)) as never);
    fixture = TestBed.createComponent(QueryBuilderComponent);
    detect();
    backend.expectOne('/api/DataQueries/catalog').flush(testCatalog());
    detect();
    expect(get('app-look-stage').getBoundingClientRect().height).withContext('its place is kept').toBeGreaterThanOrEqual(320);
    found('101', '204');
    expect(rows().length).toBe(2);
    expect(rows().flatMap(r => r.getAnimations())).toEqual([]);

    loaded();
    await settle();
    giveRooms(HOUSE);
    await settle();
    expect(light.calls.allArgs()).toEqual([[['101', '204'], false]]);
    expect(get('.number').textContent).toBe('2');
    pass(16);
    expect(labels()).toEqual(['101', '204']);
  });

  it('draws at most 2 pixels for each point of the screen, and 1.5 on phones', async () => {
    const real = window.matchMedia.bind(window);
    let phone = false;
    spyOn(window, 'matchMedia').and.callFake(q => q.includes('max-width: 700px') ? { matches: phone } as MediaQueryList : real(q));
    spyOnProperty(window, 'devicePixelRatio').and.returnValue(3);
    await open();
    expect(renderer.setPixelRatio.calls.allArgs()).toEqual([[2]]);
    fixture.destroy();
    phone = true;
    await open();
    expect(renderer.setPixelRatio.calls.mostRecent().args).toEqual([1.5]);
  });

  it('saves work step by step on a slow device, and gives up at the end', async () => {
    await open();
    const effects = spyOn(HotelScene.prototype, 'effects').and.callThrough();
    renderer.setPixelRatio.calls.reset();
    found('101');
    const slowly = () => pass(2200, 60);
    slowly();
    expect(effects.calls.allArgs()).toEqual([[false]]);
    expect(renderer.setPixelRatio).not.toHaveBeenCalled();
    slowly();
    slowly();
    const [first, second] = renderer.setPixelRatio.calls.allArgs().flat() as number[];
    expect(first).toBeLessThanOrEqual(1);
    expect(second).toBeLessThanOrEqual(0.75);
    for (let i = 0; i < 4 && !fixture.componentInstance.stage().note; i++) { rows()[0].click(); detect(); pass(2500, 100); }
    detect();
    noPicture('too slow');
    expect(rows().length).toBe(1);
  });

  // ----- no picture -----

  it('needs one hotel, access to the rooms and at most 80 of them', async () => {
    const many = (count: number) => Array.from({ length: count }, (_, i) => String(100 * (1 + Math.floor(i / 20)) + i % 20));
    await open(many(80));
    expect(get('.picture-note')).toBeNull();
    fixture.destroy();
    await open(many(81));
    noPicture('has 81');
    fixture.destroy();
    const catalog = testCatalog();
    await open(null, { ...catalog, dataSets: catalog.dataSets.filter(s => s.key !== 'rooms') });
    noPicture('Rooms Master');
    fixture.destroy();
    localStorage.setItem('selectedPropertyIds', '[5,7]');
    await open(null);
    noPicture('only one hotel');
  });

  it('shows the table alone without WebGL', async () => {
    canDraw = false;
    await open();
    noPicture('cannot show the 3D picture');
    found('101');
    expect(rows().length).toBe(1);
  });

  it('does not draw with the processor', () => {
    const lost = jasmine.createSpy('loseContext');
    const asked: unknown[] = [];
    const canvas = (name: string | null) => ({
      getContext: (_: string, options: unknown) => {
        asked.push(options);
        return name && { RENDERER: 1, getParameter: () => name, getExtension: (e: string) => e === 'WEBGL_lose_context' ? { loseContext: lost } : { UNMASKED_RENDERER_WEBGL: 2 } };
      }
    }) as unknown as HTMLCanvasElement;
    expect(createHotelRenderer(canvas(null))).toBeNull();
    expect(createHotelRenderer(canvas('ANGLE (Google, Vulkan 1.3 (SwiftShader Device), SwiftShader driver)'))).toBeNull();
    expect(lost).toHaveBeenCalledTimes(1);
    expect(asked[0]).toEqual(jasmine.objectContaining({ failIfMajorPerformanceCaveat: true }));
  });

  it('goes on without a picture when the graphics context is lost', async () => {
    await open();
    found('101');
    get('canvas').dispatchEvent(new Event('webglcontextlost', { cancelable: true }));
    detect();
    noPicture('stopped by the device');
    expect(rows().length).toBe(1);
    found('102');
    expect(rows().length).toBe(1);
    noPicture('stopped by the device');
  });

  // ----- leaving -----

  it('leaving the page stops the loop and gives back all memory', async () => {
    await open();
    found('101', '204');
    pass(500);
    const parts = new Set<BufferGeometry | Material | Texture>(), freed = new Set<unknown>();
    (renderer.render.calls.mostRecent().args[0] as Scene).traverse(o => {
      const { geometry, material } = o as Partial<Mesh>;
      for (const p of [geometry, material as Material & { map?: Texture }, (material as { map?: Texture } | undefined)?.map]) if (p) parts.add(p);
    });
    expect(parts.size).toBeGreaterThan(40);
    parts.forEach(p => (p as Texture).addEventListener('dispose', () => freed.add(p)));
    const canvas = get('canvas');

    fixture.destroy();
    expect(frames.size).toBe(0);
    expect([...parts].filter(p => !freed.has(p))).toEqual([]);
    expect(renderer.dispose).toHaveBeenCalledTimes(1);
    expect(renderer.forceContextLoss).toHaveBeenCalledTimes(1);
    expect(canvas.isConnected).toBeFalse();
    const drawn = drawings();
    document.dispatchEvent(new Event('visibilitychange'));
    pass(200);
    expect(drawings()).toBe(drawn);
  });

  it('another look gives it back too', async () => {
    await open();
    fixture.componentInstance.onLook(LOOKS.find(l => l.key === 'none')!);
    detect();
    expect(renderer.forceContextLoss).toHaveBeenCalledTimes(1);
    expect(frames.size).toBe(0);
  });
});
