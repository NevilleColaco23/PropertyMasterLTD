import { WidgetLibraryItem } from '../../models/dashboard.models';
import {
  HELP_SECTIONS, WIDGET_GUIDE, buildWidgetGuide, matchesQuery, sectionText, widgetText
} from './dashboard-help.content';

function lib(over: Partial<WidgetLibraryItem> & { widgetId: string }): WidgetLibraryItem {
  return {
    widgetType: 'kpi-card', name: over.widgetId, description: 'From the library', icon: 'star', category: 'KPI',
    defaultSettings: {}, defaultSize: { width: 3, height: 2 }, minSize: { width: 1, height: 1 }, maxSize: { width: 12, height: 8 },
    requiredPermissions: [], isActive: true, ...over
  } as WidgetLibraryItem;
}

describe('Dashboard help content', () => {
  describe('the written help', () => {
    it('has every topic the page needs: customize, new dashboard, add widget, remove, default, widgets, tabs, problems, admin', () => {
      const ids = HELP_SECTIONS.map(s => s.id);
      for (const id of ['overview', 'controls', 'modify', 'new-dashboard', 'add-widget', 'remove-widget', 'default', 'widgets', 'other-tabs', 'tips', 'admin']) {
        expect(ids).toContain(id);
      }
    });

    it('has unique section ids, each with a title and an icon', () => {
      const ids = HELP_SECTIONS.map(s => s.id);
      expect(new Set(ids).size).toBe(ids.length);
      for (const s of HELP_SECTIONS) {
        expect(s.title.length).toBeGreaterThan(0);
        expect(s.icon.length).toBeGreaterThan(0);
      }
    });

    it('explains every button in the dashboard header', () => {
      const controls = HELP_SECTIONS.find(s => s.id === 'controls')!.table!;
      const names = controls.rows.map(r => r[0]);
      for (const button of ['Dashboard', 'Customize', 'Save', 'Save As', 'Cancel', 'Revert', 'Add Widget', 'Star', 'Bin', 'Transparent', 'Tiled dashboard', 'Help']) {
        expect(names.some(n => n.includes(button))).withContext(button).toBeTrue();
      }
      // every row has a cell for each column
      for (const row of controls.rows) expect(row.length).toBe(controls.headers.length);
    });

    it('gives each table row a cell per column in the problems table too', () => {
      const tips = HELP_SECTIONS.find(s => s.id === 'tips')!.table!;
      for (const row of tips.rows) expect(row.length).toBe(tips.headers.length);
    });

    it('describes each widget in the guide, with an id, a purpose and something to do with it', () => {
      const ids = WIDGET_GUIDE.map(w => w.id);
      expect(new Set(ids).size).toBe(ids.length);
      for (const w of WIDGET_GUIDE) {
        expect(w.purpose.length).withContext(w.id).toBeGreaterThan(10);
        expect(w.howTo.length).withContext(w.id).toBeGreaterThan(0);
      }
    });

    it('covers the widgets the dashboard ships with', () => {
      const ids = WIDGET_GUIDE.map(w => w.id);
      for (const id of ['total-properties', 'total-rooms', 'bookings-today', 'occupancy-rate', 'revenue-chart', 'recent-activity',
        'booking-calendar', 'activity-stream', 'needs-confirmation', 'arrivals-today', 'departures-today']) {
        expect(ids).toContain(id);
      }
    });
  });

  describe('buildWidgetGuide', () => {
    it('lists the widgets in the library, with the written guide when there is one', () => {
      const items = buildWidgetGuide([lib({ widgetId: 'bookings-today', name: 'Bookings Today' })], []);
      const w = items.find(i => i.id === 'bookings-today')!;

      expect(w.purpose).toBe(WIDGET_GUIDE.find(g => g.id === 'bookings-today')!.purpose);
      expect(w.howTo.length).toBeGreaterThan(0);
      expect(w.status).toBe('available');
    });

    it('shows the size of a widget from the library, and none for one that is not in it', () => {
      const items = buildWidgetGuide([lib({ widgetId: 'bookings-today', defaultSize: { width: 4, height: 4 } })], []);
      expect(items.find(i => i.id === 'bookings-today')!.size).toBe('4 wide x 4 tall');
      expect(items.find(i => i.id === 'total-rooms')!.size).toBe('');
    });

    it('marks a widget already on the dashboard', () => {
      const items = buildWidgetGuide([lib({ widgetId: 'total-rooms' }), lib({ widgetId: 'bookings-today' })], ['total-rooms']);
      expect(items.find(i => i.id === 'total-rooms')!.status).toBe('on-dashboard');
      expect(items.find(i => i.id === 'bookings-today')!.status).toBe('available');
    });

    it('flags a documented widget that is not in the library, so people know to ask for it', () => {
      const items = buildWidgetGuide([lib({ widgetId: 'bookings-today' })], []);
      expect(items.find(i => i.id === 'arrivals-today')!.status).toBe('not-in-library');
    });

    it('still shows a documented widget as on the dashboard even if it is no longer in the library', () => {
      const items = buildWidgetGuide([], ['arrivals-today']);
      expect(items.find(i => i.id === 'arrivals-today')!.status).toBe('on-dashboard');
    });

    it('includes a widget an administrator added later, using its library description', () => {
      const items = buildWidgetGuide([lib({ widgetId: 'room-service', name: 'Room Service', widgetType: 'list', description: 'Open room-service orders', category: 'Bookings' })], []);
      const w = items.find(i => i.id === 'room-service')!;

      expect(w.name).toBe('Room Service');
      expect(w.purpose).toBe('Open room-service orders');
      expect(w.howTo).toEqual([]);
    });

    it('falls back to a line about the kind of widget when a new widget has no description', () => {
      const items = buildWidgetGuide([lib({ widgetId: 'x-kpi', description: '', widgetType: 'kpi-card' })], []);
      expect(items.find(i => i.id === 'x-kpi')!.purpose).toContain('key number');
    });

    it('never leaves a widget without some description', () => {
      const items = buildWidgetGuide([lib({ widgetId: 'mystery', description: '', widgetType: 'something-new' })], []);
      expect(items.find(i => i.id === 'mystery')!.purpose).toBe('No description yet.');
    });

    it('prefers the name from the library (it may have been renamed)', () => {
      const items = buildWidgetGuide([lib({ widgetId: 'bookings-today', name: 'Today\'s Bookings' })], []);
      expect(items.find(i => i.id === 'bookings-today')!.name).toBe('Today\'s Bookings');
    });

    it('lists each widget once, even when it is in both the library and the guide', () => {
      const items = buildWidgetGuide(WIDGET_GUIDE.map(g => lib({ widgetId: g.id })), []);
      const ids = items.map(i => i.id);
      expect(new Set(ids).size).toBe(ids.length);
      expect(items.length).toBe(WIDGET_GUIDE.length);
    });

    it('groups by category (KPI, Analytics, Bookings, Activity, then others), by name within a category', () => {
      const items = buildWidgetGuide([lib({ widgetId: 'zzz', name: 'Zed', category: 'Misc' })], []);
      const categories = items.map(i => i.category);

      expect(categories.indexOf('KPI')).toBeLessThan(categories.indexOf('Analytics'));
      expect(categories.indexOf('Analytics')).toBeLessThan(categories.indexOf('Bookings'));
      expect(categories.indexOf('Bookings')).toBeLessThan(categories.indexOf('Activity'));
      expect(categories.indexOf('Activity')).toBeLessThan(categories.indexOf('Misc'));

      const kpiNames = items.filter(i => i.category === 'KPI').map(i => i.name);
      expect(kpiNames).toEqual([...kpiNames].sort((a, b) => a.localeCompare(b)));
    });
  });

  describe('searching', () => {
    it('matches when every word appears somewhere, in any order, ignoring case', () => {
      expect(matchesQuery('How to Add a Widget', 'widget add')).toBeTrue();
      expect(matchesQuery('How to Add a Widget', 'ADD')).toBeTrue();
    });

    it('does not match when a word is missing', () => {
      expect(matchesQuery('How to Add a Widget', 'add chart')).toBeFalse();
    });

    it('matches everything when nothing is typed', () => {
      expect(matchesQuery('anything', '')).toBeTrue();
      expect(matchesQuery('anything', '   ')).toBeTrue();
    });

    it('searches the whole of a section, including its steps and table', () => {
      const modify = HELP_SECTIONS.find(s => s.id === 'modify')!;
      expect(matchesQuery(sectionText(modify), 'grip icon')).toBeTrue();
      const controls = HELP_SECTIONS.find(s => s.id === 'controls')!;
      expect(matchesQuery(sectionText(controls), 'revert')).toBeTrue();
    });

    it('searches a widget by its name, category or what it does', () => {
      const w = buildWidgetGuide([], []).find(i => i.id === 'occupancy-rate')!;
      expect(matchesQuery(widgetText(w), 'occupancy')).toBeTrue();
      expect(matchesQuery(widgetText(w), 'kpi')).toBeTrue();
      expect(matchesQuery(widgetText(w), 'last week')).toBeTrue();
    });
  });
});
