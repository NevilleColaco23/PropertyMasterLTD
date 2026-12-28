import { MAX_CARDS } from './key-cards.logic';

/** Cards in the ring. A slow device gets half of them. */
export const RING_CARDS = 2 * MAX_CARDS;
/** The distance of the eye, in pixels. The stylesheet gets it from here. */
const EYE = 1100;
const FULL = 2 * Math.PI;
/** Seconds between two cards that come forward. */
const EACH = 0.04;

export interface DeckStep {
  /** Everything is at its place at once, and nothing turns. */
  still: boolean;
  /** The ring stands; what has begun goes to its end. */
  calm: boolean;
}
interface Place { x: number; y: number; z: number; /** degrees; 180 shows the front */ turn: number; o: number; }
interface Card extends Place { element: HTMLElement; sides: HTMLElement[]; }

/** Where every card is and goes. It moves the elements itself, so the page has nothing to check. */
export class CardDeck {
  readonly cards: Card[];
  /** The card in front; between two cards while the user swipes. */
  front = 0;
  /** The selected row has no card, so none is in front. */
  back = false;
  /** 0 to 1: how far the pointer is to the left or right of the middle. */
  tilt = 0;
  /** The foil shimmers. */
  shimmer = true;

  private count = 0;
  private thinking = false;
  private spin = 0;
  private shine = 0;
  private age = 9;
  private snap = true;
  private width = 1;
  private cardWidth = 1;
  private cardHeight = 1;
  private middle = 0;
  private ring = RING_CARDS;

  constructor(private scene: HTMLElement) {
    scene.style.perspective = `${EYE}px`;
    this.cards = Array.from(scene.querySelectorAll<HTMLElement>('.card'), (element, i) =>
      ({ element, sides: Array.from(element.children) as HTMLElement[], x: 0, y: 0, z: -300, turn: i / RING_CARDS * 360, o: 1 }));
  }

  /** @param top The text above the cards ends here. @param bottom The text below them begins here. */
  resize(width: number, top: number, bottom: number): void {
    this.width = width;
    this.middle = (top + bottom) / 2;
    // The card in front is nearer, so it is a little larger than its size
    this.cardHeight = Math.max(150, Math.min(286, (bottom - top - 16) / 1.1));
    this.cardWidth = Math.round(this.cardHeight * 0.69);
    this.scene.style.perspectiveOrigin = `50% ${this.middle}px`;
    this.scene.style.setProperty('--middle', `${this.middle}px`);
    this.scene.style.setProperty('--width', `${this.cardWidth}px`);
    this.scene.style.setProperty('--height', `${this.cardHeight}px`);
    this.snap = true;
  }

  rest(): void { this.count = 0; this.thinking = this.back = false; }
  think(): void { this.rest(); this.thinking = true; }

  /** The first cards come forward one after another and turn round, or are there at once. */
  show(count: number, sequence: boolean): void {
    this.rest();
    this.count = count;
    this.front = 0;
    this.age = sequence ? 0 : 9;
    if (!sequence) this.snap = true;
  }

  /** Fewer cards for a slow device. The ones with a result all stay. */
  fewer(): void {
    this.ring = MAX_CARDS;
    this.cards.forEach((c, i) => c.element.hidden = i >= MAX_CARDS);
  }

  /** Moves everything on by some seconds. False when nothing will change any more, apart from the ring. */
  step(seconds: number, { still, calm }: DeckStep): boolean {
    const atOnce = still || this.snap;
    this.snap = false;
    this.age += seconds;
    if (!still && !calm) {
      this.spin = (this.spin + seconds * (this.thinking ? 4.2 : this.count ? 0.1 : 0.28)) % FULL;
      if (this.shimmer) this.shine = (this.shine + seconds * 16) % 260;
    }
    const part = atOnce ? 1 : 1 - Math.exp(-seconds * (this.thinking ? 14 : 8));
    let moving = this.thinking && !still;
    this.cards.slice(0, this.ring).forEach((card, i) => {
      const to = this.place(i);
      // The short way round
      to.turn += 360 * Math.round((card.turn - to.turn) / 360);
      const far = Math.abs(to.x - card.x) + Math.abs(to.y - card.y) + Math.abs(to.z - card.z) + Math.abs(to.turn - card.turn) + Math.abs(to.o - card.o) * 100;
      const share = far < 0.5 ? 1 : part;
      if (share < 1) moving = true;
      for (const key of ['x', 'y', 'z', 'turn', 'o'] as const) card[key] += (to[key] - card[key]) * share;
    });
    return moving || (this.count > 0 && this.age < this.count * EACH);
  }

  draw(): void {
    this.scene.classList.toggle('stepped-back', this.back);
    for (const card of this.cards.slice(0, this.ring)) {
      card.element.style.transform = `translate3d(${card.x.toFixed(1)}px, ${card.y.toFixed(1)}px, ${card.z.toFixed(1)}px) rotateY(${card.turn.toFixed(2)}deg)`;
      const foil = `${(this.shimmer ? card.turn * 1.4 + this.tilt * 30 + this.shine : 0).toFixed(1)}% 0`, seen = card.o.toFixed(2);
      for (const side of card.sides) { side.style.opacity = seen; side.style.backgroundPosition = foil; }
    }
  }

  private place(i: number): Place {
    const angle = i / this.ring * FULL + this.spin, round = Math.min(this.width * 0.62, 400);
    const ring: Place = {
      x: Math.sin(angle) * round, y: this.thinking ? Math.sin(angle * 3) * 34 : Math.sin(this.spin * 2 + i) * 7, z: Math.cos(angle) * round - round - 90, turn: angle * 180 / Math.PI, o: 1
    };
    if (!this.count) return ring;
    if (i >= this.count) return { ...ring, x: ring.x * 1.5, y: ring.y - 30, z: ring.z - 700, o: 0.22 };
    if (this.age < i * EACH) return ring;

    const away = i - this.front, side = Math.sign(away), near = Math.min(1, Math.abs(away)), gap = Math.min(this.width * 0.3, this.cardWidth * 0.87);
    return {
      x: away * gap * 0.62 + side * near * gap * 0.45, y: -8 * (1 - near), z: 90 - near * 150 - Math.abs(away) * 40 - (this.back ? 260 : 0),
      turn: 180 - side * near * 42 + this.tilt * 8 * (1 - near), o: Math.abs(away) > 5 ? 0 : 1
    };
  }

  /** The card with a row at a point of the picture, the nearest one to the eye; -1 when there is none. */
  cardAt(x: number, y: number): number {
    let found = -1;
    this.cards.slice(0, this.count).forEach((card, i) => {
      const size = EYE / (EYE - card.z), half = this.cardWidth / 2 * size * Math.abs(Math.cos(card.turn * Math.PI / 180));
      const hit = card.o > 0.3 && Math.abs(x - this.width / 2 - card.x * size) <= half && Math.abs(y - this.middle - card.y * size) <= this.cardHeight / 2 * size;
      if (hit && (found < 0 || card.z > this.cards[found].z)) found = i;
    });
    return found;
  }
}
