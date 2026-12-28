import { Component, ElementRef, inject, signal } from '@angular/core';
import { LookPicture, PictureGrouping, PictureInput, PicturePage } from '../look-picture';
import { wantsNoMovement } from '../motion';
import { Pace, REST_AFTER, TAP } from '../webgl';
import { CardDeck, RING_CARDS } from './card-deck';
import { Deck, MAX_CARDS, deckOf } from './key-cards.logic';

/** Pixels of a swipe for each card. */
const PER_CARD = 110;
/** A swipe of at least this many pixels goes to the next card, also when that is not half way yet. */
const FLICK = 30;
/** A value with more letters than this has no room for its label. */
const LONG = 16;

/** Look C: a ring of hotel key cards that spins while the AI reads. The cards of the rows on screen come forward and turn round. */
@Component({
  selector: 'app-key-cards',
  standalone: true,
  templateUrl: './key-cards.component.html',
  styleUrl: './key-cards.component.css'
})
export class KeyCardsComponent extends LookPicture {
  private host = inject<ElementRef<HTMLElement>>(ElementRef).nativeElement;

  readonly ring = Array.from({ length: RING_CARDS }, (_, i) => i);
  readonly LONG = LONG;
  readonly deck = signal<Deck | null>(null);

  private now!: PictureInput;
  private thinking = false;
  /** The page whose cards are here, and the last result that was drawn at all. */
  private drawn: PicturePage | null = null;
  private seen: PicturePage | PictureGrouping | null = null;
  /** The selection that the cards show. */
  private picked = '';

  drawing: CardDeck | null = null;

  // ---------- the loop ----------
  private frame = 0;
  private last = 0;
  private active = 0;
  private onScreen = true;
  /** This device cannot show it, and the page has been told. */
  private gone = false;
  private pace = new Pace();
  /** Steps taken because the device was too slow: 1 without the shimmer, 2 with fewer cards, then no picture. */
  private saving = 0;
  /** A swipe, and how the cards were when it began. */
  private drag: { id: number; x: number; moved: number; front: number; back: boolean } | null = null;

  private resized = new ResizeObserver(() => this.guard(() => this.resize()));
  private seenOnScreen = new IntersectionObserver(entries => {
    this.onScreen = entries[entries.length - 1].isIntersecting;
    if (this.onScreen) this.start(); else this.stop();
  });
  private readonly onVisibility = () => document.hidden ? this.stop() : this.start();

  constructor() {
    super();
    document.addEventListener('visibilitychange', this.onVisibility);
  }

  show(input: PictureInput): void {
    this.now = input;
    if (!this.drawing && !this.gone) this.build();
    if (this.gone) return;
    const { state, page, grouping } = input;
    if (state === 'result' && page) {
      const fresh = this.drawn !== page, result = grouping ?? page;
      if (fresh) this.drawResult(page, input.play === 'sequence' && this.seen !== result);
      this.drawn = page;
      this.seen = result;
      this.pick(fresh);
      return;
    }
    if (state === 'thinking' && this.thinking) return;
    const changed = this.drawn || this.thinking || state === 'thinking';
    this.empty();
    this.thinking = state === 'thinking';
    if (this.thinking) this.drawing!.think(); else this.drawing!.rest();
    if (changed) this.wake(); else this.start();
  }

  private build(): void {
    this.render();
    this.drawing = new CardDeck(this.host.querySelector<HTMLElement>('.scene')!);
    this.active = performance.now();
    this.resize(false);
    this.resized.observe(this.host);
    this.seenOnScreen.observe(this.host);
  }

  /** Nothing of an earlier result is left. */
  private empty(): void {
    this.motion.stop();
    this.drawn = this.drag = null;
    this.deck.set(null);
    this.render();
    this.headline('', '');
    this.which();
  }

  private drawResult(page: PicturePage, sequence: boolean): void {
    this.empty();
    this.thinking = false;
    const deck = deckOf(this.now, page), { total, noun, grouping } = this.now;
    this.deck.set(deck);
    this.render();
    const more = grouping?.hasMore ? 'More than ' : '', say = (part: number) => this.headline(more + Math.round(total * part).toLocaleString(), noun);
    this.resize(false);
    this.drawing!.show(deck.faces.length, sequence);
    if (sequence && total) this.motion.count(700, say);
    else {
      say(1);
      this.motion.play(this.host.querySelector('.scene')!, [{ opacity: 0.6 }, { opacity: 1 }], { duration: 150 });
    }
    this.wake();
  }

  /** Brings the card of the selected row forward. A card in front always has its row marked, so without a selection it marks its own. */
  private pick(fresh: boolean): void {
    const count = this.deck()?.faces.length ?? 0, key = this.now.selected.join();
    if (!count || (!fresh && key === this.picked)) return;
    const [row] = this.now.selected;
    this.drag = null;
    if (row === undefined || row < count) this.bring(row ?? Math.round(this.drawing!.front));
    else {
      this.picked = key;
      this.drawing!.back = true;
      this.which();
      this.wake();
    }
  }

