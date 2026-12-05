import { ChangeDetectorRef, Component, Input, OnInit } from '@angular/core';
import { CommonModule, DatePipe } from '@angular/common';
import { Router } from '@angular/router';
import { MatIconModule } from '@angular/material/icon';
import { MatButtonModule } from '@angular/material/button';
import { MatTooltipModule } from '@angular/material/tooltip';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import {
  StaffDashboard, StaffDashboardPerson, StaffMasterService, StaffShiftGroup
} from '../../core/Settings/StaffMaster/staff-master.service';

/** Which staff widget to draw. Each is its own entry in the widget library (widgetType staff-shifts, ...). */
export type StaffWidgetView = 'shifts' | 'overview' | 'new-starters';

const VIEWS: Record<StaffWidgetView, { title: string; icon: string; tint: string; ink: string }> = {
  shifts: { title: 'Staff by shift', icon: 'schedule', tint: '#e0f2fe', ink: '#0369a1' },
  overview: { title: 'Team overview', icon: 'groups', tint: '#ede9fe', ink: '#6d28d9' },
  'new-starters': { title: 'New starters', icon: 'person_add', tint: '#dcfce7', ink: '#15803d' }
};

/** An icon and colour per usual shift name; any other shift gets the clock. */
const SHIFT_STYLE: Record<string, { icon: string; color: string }> = {
  morning: { icon: 'wb_sunny', color: '#f59e0b' },
  afternoon: { icon: 'light_mode', color: '#f97316' },
  evening: { icon: 'wb_twilight', color: '#8b5cf6' },
  night: { icon: 'bedtime', color: '#4338ca' },
  'split shift': { icon: 'call_split', color: '#0d9488' },
  'on-call': { icon: 'phone_in_talk', color: '#e11d48' },
  rotating: { icon: 'autorenew', color: '#0284c7' }
};

/**
 * The dashboard's staff widgets: Staff by Shift, Team Overview and New Starters. They read GET Staff/dashboard, which
 * applies the same access as Staff Master (the Staff menu, the user's own properties), so someone without Staff access
 * sees a short "no access" note instead of names.
 */
