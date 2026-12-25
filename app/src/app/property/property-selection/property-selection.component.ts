import { ChangeDetectorRef, Component, OnInit, inject } from '@angular/core';
import { FormControl } from '@angular/forms';
import { UserPropertyAccessService, PropertyModel } from '../services/user-property-access.service';
import { ActivatedRoute, Router } from '@angular/router';
import { MatButtonModule } from '@angular/material/button';
import { MatIconModule } from '@angular/material/icon';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { MatCheckboxModule } from '@angular/material/checkbox';
import { HttpClient, HttpHeaders } from '@angular/common/http';
import { ActivityMessageService } from '../../services/activity-message.service';
import { APP_CONFIG, AppConfig } from '../../configuration/app.config.token';
import { ActivityMessages } from '../../constants/activity-messages';
import { AuthService } from '../../core/auth/services/auth.service';
import { NotificationService } from '../../services/notification.service';
import { HelpButtonComponent } from '../../shared/help-button/help-button.component';
import { PROPERTY_SELECTION_HELP } from '../../shared/page-help/master-help.content';


@Component({
  selector: 'app-property-selection',
  standalone: true,
  imports: [HelpButtonComponent, MatButtonModule, MatIconModule, MatProgressSpinnerModule, MatCheckboxModule],
  templateUrl: './property-selection.component.html',
  styleUrls: ['./property-selection.component.css']
})
export class PropertySelectionComponent implements OnInit {
  /** The text of the Help button. */
  readonly help = PROPERTY_SELECTION_HELP;


  toppings = new FormControl<PropertyModel[] | null>([]);
  toppingList: PropertyModel[] = [];
  isLoading = true;
  private loaderService = inject(UserPropertyAccessService);
  private http = inject(HttpClient);
  private activityMessage = inject(ActivityMessageService);
  private config = inject(APP_CONFIG);
  private authService = inject(AuthService);
  // The app is zoneless, so state set in an HTTP callback must mark the view for check.
  private cdr = inject(ChangeDetectorRef);
  private route = inject(ActivatedRoute);
  private notify = inject(NotificationService);

  /** "Remember my choice": next time this user signs in, these properties open straight away. */
  rememberChoice = false;

  constructor( private router: Router) {  }

  /** The properties couldn't be loaded (as opposed to the user having none): shows "try again", not "no properties". */
  loadFailed = false;

  ngOnInit(): void {
    this.loadProperties();
  }

  /** Loads the user's properties; also the "Try again" button after a failed load. */
  loadProperties(): void {
  this.isLoading = true;
  this.loadFailed = false;
  this.cdr.markForCheck();
  this.loaderService.getDropdownOptions().subscribe({
    next: (data) => {
      // The service's error handler turns a failed request into null rather than an error
      if (data == null) {
        this.showLoadError();
        return;
      }
      this.toppingList = data;
      this.isLoading = false;

      // A remembered choice is ticked again (only properties the user can still open). Straight after signing in
      // (?auto=1, set by the login form) it is applied without showing this page.
      const remembered = this.rememberedIds();
      const still = this.toppingList.filter(p => p.id != null && remembered?.includes(p.id));
      this.rememberChoice = remembered !== null;
      if (still.length) {
        this.toppings.setValue(still);
        if (this.route.snapshot.queryParamMap.get('auto') === '1') {
          this.isLoading = true; // keep the spinner rather than flashing the list
          this.cdr.markForCheck();
          this.applySelection();
          return;
        }
      }

      if (this.toppingList.length > 0 && (this.toppings.value?.length ?? 0) === 0) {
        this.toppings.setValue([this.toppingList[0]]);
      }
      this.cdr.markForCheck();
    },
    error: err => {
      console.error(err);
      this.showLoadError();
    }
  });

}

  private showLoadError(): void {
    this.toppingList = [];
    this.loadFailed = true;
    this.isLoading = false;
    this.cdr.markForCheck();
  }

  get selectedLabel(): string {
    const vals = this.toppings.value ?? [];
    if (!Array.isArray(vals) || vals.length === 0) {
      return 'None';
    }
    return vals.map(p => p.name ?? '').filter(n => !!n).join(', ');
  }

  trackById(index: number, item: PropertyModel) {
    return item.id ?? index;
  }

  compareProperties = (a: PropertyModel | null, b: PropertyModel | null) => {
    if (!a || !b) return a === b;
    return a.id === b.id;
  };

