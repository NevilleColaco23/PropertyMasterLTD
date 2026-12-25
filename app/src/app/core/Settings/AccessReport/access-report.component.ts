import { Component, OnDestroy, OnInit, computed, inject, signal } from '@angular/core';
import { DatePipe, DecimalPipe } from '@angular/common';
import { firstValueFrom } from 'rxjs';
import { MatButtonModule } from '@angular/material/button';
import { MatIconModule } from '@angular/material/icon';
import { MatProgressBarModule } from '@angular/material/progress-bar';
import { MatTooltipModule } from '@angular/material/tooltip';
import { NotificationService } from '../../../services/notification.service';
import { UserAccountsService } from '../UserAccounts/user-accounts.service';
import {
  AccessReportFilters, AccessReportOptions, AccessReportPage, AccessReportRow, AccessReportService
} from './access-report.service';
import { HelpButtonComponent } from '../../../shared/help-button/help-button.component';
import { ACCESS_REPORT_HELP } from '../../../shared/page-help/admin-help.content';

export type Period = 'today' | '7d' | '30d' | 'custom';

/** The most rows one CSV export downloads. */
export const EXPORT_LIMIT = 2000;

/** yyyy-MM-dd of a date, in local time (what a date input holds). */
export function toDateInput(d: Date): string {
  const p = (n: number) => String(n).padStart(2, '0');
  return `${d.getFullYear()}-${p(d.getMonth() + 1)}-${p(d.getDate())}`;
}

/**
 * The period as UTC instants. Days are the admin's local days: "today" starts at local midnight, and a custom period
 * runs from the start of its first day to the end of its last. Null when a custom period is incomplete or reversed.
 */
export function periodRange(period: Period, now: Date, customFrom: string, customTo: string): { from: string; to: string } | null {
  const startOfDay = (d: Date) => new Date(d.getFullYear(), d.getMonth(), d.getDate());
  switch (period) {
    case 'today': return { from: startOfDay(now).toISOString(), to: now.toISOString() };
    case '7d': return { from: new Date(now.getTime() - 7 * 864e5).toISOString(), to: now.toISOString() };
    case '30d': return { from: new Date(now.getTime() - 30 * 864e5).toISOString(), to: now.toISOString() };
    case 'custom': {
      if (!customFrom || !customTo || customFrom > customTo) return null;
      const [fy, fm, fd] = customFrom.split('-').map(Number);
      const [ty, tm, td] = customTo.split('-').map(Number);
      return { from: new Date(fy, fm - 1, fd).toISOString(), to: new Date(ty, tm - 1, td + 1).toISOString() };
    }
  }
}

