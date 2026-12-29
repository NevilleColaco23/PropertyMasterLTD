import { HelpGuideData } from '../help-guide-dialog/help-guide-dialog.component';
import * as bookings from './bookings-help.content';
import * as master from './master-help.content';
import * as admin from './admin-help.content';
import * as auth from './auth-help.content';

const REPORT_KEYS = ['revenue', 'occupancy', 'arrivals-departures', 'outstanding-payments', 'cancellations'];

const guides = [
  ...[bookings, master, admin, auth].flatMap(m => Object.values(m)).filter((v): v is HelpGuideData => typeof v === 'object' && 'sections' in v),
  { ...bookings.QUERY_BUILDER_HELP, title: 'Query Builder help for system admins', sections: [...bookings.QUERY_BUILDER_HELP.sections, ...bookings.QUERY_BUILDER_ADMIN_HELP] },
  ...REPORT_KEYS.map(bookings.reportHelpFor)
];

describe('Page help content', () => {
  it('gives every page its own title', () => {
    const titles = guides.map(g => g.title);
    expect(new Set(titles).size).toBe(titles.length);
  });

  for (const g of guides) {
    it(`${g.title}: unique section ids, no empty section, full table rows and a search example that finds something`, () => {
      expect(new Set(g.sections.map(s => s.id)).size).toBe(g.sections.length);
      for (const s of g.sections) {
        expect(s.title && s.icon && (s.summary || s.steps?.length || s.bullets?.length || s.table)).toBeTruthy();
        for (const row of s.table?.rows ?? []) expect(row.length).toBe(s.table!.headers.length);
      }
      expect(JSON.stringify(g.sections).toLowerCase()).toContain(g.searchExample);
    });
  }

  it('has general help for a report it does not know', () => {
    expect(bookings.reportHelpFor('something-new').title).toBe('Report help');
  });
});
