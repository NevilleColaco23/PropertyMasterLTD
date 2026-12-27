import { ANIMATED_ROWS } from '../look-picture';
import { Mark, Ring, short } from './ai-orb.logic';
import { OrbFrame } from './orb-renderer';

const COLORS = ['#ff6d9c', '#6fa8ff', '#ffe0a8'], REST = '#8f9ac4', LINE = '#3a4680', DIM = '#aab4da', LIGHT = '#f5f7ff', DARK = '#14061a';
const FULL = 2 * Math.PI;
/** Seconds: between two marks, and for one of them. With 12 that are animated, the last one is there within a second. */
const STEP = 0.025, GROW = 0.55, START = 0.05;

export interface OrbStep {
  /** How far the user has turned the ring, in radians. */
  turn: number;
  /** Everything is at its place at once, and the orb stands still. */
  still: boolean;
  /** The orb stands still; what has begun goes to its end. */
  calm: boolean;
}
interface Box { x: number; y: number; w: number; h: number; }
interface Spot { x: number; y: number; fromX: number; fromY: number; }

/** What is around the orb, how everything moves and what is where. The ring is drawn on a 2D canvas, the orb by its renderer. */
export class OrbDrawing {
  private ring: Ring | null = null;
  private selected: Mark | null = null;
  private thinking = false;
  private width = 1;
  private height = 1;

  // From 0 to 1: how wild the orb is, how far it has made room for the ring, how dark it is behind the text, and the shock wave
  private energy = 0;
  private open = 0;
  private dim = 0;
  private wave = 0;
  private time = 2;
  private spin = 0;
  private angle = 0;
  private age = 9;
  private snap = true;
  private sequence = false;
  private spots: Spot[] = [];

  constructor(private pen: CanvasRenderingContext2D, private font: string) {}

  resize(width: number, height: number): void { this.width = width; this.height = height; }

  rest(): void { this.ring = this.selected = null; this.thinking = false; }
  think(): void { this.ring = this.selected = null; this.thinking = true; }
  show(ring: Ring, sequence: boolean): void {
    this.ring = ring;
    this.selected = null;
    this.thinking = false;
    this.age = sequence ? 0 : 9;
    this.sequence = sequence;
    if (!sequence) this.snap = true;
    this.wave = sequence && ring.marks.length ? 1 : 0;
  }
  select(mark: Mark | null): void { this.selected = mark; }
  get marks(): Mark[] { return this.ring?.marks ?? []; }

  // ---------- measures ----------

  /** The picture's size: the ring with its labels fits in both directions. */
  private get measure(): number {
    const fits = Math.min(this.width, (this.height - 44) * 1.02), labels = this.ring?.kind === 'ring' || this.ring?.kind === 'values';
    return labels ? Math.min(fits, Math.max(200, (this.width - 130) / 0.8)) : fits;
  }
  private get big(): number { return this.measure * 0.4; }
  private get center(): { x: number; y: number } { return { x: this.width / 2, y: this.height / 2 + 10 }; }
  /** Where the text in the middle is, and how wide it can be. */
  get middle(): { y: number; width: number } { return { y: this.center.y, width: this.measure * 0.45 }; }

  // ---------- movement ----------

  /** Moves everything on by some seconds. False when nothing will change any more, apart from the swirl. */
  step(seconds: number, { turn, still, calm }: OrbStep): boolean {
    const atOnce = still || this.snap;
    this.snap = false;
    let moving = this.thinking && !still;
    const toward = (now: number, to: number, rate: number) => {
      const next = atOnce ? to : now + (to - now) * (1 - Math.exp(-seconds * rate));
      if (Math.abs(to - next) < 0.003) return to;
      moving = true;
      return next;
    };
    const show = !!this.ring;
    this.energy = toward(this.energy, this.thinking && !still ? 1 : 0, show ? 6 : 3);
    this.open = toward(this.open, show ? 1 : 0, show ? 6 : 7);
    this.dim = toward(this.dim, show ? 1 : 0, 6);
    this.wave = toward(this.wave, 0, 3.2);
    if (this.thinking && !still) this.spin += seconds * 1.4;
    else this.spin = toward(Math.atan2(Math.sin(this.spin), Math.cos(this.spin)), 0, 5);
    if (!calm) this.time += seconds * (0.5 + this.energy * 2.6 + this.wave * 2);
    this.age += seconds;
    if (atOnce) this.age = 9;
    if (this.age < 1) moving = true;
    this.angle = this.spin + turn;
    return moving;
  }

  orb(scale: number): OrbFrame {
    const { x, y } = this.center;
    return {
      x: x * scale, y: y * scale, radius: this.measure * (0.31 - 0.115 * this.open) * (1 + this.wave * 0.16) * scale,
      time: this.time, energy: this.energy * 0.8 + this.wave * 0.6, dim: this.dim
    };
  }

