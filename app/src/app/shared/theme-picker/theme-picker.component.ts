import { Component, inject, signal } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatButtonToggleModule } from '@angular/material/button-toggle';
import { MatCheckboxModule } from '@angular/material/checkbox';
import { MatIconModule } from '@angular/material/icon';
import { MatMenuModule } from '@angular/material/menu';
import { MatSnackBar } from '@angular/material/snack-bar';

import { BACKGROUNDS, ThemeService } from '../../core/theme/theme.service';
import { shrinkImage } from '../../widgets/team-feed-widget/shrink-image';

/**
 * Choose the theme, and with the transparent one the picture behind it and whether the dashboard shows tiles.
 * On the Profile page and the dashboard.
 */
@Component({
  selector: 'app-theme-picker',
  imports: [MatButtonModule, MatButtonToggleModule, MatCheckboxModule, MatIconModule, MatMenuModule],
  template: `
    <mat-button-toggle-group class="themes" aria-label="Theme" hideSingleSelectionIndicator
                             [value]="theme.theme()" (change)="theme.setTheme($event.value)">
      <mat-button-toggle value="light">Standard</mat-button-toggle>
      <mat-button-toggle value="glass">Transparent</mat-button-toggle>
    </mat-button-toggle-group>
    @if (theme.theme() === 'glass') {
      <button mat-button type="button" class="background-btn" [matMenuTriggerFor]="backgrounds" (menuOpened)="theme.loadPhoto()">
        <mat-icon>wallpaper</mat-icon>
        Background
      </button>
      <mat-checkbox class="tiles" [checked]="theme.dashboardTiles()" (change)="theme.setDashboardTiles($event.checked)">
        Tiled dashboard
      </mat-checkbox>
    }

    <mat-menu #backgrounds="matMenu">
      @for (b of pictures; track b.id) {
        <button mat-menu-item type="button" role="menuitemradio" [attr.aria-checked]="theme.background() === b.id" (click)="theme.setBackground(b.id)">
          <span class="choice">
            <span class="thumb" [class.selected]="theme.background() === b.id" [attr.data-background]="b.id"></span>{{ b.name }}
          </span>
        </button>
      }
      @if (theme.canUsePhoto) {
        @if (theme.hasPhoto()) {
          <button mat-menu-item type="button" role="menuitemradio" [attr.aria-checked]="theme.background() === 'photo'" (click)="theme.setBackground('photo')">
            <span class="choice">
              <span class="thumb" [class.selected]="theme.background() === 'photo'" data-background="photo"
                    [style.background-image]="theme.photoUrl() ? 'url(' + theme.photoUrl() + ')' : null"></span>My photo
            </span>
          </button>
        }
        <button mat-menu-item type="button" [disabled]="busy()" (click)="file.click()">
          <mat-icon>add_photo_alternate</mat-icon>
          {{ theme.hasPhoto() ? 'Use another photo' : 'Use my own photo' }}
        </button>
        @if (theme.hasPhoto()) {
          <button mat-menu-item type="button" [disabled]="busy()" (click)="removePhoto()">
            <mat-icon>delete</mat-icon>
            Remove my photo
          </button>
        }
      }
    </mat-menu>
    <input #file type="file" hidden accept="image/jpeg,image/png,image/webp" (change)="usePhoto(file)">
  `,
  styles: [`
    :host { display: flex; flex-wrap: wrap; align-items: center; gap: 4px 10px; }
    .themes {
      --mat-button-toggle-height: 34px;
      --mat-button-toggle-label-text-size: 13px;
      --mat-button-toggle-label-text-weight: 500;
      --mat-button-toggle-text-color: #344054;
      --mat-button-toggle-background-color: #ffffff;
      --mat-button-toggle-selected-state-text-color: #ffffff;
      --mat-button-toggle-selected-state-background-color: #1d4ed8;
      --mat-button-toggle-divider-color: #d0d5dd;
    }
    .background-btn { height: 34px; font-size: 13px; color: #344054; }
    .tiles { --mat-checkbox-label-text-size: 13px; --mat-checkbox-label-text-color: #344054; }
    .choice { display: flex; align-items: center; gap: 12px; }
    .thumb { width: 60px; height: 38px; border-radius: 6px; background: var(--glass-picture) center / cover; }
    .thumb.selected { box-shadow: inset 0 0 0 2px #1d4ed8, inset 0 0 0 4px #ffffff; }
  `]
})
export class ThemePickerComponent {
  readonly theme = inject(ThemeService);
  readonly pictures = BACKGROUNDS;
  readonly busy = signal(false);
  private snackBar = inject(MatSnackBar);

  async usePhoto(input: HTMLInputElement): Promise<void> {
    const chosen = input.files?.[0];
    input.value = '';   // so the same photo can be chosen again
    if (!chosen) return;

    this.busy.set(true);
    const photo = await shrinkImage(chosen, 1920);
    this.theme.usePhoto(photo).subscribe({
      next: () => this.busy.set(false),
      error: err => this.failed(Object.values<string[]>(err?.error?.errors ?? {}).flat()[0]
        ?? (err?.status === 413 ? 'The photo is too large.' : 'Your photo could not be uploaded. Please try again later.'))
    });
  }

  removePhoto(): void {
    this.busy.set(true);
    this.theme.removePhoto().subscribe({
      next: () => this.busy.set(false),
      error: () => this.failed('Your photo could not be removed. Please try again later.')
    });
  }

  private failed(message: string): void {
    this.busy.set(false);
    this.snackBar.open(message, 'OK', { duration: 6000 });
  }
}
