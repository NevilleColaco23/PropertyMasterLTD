import { Component, ElementRef, inject, signal } from '@angular/core';
import { LookPicture, PictureGrouping, PictureInput, PicturePage } from '../look-picture';
import { wantsNoMovement } from '../motion';
import { Pace, REST_AFTER, TAP, sharpness } from '../webgl';
import { Mark, Middle, Ring, ringOf } from './ai-orb.logic';
import { OrbDrawing } from './orb-drawing';
import { ORB_RENDERER, OrbRenderer } from './orb-renderer';

/** The orb is soft, so it needs fewer pixels than the ring. */
const ORB_SHARPNESS = 1.25;
const LARGEST_NUMBER = 34;

/** Look E: a liquid orb that swirls while the AI reads. The rows or groups of the result are a ring around it. */
@Component({
  selector: 'app-ai-orb',
  standalone: true,
  templateUrl: './ai-orb.component.html',
  styleUrl: './ai-orb.component.css'
})
export class AiOrbComponent extends LookPicture {
  private createRenderer = inject(ORB_RENDERER);
  private host = inject<ElementRef<HTMLElement>>(ElementRef).nativeElement;

  readonly ring = signal<Ring | null>(null);

  private now!: PictureInput;
  private thinking = false;
  /** What is drawn now, and the last result that was drawn at all. */
  private drawn: PicturePage | PictureGrouping | null = null;
  private seen: PicturePage | PictureGrouping | null = null;
  /** A picked part that has no row on this page of the table. */
  private alone: Mark | null = null;
  private about = '';

  drawing: OrbDrawing | null = null;
  private renderer: OrbRenderer | null = null;
  private canvases: HTMLCanvasElement[] = [];
  private sharp = 1;
  private orbSharp = 1;

  // ---------- the loop ----------
  private frame = 0;
  private last = 0;
  private active = 0;
  private onScreen = true;
  /** This device cannot show it, and the page has been told. */
  private gone = false;
  private pace = new Pace();
  /** How often there are fewer pixels already because the device was too slow. */
  private saving = 0;
  private turn = 0;
  private drag: { id: number; from: number; x: number; moved: number } | null = null;

