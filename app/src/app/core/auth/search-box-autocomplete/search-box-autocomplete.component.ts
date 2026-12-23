import { Component, ElementRef, ViewChild, Output, EventEmitter, Input, OnChanges, HostListener, inject, DestroyRef, ChangeDetectorRef } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { HttpClient, HttpParams } from '@angular/common/http';
import { FormsModule } from '@angular/forms';
import { MatIconModule } from '@angular/material/icon';
import { Subject, catchError, of, switchMap, timer } from 'rxjs';
import { APP_CONFIG } from '../../../configuration/app.config.token';
import { LOG_SEARCH } from '../../../common/Constants/Constants';
import { LoggingService } from '../../system/service/logging.service';
import { PropertySelectionComponent } from '../../../property/property-selection/property-selection.component';
import { silentLoadingContext } from '../../interceptors/loading.interceptor';

export interface GetSearchResultsDTO {
  label: string;
  path: string;
  parentLabel: string | null;
  isSubItem: boolean;
}

interface GuestHit { guestId: number; name: string; detail: string; }
interface BookingHit { bookingId: string; guestName: string; roomNumber: string; checkIn: string | null; checkOut: string | null; status: string; }
interface RecordResults { guests: GuestHit[]; bookings: BookingHit[]; }

type RowKind = 'page' | 'guest' | 'booking';

/** One row in the dropdown, with its label split around the matched text. */
interface SearchRow {
  kind: RowKind;
  key: string;
  before: string;
  match: string;
  after: string;
  meta: string;      // smaller second line (guest email, booking room and dates)
  tag: string;       // pill on the right (page section, booking status)
  entry: GetSearchResultsDTO;
}

const MAX_PAGES = 8;
const MIN_RECORD_QUERY = 2;
/** Pause after the last key before asking the API (a newer key press cancels the request anyway). */
const RECORD_WAIT_MS = 150;
const NO_RECORDS: RecordResults = { guests: [], bookings: [] };

export const SEARCH_GROUP_TITLES: Record<RowKind, string> = { page: 'Pages', guest: 'Guests', booking: 'Bookings' };

const STATUS_LABELS: Record<string, string> = {
  confirmed: 'Confirmed', unconfirmed: 'Unconfirmed', pending: 'Pending', checkedin: 'Checked in',
  checkedout: 'Checked out', cancelled: 'Cancelled', noshow: 'No-show',
  // spellings found in older bookings
  checkin: 'Checked in', checkout: 'Checked out', canceled: 'Cancelled',
};

/**
 * Top-bar search. Pages are searched in the browser over the menu the shell has already loaded for this user (so it
 * only offers pages the user may open); guests and bookings come from the API (api/v1/Search), which decides which
 * properties the user may search.
 */
@Component({
  selector: 'app-search-box-autocomplete',
  imports: [FormsModule, MatIconModule],
  templateUrl: './search-box-autocomplete.component.html',
  styleUrl: './search-box-autocomplete.component.css'
})
export class SearchBoxAutocompleteComponent implements OnChanges {
  /** The shell's menu items: { label, path, subItems: [{ subLabel, subPath }] }. */
  @Input() items: any[] = [];
  @Output() searchSelected = new EventEmitter<GetSearchResultsDTO>();

  @ViewChild('searchBoxWrapper') searchBoxWrapper!: ElementRef<HTMLElement>;
  @ViewChild('searchInput') searchInput!: ElementRef<HTMLInputElement>;

  searchQuery = '';
  rows: SearchRow[] = [];
  selectedIndex = -1;
  isOpen = false;
  isLoadingRecords = false;
  readonly groupTitles = SEARCH_GROUP_TITLES;
  readonly kindIcons: Record<RowKind, string> = { page: 'description', guest: 'person', booking: 'event' };
  readonly shortcutHint = typeof navigator !== 'undefined' && /Mac|iPhone|iPad/.test(navigator.platform) ? '⌘K' : 'Ctrl K';

  private index: GetSearchResultsDTO[] = [];
  private pageRows: SearchRow[] = [];
  private recordRows: SearchRow[] = [];
  private recordQuery$ = new Subject<string>();
  private lastPointer = '';

  private http = inject(HttpClient);
  private apiUrl = inject(APP_CONFIG).apiUrl;
  private loggingService = inject(LoggingService);
  private cdr = inject(ChangeDetectorRef);

