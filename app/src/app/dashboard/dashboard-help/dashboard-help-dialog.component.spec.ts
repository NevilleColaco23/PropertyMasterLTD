import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MAT_DIALOG_DATA, MatDialogRef } from '@angular/material/dialog';
import { WidgetLibraryItem } from '../../models/dashboard.models';
import { DashboardHelpDialogComponent, DashboardHelpData } from './dashboard-help-dialog.component';
import { HELP_SECTIONS } from './dashboard-help.content';

function lib(widgetId: string, name: string, over: Partial<WidgetLibraryItem> = {}): WidgetLibraryItem {
  return {
    widgetId, name, widgetType: 'kpi-card', description: 'From the library', icon: 'star', category: 'KPI',
    defaultSettings: {}, defaultSize: { width: 3, height: 2 }, minSize: { width: 1, height: 1 }, maxSize: { width: 12, height: 8 },
    requiredPermissions: [], isActive: true, ...over
  } as WidgetLibraryItem;
}

describe('DashboardHelpDialogComponent', () => {
  let fixture: ComponentFixture<DashboardHelpDialogComponent>;
  let closed: number;

  function create(data: DashboardHelpData) {
    closed = 0;
    TestBed.configureTestingModule({
      imports: [DashboardHelpDialogComponent],
      providers: [
        { provide: MatDialogRef, useValue: { close: () => { closed++; } } },
        { provide: MAT_DIALOG_DATA, useValue: data }
      ]
    });
    fixture = TestBed.createComponent(DashboardHelpDialogComponent);
    fixture.detectChanges();
  }

  const el = () => fixture.nativeElement as HTMLElement;
  const text = () => el().textContent ?? '';
  const type = (q: string) => { fixture.componentInstance.query = q; fixture.detectChanges(); };
  const sectionIds = () => Array.from(el().querySelectorAll('.help-section')).map(s => s.id);
  const widgetIds = () => Array.from(el().querySelectorAll('.widget-card')).map(c => c.getAttribute('data-widget'));

  const library = [
    lib('bookings-today', 'Bookings Today'),
    lib('total-rooms', 'Total Rooms'),
    lib('room-service', 'Room Service', { widgetType: 'list', category: 'Bookings', description: 'Open room-service orders' })
  ];

  describe('the guide', () => {
    beforeEach(() => create({ widgetLibrary: library, addedWidgetIds: ['total-rooms'] }));

    it('has a title and shows every section', () => {
      expect(text()).toContain('Dashboard help');
      expect(sectionIds()).toEqual(HELP_SECTIONS.map(s => 'help-' + s.id));
    });

    it('has a contents entry for each section', () => {
      const links = Array.from(el().querySelectorAll('.toc-link')).map(l => l.textContent!.trim());
      for (const s of HELP_SECTIONS) expect(links.some(l => l.includes(s.title))).withContext(s.title).toBeTrue();
    });

    it('covers how to modify a dashboard, add a dashboard and add a widget', () => {
      expect(text()).toContain('How to modify a dashboard');
      expect(text()).toContain('How to add a new dashboard');
      expect(text()).toContain('How to add a widget');
      expect(text()).toContain('Create New Dashboard');
      expect(text()).toContain('Add Widget');
    });

    it('explains the buttons in a table', () => {
      const rows = el().querySelectorAll('#help-controls tbody tr');
      expect(rows.length).toBeGreaterThanOrEqual(8);
      expect(el().querySelector('#help-controls')!.textContent).toContain('Revert');
    });

    it('lists the widgets from the library and the documented ones that are not in it', () => {
      const ids = widgetIds();
      expect(ids).toContain('bookings-today');
      expect(ids).toContain('room-service');        // added by an administrator: shows up by itself
      expect(ids).toContain('arrivals-today');      // documented but not in this library
    });

    it('says whether each widget is on this dashboard, available, or not in the library', () => {
      const card = (id: string) => el().querySelector(`.widget-card[data-widget="${id}"]`)!.textContent!;
      expect(card('total-rooms')).toContain('On this dashboard');
      expect(card('bookings-today')).toContain('Available to add');
      expect(card('arrivals-today')).toContain('Not in your widget library');
    });

    it('shows what a widget is for and how to use it', () => {
      const card = el().querySelector('.widget-card[data-widget="bookings-today"]')!.textContent!;
      expect(card).toContain('compared with yesterday');
      expect(card).toContain('Bookings Report');
    });

    it('uses the library description for a widget it has no written guide for', () => {
      expect(el().querySelector('.widget-card[data-widget="room-service"]')!.textContent).toContain('Open room-service orders');
    });

    it('scrolls to a section from the contents list', () => {
      const spy = spyOn(Element.prototype, 'scrollIntoView');
      (el().querySelectorAll('.toc-link')[2] as HTMLElement).click();
      expect(spy).toHaveBeenCalledTimes(1);
    });

    it('closes from both close buttons', () => {
      (el().querySelector('.help-header button') as HTMLElement).click();
      (el().querySelector('mat-dialog-actions button') as HTMLElement).click();
      expect(closed).toBe(2);
    });
  });

  describe('searching', () => {
    beforeEach(() => create({ widgetLibrary: library, addedWidgetIds: [] }));

    it('shows everything when the search is empty', () => {
      type('');
      expect(sectionIds().length).toBe(HELP_SECTIONS.length);
    });

    it('narrows the sections to the ones that match, and the contents list with them', () => {
      type('revert');
      const ids = sectionIds();
      expect(ids).toContain('help-controls');
      expect(ids).toContain('help-modify');
      expect(ids.length).toBeLessThan(HELP_SECTIONS.length);
      expect(el().querySelectorAll('.toc-link').length).toBe(ids.length);
    });

    it('finds a widget by what it does, and shows only the matching widgets', () => {
      type('occupied tonight');
      expect(sectionIds()).toEqual(['help-widgets']);
      expect(widgetIds()).toEqual(['occupancy-rate']);
    });

    it('shows all the widgets when the search matches the widgets section itself', () => {
      type('widgets');
      expect(widgetIds().length).toBeGreaterThan(5);
    });

    it('says so when nothing matches', () => {
      type('zzzxqv');
      expect(sectionIds()).toEqual([]);
      expect(text()).toContain('Nothing in the help matches');
    });
  });

  it('copes with no widget library (it has not loaded yet)', () => {
    create({ widgetLibrary: [], addedWidgetIds: [] });
    expect(sectionIds().length).toBe(HELP_SECTIONS.length);
    expect(widgetIds()).toContain('arrivals-today');
  });
});