  private resized = new ResizeObserver(() => this.guard(() => this.resize()));
  private seenOnScreen = new IntersectionObserver(entries => {
    this.onScreen = entries[entries.length - 1].isIntersecting;
    if (this.onScreen) this.start(); else this.stop();
  });
  private readonly onVisibility = () => document.hidden ? this.stop() : this.start();
  private readonly onLost = (event: Event) => {
    event.preventDefault();
    this.guard(() => this.giveUp('The picture was stopped by the device, so there is only the table.'));
  };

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
      const result = grouping ?? page;
      if (this.drawn !== result) this.drawResult(page, input.play === 'sequence' && this.seen !== result);
      this.drawn = this.seen = result;
      this.pick();
      return;
    }
    if (state === 'thinking' && this.thinking) return;
    const changed = this.drawn || this.thinking || state === 'thinking';
    this.empty();
    this.cannotShow.emit(null);
    this.thinking = state === 'thinking';
    if (this.thinking) this.drawing!.think(); else this.drawing!.rest();
    if (changed) this.wake(); else this.start();
  }

  private build(): void {
    this.render();
    const view = this.host.querySelector('.view')!, canvas = document.createElement('canvas'), over = document.createElement('canvas');
    const pen = over.getContext('2d');
    this.renderer = pen && this.createRenderer(canvas);
    if (!pen || !this.renderer) return this.giveUp('This device cannot show the AI orb, so there is only the table.');
    this.canvases = [canvas, over];
    canvas.addEventListener('webglcontextlost', this.onLost);
    view.prepend(canvas, over);
    this.sharp = sharpness();
    this.orbSharp = Math.min(this.sharp, ORB_SHARPNESS);
    this.drawing = new OrbDrawing(pen, getComputedStyle(this.host).fontFamily);
    this.resize(false);
    this.resized.observe(this.host);
    this.seenOnScreen.observe(this.host);
  }

  /** Nothing of an earlier result is left. */
  private empty(): void {
    this.motion.stop();
    this.drawn = this.alone = null;
    this.about = '';
    this.turn = 0;
    this.ring.set(null);
    this.render();
    this.middle({ number: '', text: '' });
  }

  private drawResult(page: PicturePage, sequence: boolean): void {
    this.empty();
    this.thinking = false;
    const ring = ringOf(this.now, page);
    this.cannotShow.emit(ring ? null : 'These amounts are in different currencies, so there is only the table.');
    if (!ring) { this.drawing!.rest(); return; }
    this.ring.set(ring);
    this.render();
    this.drawing!.show(ring, sequence);
    this.middle(ring.middle);
    const total = this.now.total;
    // Only a number of rows is counted up. An amount is there at once
    if (sequence && total && ring.kind !== 'shares') this.motion.count(700, part => { if (!this.about) this.middle({ ...ring.middle, number: Math.round(total * part).toLocaleString() }); });
    if (!sequence) this.motion.play(this.canvases[1], [{ opacity: 0.6 }, { opacity: 1 }], { duration: 150 });
    this.wake();
  }

  /** Lights the mark of the selected row, and says in the middle what it is. */
  private pick(): void {
    const ring = this.ring(), page = this.now.page!;
    if (!ring) return;
    const row = page.rows[this.now.selected[0]] ?? null;
    if (row) this.alone = null;
    const mark = row ? ring.marks.find(m => m.row === row) ?? null : this.alone;
    this.drawing!.select(mark);
    const middle = mark?.middle ?? (row && ring.about(row)), about = middle ? JSON.stringify(middle) : '';
    if (about === this.about) return;
    this.about = about;
    this.middle(middle ?? ring.middle);
    this.wake();
  }

  /** The text inside the orb, as large as fits. */
  private middle({ number, text }: Middle): void {
    const place = this.host.querySelector<HTMLElement>('.middle')!, big = place.querySelector<HTMLElement>('.number')!, width = this.drawing!.middle.width;
    big.textContent = number;
    place.querySelector('.text')!.textContent = text;
    place.style.top = `${this.drawing!.middle.y}px`;
    place.style.width = `${width}px`;
    big.style.fontSize = `${Math.max(14, Math.min(LARGEST_NUMBER, width / Math.max(1, number.length) * 1.65))}px`;
  }

  // ---------- drawing ----------

  /** Something happened: the orb may move again for a while. */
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

  /** Draws the picture once. False when the next one would be the same. */
  private drawFrame(seconds: number, now: number): boolean {
    const still = wantsNoMovement(), calm = still || (!this.thinking && now - this.active >= REST_AFTER);
    const moving = this.drawing!.step(seconds, { turn: this.turn, still, calm });
    this.renderer!.draw(this.drawing!.orb(this.orbSharp));
    this.drawing!.draw(this.sharp);
    return moving || !calm;
  }

  /** The picture is too slow for this device. */
  private save(): void {
    if (++this.saving > 2) return this.giveUp('This device is too slow for the picture, so there is only the table.');
    this.orbSharp *= 0.6;
    this.sharp = Math.min(this.sharp, this.saving === 1 ? 1.25 : 1);
    this.resize();
  }

  private giveUp(reason: string): void {
    this.gone = true;
    this.motion.stop();
    this.release();
    this.failed.emit(reason);
  }

  private resize(drawNow = true): void {
    const width = this.host.clientWidth, height = this.host.clientHeight;
    if (!width || !height || !this.drawing) return;
    const over = this.canvases[1];
    this.renderer!.size(Math.round(width * this.orbSharp), Math.round(height * this.orbSharp));
    over.width = Math.round(width * this.sharp);
    over.height = Math.round(height * this.sharp);
    this.drawing.resize(width, height);
    const ring = this.ring();
    if (ring) this.middle(this.about ? JSON.parse(this.about) as Middle : ring.middle);
    // A canvas with a new size is empty until it is drawn
    if (drawNow) { this.drawFrame(0, performance.now()); this.start(); }
  }

  // ---------- the pointer: a drag turns, a tap picks ----------

  onDown(event: PointerEvent): void {
    if (!event.isPrimary || event.button) return;
    this.drag = { id: event.pointerId, from: event.clientX, x: event.clientX, moved: 0 };
    try { (event.currentTarget as Element).setPointerCapture(event.pointerId); } catch { /* the pointer is gone already */ }
    this.wake();
  }

  onMove(event: PointerEvent): void {
    if (this.drag?.id === event.pointerId) {
      this.drag.moved = Math.max(this.drag.moved, Math.abs(event.clientX - this.drag.from));
      this.turn += (event.clientX - this.drag.x) / 160;
      this.drag.x = event.clientX;
    }
    this.wake();
  }

  onUp(event: PointerEvent): void {
    const drag = this.drag, page = this.now.page;
    this.drag = null;
    if (!drag || drag.moved >= TAP || !this.ring() || !page) return;
    const box = this.host.getBoundingClientRect(), mark = this.drawing!.markAt(event.clientX - box.left, event.clientY - box.top);
    const selected = page.rows[this.now.selected[0]], index = mark?.row ? page.rows.indexOf(mark.row) : -1;
    // Next to the marks, or the same one again: back to the whole result
    const same = !mark || mark === this.alone || (!!selected && mark.row === selected);
    this.alone = same || index >= 0 ? null : mark;
    this.rowsSelected.emit(!same && index >= 0 ? [index] : []);
    this.now = { ...this.now, selected: !same && index >= 0 ? [index] : [] };
    this.pick();
  }

  onCancel(): void { this.drag = null; }

  // ---------- the end ----------

  /** Stops the loop and gives back the canvases and everything on the graphics card. */
  private release(): void {
    this.stop();
    this.resized.disconnect();
    this.seenOnScreen.disconnect();
    this.canvases[0]?.removeEventListener('webglcontextlost', this.onLost);
    this.renderer?.free();
    this.renderer = this.drawing = null;
    this.canvases.forEach(c => { c.width = c.height = 0; c.remove(); });
    this.canvases = [];
  }

  override ngOnDestroy(): void {
    document.removeEventListener('visibilitychange', this.onVisibility);
    this.release();
    super.ngOnDestroy();
  }
}