  /** Text typed in the search box (the box is shown when there are many properties). */
  searchTerm = '';

  get filteredList(): PropertyModel[] {
    const term = this.searchTerm.trim().toLowerCase();
    return term
      ? this.toppingList.filter(p => (p.name ?? '').toLowerCase().includes(term))
      : this.toppingList;
  }

  get selectedCount(): number {
    return this.toppings.value?.length ?? 0;
  }

  isSelected(property: PropertyModel): boolean {
    return (this.toppings.value ?? []).some(s => this.compareProperties(s, property));
  }

  toggle(property: PropertyModel): void {
    const current = this.toppings.value ?? [];
    this.toppings.setValue(
      this.isSelected(property)
        ? current.filter(s => !this.compareProperties(s, property))
        : [...current, property]
    );
  }

  selectAll(): void {
    this.toppings.setValue([...this.toppingList]);
  }

   applySelection(): void {
    const selected = this.toppings.value ?? [];


    // Extract property IDs and save to localStorage
    const propertyIds = selected
      .map(p => p.id)
      .filter(id => id !== null && id !== undefined);


    localStorage.setItem('selectedPropertyIds', JSON.stringify(propertyIds));

    const key = this.rememberKey();
    if (key) {
      if (this.rememberChoice) localStorage.setItem(key, JSON.stringify(propertyIds));
      else localStorage.removeItem(key);
    }
    if (this.rememberChoice) {
      // They will not see this page at the next sign-in, so say where to switch
      const names = selected.map(p => p.name).filter(n => !!n).join(', ');
      this.notify.info(`Working in ${names}. To switch property, use "Change Properties" (the building icon) in the top bar.`, 'OK', 8000);
    }

    // Log property selection to backend using centralized message template
    const propertyNames = selected.map(p => p.name).join(', ');
    const message = selected.length === 1
      ? ActivityMessages.PROPERTY_SELECTED(propertyNames)
      : ActivityMessages.PROPERTIES_BULK_SELECTED(selected.length, propertyNames);

    const headers = this.activityMessage.createHeaders(message);

    // Make API call to log the selection
    const url = `${this.config.apiUrl}/property/selection/log`;

    this.http.post(url, {
      propertyIds: propertyIds,
      propertyNames: propertyNames
    }, { headers }).subscribe({
      next: () => {
        this.navigateAfterSelection();
      },
      error: (err) => {
        console.error('⚠️ Failed to log property selection, but continuing:', err);
        // Still navigate even if logging fails
        this.navigateAfterSelection();
      }
    });
  }

  /**
   * Navigate to the appropriate page after property selection
   * Checks for stored redirect URL from propertySelectionGuard
   */
  private navigateAfterSelection(): void {
    // Check if there was a redirect URL stored by the guard
    const redirectUrl = sessionStorage.getItem('redirect_after_property_selection');

    if (redirectUrl) {
      sessionStorage.removeItem('redirect_after_property_selection');
      this.router.navigateByUrl(redirectUrl);
    } else {
      // Default navigation to property landing
      this.router.navigate(['/propertyLanding']);
    }
  }

  /** Per user, so people sharing a computer each keep their own choice. Kept when signing out. */
  private rememberKey(): string | null {
    try {
      const user = this.authService.currentUser;
      const who = (user?.email || user?.username || '').toString().trim().toLowerCase();
      return who ? `rememberedPropertyIds:${who}` : null;
    } catch {
      return null;
    }
  }

  private rememberedIds(): number[] | null {
    const key = this.rememberKey();
    if (!key) return null;
    try {
      const ids = JSON.parse(localStorage.getItem(key) ?? 'null');
      return Array.isArray(ids) ? ids : null;
    } catch {
      return null;
    }
  }

  clearSelection(): void {
    this.toppings.setValue([]);
  }

  signOut(): void {
    // Clear the property context and the auth token, then go back to the login page.
    localStorage.removeItem('selectedPropertyIds');
    this.authService.signOut().subscribe(() => this.router.navigate(['/']));
  }

  // Helper method to get selected property IDs from localStorage (can be used in other components)
  static getSelectedPropertyIds(): number[] {
    const stored = localStorage.getItem('selectedPropertyIds');
    if (!stored) return [];
    try {
      return JSON.parse(stored) as number[];
    } catch {
      return [];
    }
  }
}