@Component({
  selector: 'app-staff-widget',
  standalone: true,
  imports: [CommonModule, DatePipe, MatIconModule, MatButtonModule, MatTooltipModule, MatProgressSpinnerModule],
  template: `
    <div class="sw">
      <header class="sw-header">
        <span class="sw-badge" [style.background]="meta.tint" [style.color]="meta.ink"><mat-icon>{{ meta.icon }}</mat-icon></span>
        <div class="sw-title">
          <span class="sw-name">{{ meta.title }}</span>
          <span class="sw-sub">{{ subtitle() }}</span>
        </div>
        <button mat-icon-button class="sw-icon-btn" matTooltip="Open Staff Master" (click)="openStaff()" aria-label="Open Staff Master">
          <mat-icon>open_in_new</mat-icon>
        </button>
        <button mat-icon-button class="sw-icon-btn" matTooltip="Refresh" (click)="load()" [disabled]="loading" aria-label="Refresh">
          <mat-icon>refresh</mat-icon>
        </button>
      </header>

      <div class="sw-body">
        @if (denied) {
          <div class="sw-empty">
            <mat-icon>lock</mat-icon>
            <p>You need access to Staff to see this widget.</p>
            <span class="sw-hint">Ask an administrator to give you the Staff menu in Menu Access Management.</span>
          </div>
        } @else if (error) {
          <div class="sw-empty">
            <mat-icon>error_outline</mat-icon>
            <p>Couldn't load staff.</p>
            <button mat-stroked-button (click)="load()">Try again</button>
          </div>
        } @else if (!data) {
          <div class="sw-empty"><mat-spinner diameter="28"></mat-spinner></div>
        } @else {
          @switch (view) {

            <!-- ===== Staff by shift ===== -->
            @case ('shifts') {
              @if (!data.shifts.length) {
                <div class="sw-empty"><mat-icon>badge</mat-icon><p>No active staff at the selected properties.</p></div>
              } @else {
                <div class="sw-chips" role="group" aria-label="Show one shift">
                  <button type="button" class="sw-chip" [class.active]="shiftFilter === null" (click)="shiftFilter = null">
                    All <span class="sw-chip-count">{{ data.active }}</span>
                  </button>
                  @for (g of data.shifts; track g.shift) {
                    <button type="button" class="sw-chip" [class.active]="shiftFilter === g.shift" (click)="shiftFilter = g.shift">
                      <mat-icon [style.color]="shiftStyle(g.shift).color">{{ shiftStyle(g.shift).icon }}</mat-icon>
                      {{ shiftLabel(g.shift) }} <span class="sw-chip-count">{{ g.count }}</span>
                    </button>
                  }
                </div>
                @for (g of visibleShifts(); track g.shift) {
                  <section class="sw-group">
                    <h4 class="sw-group-head">
                      <mat-icon [style.color]="shiftStyle(g.shift).color">{{ shiftStyle(g.shift).icon }}</mat-icon>
                      {{ shiftLabel(g.shift) }}
                      <span class="sw-group-count">{{ g.count }}</span>
                    </h4>
                    <ul class="sw-list">
                      @for (p of g.people; track p.staffId) {
                        <li class="sw-row">
                          <span class="sw-avatar" [style.background]="shiftStyle(g.shift).color">{{ initials(p) }}</span>
                          <span class="sw-main">
                            <span class="sw-person">{{ p.name }}</span>
                            <span class="sw-meta">{{ jobLine(p) }}</span>
                          </span>
                        </li>
                      }
                    </ul>
                  </section>
                }
              }
            }

            <!-- ===== Team overview ===== -->
            @case ('overview') {
              <div class="sw-stats">
                <div class="sw-stat"><span class="sw-stat-value">{{ data.active }}</span><span class="sw-stat-label">Active staff</span></div>
                <div class="sw-stat"><span class="sw-stat-value">{{ data.shifts.length ? shiftCount() : 0 }}</span><span class="sw-stat-label">Shifts covered</span></div>
                <div class="sw-stat" [class.warn]="noShiftCount() > 0">
                  <span class="sw-stat-value">{{ noShiftCount() }}</span><span class="sw-stat-label">Without a shift</span>
                </div>
                <div class="sw-stat muted"><span class="sw-stat-value">{{ data.inactive }}</span><span class="sw-stat-label">Inactive</span></div>
              </div>

              @if (data.active) {
                <h4 class="sw-section">Shift coverage</h4>
                <div class="sw-bar" role="img" [attr.aria-label]="coverageLabel()">
                  @for (g of data.shifts; track g.shift) {
                    <span class="sw-bar-seg" [style.flex]="g.count" [style.background]="shiftStyle(g.shift).color"
                          [matTooltip]="shiftLabel(g.shift) + ': ' + g.count"></span>
                  }
                </div>
                <div class="sw-legend">
                  @for (g of data.shifts; track g.shift) {
                    <span><i [style.background]="shiftStyle(g.shift).color"></i>{{ shiftLabel(g.shift) }} {{ g.count }}</span>
                  }
                </div>

                <h4 class="sw-section">By department</h4>
                <ul class="sw-deps">
                  @for (d of data.departments; track d.department) {
                    <li>
                      <span class="sw-dep-name">{{ d.department || 'No department' }}</span>
                      <span class="sw-dep-track"><span class="sw-dep-fill" [style.width.%]="100 * d.count / maxDepartment()"></span></span>
                      <span class="sw-dep-count">{{ d.count }}</span>
                      @if (d.withoutShift) {
                        <mat-icon class="sw-dep-warn" [matTooltip]="d.withoutShift + ' without a shift'">warning_amber</mat-icon>
                      }
                    </li>
                  }
                </ul>
              } @else {
                <div class="sw-empty small"><p>No active staff at the selected properties.</p></div>
              }
            }

            <!-- ===== New starters ===== -->
            @case ('new-starters') {
              @if (!data.newStarters.length) {
                <div class="sw-empty"><mat-icon>person_add_disabled</mat-icon><p>Nobody has joined in the last 90 days.</p></div>
              } @else {
                <ul class="sw-list">
                  @for (p of data.newStarters; track p.staffId) {
                    <li class="sw-row">
                      <span class="sw-avatar" [style.background]="'#16a34a'">{{ initials(p) }}</span>
                      <span class="sw-main">
                        <span class="sw-person">{{ p.name }}</span>
                        <span class="sw-meta">{{ jobLine(p) }}{{ p.shift ? ' · ' + p.shift : '' }}</span>
                      </span>
                      <span class="sw-when" [class.future]="daysFromToday(p.hireDate) > 0"
                            [matTooltip]="(p.hireDate | date:'d MMM y':'UTC') ?? ''">{{ startLabel(p) }}</span>
                    </li>
                  }
                </ul>
              }
            }
          }
        }
      </div>
    </div>
  `,
  styles: [`
    :host { display: block; height: 100%; width: 100%; }
    .sw { height: 100%; display: flex; flex-direction: column; box-sizing: border-box; color: #101828; }

    .sw-header { display: flex; align-items: center; gap: 10px; padding: 18px 16px 10px 20px; }
    .sw-badge { display: inline-flex; align-items: center; justify-content: center; width: 40px; height: 40px; border-radius: 10px; flex-shrink: 0; }
    .sw-badge mat-icon { font-size: 22px; width: 22px; height: 22px; }
    .sw-title { flex: 1; min-width: 0; display: flex; flex-direction: column; }
    .sw-name { font-size: 15px; font-weight: 700; line-height: 1.3; }
    .sw-sub { font-size: 12px; font-weight: 500; color: #667085; margin-top: 2px; }
    .sw-icon-btn { width: 32px; height: 32px; padding: 4px; color: #667085; opacity: .55; transition: opacity .15s ease; }
    .sw:hover .sw-icon-btn { opacity: 1; }
    .sw-icon-btn mat-icon { font-size: 18px; width: 18px; height: 18px; }

    .sw-body { flex: 1; min-height: 0; overflow-y: auto; padding: 0 16px 14px; }

    /* Shift chips */
    .sw-chips { display: flex; flex-wrap: wrap; gap: 6px; margin: 2px 0 10px; }
    .sw-chip { display: inline-flex; align-items: center; gap: 4px; padding: 3px 9px; border: 1px solid #eaecf0; border-radius: 999px;
               background: #fff; font: inherit; font-size: 12px; font-weight: 600; color: #344054; cursor: pointer; }
    .sw-chip:hover { background: #f2f4f7; }
    .sw-chip.active { background: #eff4ff; border-color: #c7d7fe; color: #1d4ed8; }
    .sw-chip mat-icon { font-size: 15px; width: 15px; height: 15px; }
    .sw-chip-count { min-width: 16px; padding: 0 4px; border-radius: 999px; background: #f2f4f7; font-size: 11px; line-height: 16px; text-align: center; }
    .sw-chip.active .sw-chip-count { background: #fff; }

    /* Groups and rows */
    .sw-group + .sw-group { margin-top: 8px; }
    .sw-group-head { display: flex; align-items: center; gap: 6px; margin: 0; padding: 6px 4px; font-size: 12px; font-weight: 700;
                     color: #475467; text-transform: uppercase; letter-spacing: .03em; }
    .sw-group-head mat-icon { font-size: 16px; width: 16px; height: 16px; }
    .sw-group-count { margin-left: auto; font-weight: 600; color: #98a2b3; }
    .sw-list { list-style: none; margin: 0; padding: 0; }
    .sw-row { display: flex; align-items: center; gap: 10px; padding: 7px 4px; border-top: 1px solid #f2f4f7; }
    .sw-row:first-child { border-top: none; }
    .sw-avatar { display: grid; place-items: center; flex: 0 0 30px; width: 30px; height: 30px; border-radius: 50%;
                 color: #fff; font-size: 11.5px; font-weight: 700; letter-spacing: .02em; }
    .sw-main { flex: 1; min-width: 0; display: flex; flex-direction: column; }
    .sw-person { font-size: 13.5px; font-weight: 600; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
    .sw-meta { font-size: 12px; color: #667085; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
    .sw-when { flex-shrink: 0; padding: 2px 9px; border-radius: 999px; font-size: 12px; font-weight: 600; color: #15803d; background: #dcfce7; }
    .sw-when.future { color: #1e40af; background: #dbeafe; }

    /* Overview */
    .sw-stats { display: grid; grid-template-columns: repeat(auto-fit, minmax(90px, 1fr)); gap: 8px; margin-bottom: 12px; }
    .sw-stat { display: flex; flex-direction: column; padding: 10px 12px; border-radius: 10px; background: #f9fafb; border: 1px solid #f2f4f7; }
    .sw-stat-value { font-size: 22px; font-weight: 700; line-height: 1.1; font-variant-numeric: tabular-nums; }
    .sw-stat-label { font-size: 11.5px; color: #667085; margin-top: 2px; }
    .sw-stat.warn { background: #fffaeb; border-color: #fef0c7; }
    .sw-stat.warn .sw-stat-value { color: #b54708; }
    .sw-stat.muted .sw-stat-value { color: #98a2b3; }
    .sw-section { margin: 12px 0 6px; font-size: 12px; font-weight: 700; color: #475467; text-transform: uppercase; letter-spacing: .03em; }
    .sw-bar { display: flex; height: 10px; border-radius: 999px; overflow: hidden; gap: 2px; background: #f2f4f7; }
    .sw-bar-seg { min-width: 4px; }
    .sw-legend { display: flex; flex-wrap: wrap; gap: 4px 12px; margin-top: 8px; font-size: 12px; color: #475467; }
    .sw-legend i { display: inline-block; width: 8px; height: 8px; margin-right: 5px; border-radius: 50%; }
    .sw-deps { list-style: none; margin: 0; padding: 0; }
    .sw-deps li { display: grid; grid-template-columns: minmax(80px, 1.2fr) 2fr 28px 18px; align-items: center; gap: 8px; padding: 5px 0; font-size: 13px; }
    .sw-dep-name { overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
    .sw-dep-track { height: 8px; border-radius: 999px; background: #f2f4f7; overflow: hidden; }
    .sw-dep-fill { display: block; height: 100%; border-radius: 999px; background: #8b5cf6; }
    .sw-dep-count { text-align: right; font-weight: 600; font-variant-numeric: tabular-nums; }
    .sw-dep-warn { font-size: 16px; width: 16px; height: 16px; color: #f79009; }

    .sw-empty { height: 100%; min-height: 120px; display: flex; flex-direction: column; align-items: center; justify-content: center;
                gap: 6px; text-align: center; color: #667085; }
    .sw-empty.small { min-height: 60px; }
    .sw-empty mat-icon { font-size: 32px; width: 32px; height: 32px; color: #98a2b3; }
    .sw-empty p { margin: 0; font-size: 14px; }
    .sw-hint { font-size: 12px; color: #98a2b3; max-width: 260px; }
  `]
})
export class StaffWidgetComponent implements OnInit {
  @Input() view: StaffWidgetView = 'shifts';
  @Input() settings: any = {};

