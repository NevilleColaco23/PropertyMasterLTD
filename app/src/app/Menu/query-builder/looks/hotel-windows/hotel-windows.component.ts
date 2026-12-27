import { Component, ElementRef, inject, signal } from '@angular/core';
import { Subscription } from 'rxjs';
import { HotelRoomsService } from '../hotel-rooms.service';
import { ANIMATED_ROWS, LookPicture, PictureGroups, PictureInput, PicturePage, ROW_TIMES } from '../look-picture';
import { Bars, Floor, MAX_ROOMS, barsOf, floorsOf, roomKey } from './hotel-windows.logic';

const DARK = '#0f1e43', EDGE = '#223767', SCANNED = '#1d4f7d', BEAM_WIDTH = 90, BEAM_TIME = 1600;

/** Look A: the front of the hotel, with a window for each room. The rooms of the rows on screen are lit. */
@Component({
  selector: 'app-hotel-windows',
  standalone: true,
  templateUrl: './hotel-windows.component.html',
  styleUrl: './hotel-windows.component.css'
})
export class HotelWindowsComponent extends LookPicture {
  private rooms = inject(HotelRoomsService);
  private host = inject<ElementRef<HTMLElement>>(ElementRef).nativeElement;

  readonly hotel = signal('');
  readonly noun = signal('');
  readonly floors = signal<Floor[]>([]);
  /** Windows next to each other: on a wide screen, and on a phone. */
  readonly widest = signal(1);
  readonly bars = signal<Bars | null>(null);

  private now!: PictureInput;
  private hotelId: number | null = null;
  /** undefined: still loading, null: could not be loaded. */
  private codes: string[] | null | undefined;
  private loading?: Subscription;
  private searching = false;
  /** What is drawn now, and the last result that was drawn at all. */
  private drawn: PicturePage | PictureGroups | null = null;
  private seen: PicturePage | PictureGroups | null = null;
  private rowRooms: string[] = [];
  private windows = new Map<string, HTMLElement>();

  show(input: PictureInput): void {
    this.now = input;
    const reason = this.whyNot();   // without a reason to load them, the rooms are not asked for
    if (!reason) this.loadRooms();
    this.draw(input.play === 'sequence');
  }

  private loadRooms(): void {
    const { id, name } = this.now.hotels[0];
    this.hotel.set(name);
    if (id === this.hotelId) return;
    this.hotelId = id;
    this.codes = undefined;
    this.floors.set([]);
    this.drawn = null;
    this.loading?.unsubscribe();
    let late = false;
    this.loading = this.rooms.codes(id).subscribe(codes => {
      this.codes = codes;
      this.floors.set(codes ? floorsOf(codes) : []);
      this.widest.set(Math.max(1, ...this.floors().map(f => f.rooms.length)));
      this.drawn = null;
      this.searching = false;   // the beam starts again, now with windows
      if (late) this.guard(() => this.draw(false));
    });
    late = true;
  }

  private whyNot(): string | null {
    const { hotels, canSeeRooms, state, grouped, groups, page } = this.now;
    if (!canSeeRooms) return 'Hotel windows needs access to Rooms Master, so there is only the table.';
    if (hotels.length !== 1) return 'Hotel windows can show only one hotel. Select one hotel to see it.';
    if (state === 'result' && grouped && !groups && page?.rows.length) return 'Hotel windows cannot draw these groups, so there is only the table.';
    if (hotels[0].id !== this.hotelId || this.codes === undefined) return null;
    if (this.codes === null) return 'The rooms could not be loaded, so there is only the table.';
    const count = this.floors().reduce((sum, f) => sum + f.rooms.length, 0);
    if (!count) return 'This hotel has no rooms yet, so there is only the table.';
    return count > MAX_ROOMS ? `Hotel windows can show at most ${MAX_ROOMS} rooms, and this hotel has ${count}.` : null;
  }

  private draw(sequence: boolean): void {
    const reason = this.whyNot();
    this.cannotShow.emit(reason);
    const { state, page, groups } = this.now;

    if (!reason && state === 'result' && page) {
      const result = groups ?? page;
      if (this.drawn !== result) this.drawResult(page, groups, sequence && this.seen !== result, this.seen !== result);
      this.drawn = this.seen = result;
      this.pick();
      return;
    }

    if (!reason && state === 'thinking' && this.searching) return;
    this.empty();
    if (!reason && state === 'thinking') this.search();
  }

