import { Component, ElementRef, inject, signal } from '@angular/core';
import { Subscription } from 'rxjs';
import { HotelRoomsService } from '../hotel-rooms.service';
import { floorsOf, MAX_ROOMS, roomKey } from '../hotel-windows/hotel-windows.logic';
import { LookPicture, PictureGroups, PictureInput, PicturePage } from '../look-picture';
import { wantsNoMovement } from '../motion';
import { Pace, Towers, buildingOf, selectedLabel, towersOf } from './hotel-3d.logic';
import { HOTEL_RENDERER, HotelRenderer } from './hotel-renderer';
import { HotelScene, Label } from './hotel-scene';

/** Snow and sway end this long after the last pointer, question or result. */
export const REST_AFTER = 20_000;
/** A pointer that moved less than this many pixels is a tap, not a drag. */
const TAP = 8;

/** Look D: the hotel at night in 3D. The rooms of the rows on screen glow and slide out; groups are towers in front of it. */
@Component({
  selector: 'app-hotel-3d',
  standalone: true,
  templateUrl: './hotel-3d.component.html',
  styleUrl: './hotel-3d.component.css'
})
export class Hotel3dComponent extends LookPicture {
  private rooms = inject(HotelRoomsService);
  private createRenderer = inject(HOTEL_RENDERER);
  private host = inject<ElementRef<HTMLElement>>(ElementRef).nativeElement;

  readonly hotel = signal('');
  readonly noun = signal('');
  readonly towers = signal<Towers | null>(null);

  private now!: PictureInput;
  private hotelId: number | null = null;
  /** undefined: still loading, null: could not be loaded. */
  private codes: string[] | null | undefined;
  private loading?: Subscription;
  /** Why this device cannot show it. That does not change any more. */
  private unable: string | null = null;
  private reason: string | null = null;
  private searching = false;
  /** What is drawn now, and the last result that was drawn at all. */
  private drawn: PicturePage | PictureGroups | null = null;
  private seen: PicturePage | PictureGroups | null = null;
  private rowRooms: string[] = [];

  scene: HotelScene | null = null;
  private renderer: HotelRenderer | null = null;
  private canvas: HTMLCanvasElement | null = null;
  private labels = new Map<string, { element: HTMLElement; half: number }>();
  private pixelRatio = 1;

  // ---------- the loop ----------
  private frame = 0;
  private last = 0;
  private active = 0;
  private onScreen = true;
  private pace = new Pace();
  /** Steps taken because the device was too slow: 1 without effects, 2 and 3 with fewer pixels, then no picture. */
  private saving = 0;
  private turn = 0;
  private drag: { id: number; x: number; turn: number; moved: number } | null = null;

  private resized = new ResizeObserver(() => this.guard(() => this.resize()));
  private seenOnScreen = new IntersectionObserver(entries => {
    this.onScreen = entries[entries.length - 1].isIntersecting;
    if (this.onScreen) this.start(); else this.stop();
  });
  private readonly onVisibility = () => document.hidden ? this.stop() : this.start();
  private readonly onLost = (event: Event) => {
    event.preventDefault();
    this.guard(() => this.giveUp('The 3D picture was stopped by the device, so there is only the table.'));
  };

  constructor() {
    super();
    document.addEventListener('visibilitychange', this.onVisibility);
  }

  show(input: PictureInput): void {
    this.now = input;
    if (!this.whyNot()) this.loadRooms();
    this.draw(input.play === 'sequence');
  }

  private loadRooms(): void {
    const { id, name } = this.now.hotels[0];
    if (id === this.hotelId) return;
    this.hotelId = id;
    this.hotel.set(name);
    this.codes = undefined;
    this.scene?.dispose();
    this.scene = null;
    this.drawn = null;
    this.loading?.unsubscribe();
    let late = false;
    this.loading = this.rooms.codes(id).subscribe(codes => {
      this.codes = codes;
      if (late) this.guard(() => this.draw(false));
    });
    late = true;
  }

  private whyNot(): string | null {
    const { hotels, canSeeRooms, state, grouped, groups, page } = this.now;
    if (this.unable) return this.unable;
    if (!canSeeRooms) return '3D hotel needs access to Rooms Master, so there is only the table.';
    if (hotels.length !== 1) return '3D hotel can show only one hotel. Select one hotel to see it.';
    if (state === 'result' && grouped && !groups && page?.rows.length) return '3D hotel cannot draw these groups, so there is only the table.';
    if (hotels[0].id !== this.hotelId || this.codes === undefined) return null;
    if (this.codes === null) return 'The rooms could not be loaded, so there is only the table.';
    const count = new Set(this.codes.map(roomKey).filter(Boolean)).size;
    if (!count) return 'This hotel has no rooms yet, so there is only the table.';
    return count > MAX_ROOMS ? `3D hotel can show at most ${MAX_ROOMS} rooms, and this hotel has ${count}.` : null;
  }

