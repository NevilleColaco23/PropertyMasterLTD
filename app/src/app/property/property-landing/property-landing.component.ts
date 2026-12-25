import {
  Component, ViewChildren, QueryList, ViewChild, ElementRef,  AfterViewInit, OnDestroy, inject,OnInit
,ChangeDetectorRef, HostListener, computed, signal } from '@angular/core';
import { Router, RouterOutlet, RouterLink, RouterLinkActive, ActivatedRoute } from '@angular/router';
import { MatMenuTrigger } from '@angular/material/menu';
import { takeUntil, Subject, catchError, filter, map, Observable, switchMap } from 'rxjs';
import { APP_CONFIG, AppConfig } from '../../configuration/app.config.token';
import { HttpClient, HttpParams } from "@angular/common/http";
import { ErrorHandlingService } from '../../core/system/service/error-handling-service.service';
import { GetSearchResultsDTO, SearchBoxAutocompleteComponent } from '../../core/auth/search-box-autocomplete/search-box-autocomplete.component';
import { LOG_LOGOUT } from '../../common/Constants/Constants';
import { LoggingService } from '../../core/system/service/logging.service';
import { SystemMessagesSnackbarComponent } from '../../core/system/system-messages-snackbar/system-messages-snackbar.component';
import { MatButtonModule } from '@angular/material/button';
import { MatIconModule } from '@angular/material/icon';
import { MatTooltipModule } from '@angular/material/tooltip';
import { AuthService } from '../../core/auth/services/auth.service';
import { TwoFactorService } from '../../core/auth/services/two-factor.service';
import { UserAccountsService } from '../../core/Settings/UserAccounts/user-accounts.service';
import { NotificationBellComponent } from '../../core/notifications/notification-bell.component';
import { ThemeService } from '../../core/theme/theme.service';
import { AssistantChatComponent } from '../../core/assistant/assistant-chat.component';

@Component({
  selector: 'app-property-landing',
  imports: [
    RouterLink,
    RouterLinkActive,
    RouterOutlet,
    SearchBoxAutocompleteComponent,
    SystemMessagesSnackbarComponent,
    MatButtonModule,
    MatIconModule,
    MatTooltipModule,
    NotificationBellComponent,
    AssistantChatComponent
  ],
  templateUrl: './property-landing.component.html',
  styleUrls: ['./property-landing.component.css']
})
export class PropertyLandingComponent implements AfterViewInit, OnDestroy, OnInit {
  @ViewChildren(MatMenuTrigger) megaMenuTriggerRefs!: QueryList<MatMenuTrigger>;
  @ViewChild('searchInput') searchInputRef!: ElementRef<HTMLInputElement>;

  searchQuery: string = '';
  hardcodedValues: string[] = [];
  filteredSuggestions: string[] = [];
  showSuggestionsList: boolean = false;
  activeSuggestionIndex: number = -1;
  dropdownOptions: any[] = [];
  selectedCountry: string = '';
  private closeMenuTimeout: any;
  private openMenuTimeout: any;
  private destroy$ = new Subject<void>();

  activeMenuItem: any | null = null;
  private pathAPI: string;

  navItems: any[] = [];
  logoPath: string | null = null;
  isMobileMenuOpen: boolean = false;
  currentPropertyName: string = '';
  readonly brandName: string = 'PropertyMaster';

  get isGuest(): boolean { return this.authService.isGuestUser(); }

  private appConfig = inject<AppConfig>(APP_CONFIG);
  private route = inject(ActivatedRoute);
  private twoFactor = inject(TwoFactorService);
  private userAccounts = inject(UserAccountsService);

  /** A reminder for system admins only. It never blocks anything, and stays closed until the browser tab is closed. */
  private readonly remindTwoFactor = signal(false);
  readonly showTwoFactorReminder = computed(() => {
    const status = this.twoFactor.status();
    return this.remindTwoFactor() && !!status?.available && !status.enabled;
  });
  private get reminderKey(): string { return `two_factor_reminder_closed_${this.authService.getUserId()}`; }

