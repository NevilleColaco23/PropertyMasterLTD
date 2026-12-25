import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { DatePipe } from '@angular/common';
import { MatButtonModule } from '@angular/material/button';
import { MatIconModule } from '@angular/material/icon';
import { MatProgressBarModule } from '@angular/material/progress-bar';
import { MatSlideToggleModule } from '@angular/material/slide-toggle';
import { NotificationService } from '../../../services/notification.service';
import { UserAccountsService } from '../UserAccounts/user-accounts.service';
import { AdminSettingsService, AppSetting } from './admin-settings.service';
import { HelpButtonComponent } from '../../../shared/help-button/help-button.component';
import { DatabaseBackupComponent } from './database-backup.component';
import { ADMIN_SETTINGS_HELP } from '../../../shared/page-help/admin-help.content';

/**
 * Admin Settings: the app's on/off switches, for the master admin (today, a system admin). A switch saves as soon as
 * it is flipped and goes back if the save fails. The API makes the same check, so anyone else only sees a message.
 */
@Component({
  selector: 'app-admin-settings',
  standalone: true,
  imports: [DatabaseBackupComponent, HelpButtonComponent, DatePipe, MatButtonModule, MatIconModule, MatProgressBarModule, MatSlideToggleModule],
  templateUrl: './admin-settings.component.html',
  styleUrl: './admin-settings.component.css'
})
export class AdminSettingsComponent implements OnInit {
  /** The text of the Help button. */
  readonly help = ADMIN_SETTINGS_HELP;

  private api = inject(AdminSettingsService);
  private accounts = inject(UserAccountsService);
  private notify = inject(NotificationService);

  /** null while checking; false shows the "master admin only" message. */
  readonly allowed = signal<boolean | null>(null);
  readonly loading = signal(false);
  /** Keys being saved right now (their switch is disabled). */
  readonly saving = signal<ReadonlySet<string>>(new Set());
  readonly settings = signal<AppSetting[]>([]);

  /** Settings grouped for display, in the order the API sends them. */
  readonly groups = computed(() => {
    const map = new Map<string, AppSetting[]>();
    for (const s of this.settings()) map.set(s.group, [...(map.get(s.group) ?? []), s]);
    return [...map].map(([name, items]) => ({ name, items }));
  });

  ngOnInit(): void {
    // Same check the User Account Master screen uses: is the signed-in user a system admin?
    this.accounts.me().subscribe({
      next: r => {
        this.allowed.set(r.isSystemAdmin);
        if (r.isSystemAdmin) this.load();
      },
      error: () => this.allowed.set(false)
    });
  }

  load(): void {
    this.loading.set(true);
    this.api.list().subscribe({
      next: list => { this.settings.set(list); this.loading.set(false); },
      error: err => {
        this.loading.set(false);
        if (err?.status === 403) this.allowed.set(false);
        else this.notify.error(err?.error?.message ?? 'Could not load the settings.');
      }
    });
  }

  toggle(setting: AppSetting, value: boolean): void {
    this.patch(setting.key, { value });
    this.markSaving(setting.key, true);
    this.api.set(setting.key, value).subscribe({
      next: () => {
        this.markSaving(setting.key, false);
        this.notify.success(`${setting.label} is now ${value ? 'on' : 'off'}.`);
        this.load();
      },
      error: err => {
        this.markSaving(setting.key, false);
        this.patch(setting.key, { value: !value });
        this.notify.error(err?.error?.message ?? 'That did not save. Please try again.');
      }
    });
  }

  /** A number setting saves when the box is left or Enter is pressed; a bad number goes back to the saved one. */
  saveNumber(setting: AppSetting, input: HTMLInputElement): void {
    const value = Number(input.value);
    if (input.value.trim() === '' || !Number.isInteger(value) || value < setting.min || value > setting.max) {
      input.value = String(setting.intValue);
      this.notify.error(`Enter a whole number from ${setting.min} to ${setting.max}.`);
      return;
    }
    if (value === setting.intValue) return;
    this.markSaving(setting.key, true);
    this.api.setNumber(setting.key, value).subscribe({
      next: () => {
        this.markSaving(setting.key, false);
        this.notify.success(`${setting.label} is now ${value}.`);
        this.load();
      },
      error: err => {
        this.markSaving(setting.key, false);
        input.value = String(setting.intValue);
        this.notify.error(err?.error?.message ?? 'That did not save. Please try again.');
      }
    });
  }

  private patch(key: string, change: Partial<AppSetting>): void {
    this.settings.update(list => list.map(s => (s.key === key ? { ...s, ...change } : s)));
  }

  private markSaving(key: string, on: boolean): void {
    this.saving.update(current => {
      const next = new Set(current);
      if (on) next.add(key); else next.delete(key);
      return next;
    });
  }
}
