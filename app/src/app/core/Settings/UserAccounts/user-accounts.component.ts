import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { DatePipe } from '@angular/common';
import { MatButtonModule } from '@angular/material/button';
import { MatIconModule } from '@angular/material/icon';
import { MatProgressBarModule } from '@angular/material/progress-bar';
import { MatSlideToggleModule } from '@angular/material/slide-toggle';
import { MatSelectModule } from '@angular/material/select';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatTooltipModule } from '@angular/material/tooltip';
import { Observable } from 'rxjs';
import { NotificationService } from '../../../services/notification.service';
import { getCurrentUserId } from '../../auth/current-user';
import { PropertyOption, UserAccount, UserAccountsService, UserPropertyAccess } from './user-accounts.service';
import { HelpButtonComponent } from '../../../shared/help-button/help-button.component';
import { USER_ACCOUNTS_HELP } from '../../../shared/page-help/admin-help.content';

type StatusFilter = 'all' | 'active' | 'deactivated' | 'pending' | 'admins';

/**
 * User Account Master: every login in the system, for system admins. Activate or deactivate a login, resend the
 * activation email, change which properties it can use, and make someone a system admin (or stop them being one).
 */
@Component({
  selector: 'app-user-accounts',
  standalone: true,
  imports: [HelpButtonComponent, DatePipe, MatButtonModule, MatIconModule, MatProgressBarModule, MatSlideToggleModule, MatSelectModule,
    MatFormFieldModule, MatTooltipModule],
  templateUrl: './user-accounts.component.html',
  styleUrl: './user-accounts.component.css'
})
export class UserAccountsComponent implements OnInit {
  /** The text of the Help button. */
  readonly help = USER_ACCOUNTS_HELP;

  private api = inject(UserAccountsService);
  private notify = inject(NotificationService);

  /** null while checking; false shows the "system admins only" message. */
  readonly allowed = signal<boolean | null>(null);
  readonly loading = signal(false);
  readonly busy = signal(false);
  readonly users = signal<UserAccount[]>([]);
  readonly properties = signal<PropertyOption[]>([]);
  readonly search = signal('');
  readonly status = signal<StatusFilter>('all');
  readonly selectedId = signal<number | null>(null);

  /** The selected user's property list being edited (saved with "Save property access"). */
  readonly draft = signal<UserPropertyAccess[]>([]);
  readonly addPropertyId = signal<number | null>(null);

  /** The selected user's AI assistant access being edited (saved with "Save assistant access"). */
  readonly aiEnabled = signal(false);
  readonly aiUntil = signal('');   // yyyy-MM-dd, empty = no end date
  readonly aiLimit = signal('');   // empty = use the Admin Settings default

  readonly chips: { id: StatusFilter; label: string }[] = [
    { id: 'all', label: 'All' },
    { id: 'active', label: 'Active' },
    { id: 'deactivated', label: 'Deactivated' },
    { id: 'pending', label: 'Not activated' },
    { id: 'admins', label: 'System admins' }
  ];

  readonly counts = computed(() => {
    const list = this.users();
    return {
      all: list.length,
      active: list.filter(u => u.isActive).length,
      deactivated: list.filter(u => !u.isActive).length,
      pending: list.filter(u => !u.emailConfirmed).length,
      admins: list.filter(u => u.isSystemAdmin).length
    } as Record<StatusFilter, number>;
  });

  readonly filtered = computed(() => {
    const q = this.search().trim().toLowerCase();
    const status = this.status();
    return this.users().filter(u => {
      if (status === 'active' && !u.isActive) return false;
      if (status === 'deactivated' && u.isActive) return false;
      if (status === 'pending' && u.emailConfirmed) return false;
      if (status === 'admins' && !u.isSystemAdmin) return false;
      if (!q) return true;
      return [u.userName, u.email, u.phoneNumber, u.staffName, String(u.id), ...u.properties.map(p => p.propertyName)]
        .some(v => (v ?? '').toLowerCase().includes(q));
    });
  });

  readonly selected = computed(() => this.users().find(u => u.id === this.selectedId()) ?? null);

