import { Component, OnInit, inject } from '@angular/core';
import { CommonModule } from '@angular/common';
import { Router } from '@angular/router';
import { MatButtonModule } from '@angular/material/button';
import { MatIconModule } from '@angular/material/icon';
import { MatDialog, MatDialogModule } from '@angular/material/dialog';
import { MatSnackBar } from '@angular/material/snack-bar';
import { MatTooltipModule } from '@angular/material/tooltip';
import { Observable, catchError, of, shareReplay } from 'rxjs';
import { AuthService } from '../core/auth/services/auth.service';
import { TwoFactorService } from '../core/auth/services/two-factor.service';
import { AuthenticationSuccessData } from '../core/auth/model/login-data';
import { PostsService } from './posts.service';
import { Post } from './post.model';
import { ProfileSettingsDialogComponent, ProfileSettingsData } from './profile-settings-dialog/profile-settings-dialog.component';
import { ChangePasswordDialogComponent } from './change-password-dialog/change-password-dialog.component';
import { TwoFactorAction, TwoFactorDialogComponent } from './two-factor-dialog/two-factor-dialog.component';
import { TeamFeedWidgetComponent } from '../widgets/team-feed-widget/team-feed-widget.component';
import { PropertyModel, UserPropertyAccessService } from '../property/services/user-property-access.service';
import { PropertySelectionComponent } from '../property/property-selection/property-selection.component';
import { ThemePickerComponent } from '../shared/theme-picker/theme-picker.component';
import { HelpButtonComponent } from '../shared/help-button/help-button.component';
import { PROFILE_HELP } from '../shared/page-help/master-help.content';

/**
 * The user's profile, with the Team Feed of the selected property beside it. The feed is the same Team Feed widget as
 * on the dashboard (one implementation of posting, groups, attachments and mentions); groups are managed in Group Master.
 */
@Component({
  selector: 'app-profile',
  standalone: true,
  imports: [
    HelpButtonComponent,
    ThemePickerComponent,
    CommonModule,
    MatButtonModule,
    MatIconModule,
    MatDialogModule,
    MatTooltipModule,
    TeamFeedWidgetComponent
  ],
  templateUrl: './profile.component.html',
  styleUrls: ['./profile.component.css']
})
export class ProfileComponent implements OnInit {
  /** The text of the Help button. */
  readonly help = PROFILE_HELP;
  readonly twoFactor = inject(TwoFactorService);

  user$!: Observable<AuthenticationSuccessData | null>;
  isGuest = false;
  posts$!: Observable<Post[]>;
  /** The properties the user has access to (the same list as the property selector). */
  properties$!: Observable<PropertyModel[]>;
  /** The property the app is working in, marked "Current" in the list. */
  currentPropertyId: number | null = null;

  displayUsername: string | null = null;
  displayEmail: string | null = null;

  constructor(
    private authService: AuthService,
    private router: Router,
    private postsService: PostsService,
    private propertyAccess: UserPropertyAccessService,
    private dialog: MatDialog,
    private snackBar: MatSnackBar
  ) {}

  ngOnInit(): void {
    this.user$ = this.authService.signInState;
    this.isGuest = this.authService.isGuestUser();
    // Without an answer the row is not shown
    if (!this.isGuest) this.twoFactor.load().subscribe({ error: () => {} });
    this.posts$ = this.postsService.posts$;
    this.properties$ = this.propertyAccess.getDropdownOptions().pipe(catchError(() => of([] as PropertyModel[])), shareReplay(1));
    this.currentPropertyId = PropertySelectionComponent.getSelectedPropertyIds()?.[0] ?? null;
  }

  goBack(): void {
    this.router.navigate(['/propertyLanding']);
  }

  signOut(): void {
    this.authService.signOut().subscribe(() => {
      this.router.navigate(['/']);
    });
  }

  changePassword(): void {
    this.dialog.open(ChangePasswordDialogComponent, { width: '440px', maxWidth: '96vw' })
      .afterClosed().subscribe((message: string | undefined) => {
        if (!message) return;
        // The API has ended the session already
        this.authService.endSession();
        this.snackBar.open(message, 'OK', { duration: 8000 });
      });
  }

  openTwoFactor(action: TwoFactorAction): void {
    this.dialog.open(TwoFactorDialogComponent, { width: '460px', maxWidth: '96vw', data: action })
      .afterClosed().subscribe((message: string | undefined) => {
        if (message) this.snackBar.open(message, 'OK', { duration: 8000 });
      });
  }

  openSettings(user: AuthenticationSuccessData): void {
    const dialogRef = this.dialog.open(ProfileSettingsDialogComponent, {
      width: '420px', maxWidth: '96vw',
      data: {
        username: this.displayUsername ?? user.username,
        email: this.displayEmail ?? user.email
      } as ProfileSettingsData
    });

    dialogRef.afterClosed().subscribe((result: ProfileSettingsData | undefined) => {
      if (result) {
        this.displayUsername = result.username;
        this.displayEmail = result.email;
      }
    });
  }
}
