import { Chart, Mark } from './points-of-light.logic';

const DIM_POINTS = 140;
const HOT = '#ff7a59', DIM = '#a58cc4', LINE = '#6b5286', LIGHT = '#fff3ec', SOFT = '#bfb0cc', DARK = '#0e0914';
/** Up to three groups have a colour each. More are told apart by their place and name only. */
const GROUPS = [HOT, '#ffd166', '#7fd8ff'];
const FULL = 2 * Math.PI;
/** A finger needs more room than a point has. */
const REACH = 24;
/** Seconds until every point is at its place. */
const FLIGHT = 1.1;
const LARGEST_STEP = 18;

export interface LightStep {
  /** Everything is at its place at once, and nothing drifts. */
  still: boolean;
  /** Nothing drifts any more; what has begun goes to its end. */
  calm: boolean;
}
interface Dot { x: number; y: number; vx: number; vy: number; r: number; o: number; }
/** One point of a row or group, and where it goes. */
interface Bright extends Dot { mark: Mark; toX: number; toY: number; size: number; color: string; }
interface Label { text: string; x: number; y: number; bold: boolean; color: string; }
interface Box { x: number; y: number; w: number; }

/** The most room for each point, so that every pile fits in its place. */
export function stepFor(largest: number, width: number, height: number): { step: number; across: number } {
  const square = Math.max(4, Math.ceil(Math.sqrt(largest)));
  for (let step = LARGEST_STEP; ; step -= 0.25) {
    const across = Math.max(1, Math.min(square, Math.floor(width / step)));
    if (step <= 1 || Math.ceil(largest / across) * step <= height) return { step, across };
    // A wider pile can still be low enough
    const wide = Math.max(1, Math.floor(width / step));
    if (Math.ceil(largest / wide) * step <= height && step <= 6) return { step, across: wide };
  }
}

/** Where every point is and goes, and how it is drawn. */
export class LightDrawing {
  private chart: Chart | null = null;
  private selected: Mark | null = null;
  private thinking = false;
  private width = 1;
  private height = 1;
  /** The text above the points ends here. */
  private top = 0;

  /** The background. It stands for nothing. */
  readonly dim = Array.from({ length: DIM_POINTS }, (_, i) => ({
    x: 0, y: 0, vx: 0, vy: 0, r: 2, o: 0.5, angle: i * 2.39996, away: 0.35 + 0.65 * Math.sqrt((i + 1) / DIM_POINTS), speed: 0.6 + (i * 37 % 10) / 12
  }));
  bright: Bright[] = [];
  private labels: Label[] = [];
  private zeroAt: number | null = null;
  private spin = 0;
  private age = 9;
  private snap = true;
  /** 0 to 1: how visible the text is. */
  private shown = 0;

  constructor(private pen: CanvasRenderingContext2D, private font: string) {}

  resize(width: number, height: number, top: number): void {
    this.width = width;
    this.height = height;
    this.top = top;
    this.snap = true;
    this.place();
  }

  rest(): void { this.clear(); this.thinking = false; }
  think(): void { this.clear(); this.thinking = true; }
  private clear(): void { this.chart = this.selected = null; this.bright = []; this.labels = []; this.zeroAt = null; this.shown = 0; }

  /** The points fly out of the swarm to their places, or are there at once. */
  show(chart: Chart, top: number, sequence: boolean): void {
    this.clear();
    this.thinking = false;
    this.chart = chart;
    this.top = top;
    this.age = sequence ? 0 : 9;
    if (!sequence) this.snap = true;
    const colored = chart.kind === 'blocks' && chart.marks.length <= GROUPS.length;
    chart.marks.forEach((mark, m) => {
      for (let i = 0; i < mark.points; i++) {
        const { x, y, vx, vy } = this.dim[this.bright.length % DIM_POINTS];
        this.bright.push({ x, y, vx, vy, r: 2, o: 0.6, mark, toX: x, toY: y, size: 2, color: colored ? GROUPS[m] : HOT });
      }
    });
    this.place();
  }

  select(mark: Mark | null): void { if (mark !== this.selected) { this.selected = mark; this.write(); } }

  // ---------- places ----------

  private base = 0;
  private slotWidth = 1;
  private left = 0;
  /** Long names are on two lines in turn. */
  private lanes = 1;