  /** Properties the selected user does not have yet, for the "Add property" picker. */
  readonly addable = computed(() => {
    const have = new Set(this.draft().map(p => p.propertyId));
    return this.properties().filter(p => !have.has(p.id));
  });

  readonly draftChanged = computed(() => {
    const user = this.selected();
    if (!user) return false;
    const key = (list: UserPropertyAccess[]) =>
      list.map(p => `${p.propertyId}:${p.isActive}`).sort().join(',');
    return key(user.properties) !== key(this.draft());
  });

  ngOnInit(): void {
    this.api.me().subscribe({
      next: r => {
        this.allowed.set(r.isSystemAdmin);
        if (r.isSystemAdmin) this.load();
      },
      error: () => this.allowed.set(false)
    });
  }

  load(keepSelection = true): void {
    this.loading.set(true);
    this.api.list().subscribe({
      next: res => {
        this.users.set(res.users ?? []);
        this.properties.set(res.properties ?? []);
        this.loading.set(false);
        const still = keepSelection ? this.users().find(u => u.id === this.selectedId()) : null;
        if (still) { this.draft.set(still.properties.map(p => ({ ...p }))); this.loadAssistantDraft(still); }
        else this.selectedId.set(null);
      },
      error: err => {
        this.loading.set(false);
        if (err?.status === 403) this.allowed.set(false);
        else this.notify.error(err?.error?.message ?? 'Could not load the user accounts.');
      }
    });
  }

  select(user: UserAccount): void {
    if (this.draftChanged()) {
      this.notify.confirmDiscard().subscribe(ok => { if (ok) this.doSelect(user); });
      return;
    }
    this.doSelect(user);
  }

  private doSelect(user: UserAccount): void {
    this.selectedId.set(user.id);
    this.draft.set(user.properties.map(p => ({ ...p })));
    this.loadAssistantDraft(user);
    this.addPropertyId.set(null);
  }

  closeDetail(): void { this.selectedId.set(null); }

  onSearch(event: Event): void { this.search.set((event.target as HTMLInputElement).value); }

  initial(u: UserAccount): string { return (u.staffName || u.userName || '?').charAt(0).toUpperCase(); }

  avatarColors(name: string): Record<string, string> {
    let hash = 0;
    for (let i = 0; i < name.length; i++) hash = (hash * 31 + name.charCodeAt(i)) % 360;
    return { background: `hsl(${hash} 80% 93%)`, color: `hsl(${hash} 60% 32%)` };
  }

  // ----- Actions -----

  toggleActive(user: UserAccount): void {
    const activate = !user.isActive;
    const confirm$ = activate
      ? this.notify.confirm('Activate login?', `${user.userName} will be able to sign in again.`, 'Activate', 'Cancel', 'lock_open', '#16a34a', 'primary')
      : this.notify.confirm('Deactivate login?',
          `${user.userName} will not be able to sign in, and any session they have open stops within a minute. You can activate the login again later.`,
          'Deactivate', 'Cancel', 'block', '#dc2626', 'warn');
    confirm$.subscribe(ok => { if (ok) this.run(this.api.setActive(user.id, activate)); });
  }

  /** Ends a lock after too many failed sign-ins now. "Activate" does that too: it clears the lock and the failed count. */
  unlock(user: UserAccount): void {
    this.notify.confirm('Unlock login?', `${user.userName} can try to sign in again straight away. The password stays the same.`,
      'Unlock', 'Cancel', 'lock_open', '#16a34a', 'primary')
      .subscribe(ok => { if (ok) this.run(this.api.setActive(user.id, true)); });
  }

  resendActivation(user: UserAccount): void {
    this.notify.confirm('Resend activation email?', `A new activation link will be emailed to ${user.email}.`,
      'Send', 'Cancel', 'mark_email_unread', '#2563eb', 'primary')
      .subscribe(ok => { if (ok) this.run(this.api.resendActivation(user.id), false); });
  }

  /** Only for others: for their own login the admin uses the Profile page, which asks for a code. */
  canTurnOffTwoFactor(user: UserAccount): boolean { return user.twoFactorEnabled && user.id !== getCurrentUserId(); }

