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
  import { LOG_DELETE_BOOKING, LOG_EDIT_GRID, LOG_EDIT_VIEW } from '../../common/Constants/Constants';
  import { PropertySelectionComponent } from '../../property/property-selection/property-selection.component';
  import { MatDialog } from '@angular/material/dialog';
  import { CheckOutDialogComponent, CheckOutDialogData } from '../../bookings/check-out-dialog/check-out-dialog.component';
  import { CheckInDialogComponent, CheckInDialogData } from '../../bookings/check-in-dialog/check-in-dialog.component';
  import { NotificationService } from '../../services/notification.service';
  import { BookingsService } from '../../bookings/services/bookings.service';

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
    imports: [MatProgressBarModule, MatTableModule, MatIconModule, MatPaginatorModule, MatButtonModule,
      MatTooltipModule, DatePipe, CurrencyPipe, CommonModule, MatSortModule, RouterModule],
    templateUrl: './reports.component.html',
    styleUrl: './reports.component.css'
  })

  export class ReportsComponent implements OnInit, AfterViewInit {

    // Corrected: Updated column names to match the matColumnDef IDs in the HTML.
    displayedColumns: string[] = ['srNo', 'bookingId', 'guestId', 'roomNumber', 'bookingDate', 'totalPrice', 'isConfirmed', 'actions'];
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

    // Search text typed by the user. It is sent to the API only after a short pause in typing.
    private readonly searchTerms$ = new Subject<string>();
    private static readonly SEARCH_DELAY_MS = 350;

    // Filter parameters from dashboard
    filterMode: 'today' | 'recent' | 'trends' | 'calendar' | null = null;

    // "Needs confirmation" filter (same definition as the dashboard widget)
    confirmationFilter: 'all' | 'unconfirmed' | 'checkedin' | 'checkedout' | 'cancelled' = 'all';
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

      let params = new HttpParams();
      params = params.set('PageIndex', (this.pageIndex + 1).toString());
      params = params.set('PageSize', this.pageSize.toString());
      params = params.set('BookingId', '66');

      // Add PropertyIds parameter for multiple property selection
      if (this.selectedPropertyIds && this.selectedPropertyIds.length > 0) {
        this.selectedPropertyIds.forEach(id => {
          params = params.append('PropertyIds', id.toString());
        });
      }

      // Added dynamic sort parameters to the request
      params = params.set('OrderBy', this.orderBy);
      params = params.set('ActiveOrderBy', this.sortOrder);

      params = params.set('ActiveFilter', '10');
      params = params.set('SearchItem', this.filterString);
      if (this.confirmationFilter !== 'all') {
        params = params.set('Confirmation', this.confirmationFilter);
      }
      params = params.set('ActiveSortDirection', this.sortOrder == 'asc' ? 1 : -1);

      // Add date range filters if present
      if (this.startDate) {
        params = params.set('StartDate', this.startDate);
      }
      if (this.endDate) {
        params = params.set('EndDate', this.endDate);
      }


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

    setConfirmationFilter(mode: 'all' | 'unconfirmed' | 'checkedin' | 'checkedout' | 'cancelled'): void {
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
    }

    /** Cancelled and already-checked-in bookings can't be checked in. */
    canCheckIn(booking: Booking): boolean {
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

    deleteBooking(booking: Booking): void {
      if (confirm(`Are you sure you want to delete booking ID: ${booking.bookingId}?`)) {
        this.loggingService.logPageNavigation(`deleteBooking`, LOG_DELETE_BOOKING, `User deleted booking with ID: ${booking.bookingId}`);
      }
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