  /** How far mark number i has grown, 0 to 1. The ones after the first 12 are there at once. */
  private grown(i: number): number {
    if (!this.sequence || i >= ANIMATED_ROWS) return 1;
    return Math.min(1, Math.max(0, (this.age - START - i * STEP) / GROW));
  }

  // ---------- drawing ----------

  draw(scale: number): void {
    const { pen, big, measure } = this, { x, y } = this.center;
    pen.setTransform(scale, 0, 0, scale, 0, 0);
    pen.clearRect(0, 0, this.width, this.height);
    pen.translate(x, y);
    pen.textAlign = 'center';
    pen.textBaseline = 'middle';
    this.spots = [];

    // Thinking: three orbits
    if (this.energy > 0.02) for (let i = 0; i < 3; i++) {
      const at = this.time * (1.1 + i * 0.3);
      pen.globalAlpha = this.energy * 0.9;
      pen.strokeStyle = COLORS[i];
      pen.lineWidth = 2.5;
      pen.beginPath();
      pen.ellipse(0, 0, measure * 0.4, measure * (0.14 + i * 0.09), i * 1.05 + this.time * 0.12, at, at + 1.5);
      pen.stroke();
    }
    if (this.ring?.marks.length) this.ring.kind === 'shares' ? this.shares(this.ring) : this.lines(this.ring);
    if (this.wave > 0.02) {
      pen.globalAlpha = this.wave * 0.8;
      pen.strokeStyle = '#fff';
      pen.lineWidth = 3 * this.wave;
      pen.beginPath();
      pen.arc(0, 0, big * (0.5 + 1.05 * (1 - this.wave)), 0, FULL);
      pen.stroke();
    }
    pen.globalAlpha = 1;
  }

  private at(part: number): number { return part * FULL - Math.PI / 2 + this.angle; }

  private shares(ring: Ring): void {
    const { pen, big } = this, n = ring.marks.length, middle = big * 0.86, thick = big * 0.34, beside = this.width / 2 - big * 1.05 > 120;
    const taken: Box[] = [];
    ring.marks.forEach((mark, i) => {
      const on = this.selected === mark, faded = !!this.selected && !on, p = 1 - (1 - this.grown(i)) ** 3;
      const gap = Math.min(0.025, (mark.to - mark.from) * FULL * 0.2), from = this.at(mark.from) + gap, to = this.at(mark.from + (mark.to - mark.from) * p) - gap;
      const a = this.at((mark.from + mark.to) / 2), px = Math.cos(a) * middle, py = Math.sin(a) * middle;
      this.spots.push({ x: px, y: py, fromX: px, fromY: py });
      // Two neighbours never have the same colour, also where the ring closes
      const color = mark.row ? COLORS[i === n - 1 && i % 3 === 0 && i > 0 ? 1 : i % 3] : REST;
      pen.globalAlpha = this.open * (faded ? 0.35 : 1);
      pen.strokeStyle = color;
      pen.lineWidth = on ? big * 0.42 : thick;
      if (to > from) { pen.beginPath(); pen.arc(0, 0, middle, from, to); pen.stroke(); }

      const length = (mark.to - mark.from) * FULL * middle;
      if (p < 0.6 || length < 26) return;
      pen.globalAlpha = 1;
      pen.fillStyle = faded ? LIGHT : DARK;
      // How much room a line of text has on this part of the ring
      const room = Math.min(thick / Math.max(0.01, Math.abs(Math.cos(a))), Math.max(thick, length * Math.abs(Math.sin(a)))) - 8;
      this.write(700, 13);
      const inside = [mark.label, short(mark.label, 10)].find(t => pen.measureText(t).width <= room);
      pen.fillText(mark.value, px, py + (inside && length > 44 ? 8 : 0));
      if (inside && length > 44) pen.fillText(inside, px, py - 8);
      else if (beside) this.outside([short(mark.label, 22)], a, big * 1.1, taken, on);
    });
  }

