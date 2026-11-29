import { ChangeDetectorRef, Component, Input, OnChanges, inject } from '@angular/core';
import { CommonModule, DatePipe } from '@angular/common';
import { MatExpansionModule } from '@angular/material/expansion';
import { MatIconModule } from '@angular/material/icon';
import { MatButtonModule } from '@angular/material/button';
import { BookingsService } from '../services/bookings.service';

/** One line of the booking's log, split into parts for display. */
export interface HistoryEntry {
  time: Date | null;
  action: string;
  /** Who did it, as written in the log (e.g. "neville@example.com (user 1)"), or empty */
  user: string;
  detail: string;
  /** The detail split into its parts, e.g. one "Price: 500 → 750" per item, to show one per line */
  items: string[];
  raw: string;
}

/**
 * Splits a log line such as
 * "2026-11-29 22:19:33 UTC | Check-in undone | by neville@example.com (user 1) | details kept".
 * Lines that don't look like that are shown as they are.
 */
export function parseLogLine(raw: string): HistoryEntry {
  const m = /^(\d{4}-\d{2}-\d{2}) (\d{2}:\d{2}:\d{2}) UTC \| (.*)$/.exec(raw);
  if (!m) return { time: null, action: raw, user: '', detail: '', items: [], raw };

  const parts = m[3].split(' | ');
  const userIdx = parts.findIndex((p, i) => i > 0 && p.startsWith('by '));
  const user = userIdx > 0 ? parts[userIdx].slice(3) : '';
  const detailParts = parts.filter((_, i) => i > 0 && i !== userIdx);
  const detail = detailParts.join(' · ');
  const items = detailParts.flatMap(p => p.split('; ')).map(i => i.trim()).filter(i => i.length > 0);
  return { time: new Date(`${m[1]}T${m[2]}Z`), action: parts[0], user, detail, items, raw };
}

/**
 * The booking's history (its log), oldest first, in a panel that is collapsed until opened.
 *
 * Give it the booking's `log` when you already have it (the check-in / check-out dialogs do), or just the
 * `bookingId` and it loads the log the first time the panel is opened (the planner's booking dialog).
 */
@Component({
  selector: 'app-booking-history',
  standalone: true,
  imports: [CommonModule, DatePipe, MatExpansionModule, MatIconModule, MatButtonModule],
  template: `
    <mat-expansion-panel class="history" [expanded]="false" (opened)="load()">
      <mat-expansion-panel-header>
        <mat-panel-title><mat-icon>history</mat-icon> History</mat-panel-title>
        @if (state === 'loaded') {
          <mat-panel-description>{{ entries.length }} {{ entries.length === 1 ? 'entry' : 'entries' }}</mat-panel-description>
        }
      </mat-expansion-panel-header>

      @if (state === 'loading') { <p class="note">Loading history...</p> }
      @if (state === 'error') {
        <p class="note error">
          Couldn't load the history.
          <button mat-button type="button" (click)="load(true)">Try again</button>
        </p>
      }
      @if (state === 'loaded' && !entries.length) {
        <p class="note">No history recorded for this booking yet. Actions from now on will appear here.</p>
      }

      @if (entries.length) {
        <ol class="timeline">
          @for (e of entries; track $index) {
            <li>
              <span class="dot"></span>
              <div class="entry">
                <div class="entry-head">
                  <span class="entry-action">{{ e.action }}</span>
                  @if (e.time) { <span class="entry-time">{{ e.time | date:'d MMM y, HH:mm' }}</span> }
                </div>
                @if (e.user) { <div class="entry-meta">by {{ e.user }}</div> }
                @for (item of e.items; track $index) {
                  <div class="entry-item">{{ item }}</div>
                }
              </div>
            </li>
          }
        </ol>
      }
    </mat-expansion-panel>
  `,
  styles: [`
    :host { display: block; }
    mat-expansion-panel.history {
      box-shadow: none;
      border: 1px solid #e2e8f0;
      border-radius: 10px;
    }
    mat-panel-title { gap: 6px; font-size: 13px; font-weight: 700; letter-spacing: .4px; text-transform: uppercase; color: #475569; }
    mat-panel-title mat-icon { font-size: 18px; width: 18px; height: 18px; color: #64748b; }
    .note { margin: 0; font-size: 13px; color: #64748b; }
    .note.error { color: #b42318; }

    .timeline { list-style: none; margin: 0; padding: 0 0 0 4px; }
    .timeline li { position: relative; display: flex; gap: 12px; padding: 0 0 14px 0; }
    .timeline li:last-child { padding-bottom: 0; }
    .timeline li::before { content: ''; position: absolute; left: 4px; top: 12px; bottom: -2px; width: 2px; background: #e2e8f0; }
    .timeline li:last-child::before { display: none; }
    .timeline .dot { position: relative; z-index: 1; flex: 0 0 10px; width: 10px; height: 10px; margin-top: 5px; border-radius: 50%; background: #3b82f6; }
    .entry { min-width: 0; }
    .entry-head { display: flex; flex-wrap: wrap; align-items: baseline; gap: 4px 10px; }
    .entry-action { font-size: 14px; font-weight: 600; color: #0f172a; }
    .entry-time { font-size: 12px; color: #94a3b8; }
    .entry-meta { font-size: 12.5px; color: #64748b; overflow-wrap: anywhere; }
    .entry-item { font-size: 13px; color: #334155; overflow-wrap: anywhere; }
  `]
})
export class BookingHistoryComponent implements OnChanges {
  /** Needed when `log` isn't given: the history is then loaded when the panel is first opened. */
  @Input() bookingId = '';

  /** The booking's log when the caller already has it (no request is made). */
  @Input() log?: string[] | null;

  entries: HistoryEntry[] = [];
  state: 'idle' | 'loading' | 'loaded' | 'error' = 'idle';

  private bookings = inject(BookingsService);
  private cdr = inject(ChangeDetectorRef);
  private requested = false;

  ngOnChanges(): void {
    // A log handed in by the parent: show it straight away (ngOnChanges runs before this view is checked)
    if (this.log) {
      this.entries = this.log.map(parseLogLine);   // stored oldest first, shown oldest first
      this.state = 'loaded';
      this.requested = true;
    }
  }

  /**
   * Called when the panel is opened. The panel emits `opened` while Angular is still rendering, so the state is
   * changed a moment later, never in that same pass (that is what produced ExpressionChangedAfterItHasBeenChecked).
   */
  load(retry = false): void {
    if (this.requested && !retry) return;
    if (!this.bookingId) return;
    this.requested = true;

    this.afterRender(() => {
      this.state = 'loading';
      this.bookings.getBookingDetails(this.bookingId).subscribe({
        next: b => this.afterRender(() => {
          this.entries = (b.log ?? []).map(parseLogLine);
          this.state = 'loaded';
        }),
        error: () => this.afterRender(() => { this.state = 'error'; })
      });
    });
  }

  private afterRender(apply: () => void): void {
    Promise.resolve().then(() => {
      apply();
      this.cdr.markForCheck();
    });
  }
}