  turnOffTwoFactor(user: UserAccount): void {
    this.notify.confirm('Switch off two-step login?',
      `Only do this when you are sure that ${user.userName} asked for it, for example because they lost their phone. They are signed out everywhere and then log in with only their password.`,
      'Switch off', 'Cancel', 'phonelink_erase', '#dc2626', 'warn')
      .subscribe(ok => { if (ok) this.run(this.api.turnOffTwoFactor(user.id)); });
  }

  toggleAdmin(user: UserAccount): void {
    const grant = !user.isSystemAdmin;
    const confirm$ = grant
      ? this.notify.confirm('Make system admin?',
          `${user.userName} will be able to see every user account, deactivate logins, change property access and make other people system admins.`,
          'Make admin', 'Cancel', 'admin_panel_settings', '#7c3aed', 'primary')
      : this.notify.confirm('Remove system admin?', `${user.userName} will no longer be able to open User Account Master.`,
          'Remove', 'Cancel', 'remove_moderator', '#dc2626', 'warn');
    confirm$.subscribe(ok => { if (ok) this.run(this.api.setSystemAdmin(user.id, grant)); });
  }

  // ----- Property access (edited, then saved together) -----

  setDraftActive(propertyId: number, isActive: boolean): void {
    this.draft.update(list => list.map(p => p.propertyId === propertyId ? { ...p, isActive } : p));
  }

  removeDraft(propertyId: number): void {
    this.draft.update(list => list.filter(p => p.propertyId !== propertyId));
  }

  addDraft(): void {
    const id = this.addPropertyId();
    const option = this.properties().find(p => p.id === id);
    if (!option) return;
    this.draft.update(list => [...list, { propertyId: option.id, propertyName: option.name, isActive: true }]
      .sort((a, b) => a.propertyName.localeCompare(b.propertyName)));
    this.addPropertyId.set(null);
  }

  resetDraft(): void {
    const user = this.selected();
    if (user) this.draft.set(user.properties.map(p => ({ ...p })));
  }

  saveProperties(user: UserAccount): void {
    this.run(this.api.setProperties(user.id, this.draft().map(p => ({ propertyId: p.propertyId, isActive: p.isActive }))));
  }

  // ----- AI assistant access (edited, then saved together) -----

  private loadAssistantDraft(user: UserAccount): void {
    this.aiEnabled.set(user.assistantEnabled);
    this.aiUntil.set(user.assistantEnabledUntil ? user.assistantEnabledUntil.slice(0, 10) : '');
    this.aiLimit.set(user.assistantDailyLimit == null ? '' : String(user.assistantDailyLimit));
  }

  readonly assistantChanged = computed(() => {
    const u = this.selected();
    if (!u) return false;
    return this.aiEnabled() !== u.assistantEnabled
      || this.aiUntil() !== (u.assistantEnabledUntil ? u.assistantEnabledUntil.slice(0, 10) : '')
      || this.aiLimit() !== (u.assistantDailyLimit == null ? '' : String(u.assistantDailyLimit));
  });

  saveAssistant(user: UserAccount): void {
    const limitText = this.aiLimit().trim();
    const limit = limitText === '' ? null : Number(limitText);
    if (limit !== null && (!Number.isInteger(limit) || limit < 0 || limit > 10000)) {
      this.notify.error('The daily limit must be a whole number from 0 to 10000, or empty to use the default.');
      return;
    }
    this.run(this.api.setAssistant(user.id, {
      enabled: this.aiEnabled(),
      enabledUntil: this.aiUntil() || null,
      dailyLimit: limit
    }));
  }

  private run(request: Observable<{ message: string }>, reload = true): void {
    this.busy.set(true);
    request.subscribe({
      next: res => {
        this.busy.set(false);
        this.notify.success(res?.message ?? 'Done');
        if (reload) this.load();
      },
      error: err => {
        this.busy.set(false);
        this.notify.error(err?.error?.message ?? 'That did not work. Please try again.');
      }
    });
  }
}
