import { Component, ElementRef, inject, signal } from '@angular/core';
import { LookPicture, PictureGrouping, PictureInput, PicturePage } from '../look-picture';
import { wantsNoMovement } from '../motion';
import { Pace, REST_AFTER, TAP, sharpness } from '../webgl';
import { LightDrawing } from './light-drawing';
import { Chart, Headline, Mark, chartOf } from './points-of-light.logic';

/** Look B: a swarm of points that gathers while the AI reads. The rows or groups of the result fly out of it into a chart. */
@Component({
  selector: 'app-points-of-light',
  standalone: true,
  templateUrl: './points-of-light.component.html',
  styleUrl: './points-of-light.component.css'
})
export class PointsOfLightComponent extends LookPicture {
  private host = inject<ElementRef<HTMLElement>>(ElementRef).nativeElement;

  readonly chart = signal<Chart | null>(null);

  private now!: PictureInput;
  private thinking = false;
  /** What is drawn now, and the last result that was drawn at all. */
  private drawn: PicturePage | PictureGrouping | null = null;
  private seen: PicturePage | PictureGrouping | null = null;
  /** A picked group that has no row on this page of the table. */
  private alone: Mark | null = null;
  private about = '';

  drawing: LightDrawing | null = null;
  private canvas: HTMLCanvasElement | null = null;
  private sharp = 1;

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
  private press: { id: number; x: number; y: number; moved: number } | null = null;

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
    const canvas = document.createElement('canvas'), pen = canvas.getContext('2d');
    if (!pen) return this.giveUp('This device cannot show Points of light, so there is only the table.');
    this.canvas = canvas;
    this.host.querySelector('.view')!.prepend(canvas);
    this.sharp = sharpness();
    this.drawing = new LightDrawing(pen, getComputedStyle(this.host).fontFamily);
    this.active = performance.now();
    this.resize(false);
    this.resized.observe(this.host);
    this.seenOnScreen.observe(this.host);
  }

  /** Nothing of an earlier result is left. */
  private empty(): void {
    this.motion.stop();
    this.drawn = this.alone = null;
    this.about = '';
    this.chart.set(null);
    this.render();
    this.headline({ number: '', text: '' });
  }

  private drawResult(page: PicturePage, sequence: boolean): void {
    this.empty();
    this.thinking = false;
    const chart = chartOf(this.now, page);
    this.cannotShow.emit(chart ? null : 'These amounts are in different currencies, so there is only the table.');
    if (!chart) { this.drawing!.rest(); return; }
    this.chart.set(chart);
    this.render();
    this.headline(chart.headline);
    this.drawing!.show(chart, this.textEnd(), sequence);
    const total = this.now.total;
    if (sequence && total && !this.now.grouping?.hasMore) this.motion.count(700, part => { if (!this.about) this.headline({ ...chart.headline, number: Math.round(total * part).toLocaleString() }); });
    if (!sequence) this.motion.play(this.canvas!, [{ opacity: 0.6 }, { opacity: 1 }], { duration: 150 });
    this.wake();
  }

  /** Rings the point of the selected row, and says at the top what it is. */
  private pick(): void {
    const chart = this.chart(), page = this.now.page!;
    if (!chart) return;
    const row = page.rows[this.now.selected[0]] ?? null;
    if (row) this.alone = null;
    const mark = row ? chart.marks.find(m => m.row === row) ?? null : this.alone;
    this.drawing!.select(mark);
    const headline = mark?.headline ?? (row && chart.about(row)), about = headline ? JSON.stringify(headline) : '';
    if (about === this.about) return;
    this.about = about;
    this.headline(headline ?? chart.headline);
    this.wake();
  }

  private headline({ number, text }: Headline): void {
    this.host.querySelector('.number')!.textContent = number;
    this.host.querySelector('.text')!.textContent = text;
  }

  /** Where the text at the top ends and the points can begin. */
  private textEnd(): number { return this.host.querySelector<HTMLElement>('.top')!.offsetHeight; }

  // ---------- drawing ----------

  /** Something happened: the points may drift again for a while. */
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
    const moving = this.drawing!.step(seconds, { still, calm });
    this.drawing!.draw(this.sharp);
    return moving || !calm;
  }

  /** The picture is too slow for this device. */
  private save(): void {
    if (++this.saving > 2) return this.giveUp('This device is too slow for the picture, so there is only the table.');
    this.sharp = Math.min(this.sharp * 0.75, this.saving === 1 ? 1.25 : 1);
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
    this.canvas!.width = Math.round(width * this.sharp);
    this.canvas!.height = Math.round(height * this.sharp);
    this.drawing.resize(width, height, this.textEnd());
    // A canvas with a new size is empty until it is drawn
    if (drawNow) { this.drawFrame(0, performance.now()); this.start(); }
  }

  // ---------- the pointer: a tap picks ----------

  onDown(event: PointerEvent): void {
    if (!event.isPrimary || event.button) return;
    this.press = { id: event.pointerId, x: event.clientX, y: event.clientY, moved: 0 };
    this.wake();
  }

  onMove(event: PointerEvent): void {
    const press = this.press;
    if (press?.id === event.pointerId) press.moved = Math.max(press.moved, Math.hypot(event.clientX - press.x, event.clientY - press.y));
    this.wake();
  }

  onUp(event: PointerEvent): void {
    const press = this.press, page = this.now.page;
    this.press = null;
    if (!press || press.id !== event.pointerId || press.moved >= TAP || !this.chart() || !page) return;
    const box = this.canvas!.getBoundingClientRect(), mark = this.drawing!.markAt(event.clientX - box.left, event.clientY - box.top);
    const selected = page.rows[this.now.selected[0]], index = mark ? page.rows.indexOf(mark.row) : -1;
    // Next to the points, or the same one again: back to the whole result
    const same = !mark || mark === this.alone || (!!selected && mark.row === selected);
    this.alone = same || index >= 0 ? null : mark;
    const rows = !same && index >= 0 ? [index] : [];
    this.rowsSelected.emit(rows);
    this.now = { ...this.now, selected: rows };
    this.pick();
  }

  onCancel(): void { this.press = null; }

  // ---------- the end ----------

  /** Stops the loop and gives back the canvas and the points. */
  private release(): void {
    this.stop();
    this.resized.disconnect();
    this.seenOnScreen.disconnect();
    this.drawing = null;
    if (this.canvas) { this.canvas.width = this.canvas.height = 0; this.canvas.remove(); }
    this.canvas = null;
  }

  override ngOnDestroy(): void {
    document.removeEventListener('visibilitychange', this.onVisibility);
    this.release();
    super.ngOnDestroy();
  }
}
