import { Component, ElementRef, Inject, ViewChild } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { MAT_DIALOG_DATA, MatDialogModule, MatDialogRef } from '@angular/material/dialog';
import { MatButtonModule } from '@angular/material/button';
import { MatIconModule } from '@angular/material/icon';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { WidgetLibraryItem } from '../../models/dashboard.models';
import {
  HELP_SECTIONS, HelpSection, WidgetGuideItem, WidgetStatus,
  buildWidgetGuide, matchesQuery, sectionText, widgetText
} from './dashboard-help.content';

export interface DashboardHelpData {
  /** The widgets in the live widget library (what the Add Widget picker shows) */
  widgetLibrary: WidgetLibraryItem[];
  /** Widget ids already on the dashboard being looked at */
  addedWidgetIds: string[];
}

const STATUS_LABEL: Record<WidgetStatus, string> = {
  'on-dashboard': 'On this dashboard',
  available: 'Available to add',
  'not-in-library': 'Not in your widget library'
};

/**
 * The Dashboard help: a contents list, a search box, step-by-step guides for changing dashboards and adding widgets,
 * and a reference of every widget with what it is for. The text lives in dashboard-help.content.ts.
 */
@Component({
  selector: 'app-dashboard-help-dialog',
  standalone: true,
  imports: [CommonModule, FormsModule, MatDialogModule, MatButtonModule, MatIconModule, MatFormFieldModule, MatInputModule],
  template: `
    <header class="help-header">
      <mat-icon class="help-header-icon">help_outline</mat-icon>
      <div class="help-title">
        <h2 mat-dialog-title>Dashboard help</h2>
        <p>How to customize your dashboard, add dashboards and widgets, and what each widget is for.</p>
      </div>
      <button mat-icon-button type="button" aria-label="Close help" (click)="close()"><mat-icon>close</mat-icon></button>
    </header>

    <div class="help-body">
      <nav class="help-toc" aria-label="Help contents">
        <mat-form-field appearance="outline" class="help-search" subscriptSizing="dynamic">
          <mat-label>Search help</mat-label>
          <input matInput type="search" [(ngModel)]="query" autocomplete="off" placeholder="e.g. add widget" />
          <mat-icon matSuffix>search</mat-icon>
        </mat-form-field>

        <ul>
          @for (s of visibleSections; track s.id) {
            <li>
              <button type="button" class="toc-link" (click)="goTo(s.id)">
                <mat-icon>{{ s.icon }}</mat-icon><span>{{ s.title }}</span>
              </button>
            </li>
          }
        </ul>
      </nav>

      <div class="help-content" #content>
        @if (!visibleSections.length) {
          <p class="nothing">Nothing in the help matches "{{ query }}". Try fewer or different words.</p>
        }

        @for (s of visibleSections; track s.id) {
          <section class="help-section" [id]="'help-' + s.id">
            <h3><mat-icon>{{ s.icon }}</mat-icon> {{ s.title }}</h3>

            @if (s.summary) { <p class="summary">{{ s.summary }}</p> }

            @if (s.steps?.length) {
              <ol class="steps">
                @for (step of s.steps; track $index) { <li>{{ step }}</li> }
              </ol>
            }

            @if (s.bullets?.length) {
              <ul class="bullets">
                @for (b of s.bullets; track $index) { <li>{{ b }}</li> }
              </ul>
            }

            @if (s.table; as t) {
              <div class="table-scroll">
                <table class="help-table">
                  <thead><tr>@for (h of t.headers; track $index) { <th>{{ h }}</th> }</tr></thead>
                  <tbody>
                    @for (row of t.rows; track $index) {
                      <tr>@for (cell of row; track $index) { <td [class.first]="$first">{{ cell }}</td> }</tr>
                    }
                  </tbody>
                </table>
              </div>
            }

            @if (s.note) { <p class="note"><mat-icon>lightbulb</mat-icon> {{ s.note }}</p> }

            @if (s.id === 'widgets') {
              <div class="widget-guide">
                @for (w of visibleWidgets; track w.id) {
                  <article class="widget-card" [attr.data-widget]="w.id">
                    <header>
                      <mat-icon class="widget-icon">{{ w.icon }}</mat-icon>
                      <div class="widget-name">
                        <strong>{{ w.name }}</strong>
                        <span class="widget-meta">{{ w.category }}@if (w.size) { · {{ w.size }} }</span>
                      </div>
                      <span class="status" [class]="'status ' + w.status">{{ statusLabel(w.status) }}</span>
                    </header>
                    <p class="purpose">{{ w.purpose }}</p>
                    @if (w.howTo.length) {
                      <ul class="how">
                        @for (h of w.howTo; track $index) { <li>{{ h }}</li> }
                      </ul>
                    }
                  </article>
                }
                @if (!visibleWidgets.length) { <p class="nothing">No widget matches "{{ query }}".</p> }
              </div>
            }
          </section>
        }
      </div>
    </div>

    <mat-dialog-actions align="end">
      <button mat-flat-button color="primary" type="button" (click)="close()">Close</button>
    </mat-dialog-actions>
  `,
  styles: [`
    :host { display: flex; flex-direction: column; height: 100%; max-height: 85vh; }

    .help-header { display: flex; align-items: center; gap: 12px; padding: 16px 12px 12px 24px; border-bottom: 1px solid #e2e8f0; }
    .help-header-icon { color: #2563eb; font-size: 28px; width: 28px; height: 28px; }
    .help-title { flex: 1; min-width: 0; }
    .help-title h2 { margin: 0; padding: 0; font-size: 20px; font-weight: 700; color: #0f172a; }
    .help-title h2::before { display: none; }
    .help-title p { margin: 2px 0 0; font-size: 13px; color: #64748b; }

    .help-body { flex: 1; min-height: 0; display: grid; grid-template-columns: 250px minmax(0, 1fr); }

    .help-toc { padding: 14px 12px; border-right: 1px solid #e2e8f0; overflow-y: auto; background: #f8fafc; }
    .help-search { width: 100%; }
    .help-toc ul { list-style: none; margin: 12px 0 0; padding: 0; }
    .toc-link {
      display: flex; align-items: center; gap: 8px; width: 100%; padding: 8px 10px; border: 0; border-radius: 8px;
      background: transparent; cursor: pointer; font: inherit; font-size: 13.5px; color: #334155; text-align: left;
    }
    .toc-link:hover { background: #e2e8f0; }
    .toc-link mat-icon { font-size: 18px; width: 18px; height: 18px; color: #64748b; flex-shrink: 0; }

    .help-content { padding: 8px 24px 24px; overflow-y: auto; scroll-behavior: smooth; }
    .help-section { padding: 18px 0; border-bottom: 1px solid #f1f5f9; }
    .help-section:last-child { border-bottom: 0; }
    .help-section h3 { display: flex; align-items: center; gap: 8px; margin: 0 0 10px; font-size: 17px; font-weight: 700; color: #0f172a; }
    .help-section h3 mat-icon { color: #2563eb; font-size: 22px; width: 22px; height: 22px; }
    .summary { margin: 0 0 10px; color: #334155; line-height: 1.55; }
    .steps, .bullets { margin: 0 0 10px; padding-left: 22px; color: #334155; line-height: 1.55; }
    .steps li, .bullets li { margin-bottom: 6px; }
    .note { display: flex; gap: 8px; align-items: flex-start; margin: 10px 0 0; padding: 10px 12px; border-radius: 8px; background: #fffaeb; color: #93370d; font-size: 13.5px; line-height: 1.5; }
    .note mat-icon { font-size: 18px; width: 18px; height: 18px; flex-shrink: 0; margin-top: 1px; }
    .nothing { color: #64748b; }

    .table-scroll { overflow-x: auto; }
    .help-table { width: 100%; border-collapse: collapse; font-size: 13.5px; }
    .help-table th { text-align: left; padding: 8px 10px; background: #f1f5f9; color: #475569; font-weight: 600; border-bottom: 1px solid #e2e8f0; }
    .help-table td { padding: 8px 10px; vertical-align: top; border-bottom: 1px solid #f1f5f9; color: #334155; line-height: 1.45; }
    .help-table td.first { font-weight: 600; color: #0f172a; white-space: nowrap; }

    .widget-guide { display: grid; grid-template-columns: repeat(auto-fill, minmax(300px, 1fr)); gap: 12px; margin-top: 12px; }
    .widget-card { border: 1px solid #e2e8f0; border-radius: 12px; padding: 14px; background: #fff; }
    .widget-card header { display: flex; align-items: flex-start; gap: 10px; }
    .widget-icon { color: #2563eb; flex-shrink: 0; }
    .widget-name { flex: 1; min-width: 0; display: flex; flex-direction: column; }
    .widget-name strong { font-size: 14.5px; color: #0f172a; }
    .widget-meta { font-size: 12px; color: #64748b; }
    .status { flex-shrink: 0; padding: 2px 8px; border-radius: 999px; font-size: 11px; font-weight: 600; white-space: nowrap; }
    .status.on-dashboard { background: #dcfce7; color: #166534; }
    .status.available { background: #dbeafe; color: #1e40af; }
    .status.not-in-library { background: #f3e8ff; color: #6b21a8; }
    .purpose { margin: 10px 0 6px; color: #334155; font-size: 13.5px; line-height: 1.5; }
    .how { margin: 0; padding-left: 18px; color: #475569; font-size: 13px; line-height: 1.5; }
    .how li { margin-bottom: 3px; }

    mat-dialog-actions { padding: 10px 20px 14px; border-top: 1px solid #e2e8f0; }

    /* Phones: the contents list becomes a row above the text */
    @media (max-width: 720px) {
      .help-body { grid-template-columns: 1fr; grid-template-rows: auto minmax(0, 1fr); }
      .help-toc { border-right: 0; border-bottom: 1px solid #e2e8f0; padding: 10px; max-height: 38vh; }
      .help-content { padding: 4px 16px 20px; }
      .help-table td.first { white-space: normal; }
    }
  `]
})
export class DashboardHelpDialogComponent {
  query = '';

