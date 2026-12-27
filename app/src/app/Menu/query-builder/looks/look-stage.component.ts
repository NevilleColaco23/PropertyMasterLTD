import { Component, ComponentRef, ElementRef, EnvironmentInjector, Injector, NgZone, OnDestroy, afterRenderEffect, createComponent, inject, input, output, untracked } from '@angular/core';
import { Subscription } from 'rxjs';
import { whyNotHotel } from './hotel-fit';
import { HotelRoomsService } from './hotel-rooms.service';
import { ANIMATED_ROWS, LookPicture, PictureInput, PicturePage, ROW_TIMES } from './look-picture';
import { Look, ORB } from './looks';
import { Motion } from './motion';

/** What the page needs to know about the picture. */
export interface StageState {
  /** False: there is only the table. */
  visible: boolean;
  /** The replacement is here in place of the look's own picture. */
  replaced: boolean;
  picksGroups: boolean;
  note: string | null;
}
export const NO_NOTE: StageState = { visible: true, replaced: false, picksGroups: false, note: null };

/**
 * Holds the picture of the current look, or the AI orb when a look with a hotel cannot show the result, and brings the
 * table's new rows in. The picture is not part of the page's change
 * detection and every call to it is guarded, so a picture that breaks is removed and the results stay.
 */
@Component({
  selector: 'app-look-stage',
  standalone: true,
  template: '',
  styles: [':host { display: block; min-width: 0; } :host([hidden]) { display: none; }'],
  host: { 'aria-hidden': 'true' }
})
export class LookStageComponent implements OnDestroy {
  readonly look = input.required<Look>();
  readonly input = input.required<PictureInput>();
  readonly rowsSelected = output<number[]>();
  readonly stateChange = output<StageState>();

  private host = inject<ElementRef<HTMLElement>>(ElementRef).nativeElement;
  private environment = inject(EnvironmentInjector);
  private injector = inject(Injector);
  private zone = inject(NgZone);
  private rooms = inject(HotelRoomsService);

  /** The look of the page, and the one whose picture is here: the same or the replacement. */
  private shownLook: Look | null = null;
  private current: Look | null = null;
  /** Why the look's own picture is not here. */
  private reason: string | null = null;
  private picture: ComponentRef<LookPicture> | null = null;
  /** Why the picture that is here cannot show this result. */
  private cannot: string | null = null;
  /** Pictures that broke or that this device cannot draw, until a look is chosen again. */
  private down = new Map<Look, string>();
  /** The hotels have changed, so the choice between the pictures does not wait for the result. */
  private atOnce = false;
  private hotels = '';
  private hotelId: number | null = null;
  /** The rooms of the hotel. undefined: still loading, null: could not be loaded. */
  private codes: string[] | null | undefined;
  private loadingRooms?: Subscription;

  /** Counts the pictures, so one that loads late cannot appear after another choice. */
  private turn = 0;
  private last!: PictureInput;
  private page: PicturePage | null = null;
  private rows = new Motion(() => { /* rows have no frames of their own */ });

  constructor() {
    // After the page is drawn: the new table rows are there, and not on the screen yet
    afterRenderEffect(() => {
      const look = this.look(), now = this.input();
      untracked(() => this.zone.runOutsideAngular(() => this.update(look, now)));
    });
  }

  private update(look: Look, now: PictureInput): void {
    this.last = now;
    if (look !== this.shownLook) {
      this.shownLook = look;
      this.current = this.reason = null;
      this.down.clear();
      this.remove();
      this.host.style.height = look.height ?? '';
      this.tell();
    }
    if (now.state !== 'result') this.rows.stop();
    const hotels = now.hotels.map(h => h.id).sort().join();
    if (hotels !== this.hotels) this.atOnce = true;
    this.hotels = hotels;
    if (look.needsHotel && now.canSeeRooms && now.hotels.length === 1) this.loadRooms(look, now.hotels[0].id);
    this.choose();
    if (this.picture) this.pass(now);

    const fresh = now.state === 'result' && now.page !== this.page;
    if (now.state === 'result') this.page = now.page;
    if (fresh && this.picture && !this.host.hidden) this.bringIn(now);
  }