  constructor() {
    // The wait is inside switchMap, so every keystroke also cancels a request already on its way: a slow answer for
    // an older query ("jan") can never show, or be opened with Enter, as the results for the newer one ("jane")
    this.recordQuery$.pipe(
      switchMap(q => q.length < MIN_RECORD_QUERY ? of(null) : timer(RECORD_WAIT_MS).pipe(switchMap(() => this.fetchRecords(q)))),
      takeUntilDestroyed(inject(DestroyRef))
    ).subscribe(res => {
      this.isLoadingRecords = false;
      this.recordRows = res ? this.toRecordRows(res) : [];
      this.mergeRows();
      // The app is zoneless: without this the new rows only appear at the next key press or mouse move, so the
      // highlight that ↑/↓ and Enter act on would not match what the user sees
      this.cdr.markForCheck();
    });
  }

  ngOnChanges(): void {
    this.index = this.buildIndex(this.items ?? []);
    if (this.searchQuery.trim()) this.searchPages();
  }

  // ---------- pages (in the browser) ----------

  private buildIndex(items: any[]): GetSearchResultsDTO[] {
    const entries: GetSearchResultsDTO[] = [];
    const seen = new Set<string>();
    const add = (e: GetSearchResultsDTO) => {
      if (!e.path || !e.label || seen.has(e.path)) return;
      seen.add(e.path);
      entries.push(e);
    };

    for (const item of items) {
      const subs: any[] = item?.subItems ?? [];
      if (subs.length) {
        for (const sub of subs) {
          add({ label: sub.subLabel, path: sub.subPath, parentLabel: item.label ?? null, isSubItem: true });
        }
      } else {
        add({ label: item?.label, path: item?.path, parentLabel: null, isSubItem: false });
      }
    }
    return entries;
  }

  private searchPages(): void {
    const q = this.searchQuery.trim().toLowerCase();
    const scored: { score: number; row: SearchRow }[] = [];

    for (const entry of q ? this.index : []) {
      const label = entry.label.toLowerCase();
      const pos = label.indexOf(q);

      let score: number;
      if (pos === 0) score = 0;                                              // label starts with the query
      else if (pos > 0 && /\s/.test(label[pos - 1])) score = 1;              // a word in the label starts with it
      else if (pos > 0) score = 2;                                           // label contains it
      else if ((entry.parentLabel ?? '').toLowerCase().includes(q)) score = 3; // only the section name matches
      else continue;

      scored.push({ score, row: this.row('page', entry.path, entry.label, '', entry.parentLabel ?? '', entry) });
    }

    // stable sort keeps the menu's own order within each score
    this.pageRows = scored.sort((a, b) => a.score - b.score).slice(0, MAX_PAGES).map(s => s.row);
    this.mergeRows();
  }

  // ---------- guests and bookings (from the API) ----------

  private fetchRecords(q: string) {
    let params = new HttpParams().set('q', q);
    PropertySelectionComponent.getSelectedPropertyIds().forEach(id => params = params.append('propertyIds', id));
    // Runs as the user types, so it must not raise the full-screen loader (which would also swallow clicks on the
    // results). A failed record search must not break page search: show pages only
    return this.http.get<RecordResults>(`${this.apiUrl}/Search`, { params, context: silentLoadingContext() })
      .pipe(catchError(() => of(NO_RECORDS)));
  }

  private toRecordRows(res: RecordResults): SearchRow[] {
    const guests = (res.guests ?? []).map(g => this.row('guest', `g${g.guestId}`, g.name || `Guest #${g.guestId}`, g.detail, '', {
      label: g.name, path: `/propertyLanding/guest-master?guestId=${g.guestId}`, parentLabel: 'Guests', isSubItem: false,
    }));

    const bookings = (res.bookings ?? []).map(b => {
      const label = b.guestName ? `${b.bookingId} · ${b.guestName}` : b.bookingId;
      const dates = [b.checkIn, b.checkOut].filter(Boolean).map(d => this.shortDate(d!)).join(' – ');
      const meta = [b.roomNumber ? `Room ${b.roomNumber}` : '', dates].filter(Boolean).join(' · ');
      return this.row('booking', `b${b.bookingId}`, label, meta, STATUS_LABELS[b.status?.toLowerCase()] ?? b.status, {
        label, path: `/propertyLanding/bookingsReport/edit/${encodeURIComponent(b.bookingId)}`, parentLabel: 'Bookings', isSubItem: false,
      });
    });

    return [...guests, ...bookings];
  }

  private shortDate(iso: string): string {
    const d = new Date(iso);
    return isNaN(d.getTime()) ? '' : d.toLocaleDateString(undefined, { day: 'numeric', month: 'short', year: 'numeric' });
  }

  // ---------- shared ----------

