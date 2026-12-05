import { Component, Inject, OnInit } from '@angular/core';
import { CommonModule } from '@angular/common';
import { MatDialogModule, MAT_DIALOG_DATA, MatDialogRef } from '@angular/material/dialog';
import { MatButtonModule } from '@angular/material/button';
import { MatIconModule } from '@angular/material/icon';
import { MatTooltipModule } from '@angular/material/tooltip';
import { FormsModule } from '@angular/forms';
import { WidgetLibraryItem } from '../../models/dashboard.models';

export interface WidgetPickerDialogData {
  availableWidgets: WidgetLibraryItem[];
  addedWidgetIds: string[];
}

@Component({
  selector: 'app-widget-picker-dialog',
  standalone: true,
  imports: [CommonModule, MatDialogModule, MatButtonModule, MatIconModule, MatTooltipModule, FormsModule],
  template: `
    <div class="head">
      <span class="head-icon"><mat-icon>dashboard_customize</mat-icon></span>
      <div class="head-text">
        <h2>Add a widget</h2>
        <p>{{ availableCount }} of {{ data.availableWidgets.length }} widgets can still be added to this dashboard.</p>
      </div>
      <button mat-icon-button type="button" class="close" (click)="cancel()" aria-label="Close"><mat-icon>close</mat-icon></button>
    </div>

    <div class="tools">
      <label class="search">
        <mat-icon>search</mat-icon>
        <input type="search" [(ngModel)]="searchTerm" (ngModelChange)="filterWidgets()"
               placeholder="Search by name, description or category" aria-label="Search widgets" cdkFocusInitial />
        @if (searchTerm) {
          <button type="button" class="clear" (click)="searchTerm = ''; filterWidgets()" aria-label="Clear search"><mat-icon>close</mat-icon></button>
        }
      </label>
      <div class="chips" role="group" aria-label="Filter by category">
        @for (c of categories; track c) {
          <button type="button" class="chip" [class.active]="selectedCategory === c" [attr.aria-pressed]="selectedCategory === c"
                  (click)="selectedCategory = c; filterWidgets()">
            @if (c !== 'all') { <span class="dot" [style.background]="getCategoryColor(c)"></span> }
            {{ c === 'all' ? 'All' : c }}
            <span class="chip-count">{{ countFor(c) }}</span>
          </button>
        }
      </div>
    </div>

    <mat-dialog-content class="body">
      @if (filteredWidgets.length) {
        <div class="grid">
          @for (widget of filteredWidgets; track widget.widgetId) {
            @let added = isWidgetAdded(widget.widgetId);
            <button type="button" class="card" [class.added]="added" [disabled]="added"
                    [style.--c]="getCategoryColor(widget.category)" (click)="selectWidget(widget)"
                    [attr.aria-label]="added ? widget.name + ', already on the dashboard' : 'Add ' + widget.name">
              <span class="card-icon"><mat-icon>{{ widget.icon }}</mat-icon></span>
              <span class="card-body">
                <span class="card-title">
                  <span class="name">{{ widget.name }}</span>
                  @if (added) {
                    <span class="added-tag"><mat-icon>check</mat-icon> Added</span>
                  } @else {
                    <mat-icon class="add-icon">add_circle</mat-icon>
                  }
                </span>
                <span class="desc" [matTooltip]="widget.description" matTooltipShowDelay="600">{{ widget.description }}</span>
                <span class="meta">
                  <span class="cat">{{ widget.category }}</span>
                  <span class="type">{{ widget.widgetType }}</span>
                </span>
              </span>
            </button>
          }
        </div>
      } @else {
        <div class="empty">
          <mat-icon>search_off</mat-icon>
          <p>No widgets match{{ searchTerm ? ' "' + searchTerm + '"' : '' }}.</p>
          <button mat-button type="button" (click)="resetFilters()">Clear filters</button>
        </div>
      }
    </mat-dialog-content>

    <div class="foot">
      <span class="hint">Click a widget to add it. You can move and resize it afterwards.</span>
      <button mat-button type="button" (click)="cancel()">Cancel</button>
    </div>
  `,
  styles: [`
    :host {
      display: flex; flex-direction: column; max-height: 86vh; color: #101828;
      --muted: #667085; --line: #eaecf0; --line-2: #f2f4f7; --brand: #1d4ed8; --brand-soft: #eff4ff;
    }

    /* Header */
    .head { display: flex; align-items: center; gap: 14px; padding: 20px 20px 12px 24px; }
    .head-icon { display: grid; place-items: center; flex: 0 0 44px; width: 44px; height: 44px; border-radius: 12px;
                 background: linear-gradient(135deg, #3b82f6, #1d4ed8); color: #fff; box-shadow: 0 6px 14px rgba(29, 78, 216, 0.25); }
    .head-text { flex: 1; min-width: 0; }
    .head h2 { margin: 0; font-size: 19px; font-weight: 700; }
    .head p { margin: 2px 0 0; font-size: 13px; color: var(--muted); }
    .close { color: var(--muted); }

    /* Search and category chips */
    .tools { display: flex; flex-direction: column; gap: 12px; padding: 4px 24px 16px; border-bottom: 1px solid var(--line); }
    .search { display: flex; align-items: center; gap: 8px; height: 42px; padding: 0 8px 0 12px; border: 1px solid var(--line);
              border-radius: 10px; background: #fcfcfd; }
    .search:focus-within { border-color: var(--brand); box-shadow: 0 0 0 3px var(--brand-soft); }
    .search > mat-icon { color: var(--muted); font-size: 20px; width: 20px; height: 20px; }
    .search input { flex: 1; min-width: 0; border: none; outline: none; background: transparent; font: inherit; font-size: 14px; color: inherit; }
    .search input::-webkit-search-cancel-button { display: none; }
    .clear { display: grid; place-items: center; width: 28px; height: 28px; border: none; border-radius: 50%; background: transparent;
             color: var(--muted); cursor: pointer; }
    .clear:hover { background: var(--line-2); }
    .clear mat-icon { font-size: 18px; width: 18px; height: 18px; }

    .chips { display: flex; flex-wrap: wrap; gap: 6px; }
    .chip { display: inline-flex; align-items: center; gap: 6px; padding: 5px 10px; border: 1px solid var(--line); border-radius: 999px;
            background: #fff; font: inherit; font-size: 12.5px; font-weight: 600; color: #344054; cursor: pointer; }
    .chip:hover { background: var(--line-2); }
    .chip.active { background: var(--brand-soft); border-color: #c7d7fe; color: var(--brand); }
    .dot { width: 8px; height: 8px; border-radius: 50%; }
    .chip-count { min-width: 18px; padding: 0 5px; border-radius: 999px; background: var(--line-2); font-size: 11px; line-height: 18px; text-align: center; }
    .chip.active .chip-count { background: #fff; }

    /* Widget grid */
    .body.mat-mdc-dialog-content { padding: 16px 24px; max-height: none; flex: 1; overflow-y: auto; background: #fafbfc; }
    .grid { display: grid; grid-template-columns: repeat(auto-fill, minmax(260px, 1fr)); gap: 12px; }

    .card { display: flex; align-items: flex-start; gap: 12px; padding: 14px; border: 1px solid var(--line); border-radius: 12px;
            background: #fff; font: inherit; text-align: left; color: inherit; cursor: pointer;
            transition: border-color .15s, box-shadow .15s, transform .15s; }
    .card:hover:not(:disabled), .card:focus-visible { border-color: color-mix(in srgb, var(--c) 45%, white);
            box-shadow: 0 6px 16px rgba(16, 24, 40, 0.08); transform: translateY(-1px); outline: none; }
    .card:focus-visible { box-shadow: 0 0 0 3px color-mix(in srgb, var(--c) 25%, white); }

    .card-icon { display: grid; place-items: center; flex: 0 0 40px; width: 40px; height: 40px; border-radius: 10px;
                 background: color-mix(in srgb, var(--c) 12%, white); color: var(--c); }
    .card-icon mat-icon { font-size: 22px; width: 22px; height: 22px; }

    .card-body { display: flex; flex-direction: column; gap: 4px; flex: 1; min-width: 0; }
    .card-title { display: flex; align-items: center; justify-content: space-between; gap: 8px; }
    .name { font-size: 14.5px; font-weight: 600; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
    .add-icon { flex: 0 0 auto; font-size: 20px; width: 20px; height: 20px; color: #d0d5dd; transition: color .15s; }
    .card:hover:not(:disabled) .add-icon { color: var(--c); }

    .desc { font-size: 12.5px; line-height: 1.45; color: var(--muted); display: -webkit-box; -webkit-line-clamp: 2;
            -webkit-box-orient: vertical; overflow: hidden; min-height: calc(2 * 1.45em); }
    .meta { display: flex; align-items: center; gap: 8px; margin-top: 4px; }
    .cat { padding: 2px 8px; border-radius: 999px; font-size: 11px; font-weight: 600;
           background: color-mix(in srgb, var(--c) 12%, white); color: color-mix(in srgb, var(--c) 80%, black); }
    .type { font-size: 11px; color: #98a2b3; text-transform: uppercase; letter-spacing: .04em; }

    /* Already on the dashboard: still readable, just not clickable */
    .card.added { cursor: default; background: #f9fafb; }
    .card.added .card-icon { filter: grayscale(0.6); opacity: .7; }
    .card.added .name { color: #475467; }
    .added-tag { display: inline-flex; align-items: center; gap: 2px; flex: 0 0 auto; padding: 1px 8px 1px 5px; border-radius: 999px;
                 background: #ecfdf3; color: #027a48; font-size: 11px; font-weight: 600; }
    .added-tag mat-icon { font-size: 14px; width: 14px; height: 14px; }

    .empty { display: flex; flex-direction: column; align-items: center; padding: 40px 16px; color: var(--muted); text-align: center; }
    .empty mat-icon { font-size: 40px; width: 40px; height: 40px; color: #98a2b3; }
    .empty p { margin: 8px 0 4px; }

    /* Footer */
    .foot { display: flex; align-items: center; gap: 12px; padding: 12px 16px 12px 24px; border-top: 1px solid var(--line); }
    .hint { flex: 1; font-size: 12.5px; color: var(--muted); }

    @media (max-width: 600px) {
      .head { padding: 16px 12px 8px 16px; }
      .tools { padding: 4px 16px 12px; }
      .body.mat-mdc-dialog-content { padding: 12px 16px; }
      .grid { grid-template-columns: 1fr; }
      .hint { display: none; }
    }
  `]
})
export class WidgetPickerDialogComponent implements OnInit {
  searchTerm = '';
  selectedCategory = 'all';
  filteredWidgets: WidgetLibraryItem[] = [];
  /** 'all' plus every category in the library, so new categories (e.g. Location) get a chip too. */
  categories: string[] = ['all'];
  availableCount = 0;