  private loadRooms(look: Look, id: number): void {
    if (id === this.hotelId) return;
    this.hotelId = id;
    this.codes = undefined;
    look.picture!().catch(() => null);   // most hotels fit, so it can be on its way already
    this.loadingRooms?.unsubscribe();
    let late = false;
    this.loadingRooms = this.rooms.codes(id).subscribe(codes => {
      this.codes = codes;
      if (late) this.zone.runOutsideAngular(() => this.choose());
    });
    late = true;
  }

  /** The look's own picture or the replacement. While a question is read, the one that is here stays. */
  private choose(): void {
    const look = this.shownLook!, now = this.last;
    if (!look.picture || this.down.has(look)) return;
    if (this.current && !this.atOnce && (now.state === 'thinking' || now.state === 'notUnderstood')) return;
    const reason = look.needsHotel ? whyNotHotel(look.name, now, now.hotels[0]?.id === this.hotelId ? this.codes : undefined) : null;
    if (reason === undefined) return;   // the rooms are still loading
    this.atOnce = false;
    this.reason = reason;
    const next = reason === null ? look : ORB;
    if (next !== this.current) this.load(next); else this.tell();
  }

  /** Only one picture is here at any time: the old one gives back its memory before the next one starts. */
  private async load(look: Look): Promise<void> {
    this.remove();
    const turn = this.turn;
    this.current = look;
    this.host.style.height = look.height ?? '';
    this.tell();
    if (this.down.has(look)) return;
    try {
      const type = await look.picture!();
      if (turn !== this.turn) return;
      const element = document.createElement('div');
      if (look.height) element.style.height = '100%';
      this.host.append(element);
      this.picture = createComponent(type, { environmentInjector: this.environment, elementInjector: this.injector, hostElement: element });
      const { instance } = this.picture;
      instance.rowsSelected.subscribe(rows => this.rowsSelected.emit(rows));
      instance.cannotShow.subscribe(reason => { this.cannot = reason; this.tell(); });
      instance.failed.subscribe(reason => this.fail(reason));
      this.tell();
      // Whatever is on screen already is only shown, not played again
      this.zone.runOutsideAngular(() => this.pass({ ...this.last, play: 'fade' }));
    } catch {
      if (turn === this.turn) this.fail(null);
    }
  }

  private pass(now: PictureInput): void {
    try { this.picture!.instance.show(now); } catch { this.fail(null); }
  }

  private fail(reason: string | null): void {
    const look = this.current!;
    this.remove();
    this.down.set(look, reason ?? `${look.name} could not be loaded, so there is only the table.`);
    this.tell();
  }

  private told = '';
  /** One line at most: about the replacement, or why there is only the table. */
  private tell(): void {
    const { reason, picture } = this, problem = (this.current && this.down.get(this.current)) ?? this.cannot;
    const visible = !problem;
    const state: StageState = {
      visible, replaced: visible && reason !== null && !!picture, picksGroups: !!this.current?.picksGroups,
      note: problem ? (reason === null ? problem : `${reason} Only the table is shown.`) : reason !== null && picture ? `${reason} The ${ORB.name} is shown instead.` : null
    };
    this.host.hidden = !visible;
    const text = JSON.stringify(state);
    if (text === this.told) return;
    this.told = text;
    this.stateChange.emit(state);
  }

  private remove(): void {
    this.turn++;
    const picture = this.picture;
    this.picture = null;
    this.cannot = null;
    try { picture?.destroy(); } catch { /* it is gone from the page either way */ }
    this.host.replaceChildren();
  }

  private bringIn(now: PictureInput): void {
    this.rows.stop();
    if (now.play === 'fade') {
      const body = now.rowAt(0)?.parentElement;
      if (body) this.rows.play(body, [{ opacity: 0.3 }, { opacity: 1 }], { duration: 150 });
      return;
    }
    for (let i = 0; i < ANIMATED_ROWS; i++) {
      const row = now.rowAt(i);
      if (!row) return;
      this.rows.play(row, [{ opacity: 0 }, { opacity: 1 }], { duration: ROW_TIMES.time, delay: i * ROW_TIMES.step + ROW_TIMES.delay });
    }
  }

  ngOnDestroy(): void {
    this.loadingRooms?.unsubscribe();
    this.remove();
    this.rows.destroy();
  }
}