  /** The renderer and the building, when there is something to build. */
  private build(): void {
    if (!this.renderer) {
      this.render();
      const canvas = document.createElement('canvas');
      this.renderer = this.createRenderer(canvas);
      if (!this.renderer) { this.unable = 'This device cannot show the 3D picture, so there is only the table.'; return; }
      this.canvas = canvas;
      canvas.addEventListener('webglcontextlost', this.onLost);
      this.host.querySelector('.view')!.prepend(canvas);
      this.pixelRatio = Math.min(window.devicePixelRatio || 1, window.matchMedia('(max-width: 700px), (pointer: coarse) and (max-height: 500px)').matches ? 1.5 : 2);
      this.renderer.setPixelRatio(this.pixelRatio);
      this.resized.observe(this.host);
      this.seenOnScreen.observe(this.host);
    }
    this.scene = new HotelScene(buildingOf(floorsOf(this.codes!)), this.hotel(), getComputedStyle(this.host).fontFamily);
    this.scene.effects(this.saving === 0);
    this.searching = false;
    this.resize(false);
  }

  private draw(sequence: boolean): void {
    let reason = this.whyNot();
    this.say(reason);
    if (!reason && this.codes && !this.scene) {
      this.build();
      reason = this.unable;
      if (reason) this.say(reason);
    }
    if (reason) { this.motion.stop(); this.stop(); this.drawn = null; this.searching = false; return; }

    const { state, page, groups } = this.now, scene = this.scene;
    if (state === 'result' && page) {
      const result = groups ?? page;
      if (this.drawn !== result && scene) {
        this.drawResult(scene, page, groups, sequence && this.seen !== result);
        this.drawn = this.seen = result;
        this.wake();
      }
      this.pick();
      return;
    }
    if (state === 'thinking' && this.searching) return;
    const changed = this.drawn || this.searching || state === 'thinking';
    this.motion.stop();
    this.drawn = null;
    this.rowRooms = [];
    this.turn = 0;
    this.searching = state === 'thinking' && !!scene;
    this.towers.set(null);
    this.noun.set('');
    this.render();
    this.number('');
    if (this.searching) scene!.search(); else scene?.rest();
    if (changed) this.wake(); else this.start();
  }

  private say(reason: string | null): void {
    this.reason = reason;
    this.cannotShow.emit(reason);
  }

  private number(text: string): void { this.host.querySelector('.number')!.textContent = text; }

  private drawResult(scene: HotelScene, page: PicturePage, groups: PictureGroups | null, sequence: boolean): void {
    this.motion.stop();
    this.searching = false;
    this.turn = 0;
    this.towers.set(groups ? towersOf(groups) : null);
    this.noun.set(this.now.noun);
    this.render();
    const total = this.now.total, count = (part: number) => this.number(Math.round(total * part).toLocaleString());
    if (sequence) this.motion.count(700, count);
    else {
      count(1);
      this.motion.play(this.canvas!, [{ opacity: 0.6 }, { opacity: 1 }], { duration: 150 });
    }

    const hasRooms = !groups && page.columns.some(c => c.key === this.now.roomColumn);
    this.rowRooms = hasRooms ? page.rows.map(r => roomKey(r[this.now.roomColumn])) : [];
    if (groups) scene.raise(this.towers()!.towers, sequence); else scene.light(this.rowRooms, sequence);
  }

  /** Flies to the room of the selected rows. The page itself does not move. */
  private pick(): void {
    const room = this.rowRooms[this.now.selected[0]] ?? null;
    this.scene?.select(room, room === null ? '' : selectedLabel(this.now));
    const key = this.now.selected.join();
    if (key === this.picked) return;
    this.picked = key;
    this.turn = 0;
    this.wake();
  }
  private picked = '';

  // ---------- drawing ----------

  /** Something happened: the hotel may move again for a while. */
  private wake(): void {
    this.active = performance.now();
    this.start();
  }

  private start(): void {
    if (this.frame || !this.scene || !this.renderer || this.reason || !this.onScreen || document.hidden) return;
    this.last = performance.now();
    this.pace.reset();
    this.frame = requestAnimationFrame(this.next);
  }

  private stop(): void {
    cancelAnimationFrame(this.frame);
    this.frame = 0;
  }

  private readonly next = (now: number): void => {
    this.frame = 0;
    this.guard(() => {
      const seconds = Math.min(0.1, Math.max(0, (now - this.last) / 1000));
      this.last = now;
      const goesOn = this.drawFrame(seconds, now);
      if (this.pace.tooSlow(now)) this.save();
      // A new size has started the loop already
      if (goesOn && !this.reason && !this.frame) this.frame = requestAnimationFrame(this.next);
    });
  };