  /** Nothing of an earlier result is left. */
  private empty(): void {
    this.motion.stop();
    this.searching = false;
    this.drawn = null;
    this.rowRooms = [];
    this.bars.set(null);
    this.noun.set('');
    this.render();
    this.number('');
    this.windows = new Map(Array.from(this.host.querySelectorAll<HTMLElement>('.win'), w => [w.dataset['room']!, w]));
    this.windows.forEach(w => w.classList.remove('on', 'pick'));
  }

  private number(text: string): void { this.host.querySelector('.number')!.textContent = text; }

  /** The beam crosses the building until the page says that the answer is there. */
  private search(): void {
    this.searching = true;
    const building = this.host.querySelector('.building')!.getBoundingClientRect();
    const way = building.width + BEAM_WIDTH, forever = { duration: BEAM_TIME, iterations: Infinity, easing: 'linear' };
    this.motion.play(this.host.querySelector('.beam')!, [{ transform: 'translateX(-100%)' }, { transform: `translateX(${BEAM_WIDTH}px)` }], forever);
    this.windows.forEach(w => {
      const box = w.getBoundingClientRect();
      const at = Math.min(0.85, Math.max(0.05, (box.left + box.width / 2 - building.left) / way));
      this.motion.play(w, [{ backgroundColor: DARK }, { backgroundColor: DARK, offset: at - 0.04 }, { backgroundColor: SCANNED, offset: at }, { backgroundColor: DARK, offset: at + 0.12 }, { backgroundColor: DARK }], forever);
    });
  }

  private drawResult(page: PicturePage, groups: PictureGroups | null, sequence: boolean, fresh: boolean): void {
    this.empty();
    this.noun.set(this.now.noun);
    this.bars.set(groups ? barsOf(groups) : null);
    this.render();

    const total = this.now.total, count = (part: number) => this.number(Math.round(total * part).toLocaleString());
    if (sequence) this.motion.count(700, count); else count(1);
    if (!sequence && fresh) this.motion.play(this.host.querySelector('.building')!, [{ opacity: 0.6 }, { opacity: 1 }], { duration: 150 });

    if (groups) {
      if (sequence) this.host.querySelectorAll('.bar i').forEach((bar, i) => this.motion.play(bar, [{ transform: 'scaleX(0)' }, { transform: 'none' }], { duration: 600, delay: i * 25 }));
      return;
    }
    if (!page.columns.some(c => c.key === this.now.roomColumn)) return;
    this.rowRooms = page.rows.map(r => roomKey(r[this.now.roomColumn]));
    this.rowRooms.forEach((room, i) => {
      const window = this.windows.get(room);
      if (!window) return;
      const first = !window.classList.contains('on');
      window.classList.add('on');
      if (sequence && i < ANIMATED_ROWS) this.light(window, i, first);
    });
  }

  /** The window lights up and sends a point of light to its row. */
  private light(window: HTMLElement, index: number, first: boolean): void {
    const delay = index * ROW_TIMES.step;
    if (first) this.motion.play(window, [{ backgroundColor: DARK, borderColor: EDGE, boxShadow: 'none', color: 'transparent', offset: 0 }], { duration: 250, delay });
    const row = this.now.rowAt(index)?.getBoundingClientRect();
    if (!row) return;
    const from = window.getBoundingClientRect(), dot = document.createElement('span');
    dot.className = 'dot';
    dot.style.left = `${from.left + from.width / 2 - 7}px`;
    dot.style.top = `${from.top + from.height / 2 - 7}px`;
    const x = row.left + 12 - from.left - from.width / 2, y = row.top + row.height / 2 - from.top - from.height / 2;
    this.motion.playOnce(this.host.querySelector('.dots')!, dot,
      [{ transform: 'none', opacity: 0 }, { transform: 'none', opacity: 1, offset: 0.05 }, { transform: `translate(${x}px, ${y}px) scale(.5)`, opacity: 0.2 }],
      { duration: ROW_TIMES.delay + 150, delay, easing: 'cubic-bezier(.5,0,.3,1)' });
  }

  private pick(): void {
    const picked = new Set(this.now.selected.map(i => this.rowRooms[i]));
    this.windows.forEach((w, room) => w.classList.toggle('pick', w.classList.contains('on') && picked.has(room)));
  }

  onClick(event: Event): void {
    const room = (event.target as Element).closest<HTMLElement>('.win.on')?.dataset['room'];
    if (room) this.rowsSelected.emit(this.rowRooms.flatMap((r, i) => r === room ? [i] : []));
  }

  override ngOnDestroy(): void {
    this.loading?.unsubscribe();
    super.ngOnDestroy();
  }
}
