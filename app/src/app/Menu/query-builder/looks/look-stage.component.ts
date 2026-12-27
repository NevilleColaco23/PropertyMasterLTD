import { Component, ComponentRef, ElementRef, EnvironmentInjector, Injector, NgZone, OnDestroy, afterRenderEffect, createComponent, inject, input, output, untracked } from '@angular/core';
import { ANIMATED_ROWS, LookPicture, PictureInput, PicturePage, ROW_TIMES } from './look-picture';
import { Look } from './looks';
import { Motion } from './motion';

/**
 * Holds the picture of the current look and brings the table's new rows in. The picture is not part of the page's change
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
  /** Why there is no picture now, or null. */
  readonly note = output<string | null>();

  private host = inject<ElementRef<HTMLElement>>(ElementRef).nativeElement;
  private environment = inject(EnvironmentInjector);
  private injector = inject(Injector);
  private zone = inject(NgZone);

  private shownLook: Look | null = null;
  private picture: ComponentRef<LookPicture> | null = null;
  /** Counts the looks, so a picture that loads late cannot appear in another look. */
  private turn = 0;
  private last: PictureInput | null = null;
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
      this.load(look);
    }
    if (now.state !== 'result') this.rows.stop();
    if (this.picture) this.pass(now);

    const fresh = now.state === 'result' && now.page !== this.page;
    if (now.state === 'result') this.page = now.page;
    if (fresh && this.picture && !this.host.hidden) this.bringIn(now);
  }

  private async load(look: Look): Promise<void> {
    const turn = ++this.turn;
    this.remove();
    this.host.style.height = look.height ?? '';
    this.say(null);
    if (!look.picture) return;
    try {
      const type = await look.picture();
      if (turn !== this.turn) return;
      const element = document.createElement('div');
      if (look.height) element.style.height = '100%';
      this.host.append(element);
      this.picture = createComponent(type, { environmentInjector: this.environment, elementInjector: this.injector, hostElement: element });
      const { instance } = this.picture;
      instance.rowsSelected.subscribe(rows => this.rowsSelected.emit(rows));
      instance.cannotShow.subscribe(reason => this.say(reason));
      instance.failed.subscribe(() => this.fail());
      // Whatever is on screen already is only shown, not played again
      if (this.last) this.zone.runOutsideAngular(() => this.pass({ ...this.last!, play: 'fade' }));
    } catch {
      if (turn === this.turn) this.fail();
    }
  }

  private pass(now: PictureInput): void {
    try { this.picture!.instance.show(now); } catch { this.fail(); }
  }

  private fail(): void {
    this.remove();
    this.say(`${this.shownLook!.name} could not be loaded, so there is only the table.`);
  }

  private say(reason: string | null): void {
    this.host.hidden = !!reason;
    this.note.emit(reason);
  }

  private remove(): void {
    const picture = this.picture;
    this.picture = null;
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
    this.turn++;
    this.remove();
    this.rows.destroy();
  }
}