  data: StaffDashboard | null = null;
  loading = false;
  error = false;
  denied = false;
  /** The one shift shown on Staff by Shift; null = all. */
  shiftFilter: string | null = null;

  constructor(private staff: StaffMasterService, private router: Router, private cdr: ChangeDetectorRef) {}

  get meta() { return VIEWS[this.view] ?? VIEWS.shifts; }

  ngOnInit(): void {
    this.load();
  }

  load(): void {
    this.loading = true;
    this.error = false;
    this.staff.dashboard(this.selectedPropertyIds()).subscribe({
      next: res => {
        this.data = res;
        this.denied = false;
        if (this.shiftFilter !== null && !res.shifts.some(g => g.shift === this.shiftFilter)) this.shiftFilter = null;
        this.loading = false;
        this.cdr.detectChanges();
      },
      error: err => {
        this.denied = err?.status === 403;
        this.error = !this.denied;
        this.loading = false;
        this.cdr.detectChanges();
      }
    });
  }

  subtitle(): string {
    if (this.denied) return 'No access';
    if (!this.data) return this.loading ? 'Loading...' : '';
    const d = this.data;
    switch (this.view) {
      case 'shifts': return d.active ? `${d.active} active across ${this.shiftCount()} ${this.shiftCount() === 1 ? 'shift' : 'shifts'}` : 'No active staff';
      case 'overview': return `${d.active} active · ${d.departments.length} ${d.departments.length === 1 ? 'department' : 'departments'}`;
      default: return d.newStarters.length ? `${d.newStarters.length} in the last 90 days` : 'Last 90 days';
    }
  }