  constructor(
    _theme: ThemeService,   // injecting it applies the user's theme, on whichever page they open first
    private router: Router,
    private http: HttpClient,
    private errorHandling: ErrorHandlingService,
    private loggingService: LoggingService,
    private cdr: ChangeDetectorRef,
    private authService: AuthService
  ) {
    this.pathAPI = this.appConfig.apiUrl;
  }

  ngOnInit(): void {
    this.checkTwoFactor();

    this.getMenuItems().subscribe({
      next: (data) => {

        this.navItems = data.results || [];

        // Initialize isOpen property for each menu item
        this.navItems.forEach(item => {
          item.isOpen = false;

          // Sort sub-items by subOrder/priority if they exist
          if (item.subItems && item.subItems.length > 0) {
            item.subItems.sort((a: any, b: any) => {
              const orderA = a.subOrder ?? 999;
              const orderB = b.subOrder ?? 999;
              return orderA - orderB;
            });
          }
        });

        // Sort menu items by order/priority (ascending)
        this.navItems.sort((a, b) => {
          const orderA = a.order ?? 999; // Default high number if order is missing
          const orderB = b.order ?? 999;
          return orderA - orderB;
        });

        if (this.navItems.length === 0) {
          console.warn('⚠️ WARNING: No menu items received from API!');
          console.warn('This could mean:');
          console.warn('1. User has no menu permissions');
          console.warn('2. Menu data is not in database');
          console.warn('3. API endpoint returned empty results');
        }

        // Force the template to update immediately
        this.cdr.detectChanges(); //issue 21.1
      },
      error: (err) => {
        console.error('❌ ERROR: Failed to fetch menu items');
        console.error('Error details:', err);
        console.error('Status:', err.status);
        console.error('Message:', err.message);

        // Show empty menu rather than crashing
        this.navItems = [];
        this.cdr.detectChanges();
      }
    });
  }

  private checkTwoFactor(): void {
    if (this.isGuest || sessionStorage.getItem(this.reminderKey)) return;
    this.userAccounts.me().pipe(
      filter(me => me.isSystemAdmin),
      switchMap(() => this.twoFactor.load()),
      takeUntil(this.destroy$)
    ).subscribe({ next: () => this.remindTwoFactor.set(true), error: () => {} });
  }

  closeTwoFactorReminder(): void {
    sessionStorage.setItem(this.reminderKey, '1');
    this.remindTwoFactor.set(false);
  }

  onSearchSelected(selectedResult: GetSearchResultsDTO) {
    const path = (selectedResult.path ?? '').trim();
    if (!path) return;

    // Resolve the path the same way the nav's [routerLink] does: menu paths may be stored relative to
    // propertyLanding ("bookingsReport"), which navigateByUrl would wrongly treat as starting at the site root
    const target = path.startsWith('/')
      ? this.router.parseUrl(path)
      : this.router.createUrlTree([path], { relativeTo: this.route });

    this.router.navigateByUrl(target).then(ok => {
      if (!ok) console.warn(`Search: navigation to "${path}" (${target.toString()}) did not complete`);
    }).catch(err => console.error(`Search: navigation to "${path}" failed`, err));
  }

  goToProfile() {
    this.router.navigate(['/propertyLanding/profile']);
  }

  getMenuItems() {
    const userId = this.authService.getUserId();

    if (!userId) {
      console.error('User ID not found. User may not be logged in.');
      this.router.navigate(['/login']);
      return new Observable(observer => observer.complete());
    }

    const params = new HttpParams().set('userId', userId);

    return this.http.get<any>(this.pathAPI + '/menu/GetinitialData', { params }).pipe(
      map(response => {
        this.logoPath = response?.results?.[0]?.property?.companyLogoURL || '';
        this.currentPropertyName = response?.results?.[0]?.property?.name
          || response?.results?.[0]?.property?.propertyName
          || '';
        return response;
      }),
      catchError((err) => this.errorHandling.handleError(err))
    );
  }