  private place(): void {
    const { chart } = this;
    if (!chart?.slots.length) return;
    const { slots, marks, stacked, kind, dates } = chart, inner = Math.min(this.width - 40, 900);
    this.left = (this.width - inner) / 2;
    this.slotWidth = inner / slots.length;
    this.setFont(false);
    this.lanes = !dates && slots.length > 1 && slots.some(s => this.pen.measureText(s.label).width > this.slotWidth - 6) ? 2 : 1;
    this.base = this.height - 12 - 16 * this.lanes - (kind === 'blocks' ? 18 : 0);
    const middle = (slot: number) => this.left + (slot + 0.5) * this.slotWidth;

    if (stacked) {
      const high = Math.max(20, this.base - this.top - 12), piles = slots.map(() => 0);
      marks.forEach(m => piles[m.slot] += m.points);
      const { step, across } = stepFor(Math.max(1, ...piles), this.slotWidth * 0.86, high), used = slots.map(() => 0);
      for (const p of this.bright) {
        const n = used[p.mark.slot]++, wide = Math.min(across, piles[p.mark.slot]);
        p.toX = middle(p.mark.slot) + (n % across - (wide - 1) / 2) * step;
        p.toY = this.base - step / 2 - Math.floor(n / across) * step;
        p.size = Math.max(1, step * 0.38);
      }
      this.zeroAt = null;
    } else {
      const amounts = marks.map(m => m.amount!), highest = Math.max(0, ...amounts), lowest = Math.min(0, ...amounts), whole = highest - lowest || 1;
      const from = this.top + 34, to = this.base - (lowest < 0 ? 28 : 10), high = Math.max(20, to - from);
      const size = Math.min(9, Math.max(3.5, Math.sqrt(inner * high / Math.max(1, marks.length)) * 0.12));
      const inSlot = slots.map(() => 0), used = slots.map(() => 0);
      marks.forEach(m => inSlot[m.slot]++);
      for (const p of this.bright) {
        // Rows of the same day are next to each other, so none is hidden by another one
        const { slot, amount } = p.mark, part = (used[slot]++ + 0.5) / inSlot[slot] - 0.5;
        p.toX = middle(slot) + part * this.slotWidth * 0.8;
        p.toY = from + high * (highest - amount!) / whole;
        p.size = size;
      }
      this.zeroAt = from + high * highest / whole;
    }
    this.write();
  }

  /** The text of the chart. Whatever has no room is left out, the selected one last. */
  private write(): void {
    const { chart, selected } = this, taken: Box[] = [];
    this.labels = [];
    if (!chart) return;
    const add = (text: string, x: number, y: number, bold: boolean, color: string) => {
      if (!text) return;
      this.setFont(bold);
      const w = this.pen.measureText(text).width, at = Math.max(w / 2 + 4, Math.min(this.width - w / 2 - 4, x));
      if (taken.some(b => Math.abs(b.x - at) < (b.w + w) / 2 + 5 && Math.abs(b.y - y) < 15)) return;
      taken.push({ x: at, y, w });
      this.labels.push({ text, x: at, y, bold, color });
    };
    if (this.zeroAt !== null && chart.marks.some(m => m.amount! < 0)) add(chart.zero, 0, this.zeroAt - 10, false, SOFT);

    const { slots, kind, dates } = chart, first = selected?.slot ?? -1, named = dates ? this.evenly(slots.map(s => s.label), first) : null;
    const order = slots.map((_, i) => i).sort((a, b) => Number(b === first) - Number(a === first));
    for (const i of order) {
      const x = this.left + (i + 0.5) * this.slotWidth, on = i === first, count = kind === 'blocks';
      if (count) add(slots[i].count, x, this.base + 14, true, LIGHT);
      if (named && !named.has(i)) continue;
      const label = dates ? slots[i].label : this.cut(slots[i].label, this.slotWidth * this.lanes - 6);
      add(label, x, this.base + (count ? 32 : 16) + 16 * (this.lanes === 2 ? i % 2 : 0), on, on ? LIGHT : SOFT);
    }
    if (chart.stacked) return;
    const byAmount = [...this.bright].sort((a, b) => Number(b.mark === selected) - Number(a.mark === selected) || Math.abs(b.mark.amount!) - Math.abs(a.mark.amount!));
    for (const p of byAmount) add(p.mark.value, p.toX, p.toY + (p.mark.amount! < 0 ? 1 : -1) * (p.size + 11), p.mark === selected, LIGHT);
  }