  private lines(ring: Ring): void {
    const { pen, big } = this, base = big * 0.6;
    pen.globalAlpha = this.open;
    pen.strokeStyle = LINE;
    pen.lineWidth = 1.2;
    pen.beginPath();
    pen.arc(0, 0, base, 0, FULL);
    pen.stroke();

    const taken: Box[] = [];
    // Days with marks come first when there is no room for all names
    for (const day of ring.days) {
      const a = this.at(day.from);
      if (ring.days.length > 1) { pen.beginPath(); pen.moveTo(Math.cos(a) * big * 0.57, Math.sin(a) * big * 0.57); pen.lineTo(Math.cos(a) * big * 0.63, Math.sin(a) * big * 0.63); pen.stroke(); }
    }
    for (const day of [...ring.days].sort((a, b) => Number(b.busy) - Number(a.busy))) {
      const a = this.at((day.from + day.to) / 2);
      this.write(500, 13);
      this.text([day.label], Math.cos(a) * big * 1.13, Math.sin(a) * big * 1.13, taken, DIM);
    }

    ring.marks.forEach((mark, i) => {
      const q = this.grown(i), p = q >= 1 ? 1 : q <= 0 ? 0 : 1 + 2.2 * (q - 1) ** 3 + 1.2 * (q - 1) ** 2;
      const a = this.at(mark.from), on = this.selected === mark, tip = base + big * (0.06 + 0.3 * mark.size) * p;
      const spot = { fromX: Math.cos(a) * base, fromY: Math.sin(a) * base, x: Math.cos(a) * tip, y: Math.sin(a) * tip };
      this.spots.push(spot);
      pen.globalAlpha = (this.selected && !on ? 0.4 : 1) * Math.min(1, q * 2) * (this.sequence && i >= ANIMATED_ROWS ? 1 : this.open);
      pen.lineCap = 'round';
      pen.strokeStyle = COLORS[0];
      pen.lineWidth = on ? 9 : 6;
      pen.beginPath();
      pen.moveTo(spot.fromX, spot.fromY);
      pen.lineTo(spot.x, spot.y);
      pen.stroke();
      pen.lineCap = 'butt';
      pen.beginPath();
      pen.arc(spot.x, spot.y, on ? 9 : 6.5, 0, FULL);
      pen.fillStyle = mark.negative ? '#03050f' : on ? '#fff' : '#ffd3e1';
      pen.fill();
      if (mark.negative) { pen.lineWidth = 2.5; pen.strokeStyle = on ? '#fff' : '#ffd3e1'; pen.stroke(); }
    });
    if (ring.kind === 'days') return;

    // The names: the selected one first, then the longest marks
    const wide = this.width >= 520, order = ring.marks.map((_, i) => i).sort((a, b) => Number(ring.marks[b] === this.selected) - Number(ring.marks[a] === this.selected) || ring.marks[b].size - ring.marks[a].size || a - b);
    for (const i of order) {
      const mark = ring.marks[i], values = ring.kind === 'values';
      if (this.grown(i) < 0.6) continue;
      pen.globalAlpha = this.open;
      const lines = !values ? [short(mark.label, wide ? 16 : 8)] : wide ? [short(mark.label, 18), mark.value] : [mark.value];
      this.outside(lines, this.at(mark.from), base + big * (0.06 + 0.3 * mark.size) + 13, taken, mark === this.selected);
    }
  }

  private write(weight: number, size: number): void { this.pen.font = `${weight} ${size}px ${this.font}`; }

  /** Text next to the ring, away from the middle. */
  private outside(lines: string[], a: number, away: number, taken: Box[], on: boolean): void {
    this.write(on ? 700 : 500, 13);
    const w = Math.max(...lines.map(l => this.pen.measureText(l).width));
    this.text(lines, Math.cos(a) * (away + 4 + w / 2), Math.sin(a) * (away + lines.length * 9 - 6), taken, on ? '#fff' : DIM, w);
  }

  /** Writes when nothing else is there, and never over the edge. */
  private text(lines: string[], x: number, y: number, taken: Box[], color: string, w = Math.max(...lines.map(l => this.pen.measureText(l).width))): void {
    const edge = this.width / 2 - w / 2 - 4, h = lines.length * 16;
    if (Math.abs(x) > edge + 14) return;
    x = Math.max(-edge, Math.min(edge, x));
    if (taken.some(b => Math.abs(b.x - x) < (b.w + w) / 2 + 6 && Math.abs(b.y - y) < (b.h + h) / 2)) return;
    taken.push({ x, y, w, h });
    this.pen.fillStyle = color;
    lines.forEach((line, i) => this.pen.fillText(line, x, y + (i - (lines.length - 1) / 2) * 16));
  }

  // ---------- the pointer ----------

  /** The mark or share at a point of the picture. */
  markAt(x: number, y: number): Mark | null {
    const px = x - this.center.x, py = y - this.center.y, marks = this.marks;
    if (this.ring?.kind === 'shares') {
      const away = Math.hypot(px, py) / this.big, part = (((Math.atan2(py, px) + Math.PI / 2 - this.angle) / FULL) % 1 + 1) % 1;
      return away > 0.65 && away < 1.12 ? marks.find(m => part >= m.from && part < m.to) ?? null : null;
    }
    // The nearest line; a finger needs more room than the line has
    let nearest: Mark | null = null, best = 24;
    this.spots.forEach((s, i) => {
      const dx = s.x - s.fromX, dy = s.y - s.fromY, t = Math.min(1, Math.max(0, ((px - s.fromX) * dx + (py - s.fromY) * dy) / (dx * dx + dy * dy || 1)));
      const away = Math.hypot(px - s.fromX - t * dx, py - s.fromY - t * dy);
      if (away < best) { best = away; nearest = marks[i]; }
    });
    return nearest;
  }

  /** Where a mark is on the picture. */
  whereIs(mark: Mark): { x: number; y: number } {
    const s = this.spots[this.marks.indexOf(mark)];
    return { x: s.x + this.center.x, y: s.y + this.center.y };
  }
}