  ngAfterViewInit(): void {
     this.megaMenuTriggerRefs.changes.pipe(takeUntil(this.destroy$)).subscribe(() => {});
  }

  ngOnDestroy() {
    this.destroy$.next();
    this.destroy$.complete();

    if (this.closeMenuTimeout) clearTimeout(this.closeMenuTimeout);
    if (this.openMenuTimeout) clearTimeout(this.openMenuTimeout);

    const menuPanelElement = document.querySelector('.mat-menu-panel');
    if (menuPanelElement) {
      menuPanelElement.removeEventListener('mouseenter', this.handleMenuPanelMouseEnter as EventListener);
      menuPanelElement.removeEventListener('mouseleave', this.handleMenuPanelMouseLeave as EventListener);
    }
  }

  // --- Existing Menu Methods (keep yours) ---
  startOpenMenu(item: any, index: number) { /* ... existing code ... */ }
  startCloseMenu(item: any, index: number) { /* ... existing code ... */ }
  onMenuOpened() { /* ... existing code ... */ }
  onMenuClosed() { /* ... existing code ... */ }
  handleMenuPanelMouseLeave = () => { /* ... existing code ... */ }
  handleMenuPanelMouseEnter = () => { /* ... existing code ... */ }
  fetchDropdownOptions(): void { /* ... existing code ... */ }

  signOut() {
    this.loggingService.logPageNavigation(`loginSuccess`, LOG_LOGOUT, `User logged out successfully`);
    // This used to only navigate away, which left the user signed in. Same clean-up as the property selector's Sign Out.
    localStorage.removeItem('selectedPropertyIds');
    this.authService.signOut().subscribe(() => this.router.navigate(['/']));
  }

  changeProperties() {
    // Navigate back to property selection page
    this.router.navigate(['/propertySelector']);
  }

  toggleMobileMenu(event: Event, item: any) {
    // Prevent default link behavior
    event.preventDefault();
    event.stopPropagation();

    // Close all other menus
    this.navItems.forEach(navItem => {
      if (navItem !== item) {
        navItem.isOpen = false;
      }
    });

    // Toggle this menu (accordion on mobile, dropdown on desktop)
    item.isOpen = !item.isOpen;

    // Force change detection
    this.cdr.detectChanges();
  }

  handleTouchStart(event: Event) {
    // Reserved for future touch-specific handling
  }

  closeMobileMenu(item: any) {
    item.isOpen = false;
    // Also close the whole mobile nav panel once a destination is chosen
    this.isMobileMenuOpen = false;
  }

  toggleMobileNav() {
    this.isMobileMenuOpen = !this.isMobileMenuOpen;

    // Collapse any open accordion sections when the panel itself closes
    if (!this.isMobileMenuOpen) {
      this.navItems.forEach(item => item.isOpen = false);
    }
  }

  closeMobileNav() {
    this.isMobileMenuOpen = false;
    this.navItems.forEach(item => item.isOpen = false);
  }

  onPlainNavLinkClick() {
    // For links without a dropdown, tapping them should close the mobile panel too
    this.closeMobileNav();
  }

  isMenuActive(item: any): boolean {
    // Check if any of the sub-items' paths match the current route
    if (!item.subItems || item.subItems.length === 0) {
      return false;
    }
    const currentPath = this.router.url;
    return item.subItems.some((sub: any) => currentPath.includes(sub.subPath));
  }

  @HostListener('document:click', ['$event'])
  onDocumentClick(event: Event) {
    // Close all mobile menus when clicking outside
    const target = event.target as HTMLElement;
    const clickedInsideNav = target.closest('.nav-item-wrapper');
    const clickedInsideMobileNav = target.closest('.mobile-nav-toggle');

    if (!clickedInsideNav) {
      this.navItems.forEach(item => {
        item.isOpen = false;
      });
    }

    if (!clickedInsideNav && !clickedInsideMobileNav) {
      this.isMobileMenuOpen = false;
    }
  }
}