/** One CSV field: quoted when needed, and a leading = + - @ neutralised so a spreadsheet does not run it as a formula. */
export function csvField(value: unknown): string {
  let text = value === null || value === undefined ? '' : String(value);
  if (/^[=+\-@\t\r]/.test(text)) text = `'${text}`;
  return /[",\r\n]/.test(text) ? `"${text.replace(/"/g, '""')}"` : text;
}

export function toCsv(rows: AccessReportRow[]): string {
  const header = ['Time (UTC)', 'User', 'Property', 'Module', 'Type', 'Activity', 'Outcome', 'Error', 'Changes', 'Record', 'IP address', 'Device'];
  const lines = rows.map(r => [
    r.timestamp, r.username, r.propertyName, r.module, r.activityType, r.displayMessage || r.action,
    r.isSuccess ? 'Success' : 'Failed', r.errorMessage, r.changes,
    [r.entityType, r.entityRef].filter(Boolean).join(' '), r.ipAddress, r.device
  ].map(csvField).join(','));
  return [header.join(','), ...lines].join('\r\n');
}

/**
 * Access Report: everyone's activity log for system admins. Who did what, when, on which property, from which device
 * and IP, and whether it worked. The API makes the same admin check, so anyone else only sees a message.
 */
@Component({
  selector: 'app-access-report',
  standalone: true,
  imports: [HelpButtonComponent, DatePipe, DecimalPipe, MatButtonModule, MatIconModule, MatProgressBarModule, MatTooltipModule],
  templateUrl: './access-report.component.html',
  styleUrl: './access-report.component.css'
})
export class AccessReportComponent implements OnInit, OnDestroy {
  /** The text of the Help button. */
  readonly help = ACCESS_REPORT_HELP;

  private api = inject(AccessReportService);
  private accounts = inject(UserAccountsService);
  private notify = inject(NotificationService);
  private searchTimer: ReturnType<typeof setTimeout> | undefined;

  readonly periods: { id: Period; label: string }[] = [
    { id: 'today', label: 'Today' },
    { id: '7d', label: 'Last 7 days' },
    { id: '30d', label: 'Last 30 days' },
    { id: 'custom', label: 'Custom' }
  ];
  readonly pageSizes = [25, 50, 100, 200];

  /** null while checking; false shows the "system admins only" message. */
  readonly allowed = signal<boolean | null>(null);
  readonly loading = signal(false);
  readonly exporting = signal(false);
  readonly options = signal<AccessReportOptions>({ users: [], properties: [], modules: [], activityTypes: [] });
  readonly result = signal<AccessReportPage | null>(null);
  readonly expandedId = signal<number | null>(null);

  // Filters
  readonly period = signal<Period>('7d');
  readonly customFrom = signal(toDateInput(new Date(Date.now() - 7 * 864e5)));
  readonly customTo = signal(toDateInput(new Date()));
  readonly userId = signal<number | null>(null);
  readonly propertyId = signal<number | null>(null);
  readonly module = signal('');
  readonly activityType = signal('');
  readonly outcome = signal<'' | 'success' | 'failed'>('');
  readonly search = signal('');
  readonly page = signal(1);
  readonly pageSize = signal(50);

  readonly today = toDateInput(new Date());

  readonly hasFilters = computed(() =>
    !!(this.userId() || this.propertyId() || this.module() || this.activityType() || this.outcome() || this.search().trim()));

  readonly pageCount = computed(() => {
    const r = this.result();
    return r ? Math.max(1, Math.ceil(r.total / r.pageSize)) : 1;
  });

  readonly shownFrom = computed(() => {
    const r = this.result();
    return r && r.total > 0 ? (r.page - 1) * r.pageSize + 1 : 0;
  });

  readonly shownTo = computed(() => {
    const r = this.result();
    return r ? Math.min(r.page * r.pageSize, r.total) : 0;
  });

  ngOnInit(): void {
    // Same check the User Account Master screen uses: is the signed-in user a system admin?
    this.accounts.me().subscribe({
      next: r => {
        this.allowed.set(r.isSystemAdmin);
        if (r.isSystemAdmin) {
          this.loadOptions();
          this.load();
        }
      },
      error: () => this.allowed.set(false)
    });
  }

  ngOnDestroy(): void {
    clearTimeout(this.searchTimer);
  }

  private filters(): AccessReportFilters | null {
    const range = periodRange(this.period(), new Date(), this.customFrom(), this.customTo());
    if (!range) return null;
    return {
      ...range,
      userId: this.userId(),
      propertyId: this.propertyId(),
      module: this.module(),
      activityType: this.activityType(),
      outcome: this.outcome(),
      search: this.search()
    };
  }

  loadOptions(): void {
    this.api.options().subscribe({
      next: o => this.options.set(o),
      error: () => { /* the filters fall back to empty lists; the report itself still loads */ }
    });
  }

  load(): void {
    const filters = this.filters();
    if (!filters) {
      this.notify.error('Choose a start date on or before the end date.');
      return;
    }
    this.loading.set(true);
    this.api.page(filters, this.page(), this.pageSize()).subscribe({
      next: r => {
        this.result.set(r);
        this.page.set(r.page);
        this.expandedId.set(null);
        this.loading.set(false);
      },
      error: err => {
        this.loading.set(false);
        if (err?.status === 403) this.allowed.set(false);
        else this.notify.error(err?.error?.message ?? 'Could not load the Access Report.');
      }
    });
  }

  /** Any filter change goes back to page 1. */
  private applyFilters(): void {
    this.page.set(1);
    this.load();
  }

  setPeriod(p: Period): void {
    this.period.set(p);
    this.applyFilters();
  }

  setCustom(which: 'from' | 'to', value: string): void {
    (which === 'from' ? this.customFrom : this.customTo).set(value);
    if (this.customFrom() && this.customTo() && this.customFrom() <= this.customTo()) this.applyFilters();
  }

  setUser(value: string): void { this.userId.set(value ? Number(value) : null); this.applyFilters(); }
  setProperty(value: string): void { this.propertyId.set(value ? Number(value) : null); this.applyFilters(); }
  setModule(value: string): void { this.module.set(value); this.applyFilters(); }
  setActivityType(value: string): void { this.activityType.set(value); this.applyFilters(); }
  setOutcome(value: string): void { this.outcome.set(value as '' | 'success' | 'failed'); this.applyFilters(); }

  onSearch(value: string): void {
    this.search.set(value);
    clearTimeout(this.searchTimer);
    this.searchTimer = setTimeout(() => this.applyFilters(), 400);
  }

  clearFilters(): void {
    clearTimeout(this.searchTimer);
    this.userId.set(null);
    this.propertyId.set(null);
    this.module.set('');
    this.activityType.set('');
    this.outcome.set('');
    this.search.set('');
    this.applyFilters();
  }

  setPageSize(value: string): void {
    this.pageSize.set(Number(value));
    this.applyFilters();
  }

  goTo(page: number): void {
    if (page < 1 || page > this.pageCount() || page === this.page()) return;
    this.page.set(page);
    this.load();
  }

  toggle(row: AccessReportRow): void {
    this.expandedId.set(this.expandedId() === row.id ? null : row.id);
  }

  /** Words for an activity type: "StatusChange" → "Status change". */
  typeLabel(type: string): string {
    const words = type.replace(/([a-z])([A-Z])/g, '$1 $2').toLowerCase();
    return words.charAt(0).toUpperCase() + words.slice(1);
  }

  typeIcon(type: string): string {
    switch (type) {
      case 'Create': case 'BulkCreate': case 'DashboardCreate': return 'add_circle';
      case 'Update': case 'BulkUpdate': case 'DashboardUpdate': case 'StatusChange': return 'edit';
      case 'Delete': case 'BulkDelete': case 'DashboardDelete': return 'delete';
      case 'Login': return 'login';
      case 'Logout': return 'logout';
      case 'Export': case 'Download': return 'download';
      case 'Import': case 'Upload': return 'upload';
      case 'Email': case 'Notification': return 'mail';
      case 'ConfigChange': return 'tune';
      case 'PermissionChange': return 'admin_panel_settings';
      case 'Approve': return 'check_circle';
      case 'Reject': return 'cancel';
      default: return 'visibility';
    }
  }

  /** Downloads the report with the current filters as CSV, up to EXPORT_LIMIT rows. */
  async exportCsv(): Promise<void> {
    const filters = this.filters();
    if (!filters || this.exporting()) return;
    this.exporting.set(true);
    try {
      const rows: AccessReportRow[] = [];
      let total = 0;
      for (let page = 1; rows.length < EXPORT_LIMIT; page++) {
        const r = await firstValueFrom(this.api.page(filters, page, 200));
        total = r.total;
        rows.push(...r.rows);
        if (r.rows.length < 200) break;
      }
      const kept = rows.slice(0, EXPORT_LIMIT);
      const blob = new Blob(['\uFEFF' + toCsv(kept)], { type: 'text/csv;charset=utf-8' });
      const link = document.createElement('a');
      link.href = URL.createObjectURL(blob);
      link.download = `access-report-${toDateInput(new Date())}.csv`;
      link.click();
      URL.revokeObjectURL(link.href);
      if (total > EXPORT_LIMIT) {
        this.notify.success(`Exported the newest ${EXPORT_LIMIT.toLocaleString()} of ${total.toLocaleString()} rows. Narrow the filters to export the rest.`);
      } else {
        this.notify.success(`Exported ${kept.length.toLocaleString()} row${kept.length === 1 ? '' : 's'}.`);
      }
    } catch (err: any) {
      this.notify.error(err?.error?.message ?? 'The export did not work. Please try again.');
    } finally {
      this.exporting.set(false);
    }
  }
}
