import { Catalog, CatalogField, FieldType, QueryResult, Suggestion } from './query-builder.service';

/** Made-up catalog and answers for the Query Builder specs, in the shape the API gives them. */

const field = (key: string, label: string, type: FieldType, over: Partial<CatalogField> = {}): CatalogField =>
  ({ key, label, type, canFilter: true, canSort: true, canGroup: false, canTotal: false, isProperty: false, choices: [], ...over });

export function testCatalog(): Catalog {
  const hotels = field('hotel', 'Property', 'choice', { isProperty: true, canGroup: true, choices: [{ key: '5', label: 'Sea View' }, { key: '7', label: 'Alpine Lodge' }] });
  const numbers: Catalog['comparisons']['number'] = [
    { key: 'eq', label: '=', values: 'one', sentence: 'is {0}', excludes: false },
    { key: 'gt', label: '>', values: 'one', sentence: 'is more than {0}', excludes: false },
    { key: 'between', label: 'between', values: 'two', sentence: 'is between {0} and {1}', excludes: false }
  ];
  return {
    dataSets: [
      {
        key: 'stays', label: 'Bookings', currencyField: 'money', splitField: 'money', splitNote: null,
        withoutCancelled: { field: 'state', comparison: 'not', values: ['c'] }, examples: ['Arrivals this month', 'Long stays'],
        fields: [
          field('room', 'Room', 'text'), hotels,
          field('who', 'Guest name', 'text', { canFilter: false, canSort: false }),
          field('arrival', 'Check-in', 'date', { canGroup: true }), field('nights', 'Nights', 'number', { canGroup: true, canTotal: true }),
          field('state', 'Status', 'choice', { canGroup: true, choices: [{ key: 'a', label: 'Booked' }, { key: 'b', label: 'Checked in' }, { key: 'c', label: 'Cancelled' }] }),
          field('owed', 'Unpaid balance', 'currency', { canTotal: true }), field('money', 'Currency', 'text', { canGroup: true })
        ],
        defaults: { columns: ['room', 'who', 'arrival', 'owed'], conditions: [{ field: 'arrival', comparison: 'month', values: [] }], sortField: 'arrival', sortDirection: 'asc' }
      },
      {
        key: 'rooms', label: 'Rooms', currencyField: null, splitField: 'hotel', splitNote: 'Room rates have no currency.', withoutCancelled: null, examples: ['All rooms', 'One too many'],
        fields: [field('code', 'Room code', 'text'), hotels, field('kind', 'Room type', 'text', { canGroup: true }), field('rate', 'Nightly rate', 'currency', { canTotal: true })],
        defaults: { columns: ['code'], conditions: [], sortField: null, sortDirection: 'asc' }
      }
    ],
    comparisons: {
      text: [{ key: 'is', label: 'is', values: 'one', sentence: 'is {0}', excludes: false }, { key: 'has', label: 'contains', values: 'one', sentence: 'contains {0}', excludes: false }, { key: 'none', label: 'is empty', values: 'none', sentence: 'is empty', excludes: false }],
      number: numbers, currency: numbers,
      date: [
        { key: 'on', label: 'on', values: 'one', sentence: 'is on {0}', excludes: false }, { key: 'month', label: 'this month', values: 'none', sentence: 'is this month', excludes: false },
        { key: 'last', label: 'last N days', values: 'days', sentence: 'is in the last {0} days', excludes: false }
      ],
      choice: [{ key: 'any', label: 'is any of', values: 'list', sentence: 'is {0}', excludes: false }, { key: 'not', label: 'is none of', values: 'list', sentence: 'is not {0}', excludes: true }],
      boolean: [{ key: 'yes', label: 'is yes', values: 'none', sentence: 'is yes', excludes: false }]
    },
    totals: [{ key: 'count', label: 'Count' }, { key: 'sum', label: 'Sum' }, { key: 'average', label: 'Average' }],
    periods: [{ key: 'day', label: 'Day' }, { key: 'week', label: 'Week' }, { key: 'month', label: 'Month' }],
    limits: { maxGroupFields: 2, maxTotals: 5, maxGroups: 1000, maxColumns: 20, maxConditions: 10, maxListValues: 50, maxTextLength: 200, maxPageSize: 100, maxLimit: 1000 }
  };
}