  /** A row with the first occurrence of the query in its label highlighted. */
  private row(kind: RowKind, key: string, label: string, meta: string, tag: string, entry: GetSearchResultsDTO): SearchRow {
    const q = this.searchQuery.trim();
    const pos = q ? label.toLowerCase().indexOf(q.toLowerCase()) : -1;
    return pos < 0
      ? { kind, key, before: label, match: '', after: '', meta, tag, entry }
      : { kind, key, before: label.slice(0, pos), match: label.slice(pos, pos + q.length), after: label.slice(pos + q.length), meta, tag, entry };
  }

  private mergeRows(): void {
    const selectedKey = this.rows[this.selectedIndex]?.key;
    this.rows = [...this.pageRows, ...this.recordRows];
    const keep = this.rows.findIndex(r => r.key === selectedKey);
    this.selectedIndex = keep >= 0 ? keep : this.rows.length ? 0 : -1;
  }

  /** Whether a group heading goes above this row (the first row of its kind). */
  startsGroup(i: number): boolean {
    return i === 0 || this.rows[i - 1].kind !== this.rows[i].kind;
  }

  get canSearchRecords(): boolean {
    return this.searchQuery.trim().length >= MIN_RECORD_QUERY;
  }

  onQueryChanged(): void {
    const q = this.searchQuery.trim();
    this.isOpen = true;
    this.recordRows = [];
    this.isLoadingRecords = q.length >= MIN_RECORD_QUERY;
    this.searchPages();
    this.recordQuery$.next(q);
  }

  onFocus(): void {
    this.isOpen = true;
  }

  onKeyDown(event: KeyboardEvent): void {
    const total = this.rows.length;
    switch (event.key) {
      case 'ArrowDown':
        if (!total) return;
        event.preventDefault();
        this.isOpen = true;
        this.selectedIndex = (this.selectedIndex + 1) % total;
        this.scrollSelectedIntoView();
        break;
      case 'ArrowUp':
        if (!total) return;
        event.preventDefault();
        this.selectedIndex = (this.selectedIndex - 1 + total) % total;
        this.scrollSelectedIntoView();
        break;
      case 'Enter':
        event.preventDefault();
        if (total) this.select(this.rows[Math.max(this.selectedIndex, 0)]);
        break;
      case 'Escape':
        event.preventDefault();
        if (this.isOpen && this.searchQuery) {
          this.isOpen = false;
        } else {
          this.clear();
          this.searchInput.nativeElement.blur();
        }
        break;
    }
  }

  /**
   * The mouse picks the row only when it really moves. When ↑/↓ scroll the list under a resting pointer, the browser
   * reports the mouse over the next row (mouseenter, or a mousemove at the same spot); following that would snap the
   * highlight back and undo every other key press.
   */
  onRowMouseMove(event: MouseEvent, i: number): void {
    const at = `${event.screenX},${event.screenY}`;
    if (at === this.lastPointer) return;
    this.lastPointer = at;
    this.selectedIndex = i;
  }

  private scrollSelectedIntoView(): void {
    setTimeout(() => document.getElementById('ib-search-opt-' + this.selectedIndex)?.scrollIntoView({ block: 'nearest' }));
  }

  select(row: SearchRow): void {
    const what = row.entry.parentLabel ? `${row.entry.parentLabel} > ${row.entry.label}` : row.entry.label;
    this.loggingService.logPageNavigation(`loginSuccess`, LOG_SEARCH, `User searched for "${this.searchQuery.trim()}" and opened ${what}`);
    this.searchSelected.emit(row.entry);
    this.clear();
    this.searchInput.nativeElement.blur();
  }

  clear(): void {
    this.searchQuery = '';
    this.rows = [];
    this.pageRows = [];
    this.recordRows = [];
    this.selectedIndex = -1;
    this.isOpen = false;
    this.isLoadingRecords = false;
    this.recordQuery$.next('');
  }

  /** Ctrl/Cmd+K anywhere, or "/" when not typing in a field, focuses the search. */
  @HostListener('document:keydown', ['$event'])
  onGlobalKeyDown(event: KeyboardEvent): void {
    const target = event.target as HTMLElement | null;
    const typing = !!target && (target.isContentEditable || ['INPUT', 'TEXTAREA', 'SELECT'].includes(target.tagName));
    const isShortcut = ((event.ctrlKey || event.metaKey) && event.key.toLowerCase() === 'k') || (event.key === '/' && !typing);
    if (!isShortcut) return;
    event.preventDefault();
    this.searchInput?.nativeElement.focus();
    this.searchInput?.nativeElement.select();
  }

  @HostListener('document:click', ['$event'])
  onDocumentClick(event: MouseEvent): void {
    if (this.searchBoxWrapper && !this.searchBoxWrapper.nativeElement.contains(event.target as Node)) {
      this.isOpen = false;
    }
  }
}