  private readonly sections: HelpSection[] = HELP_SECTIONS;
  private readonly widgets: WidgetGuideItem[];

  @ViewChild('content') private content?: ElementRef<HTMLElement>;

  constructor(
    private ref: MatDialogRef<DashboardHelpDialogComponent>,
    @Inject(MAT_DIALOG_DATA) data: DashboardHelpData
  ) {
    this.widgets = buildWidgetGuide(data?.widgetLibrary ?? [], data?.addedWidgetIds ?? []);
  }

  /** The sections that match the search (all of them when it is empty). The widgets section also matches on its widgets. */
  get visibleSections(): HelpSection[] {
    return this.sections.filter(s =>
      matchesQuery(sectionText(s), this.query) || (s.id === 'widgets' && this.widgets.some(w => matchesQuery(widgetText(w), this.query)))
    );
  }

  /** The widgets that match the search. A search that matches the section itself (e.g. "widgets") shows them all. */
  get visibleWidgets(): WidgetGuideItem[] {
    const widgetsSection = this.sections.find(s => s.id === 'widgets');
    if (widgetsSection && matchesQuery(sectionText(widgetsSection), this.query)) return this.widgets;
    return this.widgets.filter(w => matchesQuery(widgetText(w), this.query));
  }

  statusLabel(status: WidgetStatus): string {
    return STATUS_LABEL[status];
  }

  goTo(sectionId: string): void {
    this.content?.nativeElement.querySelector(`#help-${sectionId}`)?.scrollIntoView({ behavior: 'smooth', block: 'start' });
  }

  close(): void {
    this.ref.close();
  }
}