  /** The places whose date is written: every one, every second one and so on, counted from the selected one. */
  private evenly(labels: string[], selected: number): Set<number> {
    this.setFont(true);   // the selected one is the widest
    const widths = labels.map(l => this.pen.measureText(l).width), middle = (i: number) => this.left + (i + 0.5) * this.slotWidth;
    /** How far a date has to move to stay in the picture. */
    const moved = (i: number) => Math.max(0, widths[i] / 2 + 4 - Math.min(middle(i), this.width - middle(i)));
    const every = Math.max(1, Math.ceil((Math.max(...widths) + 6 + (selected < 0 ? 0 : moved(selected))) / this.slotWidth));
    const from = selected < 0 ? Math.max(0, labels.findIndex((_, i) => !moved(i))) : selected;
    return new Set(labels.flatMap((_, i) => (i - from) % every === 0 && (i === from || !moved(i)) ? [i] : []));
  }

  private setFont(bold: boolean): void { this.pen.font = `${bold ? 700 : 500} 13px ${this.font}`; }

  /** The text, shorter when it is too wide. With room for less than 3 letters it stays, and is written only where nothing else is. */
  private cut(text: string, room: number): string {
    this.setFont(false);
    const wide = (t: string) => this.pen.measureText(t).width > room;
    if (!wide(text)) return text;
    for (let n = Math.min(text.length - 1, 40); n >= 3; n--) if (!wide(`${text.slice(0, n)}…`)) return `${text.slice(0, n).trimEnd()}…`;
    return text.length > 12 ? `${text.slice(0, 11).trimEnd()}…` : text;
  }

  // ---------- movement ----------

  /** Moves everything on by some seconds. False when nothing will change any more, apart from the drift. */
  step(seconds: number, { still, calm }: LightStep): boolean {
    const atOnce = still || this.snap, results = this.bright.length > 0;
    this.snap = false;
    this.age += seconds;
    let moving = this.thinking && !still;
    const parts = Math.max(1, Math.ceil(seconds * 60)), dt = seconds / parts;
    for (let n = 0; n < parts; n++) {
      if (!still && (this.thinking || !calm)) this.spin += dt * (this.thinking ? 2.6 : 0.12);
      this.dim.forEach((p, i) => { if (this.move(p, ...this.drift(p, i, still), dt, atOnce, results)) moving = true; });
      const landed = atOnce || this.age >= FLIGHT;
      for (const p of this.bright) if (this.move(p, p.toX, p.toY, p.size, 1, dt, landed, true)) moving = true;
    }
    this.shown = atOnce ? 1 : Math.min(1, this.shown + seconds * 1.6);
    return moving || (!!this.chart && this.shown < 1);
  }

  /** Where a point of the background wants to be, how large and how visible. */
  private drift(p: { angle: number; away: number; speed: number }, i: number, still: boolean): [number, number, number, number] {
    const { width, height, thinking } = this, x = width / 2, y = height * 0.55;
    if (this.bright.length) {
      const a = p.angle + this.spin;
      return [x + Math.cos(a) * width * 0.52 * p.away, y + Math.sin(a) * height * 0.4 * p.away, 1.4, 0.22];
    }
    const a = p.angle + this.spin * p.speed, near = thinking ? 0.45 : 1, wave = still ? 0 : Math.sin(this.spin * 3 + i) * 8;
    return [x + Math.cos(a) * width * 0.46 * p.away * near, y + Math.sin(a) * height * 0.34 * p.away * near + wave, thinking ? 3 : 2.4, thinking ? 0.95 : 0.6];
  }

