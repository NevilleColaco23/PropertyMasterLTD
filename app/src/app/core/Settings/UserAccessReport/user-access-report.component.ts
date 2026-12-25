import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatIconModule } from '@angular/material/icon';
import { MatProgressBarModule } from '@angular/material/progress-bar';
import { MatTooltipModule } from '@angular/material/tooltip';
import { NotificationService } from '../../../services/notification.service';
import { UserAccountsService } from '../UserAccounts/user-accounts.service';
import { csvField, toDateInput } from '../AccessReport/access-report.component';
import {
  AccessLevel, UserAccessCell, UserAccessReport, UserAccessReportService, UserAccessScreen, UserAccessUser
} from './user-access-report.service';
import { HelpButtonComponent } from '../../../shared/help-button/help-button.component';
import { USER_ACCESS_REPORT_HELP } from '../../../shared/page-help/admin-help.content';

export const LEVEL_LABELS: Record<AccessLevel, string> = {
  write: 'Can edit',
  read: 'View only',
  hidden: 'Hidden',
  none: 'No access'
};

/** How many names or screens a list shows before "+N more". */
export const LIST_PREVIEW = 8;

/** Users per page in the "By user" view. */
export const USERS_PER_PAGE = 25;

export type View = 'users' | 'screens';

/** A permission that does not let the user in: hidden, or blocked by a rule (with the reason). */
export interface BlockedEntry<T> { item: T; cell: UserAccessCell; }

export interface UserRow {
  user: UserAccessUser;
  write: UserAccessScreen[];
  read: UserAccessScreen[];
  blocked: BlockedEntry<UserAccessScreen>[];
}

export interface ScreenRow {
  screen: UserAccessScreen;
  write: UserAccessUser[];
  read: UserAccessUser[];
  blocked: BlockedEntry<UserAccessUser>[];
}

const key = (userId: number, menuId: number) => `${userId}:${menuId}`;

export const userName = (u: UserAccessUser) => u.displayName ?? u.userName;

/** Screens grouped under their section, keeping the menu order. */
export function groupScreens<T extends { screen: UserAccessScreen }>(rows: T[]): { name: string; rows: T[] }[] {
  const groups: { name: string; rows: T[] }[] = [];
  for (const r of rows) {
    const name = r.screen.section ?? 'Main menu';
    const group = groups.find(g => g.name === name);
    if (group) group.rows.push(r); else groups.push({ name, rows: [r] });
  }
  return groups;
}

/** One line per user and screen they have a permission for. */
export function toAccessCsv(report: UserAccessReport): string {
  const users = new Map(report.users.map(u => [u.id, u]));
  const screens = new Map(report.screens.map(s => [s.menuId, s]));
  const header = ['User', 'Username', 'Email', 'Login', 'System admin', 'Section', 'Screen', 'Opens', 'Access', 'Permission says', 'Note'];
  const lines = report.access
    .filter(c => users.has(c.userId) && screens.has(c.menuId))
    .map(c => ({ c, u: users.get(c.userId)!, s: screens.get(c.menuId)! }))
    .sort((a, b) => userName(a.u).localeCompare(userName(b.u)) || report.screens.indexOf(a.s) - report.screens.indexOf(b.s))
    .map(({ c, u, s }) => [
      userName(u), u.userName, u.email, u.isActive ? 'Active' : 'Deactivated', u.isSystemAdmin ? 'Yes' : 'No',
      s.section ?? 'Main menu', s.label, s.subScreens.join('; '), LEVEL_LABELS[c.level], LEVEL_LABELS[c.granted], c.note
    ].map(csvField).join(','));
  return [header.join(','), ...lines].join('\r\n');
}

/**
 * User Access Report: every user and what they can do on each screen, for system admins. Users are rows, never
 * columns, so it reads the same with 5 users or 500. The levels come from the API, worked out with the same rules
 * the app uses to build each user's menu.
 */
@Component({
  selector: 'app-user-access-report',
  standalone: true,
  imports: [HelpButtonComponent, MatButtonModule, MatIconModule, MatProgressBarModule, MatTooltipModule],
  templateUrl: './user-access-report.component.html',
  styleUrl: './user-access-report.component.css'
})
export class UserAccessReportComponent implements OnInit {
  /** The text of the Help button. */
  readonly help = USER_ACCESS_REPORT_HELP;

  private api = inject(UserAccessReportService);
  private accounts = inject(UserAccountsService);
  private notify = inject(NotificationService);

  readonly preview = LIST_PREVIEW;
  readonly name = userName;

  /** null while checking; false shows the "system admins only" message. */
  readonly allowed = signal<boolean | null>(null);
  readonly loading = signal(false);
  readonly report = signal<UserAccessReport | null>(null);