  constructor(
    public dialogRef: MatDialogRef<WidgetPickerDialogComponent>,
    @Inject(MAT_DIALOG_DATA) public data: WidgetPickerDialogData
  ) {}

  ngOnInit(): void {
    const preferred = ['KPI', 'Analytics', 'Bookings', 'Staff', 'Activity'];
    const found = Array.from(new Set(this.data.availableWidgets.map(w => w.category).filter(Boolean)));
    found.sort((a, b) => {
      const ia = preferred.indexOf(a), ib = preferred.indexOf(b);
      return (ia < 0 ? 99 : ia) - (ib < 0 ? 99 : ib) || a.localeCompare(b);
    });
    this.categories = ['all', ...found];
    this.availableCount = this.data.availableWidgets.filter(w => !this.isWidgetAdded(w.widgetId)).length;
    this.filterWidgets();
  }

  filterWidgets(): void {
    let filtered = [...this.data.availableWidgets];

    if (this.selectedCategory !== 'all') {
      filtered = filtered.filter(w => w.category === this.selectedCategory);
    }

    if (this.searchTerm) {
      const term = this.searchTerm.toLowerCase();
      filtered = filtered.filter(w =>
        w.name.toLowerCase().includes(term) ||
        w.description.toLowerCase().includes(term) ||
        w.category.toLowerCase().includes(term)
      );
    }

    // Alphabetical by name; widgets already on the dashboard stay in place and are marked "Added".
    this.filteredWidgets = filtered.sort((a, b) => (a.name || '').localeCompare(b.name || '', undefined, { sensitivity: 'base' }));
  }

  countFor(category: string): number {
    return category === 'all'
      ? this.data.availableWidgets.length
      : this.data.availableWidgets.filter(w => w.category === category).length;
  }

  resetFilters(): void {
    this.searchTerm = '';
    this.selectedCategory = 'all';
    this.filterWidgets();
  }

  isWidgetAdded(widgetId: string): boolean {
    return this.data.addedWidgetIds.includes(widgetId);
  }

  selectWidget(widget: WidgetLibraryItem): void {
    if (this.isWidgetAdded(widget.widgetId)) return;
    this.dialogRef.close(widget);
  }

  cancel(): void {
    this.dialogRef.close();
  }

  getCategoryColor(category: string): string {
    const colors: { [key: string]: string } = {
      'KPI': '#1976d2',
      'Analytics': '#9c27b0',
      'Bookings': '#ff9800',
      'Activity': '#4caf50',
      'Staff': '#0369a1',
      'Location': '#0f766e'
    };
    return colors[category] || '#757575';
  }
}
