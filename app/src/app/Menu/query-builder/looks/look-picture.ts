import { ChangeDetectorRef, Directive, OnDestroy, inject, output } from '@angular/core';
import { QueryColumn, QueryRow } from '../query-builder.service';
import { Motion } from './motion';

/** At most this many rows are animated, one after another. The others are there at once. */
export const ANIMATED_ROWS = 12;
/** Row number i appears at i * step + delay. Together with its time, the last one is done within a second. */
export const ROW_TIMES = { step: 40, delay: 200, time: 250 };

export type PictureState = 'idle' | 'thinking' | 'result' | 'notUnderstood';

/** The rows on screen. A new object means other rows. */
export interface PicturePage { columns: QueryColumn[]; rows: QueryRow[]; }

/** Groups of one field, as the chart gets them. */
export interface PictureGroups { rows: QueryRow[]; group: QueryColumn; totals: QueryColumn[]; split: QueryColumn | null; currencyKey: string | null; }

/** A grouped result as it is: any number of group fields, and what each total is. */
export interface PictureGrouping {
  rows: QueryRow[];
  by: QueryColumn[];
  totals: { column: QueryColumn; kind: string }[];
  /** Amounts with another value in this column cannot be compared. It can be one of the group fields. */
  split: QueryColumn | null;
  /** There are more groups than these. */
  hasMore: boolean;
  /** The groups are not parts of a whole: the user asked for only the first ones, or a row counts in more than one group. */
  noShares?: boolean;
}

/** Everything a picture gets from the page. */
export interface PictureInput {
  state: PictureState;
  /** How a new result comes in: the full sequence after a question or a saved query, otherwise a short fade. */
  play: 'sequence' | 'fade';
  page: PicturePage | null;
  /** Everything that was found, not only this page. */
  total: number;
  /** What the total counts: "bookings". */
  noun: string;
  /** What a count in a group counts: "bookings", also when the noun is "groups". */
  counted: string;
  /** The result is grouped. groups is null when its groups cannot be drawn as one row of bars. */
  grouped: boolean;
  groups: PictureGroups | null;
  grouping: PictureGrouping | null;
  /** The hotels of the result, or the selected ones before there is a result. */
  hotels: { id: number; name: string }[];
  canSeeRooms: boolean;
  /** The column with the room's code. It is not always among the columns of the page. */
  roomColumn: string;
  /** The column with the currency of a row's amounts; null when they have none. It is not always among the columns of the page. */
  currencyKey: string | null;
  /** The column with the check-in of a booking. It is not always among the columns of the page. */
  dayColumn: string;
  /** Positions of the selected rows on the page. */
  selected: number[];
  /** The table row at a position, to let something travel to it. */
  rowAt: (index: number) => HTMLElement | null;
}

/**
 * What every look's picture is: it gets the page's state through show() and reports back through its outputs. It never runs
 * a query and never changes the result. It is an extra, so everything it shows is also in the table.
 *
 * The page's change detection does not reach a picture: it calls render() itself when its template has something new.
 * show() runs outside Angular's zone, so an animation loop started there costs the page nothing. Use motion for animations;
 * it stops with the picture. A picture with a canvas or WebGL frees it in ngOnDestroy and calls super.ngOnDestroy().
 */
@Directive()
export abstract class LookPicture implements OnDestroy {
  /** The user picked something that belongs to these rows. */
  readonly rowsSelected = output<number[]>();
  /** Why this picture cannot show the current result, as a sentence for the user; null when it can. */
  readonly cannotShow = output<string | null>();
  /** It broke, or this device cannot draw it: with a sentence for the user when there is something to say. The page goes on without it. */
  readonly failed = output<string | null>();

  private view = inject(ChangeDetectorRef);
  protected readonly motion = new Motion(() => this.failed.emit(null));

  abstract show(input: PictureInput): void;

  protected render(): void { this.view.detectChanges(); }

  /** For code that runs later, where the page cannot catch the error. */
  protected guard(work: () => void): void {
    try { work(); } catch { this.failed.emit(null); }
  }

  ngOnDestroy(): void { this.motion.destroy(); }
}
