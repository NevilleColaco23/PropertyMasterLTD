import { Component, EventEmitter, Input, OnChanges, OnDestroy, Output, SimpleChanges, inject } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { MatIconModule } from '@angular/material/icon';
import { MatTooltipModule } from '@angular/material/tooltip';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { Subject, Subscription, forkJoin, of } from 'rxjs';
import { catchError, debounceTime, switchMap } from 'rxjs/operators';
import { RoomSummary } from '../../../services/rooms.service';
import { DashboardService, RoomBlock } from '../../../services/dashboard.service';
import { BookingWithGuestData, RoomData } from '../../../models/dashboard.models';
import { getCurrentUserId } from '../../../core/auth/current-user';

export type RoomTileState = 'available' | 'booked' | 'blocked' | 'unavailable';

export interface RoomTile {
  room: RoomSummary;
  state: RoomTileState;
  label: string;
  tooltip: string;
}

interface RoomGroup {
  name: string;
  tiles: RoomTile[];
}

/** Room status values (from the room record) that mean the room can't be sold, whatever the bookings say. */
const OUT_OF_SERVICE = ['maintenance', 'outoforder', 'outofservice', 'blocked', 'inactive'];

/**
 * A clickable room chart for the booking form. Every room of the property is a button, coloured by whether it is
 * free for the stay dates (or for today when no dates are picked yet). Hovering a room shows its status.
 */
@Component({
  selector: 'app-room-chart',
  standalone: true,
  imports: [CommonModule, FormsModule, MatIconModule, MatTooltipModule, MatProgressSpinnerModule],
  templateUrl: './room-chart.component.html',
  styleUrls: ['./room-chart.component.css']
})
export class RoomChartComponent implements OnChanges, OnDestroy {
  private dashboardService = inject(DashboardService);

  @Input() rooms: RoomSummary[] = [];
  @Input() propertyId: number | null = null;
  @Input() checkIn: Date | string | null = null;
  @Input() checkOut: Date | string | null = null;
  @Input() selectedCode: string | null = null;
  @Input() invalid = false;

  @Output() roomSelected = new EventEmitter<RoomSummary>();
  /** Room codes that can't be booked for the current dates, emitted after every reload. */
  @Output() unavailableRooms = new EventEmitter<Set<string>>();

  groups: RoomGroup[] = [];
  filter = '';
  loading = false;
  counts = { available: 0, booked: 0, blocked: 0, unavailable: 0 };

  private details = new Map<string, RoomData>();
  private bookings: BookingWithGuestData[] = [];
  private blocks: RoomBlock[] = [];
  private detailsLoadedFor: number | null = null;

  private reload$ = new Subject<void>();
  private sub: Subscription;

  constructor() {
    this.sub = this.reload$.pipe(
      debounceTime(200),
      switchMap(() => {
        const pid = this.propertyId;
        if (!pid) return of(null);
        const { start, end } = this.range;
        this.loading = true;
        const userId = getCurrentUserId();
        const needDetails = this.detailsLoadedFor !== pid;
        return forkJoin({
          details: needDetails
            ? this.dashboardService.getRoomsByProperty(userId, [pid], false).pipe(catchError(() => of(null)))
            : of(null),
          bookings: this.dashboardService.getBookingsWithGuests(userId, start, end, [pid]).pipe(catchError(() => of([]))),
          blocks: this.dashboardService.getRoomBlocks(start, end, [pid]).pipe(catchError(() => of([])))
        });
      })
    ).subscribe(res => {
      this.loading = false;
      if (!res) return;
      if (res.details) {
        this.details = new Map(res.details.map(d => [d.roomNumber, d]));
        this.detailsLoadedFor = this.propertyId;
      }
      this.bookings = res.bookings || [];
      this.blocks = res.blocks || [];
      this.build(true);
    });
  }

  ngOnChanges(changes: SimpleChanges): void {
    if (changes['propertyId'] || changes['checkIn'] || changes['checkOut']) {
      this.reload$.next();
    }
    if (changes['rooms'] || changes['selectedCode']) {
      this.build();
    }
  }

  ngOnDestroy(): void {
    this.sub.unsubscribe();
  }

  get hasDates(): boolean {
    const { start, end } = this.range;
    return !!this.checkIn && !!this.checkOut && end > start;
  }

  /** The nights being checked: the stay, or tonight when the dates aren't picked yet. */
  private get range(): { start: Date; end: Date } {
    const s = this.checkIn ? this.dayOf(this.checkIn) : this.dayOf(new Date());
    const e = this.checkOut ? this.dayOf(this.checkOut) : new Date(s.getFullYear(), s.getMonth(), s.getDate() + 1);
    return { start: s, end: e > s ? e : new Date(s.getFullYear(), s.getMonth(), s.getDate() + 1) };
  }