/** The catalog with staff, room blocks and properties too. */
export function testCatalogWithMore(): Catalog {
  const catalog = testCatalog(), hotels = catalog.dataSets[0].fields.find(f => f.isProperty)!;
  const none = { currencyField: null, splitField: null, splitNote: null, withoutCancelled: null, examples: [] };
  const defaults = { columns: ['name'], conditions: [], sortField: null, sortDirection: 'asc' as const };
  catalog.dataSets.push(
    { ...none, key: 'staff', label: 'Staff', defaults, fields: [
      field('name', 'First name', 'text'), field('team', 'Department', 'choice', { canGroup: true, choices: [{ key: '1', label: 'Kitchen' }] }),
      { ...hotels, label: 'Properties', groupLabel: 'Property', canSort: false, groupNote: 'A person of two hotels is counted in each of them.' }] },
    { ...none, key: 'roomBlocks', label: 'Room blocks', defaults: { ...defaults, columns: ['room', 'start'] },
      withoutCancelled: { field: 'state', comparison: 'any', values: ['active'] }, leftOutRows: 'Removed room blocks', fields: [
      field('room', 'Room', 'text', { canGroup: true }), field('start', 'Start', 'date', { canGroup: true }), field('nights', 'Nights', 'number', { canTotal: true }), hotels,
      field('state', 'Status', 'choice', { canGroup: true, choices: [{ key: 'active', label: 'Active' }, { key: 'removed', label: 'Removed' }] })] },
    { ...none, key: 'properties', label: 'Properties', defaults: { ...defaults, columns: ['hotel'] }, fields: [{ ...hotels, label: 'Name' }, field('rooms', 'Rooms', 'number', { canTotal: true })] }
  );
  return catalog;
}

/** The catalog of a system admin, with activity as it is there: about the whole system and always with a period. */
export function testCatalogForAdmins(): Catalog {
  const catalog = testCatalog(), hotels = catalog.dataSets[0].fields.find(f => f.isProperty)!;
  catalog.dataSets.push({
    key: 'activity', label: 'Activity', currencyField: null, splitField: null, splitNote: null, withoutCancelled: null, examples: [],
    scopeNote: 'This data covers the whole system. The selected hotels do not narrow it.', periodField: 'time',
    fields: [field('time', 'Time (UTC)', 'date', { canGroup: true }), field('user', 'User', 'text', { canGroup: true }), { ...hotels, label: 'Property' }, field('done', 'Success', 'boolean', { canGroup: true })],
    defaults: { columns: ['time', 'user'], conditions: [{ field: 'time', comparison: 'last', values: ['7'] }], sortField: 'time', sortDirection: 'desc' }
  });
  return catalog;
}

export const testSuggestion = (query: Partial<Suggestion['query']> = {}, notUnderstood: string[] = []): Suggestion => ({
  query: {
    dataSet: 'stays', columns: ['room', 'owed'], match: 'all', conditions: [{ field: 'nights', comparison: 'gt', values: ['3'] }],
    sortField: null, sortDirection: 'asc', ...query
  },
  notUnderstood, remainingToday: 4
});

export const testResult = (over: Partial<QueryResult> = {}): QueryResult => ({
  columns: [
    { key: 'room', label: 'Room', format: 'text' }, { key: 'who', label: 'Guest name', format: 'text' },
    { key: 'arrival', label: 'Check-in', format: 'date' }, { key: 'owed', label: 'Unpaid balance', format: 'currency' }
  ],
  rows: [
    { room: '101', who: 'Ann Lee', arrival: '2026-03-10', owed: 80.5, money: 'EUR' },
    { room: '102', who: 'Bo Diaz', arrival: '2026-03-11', owed: 1200, money: 'USD' }
  ],
  total: 60, page: 1, pageSize: 25, ...over
});