  visibleShifts(): StaffShiftGroup[] {
    const shifts = this.data?.shifts ?? [];
    return this.shiftFilter === null ? shifts : shifts.filter(g => g.shift === this.shiftFilter);
  }

  /** Shifts that have someone on them ("no shift" doesn't count). */
  shiftCount(): number { return (this.data?.shifts ?? []).filter(g => g.shift).length; }
  noShiftCount(): number { return this.data?.shifts.find(g => !g.shift)?.count ?? 0; }
  maxDepartment(): number { return Math.max(1, ...(this.data?.departments ?? []).map(d => d.count)); }

  coverageLabel(): string {
    return 'Shift coverage: ' + (this.data?.shifts ?? []).map(g => `${this.shiftLabel(g.shift)} ${g.count}`).join(', ');
  }

  shiftLabel(shift: string): string { return shift || 'No shift'; }

  shiftStyle(shift: string): { icon: string; color: string } {
    if (!shift) return { icon: 'help_outline', color: '#98a2b3' };
    return SHIFT_STYLE[shift.toLowerCase()] ?? { icon: 'schedule', color: '#64748b' };
  }

  initials(p: StaffDashboardPerson): string {
    const parts = p.name.split(/\s+/).filter(Boolean);
    return ((parts[0]?.[0] ?? '') + (parts.length > 1 ? parts[parts.length - 1][0] : '')).toUpperCase() || '?';
  }

  jobLine(p: StaffDashboardPerson): string {
    return [p.position, p.department].filter(Boolean).join(' · ') || 'No position set';
  }

  /** Whole days from today (UTC) to the date: negative = in the past. */
  daysFromToday(date: string | null): number {
    if (!date) return 0;
    const d = new Date(date);
    const now = new Date();
    const today = Date.UTC(now.getUTCFullYear(), now.getUTCMonth(), now.getUTCDate());
    const day = Date.UTC(d.getUTCFullYear(), d.getUTCMonth(), d.getUTCDate());
    return Math.round((day - today) / 86400000);
  }

  startLabel(p: StaffDashboardPerson): string {
    const days = this.daysFromToday(p.hireDate);
    if (days === 0) return 'Starts today';
    if (days > 0) return `Starts in ${days}d`;
    return -days < 14 ? `${-days}d ago` : `${Math.round(-days / 7)}w ago`;
  }

  openStaff(): void {
    this.router.navigate(['/propertyLanding/staff-master']);
  }

  private selectedPropertyIds(): number[] {
    try {
      const stored = localStorage.getItem('selectedPropertyIds');
      return stored ? (JSON.parse(stored) as number[]) : [];
    } catch {
      return [];
    }
  }
}