  /** This card is in front, and only its row is marked. */
  private bring(card: number): void {
    this.drawing!.front = card;
    this.drawing!.back = false;
    this.which();
    this.wake();
    this.picked = String(card);
    if (this.now.selected.join() === this.picked) return;
    this.now = { ...this.now, selected: [card] };
    this.rowsSelected.emit([card]);
  }

  private headline(number: string, text: string): void {
    this.host.querySelector('.number')!.textContent = number;
    this.host.querySelector('.text')!.textContent = text;
  }

  /** Below the cards: which one is in front. */
  private which(): void {
    const count = this.deck()?.faces.length ?? 0, what = this.now.grouped ? 'group' : 'row';
    this.host.querySelector('.which')!.textContent = !count ? ''
      : this.drawing!.back ? `This ${what} has no card. Only the first ${MAX_CARDS} have one.` : `${Math.round(this.drawing!.front) + 1} of ${count}`;
  }

  // ---------- drawing ----------

  /** Something happened: the ring may turn again for a while. */
  private wake(): void {
    this.active = performance.now();
    this.start();
  }

  private start(): void {
    if (this.frame || !this.drawing || this.gone || !this.onScreen || document.hidden) return;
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
      if (goesOn && !this.gone && !this.frame) this.frame = requestAnimationFrame(this.next);
    });
  };

  /** Moves the cards once. False when the next time would change nothing. */
  private drawFrame(seconds: number, now: number): boolean {
    const still = wantsNoMovement(), calm = still || (!this.thinking && now - this.active >= REST_AFTER);
    const moving = this.drawing!.step(seconds, { still, calm });
    this.drawing!.draw();
    return moving || !calm;
  }

  /** The picture is too slow for this device. */
  private save(): void {
    this.saving++;
    if (this.saving === 1) this.drawing!.shimmer = false;
    else if (this.saving === 2) this.drawing!.fewer();
    else {
      this.gone = true;
      this.motion.stop();
      this.release();
      this.failed.emit('This device is too slow for the picture, so there is only the table.');
    }
  }

  private resize(drawNow = true): void {
    const width = this.host.clientWidth, height = this.host.clientHeight;
    if (!width || !height || !this.drawing) return;
    this.drawing.resize(width, this.host.querySelector<HTMLElement>('.top')!.offsetHeight, height - this.host.querySelector<HTMLElement>('.which')!.offsetHeight);
    if (drawNow) { this.drawFrame(0, performance.now()); this.start(); }
  }

  // ---------- the pointer: a swipe changes the card, a tap picks one ----------

  onDown(event: PointerEvent): void {
    if (!event.isPrimary || event.button || !this.drawing) return;
    const { front, back } = this.drawing;
    this.drag = this.deck()?.faces.length ? { id: event.pointerId, x: event.clientX, moved: 0, front, back } : null;
    try { (event.currentTarget as Element).setPointerCapture(event.pointerId); } catch { /* the pointer is gone already */ }
    this.wake();
  }

  onMove(event: PointerEvent): void {
    const { drag, drawing } = this;
    if (!drawing) return;
    if (event.pointerType === 'mouse') {
      const box = this.host.getBoundingClientRect();
      drawing.tilt = Math.max(-1, Math.min(1, (event.clientX - box.left) / box.width * 2 - 1));
    }
    if (drag?.id === event.pointerId) {
      const by = event.clientX - drag.x;
      drag.moved = Math.max(drag.moved, Math.abs(by));
      if (drag.moved >= TAP) {
        drawing.back = false;
        drawing.front = Math.max(0, Math.min(this.deck()!.faces.length - 1, drag.front - by / PER_CARD));
        this.which();
      }
    }
    this.wake();
  }

  onUp(event: PointerEvent): void {
    const { drag, drawing } = this;
    if (!drag || !drawing || drag.id !== event.pointerId) return;
    this.drag = null;
    if (drag.moved < TAP) {
      const box = this.host.getBoundingClientRect(), card = drawing.cardAt(event.clientX - box.left, event.clientY - box.top);
      if (card >= 0) this.bring(card);
      return;
    }
    const by = event.clientX - drag.x, near = Math.round(drawing.front), next = near === drag.front && Math.abs(by) >= FLICK ? near - Math.sign(by) : near;
    this.bring(Math.max(0, Math.min(this.deck()!.faces.length - 1, next)));
  }

  /** The browser scrolls the page instead: the cards go back to how they were. */
  onCancel(): void {
    const { drag, drawing } = this;
    this.drag = null;
    if (!drag || !drawing) return;
    drawing.front = drag.front;
    drawing.back = drag.back;
    this.which();
    this.wake();
  }

  // ---------- the end ----------

  /** Stops the loop and lets go of the cards and the rows. */
  private release(): void {
    this.stop();
    this.resized.disconnect();
    this.seenOnScreen.disconnect();
    this.host.querySelector('.scene')?.remove();
    this.drawing = this.drawn = this.seen = this.drag = null;
    this.deck.set(null);
  }

  override ngOnDestroy(): void {
    document.removeEventListener('visibilitychange', this.onVisibility);
    this.release();
    super.ngOnDestroy();
  }
}