  private dayOf(d: Date | string): Date {
    const x = new Date(d);
    return new Date(x.getFullYear(), x.getMonth(), x.getDate());
  }

  select(tile: RoomTile): void {
    if (tile.state !== 'available') return;
    this.roomSelected.emit(tile.room);
  }

  onFilter(): void {
    this.build();
  }

  trackTile = (_: number, t: RoomTile) => t.room.roomCode;

  /** Rebuild the tiles. `emit` reports the unavailable rooms: only after fresh data, never during change detection. */
  private build(emit = false): void {
    const { start, end } = this.range;
    const fmt = (d: Date) => d.toLocaleDateString(undefined, { day: 'numeric', month: 'short' });
    const unavailable = new Set<string>();
    const counts = { available: 0, booked: 0, blocked: 0, unavailable: 0 };

    const tiles: RoomTile[] = this.rooms.map(room => {
      const code = room.roomCode;
      const detail = this.details.get(code);
      const roomStatus = (detail?.status || '').trim();
      const statusKey = roomStatus.toLowerCase().replace(/[\s_-]/g, '');

      // Overlap test on whole days: a stay that ends on our check-in day doesn't clash
      const booking = this.bookings.find(b => b.roomNumber === code
        && this.dayOf(b.checkInDate) < end && this.dayOf(b.checkOutDate) > start);
      const block = this.blocks.find(b => b.roomNumber === code
        && this.dayOf(b.startDate) < end && this.dayOf(b.endDate) > start);

      let state: RoomTileState = 'available';
      const lines: string[] = [];
      const meta = [room.roomName, room.roomType, room.capacity ? `sleeps ${room.capacity}` : null]
        .filter(Boolean).join(' · ');
      lines.push(`Room ${code}${meta ? ' — ' + meta : ''}`);
      if (room.pricePerNight) lines.push(`Rate: ${room.pricePerNight.toLocaleString()} / night`);

      if (block) {
        state = 'blocked';
        lines.push(`Status: Blocked for maintenance (${fmt(this.dayOf(block.startDate))} → ${fmt(this.dayOf(block.endDate))})`);
        if (block.reason) lines.push(`Reason: ${block.reason}`);
      } else if (booking) {
        state = 'booked';
        const guest = `${booking.guestFirstName || ''} ${booking.guestLastName || ''}`.trim() || 'a guest';
        const what = /check(ed)?\s*-?in/i.test(booking.status || '') ? 'Occupied' : 'Booked';
        lines.push(`Status: ${what} by ${guest} (${fmt(this.dayOf(booking.checkInDate))} → ${fmt(this.dayOf(booking.checkOutDate))})`);
      } else if (OUT_OF_SERVICE.includes(statusKey) || detail?.isActive === false) {
        state = 'unavailable';
        lines.push(`Status: ${roomStatus || 'Inactive'}`);
      } else {
        lines.push(`Status: Available ${this.hasDates ? 'for these dates' : 'tonight'}`);
        if (roomStatus && statusKey !== 'available') lines.push(`Room status: ${roomStatus}`);
      }
      if (state !== 'available') unavailable.add(code);
      counts[state]++;

      return {
        room,
        state,
        label: state === 'available' ? 'Free' : state === 'booked' ? 'Booked' : state === 'blocked' ? 'Blocked' : 'Out',
        tooltip: lines.join('\n')
      };
    });

    this.counts = counts;

    // Group by floor when the rooms have one, otherwise by room type
    const term = this.filter.trim().toLowerCase();
    const visible = term
      ? tiles.filter(t => `${t.room.roomCode} ${t.room.roomName} ${t.room.roomType ?? ''}`.toLowerCase().includes(term))
      : tiles;
    const byFloor = visible.some(t => this.details.get(t.room.roomCode)?.floor != null);
    const map = new Map<string, RoomTile[]>();
    for (const t of visible) {
      const floor = this.details.get(t.room.roomCode)?.floor;
      const key = byFloor
        ? (floor != null ? `Floor ${floor}` : 'Other')
        : (t.room.roomType || 'Rooms');
      if (!map.has(key)) map.set(key, []);
      map.get(key)!.push(t);
    }
    const sortCode = (a: RoomTile, b: RoomTile) =>
      a.room.roomCode.localeCompare(b.room.roomCode, undefined, { numeric: true });
    this.groups = [...map.entries()]
      .map(([name, list]) => ({ name, tiles: list.sort(sortCode) }))
      .sort((a, b) => a.name.localeCompare(b.name, undefined, { numeric: true }));

    if (emit) this.unavailableRooms.emit(unavailable);
  }
}