  /** Pulls a point to its place like a spring. True while it is on its way. */
  private move(p: Dot, x: number, y: number, r: number, o: number, dt: number, atOnce: boolean, quick: boolean): boolean {
    if (atOnce) { p.x = x; p.y = y; p.r = r; p.o = o; p.vx = p.vy = 0; return false; }
    const pull = quick ? 46 : 28, brake = quick ? 10.5 : 8, ease = Math.min(1, dt * 6);
    p.vx += ((x - p.x) * pull - p.vx * brake) * dt;
    p.vy += ((y - p.y) * pull - p.vy * brake) * dt;
    p.x += p.vx * dt;
    p.y += p.vy * dt;
    p.r += (r - p.r) * ease;
    p.o += (o - p.o) * ease;
    return Math.abs(x - p.x) + Math.abs(y - p.y) > 0.3 || Math.hypot(p.vx, p.vy) > 2 || Math.abs(o - p.o) > 0.02;
  }

  // ---------- drawing ----------

  draw(scale: number): void {
    const { pen, selected } = this;
    pen.setTransform(scale, 0, 0, scale, 0, 0);
    pen.globalAlpha = 1;
    pen.clearRect(0, 0, this.width, this.height);
    pen.textAlign = 'center';
    pen.textBaseline = 'middle';
    this.dim.forEach((p, i) => this.dot(p, this.thinking && i % 3 === 0 ? HOT : DIM, 1));

    const zero = this.zeroAt ?? (this.bright.length ? this.base : null);
    if (zero !== null) {
      pen.globalAlpha = this.shown;
      pen.strokeStyle = LINE;
      pen.lineWidth = 1.5;
      pen.beginPath();
      pen.moveTo(this.left - 12, zero);
      pen.lineTo(this.width - this.left + 12, zero);
      pen.stroke();
    }
    const glow = !this.chart?.stacked;
    for (const p of this.bright) {
      const part = selected && p.mark !== selected ? 0.35 : 1;
      if (glow) { pen.globalAlpha = 0.18 * p.o * part; pen.fillStyle = p.color; pen.beginPath(); pen.arc(p.x, p.y, p.r * 2.3, 0, FULL); pen.fill(); }
      this.dot(p, p.color, part);
    }
    this.ring();
    pen.lineJoin = 'round';
    for (const label of this.labels) {
      pen.globalAlpha = this.shown;
      this.setFont(label.bold);
      // A dark edge, so it can be read on top of points
      pen.strokeStyle = DARK;
      pen.lineWidth = 4;
      pen.strokeText(label.text, label.x, label.y);
      pen.fillStyle = label.color;
      pen.fillText(label.text, label.x, label.y);
    }
    pen.globalAlpha = 1;
  }

  /** A point, with a tail when it is fast. */
  private dot(p: Dot, color: string, part: number): void {
    const { pen } = this;
    pen.globalAlpha = Math.min(1, p.o) * part;
    if (Math.hypot(p.vx, p.vy) > 90) {
      pen.strokeStyle = color;
      pen.lineWidth = p.r;
      pen.beginPath();
      pen.moveTo(p.x, p.y);
      pen.lineTo(p.x - p.vx * 0.05, p.y - p.vy * 0.05);
      pen.stroke();
    }
    pen.fillStyle = color;
    pen.beginPath();
    pen.arc(p.x, p.y, p.r, 0, FULL);
    pen.fill();
  }

  /** Around the selected point, or around the whole block of a group. */
  private ring(): void {
    const { pen } = this, own = this.bright.filter(p => p.mark === this.selected);
    if (!own.length) return;
    pen.globalAlpha = 1;
    pen.strokeStyle = LIGHT;
    pen.lineWidth = 2;
    pen.beginPath();
    if (own.length === 1) pen.arc(own[0].x, own[0].y, own[0].r + 6, 0, FULL);
    else {
      const xs = own.map(p => p.x), ys = own.map(p => p.y), edge = own[0].r + 4, x = Math.min(...xs) - edge, y = Math.min(...ys) - edge;
      pen.roundRect(x, y, Math.max(...xs) + edge - x, Math.max(...ys) + edge - y, 6);
    }
    pen.stroke();
  }

  // ---------- the pointer ----------

  /** The row or group of the nearest point within reach. The background is never meant. */
  markAt(x: number, y: number): Mark | null {
    let nearest: Mark | null = null, best = REACH;
    for (const p of this.bright) {
      const away = Math.hypot(p.x - x, p.y - y);
      if (away < best) { best = away; nearest = p.mark; }
    }
    return nearest;
  }
}
