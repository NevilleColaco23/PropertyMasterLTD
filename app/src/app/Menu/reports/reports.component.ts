  import { Component, OnInit, ViewChild, AfterViewInit, Inject, inject, DestroyRef } from '@angular/core';
  import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
  import { HttpClient, HttpParams } from '@angular/common/http';
  import { MatTableDataSource } from '@angular/material/table';
  import { MatPaginator, PageEvent } from '@angular/material/paginator';
  import { MatSort, Sort, MatSortModule } from '@angular/material/sort';
  import { catchError, map, of, Subject, debounceTime, filter } from 'rxjs';
  import { MatProgressBarModule } from '@angular/material/progress-bar'; // For loading indicator
  import { MatTableModule } from '@angular/material/table';
  import { MatIconModule } from '@angular/material/icon'; // For search icon
  import { MatPaginatorModule } from '@angular/material/paginator';
  import { MatButtonModule } from '@angular/material/button';
  import { MatTooltipModule } from '@angular/material/tooltip';
  import { DatePipe, CurrencyPipe, CommonModule } from '@angular/common';
  import { Router, ActivatedRoute, RouterModule } from '@angular/router';

  import { APP_CONFIG, AppConfig } from '../../configuration/app.config.token';
  import { ErrorHandlingService } from '../../core/system/service/error-handling-service.service';
  import { LoggingService } from '../../core/system/service/logging.service';
  import { LOG_EDIT_GRID, LOG_EDIT_VIEW } from '../../common/Constants/Constants';
  import { PropertySelectionComponent } from '../../property/property-selection/property-selection.component';
  import { MatDialog } from '@angular/material/dialog';
  import { CheckOutDialogComponent, CheckOutDialogData } from '../../bookings/check-out-dialog/check-out-dialog.component';
  import { CheckInDialogComponent, CheckInDialogData } from '../../bookings/check-in-dialog/check-in-dialog.component';
  import { BookingViewDialogComponent, BookingViewDialogData, BookingViewDialogResult } from '../../bookings/booking-view-dialog/booking-view-dialog.component';
  import { CancelBookingDialogComponent, CancelBookingDialogData } from '../../dashboard/cancel-booking-dialog/cancel-booking-dialog.component';
  import { NotificationService } from '../../services/notification.service';
  import { BookingsService } from '../../bookings/services/bookings.service';
  import { BOOKINGS_VIEW_ONLY_TEXT, BookingAccessService } from '../../bookings/services/booking-access.service';
  import { HelpButtonComponent } from '../../shared/help-button/help-button.component';
  import { BOOKINGS_REPORT_HELP } from '../../shared/page-help/bookings-help.content';

  export interface Booking {
    _id: string;
    bookingId: string;
    guestId: number;
    roomNumber: string;
    BookingDate: Date;
    totalPrice: number;
    isConfirmed: boolean;
    status?: string;
    cancellationReason?: string;
  }

  @Component({
    selector: 'app-reports',
    standalone: true,
    imports: [HelpButtonComponent, MatProgressBarModule, MatTableModule, MatIconModule, MatPaginatorModule, MatButtonModule,
      MatTooltipModule, DatePipe, CurrencyPipe, CommonModule, MatSortModule, RouterModule],
    templateUrl: './reports.component.html',
    styleUrl: './reports.component.css'
  })

  export class ReportsComponent implements OnInit, AfterViewInit {
    /** The text of the Help button. */
    readonly help = BOOKINGS_REPORT_HELP;


    /** The data columns the user can show, hide or reorder (keys match the matColumnDef ids). The actions column is always last. */
    readonly allColumns: { key: string; label: string }[] = [
      { key: 'srNo', label: '#' },
      { key: 'bookingId', label: 'Booking ID' },
      { key: 'guestId', label: 'Guest ID' },
      { key: 'roomNumber', label: 'Room' },
      { key: 'bookingDate', label: 'Booking date' },
      { key: 'totalPrice', label: 'Rate' },
      { key: 'isConfirmed', label: 'Status' },
    ];
    displayedColumns: string[] = [...this.allColumns.map(c => c.key), 'actions'];
    columnOrder: string[] = this.allColumns.map(c => c.key);
    hiddenColumns: string[] = [];
    showColumnPicker = false;
    isExporting = false;
    dataSource = new MatTableDataSource<Booking>();

    @ViewChild(MatPaginator) paginator!: MatPaginator;
    @ViewChild(MatSort) sort!: MatSort;

    isLoading = false;
    private pathAPI: string;
    orderBy = 'lastModified'; // Default sorting column
    sortOrder = 'desc'; // Default sorting order
    filterString = '';

    // Corrected: Initialize totalCount to 0 to be updated by API response.
    totalCount = 0; 
    pageSize = 10;

    // Corrected: pageIndex should be 0-based for MatPaginator.
    pageIndex = 0;
    selectedPropertyIds: number[] = [];
    private appConfig = inject<AppConfig>(APP_CONFIG);
    private destroyRef = inject(DestroyRef);
    private dialog = inject(MatDialog);
    private notifications = inject(NotificationService);
    private bookingsService = inject(BookingsService);
    /** Without write access the list is view only: no New Booking and no change buttons. */
    readonly canChange = inject(BookingAccessService).canChange();
    readonly viewOnlyText = BOOKINGS_VIEW_ONLY_TEXT;

    // Search text typed by the user. It is sent to the API only after a short pause in typing.
    private readonly searchTerms$ = new Subject<string>();
    private static readonly SEARCH_DELAY_MS = 350;

    // Filter parameters from dashboard
    filterMode: 'today' | 'recent' | 'trends' | 'calendar' | null = null;

    // Status chips. "Needs confirmation" has the same definition as the dashboard widget; "arriving" is still waiting for check-in
    confirmationFilter: 'all' | 'arriving' | 'unconfirmed' | 'checkedin' | 'checkedout' | 'cancelled' = 'all';
    unconfirmedCount = 0;
    startDate: string | null = null;
    endDate: string | null = null;
    daysBack: number | null = null;
    groupBy: 'day' | 'week' | 'month' | null = null;

    constructor(
      private http: HttpClient,
      private errorHandling: ErrorHandlingService,
      private loggingService: LoggingService,
      private router: Router,
      private route: ActivatedRoute) {

      this.pathAPI = this.appConfig.apiUrl;
    }

    ngOnInit(): void {
      this.loadSelectedProperty();
      this.loadColumnPrefs();

      this.searchTerms$
        .pipe(
          debounceTime(ReportsComponent.SEARCH_DELAY_MS),
          filter(term => term !== this.filterString), // skip if nothing actually changed
          takeUntilDestroyed(this.destroyRef)
        )
        .subscribe(term => {
          this.filterString = term;
          // Reset page index to 0 to start a new search from the first page
          this.paginator.pageIndex = 0;
          this.pageIndex = 0;
          this.getBookings();
        });

      // Check for query parameters from dashboard navigation
      this.route.queryParams.subscribe(params => {
        this.confirmationFilter = params['confirmation'] === 'unconfirmed' ? 'unconfirmed'
          : params['confirmation'] === 'arriving' ? 'arriving'
          : params['confirmation'] === 'checkedin' ? 'checkedin'
          : params['confirmation'] === 'checkedout' ? 'checkedout'
          : params['confirmation'] === 'cancelled' ? 'cancelled' : 'all';

        if (params['filter']) {
          this.filterMode = params['filter'];
        }

        if (params['daysBack']) {
          this.daysBack = parseInt(params['daysBack']);
        }

        if (params['groupBy']) {
          this.groupBy = params['groupBy'];
        }

        if (params['bookingDate']) {
          // Single date filter (for "today" or specific calendar day)
          this.startDate = params['bookingDate'];
          this.endDate = params['bookingDate'];
        } else {
          if (params['startDate']) {
            this.startDate = params['startDate'];
          }
          if (params['endDate']) {
            this.endDate = params['endDate'];
          }
        }
      });

      this.loadUnconfirmedCount();
      this.getBookings();
    }

    loadSelectedProperty(): void {
      this.selectedPropertyIds = PropertySelectionComponent.getSelectedPropertyIds();
    }

    ngAfterViewInit(): void {

      // Subscribe to the paginator's page event in ngAfterViewInit for reliable event handling
      this.paginator.page.subscribe((event: PageEvent) => {
        this.onPageChange(event);
      });
      
    this.sort.sortChange.subscribe((sort: Sort) => {
        this.onSortChange(sort);
      }); 

      this.dataSource.sort = this.sort;
      this.dataSource.filterPredicate = (data: Booking, filter: string): boolean => {
        const dataStr = Object.keys(data).reduce((currentTerm: string, key: string) => {
          if (key !== '_id' && key !== 'notes') {
            return currentTerm + (data as any)[key] + ' ';
          }
          return currentTerm;
        }, '').toLowerCase();
        const transformedFilter = filter.trim().toLowerCase();
        return dataStr.indexOf(transformedFilter) !== -1;
      };
    }

    onPageChange(event: PageEvent): void {
      this.pageIndex = event.pageIndex;
      this.pageSize = event.pageSize;
      this.getBookings();
    }

  onSortChange(sort: Sort): void {
      // Corrected: Map the sort direction to a value the API understands (e.g., 'asc' or 'desc')
      this.orderBy = sort.active;
      this.sortOrder = sort.direction === 'asc' ? 'asc' : 'desc';
      
      // Reset page index to 0 when a new sort is applied
      this.paginator.pageIndex = 0;
      this.pageIndex = 0;
      
      this.getBookings();
    }

    onFilterChange(event: Event): void {
      this.searchTerms$.next((event.target as HTMLInputElement).value.trim().toLowerCase());
    }

    getBookings(): void {
      this.isLoading = true;

      let params = this.filterParams();
      params = params.set('PageIndex', (this.pageIndex + 1).toString());
      params = params.set('PageSize', this.pageSize.toString());
      params = params.set('BookingId', '66');
      params = params.set('ActiveOrderBy', this.sortOrder);
      params = params.set('ActiveFilter', '10');


      this.http.get<any>(this.pathAPI + '/Bookings/GetBookings', { params: params })
        .pipe(
          map(response => {

            if (!response || !response.results) {
              this.errorHandling.handleError('Invalid API response format.');
              this.totalCount = 0;
              return [];
            }

            this.totalCount = response.totalRowCount || 0;
            return response.results as Booking[];
          }),
          catchError(error => {
            this.isLoading = false;
            this.errorHandling.handleError(error);
            return of([]);
          })
        )
        .subscribe({
          next: (data: Booking[]) => {
            this.dataSource.data = data;
            this.isLoading = false;
            const rowCount = data ? data.length : 0;
            const successMessage = `Successfully loaded ${rowCount} bookings.`;
            this.errorHandling.handleSuccess(successMessage);
          },
          error: (err) => {
            console.error('Subscription error:', err);
            this.isLoading = false;
          }
        });
    }

    /** The filters and sort the list and the CSV export share, so an export always matches what is on screen. */
    private filterParams(): HttpParams {
      let params = new HttpParams();

      // Add PropertyIds parameter for multiple property selection
      this.selectedPropertyIds.forEach(id => { params = params.append('PropertyIds', id.toString()); });

      params = params.set('OrderBy', this.orderBy);
      params = params.set('ActiveSortDirection', this.sortOrder == 'asc' ? 1 : -1);
      params = params.set('SearchItem', this.filterString);
      if (this.confirmationFilter !== 'all') {
        params = params.set('Confirmation', this.confirmationFilter);
      }
      if (this.confirmationFilter === 'arriving') {
        params = params.set('LocalDate', this.localToday());
      }
      if (this.startDate) {
        params = params.set('StartDate', this.startDate);
      }
      if (this.endDate) {
        params = params.set('EndDate', this.endDate);
      }
      return params;
    }

    /** Today where the hotel is (this browser), not in UTC. */
    private localToday(): string {
      const d = new Date();
      return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`;
    }

    // ---------- booking date range ----------

    /** A date as yyyy-MM-dd for the date input (the dashboard may pass a full timestamp). */
    dateInputValue(value: string | null): string {
      return value ? value.slice(0, 10) : '';
    }

    onDateChange(which: 'start' | 'end', event: Event): void {
      const value = (event.target as HTMLInputElement).value || null;
      if (which === 'start') this.startDate = value; else this.endDate = value;
      this.applyDateRange();
    }

    clearDates(): void {
      this.startDate = null;
      this.endDate = null;
      this.applyDateRange();
    }

    private applyDateRange(): void {
      // A hand-picked range replaces whatever the dashboard link had set, so the "Today's bookings" style label goes
      this.filterMode = null;
      this.daysBack = null;
      this.groupBy = null;
      this.paginator.pageIndex = 0;
      this.pageIndex = 0;
      // Keep the URL in step so the confirmation chips (which re-read it) don't bring the old dates back
      this.router.navigate([], {
        relativeTo: this.route,
        queryParams: { bookingDate: null, filter: null, daysBack: null, groupBy: null, startDate: this.startDate, endDate: this.endDate },
        queryParamsHandling: 'merge',
        replaceUrl: true
      });
      this.getBookings();
    }

    // ---------- column chooser ----------

    private static readonly COLUMN_PREFS_KEY = 'bookingsReportColumns';

    private loadColumnPrefs(): void {
      try {
        const raw = JSON.parse(localStorage.getItem(ReportsComponent.COLUMN_PREFS_KEY) ?? 'null');
        if (raw && Array.isArray(raw.order) && Array.isArray(raw.hidden)) {
          const known = this.allColumns.map(c => c.key);
          this.columnOrder = [...raw.order.filter((k: string) => known.includes(k)), ...known.filter(k => !raw.order.includes(k))];
          this.hiddenColumns = raw.hidden.filter((k: string) => known.includes(k));
          if (this.hiddenColumns.length >= known.length) this.hiddenColumns = [];
        }
      } catch { /* storage unavailable or corrupt: use the defaults */ }
      this.updateDisplayedColumns();
    }

    private saveColumnPrefs(): void {
      this.updateDisplayedColumns();
      try {
        localStorage.setItem(ReportsComponent.COLUMN_PREFS_KEY, JSON.stringify({ order: this.columnOrder, hidden: this.hiddenColumns }));
      } catch { /* not remembered */ }
    }

    private updateDisplayedColumns(): void {
      this.displayedColumns = [...this.columnOrder.filter(k => !this.hiddenColumns.includes(k)), 'actions'];
    }

    /** Columns in the user's order, for the chooser. */
    get orderedColumns(): { key: string; label: string }[] {
      return this.columnOrder.map(k => this.allColumns.find(c => c.key === k)!);
    }

    get hasCustomColumns(): boolean {
      return this.hiddenColumns.length > 0 || this.columnOrder.some((k, i) => k !== this.allColumns[i].key);
    }

    isColumnHidden(key: string): boolean { return this.hiddenColumns.includes(key); }

    toggleColumn(key: string): void {
      if (this.isColumnHidden(key)) {
        this.hiddenColumns = this.hiddenColumns.filter(k => k !== key);
      } else {
        // Keep at least one column on screen
        if (this.columnOrder.length - this.hiddenColumns.length <= 1) return;
        this.hiddenColumns = [...this.hiddenColumns, key];
      }
      this.saveColumnPrefs();
    }

    moveColumn(key: string, delta: -1 | 1): void {
      const order = [...this.columnOrder];
      const i = order.indexOf(key);
      const j = i + delta;
      if (j < 0 || j >= order.length) return;
      [order[i], order[j]] = [order[j], order[i]];
      this.columnOrder = order;
      this.saveColumnPrefs();
    }

    resetColumns(): void {
      this.columnOrder = this.allColumns.map(c => c.key);
      this.hiddenColumns = [];
      this.saveColumnPrefs();
    }

    // ---------- CSV export ----------

    /**
     * Downloads every booking that matches the current filters, search and sort (not just this page),
     * with the columns you have on screen, in your order.
     */
    exportCsv(): void {
      if (this.isExporting) return;
      this.isExporting = true;

      let params = this.filterParams();
      this.displayedColumns.filter(k => k !== 'actions').forEach(k => { params = params.append('Columns', k); });

      this.http.get(this.pathAPI + '/Bookings/ExportBookings', { params, responseType: 'blob' }).subscribe({
        next: blob => {
          const url = URL.createObjectURL(blob);
          const link = document.createElement('a');
          link.href = url;
          link.download = `bookings_${new Date().toISOString().slice(0, 10)}.csv`;
          link.click();
          URL.revokeObjectURL(url);
          this.isExporting = false;
        },
        error: () => {
          this.isExporting = false;
          this.notifications.error('Could not export the bookings', 'Close');
        }
      });
    }

    setConfirmationFilter(mode: 'all' | 'arriving' | 'unconfirmed' | 'checkedin' | 'checkedout' | 'cancelled'): void {
      if (mode === this.confirmationFilter) return;
      this.confirmationFilter = mode;
      this.paginator.pageIndex = 0;
      this.pageIndex = 0;
      // Keep the URL in sync so the view can be bookmarked or linked to (e.g. from the dashboard widget)
      this.router.navigate([], {
        relativeTo: this.route,
        queryParams: { confirmation: mode === 'all' ? null : mode },
        queryParamsHandling: 'merge',
        replaceUrl: true
      });
      this.getBookings();
    }

    /** Badge on the filter chip: how many bookings are waiting to be confirmed. */
    private loadUnconfirmedCount(): void {
      let params = new HttpParams().set('limit', '1');
      this.selectedPropertyIds.forEach(id => { params = params.append('propertyIds', id.toString()); });
      this.http.get<{ total: number }>(this.pathAPI + '/Dashboard/widgets/needs-confirmation/data', { params })
        .pipe(catchError(() => of({ total: 0 })))
        .subscribe(res => { this.unconfirmedCount = res?.total ?? 0; });
    }

    applyFilter(event: Event): void {
      const filterValue = (event.target as HTMLInputElement).value;
      this.dataSource.filter = filterValue.trim().toLowerCase();

      if (this.dataSource.paginator) {
        this.dataSource.paginator.firstPage();
      }
    }

    viewBooking(booking: Booking): void {
      this.loggingService.logPageNavigation(`viewBooking`, LOG_EDIT_VIEW, `User viewed booking with ID: ${booking.bookingId}`);
      this.dialog.open<BookingViewDialogComponent, BookingViewDialogData, BookingViewDialogResult>(BookingViewDialogComponent, {
        width: '640px', maxWidth: '96vw',
        data: { bookingId: booking.bookingId, readOnly: !this.canChange() }
      }).afterClosed().subscribe(result => {
        if (result === 'edit') this.editBooking(booking);
        else if (result === 'changed') this.getBookings();   // repriced: refresh the totals
      });
    }

    /** Cancelled and already-checked-in bookings can't be checked in. */
    canCheckIn(booking: Booking): boolean {
      return booking.status !== 'cancelled' && booking.status !== 'checkedin' && booking.status !== 'checkedout';
    }

    /** Same rule as the API: once the guest has checked in, or the booking is cancelled, it can't be cancelled. */
    canCancel(booking: Booking): boolean {
      return booking.status !== 'cancelled' && booking.status !== 'checkedin' && booking.status !== 'checkedout';
    }

    /** Only a guest who is in the house can be checked out. */
    canCheckOut(booking: Booking): boolean {
      return booking.status === 'checkedin';
    }

    /** A checked-in or checked-out booking can have that step taken back (a mistake). */
    canUndo(booking: Booking): boolean {
      return booking.status === 'checkedin' || booking.status === 'checkedout';
    }

    undoTooltip(booking: Booking): string {
      return booking.status === 'checkedout' ? 'Undo check-out' : 'Undo check-in';
    }

    undoBooking(booking: Booking): void {
      const isOut = booking.status === 'checkedout';
      this.notifications.confirm(
        isOut ? 'Undo check-out?' : 'Undo check-in?',
        isOut
          ? 'The guest goes back to being checked in. A payment taken at check-out is taken back, and a shortened stay is restored if the room is still free.'
          : 'The booking goes back to confirmed. The guest details and any payment taken stay saved.',
        'Undo', 'Keep as is', 'undo', '#ff9800', 'warn'
      ).subscribe(confirmed => {
        if (!confirmed) return;
        if (isOut) {
          this.bookingsService.undoCheckOut(booking.bookingId).subscribe({
            next: res => {
              if (res?.warning) this.notifications.warning(res.warning);
              else this.notifications.success(res?.stayRestored ? 'Check-out undone and the stay restored' : 'Check-out undone');
              this.getBookings();
            },
            error: err => this.notifications.error(err?.error?.message || 'Could not undo the check-out', 'Close')
          });
        } else {
          this.bookingsService.undoCheckIn(booking.bookingId).subscribe({
            next: () => { this.notifications.success('Check-in undone'); this.getBookings(); this.loadUnconfirmedCount(); },
            error: err => this.notifications.error(err?.error?.message || 'Could not undo the check-in', 'Close')
          });
        }
      });
    }

    checkOutBooking(booking: Booking): void {
      this.dialog.open(CheckOutDialogComponent, {
        width: '640px',
        maxWidth: '96vw',
        data: { bookingId: booking.bookingId } as CheckOutDialogData
      }).afterClosed().subscribe(res => {
        if (res?.checkedOut) {
          this.notifications.success('Guest checked out');
          this.getBookings();
        }
      });
    }

    checkInBooking(booking: Booking): void {
      this.dialog.open(CheckInDialogComponent, {
        width: '720px',
        maxWidth: '96vw',
        data: { bookingId: booking.bookingId } as CheckInDialogData
      }).afterClosed().subscribe(res => {
        if (res?.checkedIn) {
          this.notifications.success('Guest checked in');
          this.getBookings();
          this.loadUnconfirmedCount();
        }
      });
    }

    editBooking(booking: Booking): void {
      this.loggingService.logPageNavigation(`editBooking`, LOG_EDIT_GRID, `User edited booking with ID: ${booking.bookingId}`);
      this.router.navigate(['/propertyLanding/bookingsReport/edit', booking.bookingId]);
    }

    /** Bookings are never erased: cancelling frees the room and keeps the record and its history (the API logs it). */
    cancelBooking(booking: Booking): void {
      this.dialog.open<CancelBookingDialogComponent, CancelBookingDialogData, string>(CancelBookingDialogComponent, {
        width: '440px', maxWidth: '96vw',
        data: { guestName: `guest ${booking.guestId}`, roomNumber: booking.roomNumber }
      }).afterClosed().subscribe(reason => {
        if (!reason) return;
        this.bookingsService.cancelBooking(booking.bookingId, reason).subscribe({
          next: () => { this.notifications.success('Booking cancelled'); this.getBookings(); this.loadUnconfirmedCount(); },
          error: err => this.notifications.error(err?.error?.message || 'Could not cancel the booking', 'Close')
        });
      });
    }

    /**
     * Navigate back to dashboard
     */
    goBackToDashboard(): void {
      this.router.navigate(['/propertyLanding/dashboard1']);
    }

    /**
     * Get human-readable filter label
     */
    getFilterLabel(): string {
      switch (this.filterMode) {
        case 'today':
          return 'Today\'s Bookings';
        case 'recent':
          return 'Recent Bookings (Last 7 Days)';
        case 'trends':
          if (this.daysBack) {
            if (this.daysBack === 7) return 'Booking Trends (Last 7 Days)';
            if (this.daysBack === 30) return 'Booking Trends (Last 30 Days)';
            if (this.daysBack === 90) return 'Booking Trends (Last 90 Days)';
            if (this.daysBack === 180) return 'Booking Trends (Last 6 Months)';
            return `Booking Trends (Last ${this.daysBack} Days)`;
          }
          return 'Booking Trends (Last 30 Days)';
        case 'calendar':
          return 'Calendar View';
        default:
          if (this.startDate && this.startDate === this.endDate) {
            return `Bookings on ${new Date(this.startDate).toLocaleDateString()}`;
          }
          if (this.startDate && this.endDate) {
            return `Bookings from ${new Date(this.startDate).toLocaleDateString()} to ${new Date(this.endDate).toLocaleDateString()}`;
          }
          return 'Filtered Results';
      }
    }

    /**
     * Clear all filters and reload data
     */
    clearFilters(): void {
      this.filterMode = null;
      this.startDate = null;
      this.endDate = null;
      this.daysBack = null;
      this.groupBy = null;
      this.filterString = '';

      // Clear query params from URL
      this.router.navigate([], {
        relativeTo: this.route,
        queryParams: {}
      });

      // Reload bookings without filters
      this.getBookings();
    }
  }