  /** Draws the picture once. False when the next one would be the same. */
  private drawFrame(seconds: number, now: number): boolean {
    const still = wantsNoMovement();
    const calm = still || this.saving >= 3 || (!this.searching && now - this.active >= REST_AFTER);
    const moving = this.scene!.step(seconds, { turn: this.turn / 190, dragging: !!this.drag, still, calm });
    this.renderer!.render(this.scene!.scene, this.scene!.camera);
    this.place(this.scene!.labels());
    return moving || !calm;
  }

  /** The picture is too slow for this device. */
  private save(): void {
    this.saving++;
    if (this.saving === 1) this.scene!.effects(false);
    else if (this.saving <= 3) {
      this.pixelRatio = this.saving === 2 ? Math.min(1, this.pixelRatio * 0.75) : 0.75;
      this.renderer!.setPixelRatio(this.pixelRatio);
      this.resize();
    } else this.giveUp('This device is too slow for the 3D picture, so there is only the table.');
  }

  private giveUp(reason: string): void {
    this.unable = reason;
    this.motion.stop();
    this.release();
    this.say(reason);
  }

  private resize(drawNow = true): void {
    const width = this.host.clientWidth, height = this.host.clientHeight;
    if (!width || !height || !this.renderer || !this.scene) return;
    this.renderer.setSize(width, height, false);
    this.scene.resize(width, height);
    // A canvas with a new size is empty until it is drawn
    if (drawNow && !this.reason) { this.drawFrame(0, performance.now()); this.start(); }
  }

  private place(labels: Label[]): void {
    const box = this.host.querySelector('.labels')!, keep = new Set(labels.map(l => l.key)), put: { x: number; y: number; half: number }[] = [];
    this.labels.forEach((label, key) => { if (!keep.has(key)) { label.element.remove(); this.labels.delete(key); } });
    const width = this.host.clientWidth;
    for (const { key, text, strong, color, ...at } of labels) {
      let label = this.labels.get(key);
      if (!label) {
        label = { element: document.createElement('span'), half: 0 };
        this.labels.set(key, label);
        box.append(label.element);
      }
      if (label.element.textContent !== text || label.element.classList.contains('strong') !== strong) {
        label.element.textContent = text;
        label.element.classList.toggle('strong', strong);
        label.element.style.borderColor = color ?? '';   // in the colour of its tower
        label.half = label.element.offsetWidth / 2 + 3;
      }
      const x = Math.max(label.half, Math.min(width - label.half, at.x));
      let y = at.y;
      // The names of towers stand on top of each other when there is no room next to each other
      if (key.startsWith('tower')) for (let again = true; again;) {
        const other = put.find(p => Math.abs(p.x - x) < p.half + label!.half && Math.abs(p.y - y) < 23);
        again = !!other;
        if (other) y = other.y - 23;
      }
      put.push({ x, y, half: label.half });
      label.element.style.transform = `translate(${x}px, ${y}px) translate(-50%, -50%)`;
    }
  }

  // ---------- the pointer: a drag turns, a tap picks ----------

  onDown(event: PointerEvent): void {
    if (!event.isPrimary || event.button) return;
    this.drag = { id: event.pointerId, x: event.clientX, turn: this.turn, moved: 0 };
    try { (event.currentTarget as Element).setPointerCapture(event.pointerId); } catch { /* the pointer is gone already */ }
    this.wake();
  }

  onMove(event: PointerEvent): void {
    if (this.drag?.id === event.pointerId) {
      const way = event.clientX - this.drag.x;
      this.drag.moved = Math.max(this.drag.moved, Math.abs(way));
      this.turn = this.drag.turn + way;
    }
    this.wake();
  }

  onUp(event: PointerEvent): void {
    const drag = this.drag;
    this.drag = null;
    if (!drag || drag.moved >= TAP || !this.scene || !this.rowRooms.length) return;
    const box = this.host.getBoundingClientRect();
    const room = this.scene.roomAt(event.clientX - box.left, event.clientY - box.top);
    const selected = this.now.selected.length ? this.rowRooms[this.now.selected[0]] : null;
    // Next to the rooms, or the same room again: back to the whole hotel
    if (room && room !== selected) this.rowsSelected.emit(this.rowRooms.flatMap((r, i) => r === room ? [i] : []));
    else if (selected !== null) this.rowsSelected.emit([]);
  }

  onCancel(): void { this.drag = null; }

  // ---------- the end ----------

  /** Stops the loop and gives back everything on the graphics card. */
  private release(): void {
    this.stop();
    this.resized.disconnect();
    this.seenOnScreen.disconnect();
    this.scene?.dispose();
    this.scene = null;
    this.canvas?.removeEventListener('webglcontextlost', this.onLost);
    this.renderer?.dispose();
    this.renderer?.forceContextLoss();
    this.renderer = null;
    this.canvas?.remove();
    this.canvas = null;
    this.labels.forEach(l => l.element.remove());
    this.labels.clear();
  }

  override ngOnDestroy(): void {
    this.loading?.unsubscribe();
    document.removeEventListener('visibilitychange', this.onVisibility);
    this.release();
    super.ngOnDestroy();
  }
}