  // View and filters
  readonly view = signal<View>('users');
  readonly userSearch = signal('');
  readonly screenSearch = signal('');
  readonly showDeactivated = signal(false);
  readonly onlyWithAccess = signal(false);
  readonly page = signal(1);
  /** Lists opened past their first LIST_PREVIEW entries. */
  readonly expanded = signal<ReadonlySet<string>>(new Set());

  private readonly cells = computed(() => {
    const map = new Map<string, UserAccessCell>();
    for (const c of this.report()?.access ?? []) map.set(key(c.userId, c.menuId), c);
    return map;
  });

  readonly deactivatedCount = computed(() => (this.report()?.users ?? []).filter(u => !u.isActive).length);

  readonly users = computed(() => {
    const term = this.userSearch().trim().toLowerCase();
    return (this.report()?.users ?? []).filter(u =>
      (this.showDeactivated() || u.isActive)
      && (!term || [u.userName, u.displayName ?? '', u.email ?? ''].some(t => t.toLowerCase().includes(term))));
  });

  readonly screens = computed(() => {
    const term = this.screenSearch().trim().toLowerCase();
    return (this.report()?.screens ?? []).filter(s =>
      !term || [s.label, s.section ?? '', ...s.subScreens].some(t => t.toLowerCase().includes(term)));
  });

  readonly userRows = computed<UserRow[]>(() => {
    const screens = this.screens();
    return this.users().map(user => {
      const row: UserRow = { user, write: [], read: [], blocked: [] };
      for (const s of screens) {
        const cell = this.cells().get(key(user.id, s.menuId));
        if (!cell) continue;
        if (cell.level === 'write') row.write.push(s);
        else if (cell.level === 'read') row.read.push(s);
        else row.blocked.push({ item: s, cell });
      }
      return row;
    });
  });

  readonly pageCount = computed(() => Math.max(1, Math.ceil(this.userRows().length / USERS_PER_PAGE)));

  readonly pagedUserRows = computed(() => {
    const page = Math.min(this.page(), this.pageCount());
    return this.userRows().slice((page - 1) * USERS_PER_PAGE, page * USERS_PER_PAGE);
  });

  readonly screenGroups = computed(() => {
    const users = this.users();
    const rows: ScreenRow[] = this.screens().map(screen => {
      const row: ScreenRow = { screen, write: [], read: [], blocked: [] };
      for (const u of users) {
        const cell = this.cells().get(key(u.id, screen.menuId));
        if (!cell) continue;
        if (cell.level === 'write') row.write.push(u);
        else if (cell.level === 'read') row.read.push(u);
        else row.blocked.push({ item: u, cell });
      }
      return row;
    }).filter(r => !this.onlyWithAccess() || r.write.length + r.read.length > 0);
    return groupScreens(rows);
  });

  readonly totals = computed(() => {
    const rows = this.userRows();
    return {
      users: rows.length,
      screens: this.screens().length,
      write: rows.reduce((n, r) => n + r.write.length, 0),
      read: rows.reduce((n, r) => n + r.read.length, 0)
    };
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
    this.api.get().subscribe({
      next: r => { this.report.set(r); this.loading.set(false); },
      error: err => {
        this.loading.set(false);
        if (err?.status === 403) this.allowed.set(false);
        else this.notify.error(err?.error?.message ?? 'Could not load the User Access Report.');
      }
    });
  }

  setView(v: View): void { this.view.set(v); }

  /** Filters that change the user list go back to page 1. */
  setUserSearch(value: string): void { this.userSearch.set(value); this.page.set(1); }
  setShowDeactivated(value: boolean): void { this.showDeactivated.set(value); this.page.set(1); }

  goTo(page: number): void {
    if (page >= 1 && page <= this.pageCount()) this.page.set(page);
  }

  isExpanded(id: string): boolean { return this.expanded().has(id); }

  toggleExpanded(id: string): void {
    this.expanded.update(current => {
      const next = new Set(current);
      if (next.has(id)) next.delete(id); else next.add(id);
      return next;
    });
  }

  /** The first LIST_PREVIEW entries, or all of them once opened. */
  shown<T>(list: T[], id: string): T[] {
    return this.isExpanded(id) ? list : list.slice(0, LIST_PREVIEW);
  }

  blockedTip(cell: UserAccessCell): string {
    if (cell.level === 'hidden') return 'Menu hidden from this user';
    return `Permission says ${LEVEL_LABELS[cell.granted]}, but: ${cell.note ?? 'blocked'}`;
  }

  exportCsv(): void {
    const r = this.report();
    if (!r) return;
    const blob = new Blob(['\uFEFF' + toAccessCsv(r)], { type: 'text/csv;charset=utf-8' });
    const link = document.createElement('a');
    link.href = URL.createObjectURL(blob);
    link.download = `user-access-report-${toDateInput(new Date())}.csv`;
    link.click();
    URL.revokeObjectURL(link.href);
    this.notify.success('Exported the User Access Report.');
  }
}
