import { Catalog, CatalogField, FieldType, QueryResult } from './query-builder.service';

/** Made-up catalog and answers for the Query Builder specs, in the shape the API gives them. */

const field = (key: string, label: string, type: FieldType, over: Partial<CatalogField> = {}): CatalogField =>
  ({ key, label, type, canFilter: true, canSort: true, isProperty: false, choices: [], ...over });

export function testCatalog(): Catalog {
  const hotels = field('hotel', 'Property', 'choice', { isProperty: true, choices: [{ key: '5', label: 'Sea View' }, { key: '7', label: 'Alpine Lodge' }] });
  const numbers: Catalog['comparisons']['number'] = [
    { key: 'eq', label: '=', values: 'one', sentence: 'is {0}' },
    { key: 'gt', label: '>', values: 'one', sentence: 'is more than {0}' },
    { key: 'between', label: 'between', values: 'two', sentence: 'is between {0} and {1}' }
  ];
  return {
    dataSets: [
      {
        key: 'stays', label: 'Bookings', currencyField: 'money',
        fields: [
          field('room', 'Room', 'text'), hotels,
          field('who', 'Guest name', 'text', { canFilter: false, canSort: false }),
          field('arrival', 'Check-in', 'date'), field('nights', 'Nights', 'number'),
          field('state', 'Status', 'choice', { choices: [{ key: 'a', label: 'Booked' }, { key: 'b', label: 'Checked in' }] }),
          field('owed', 'Unpaid balance', 'currency'), field('money', 'Currency', 'text')
        ],
        defaults: { columns: ['room', 'who', 'arrival', 'owed'], conditions: [{ field: 'arrival', comparison: 'month', values: [] }], sortField: 'arrival', sortDirection: 'asc' }
      },
      {
        key: 'rooms', label: 'Rooms', currencyField: null, fields: [field('code', 'Room code', 'text'), hotels],
        defaults: { columns: ['code'], conditions: [], sortField: null, sortDirection: 'asc' }
      }
    ],
    comparisons: {
      text: [{ key: 'is', label: 'is', values: 'one', sentence: 'is {0}' }, { key: 'has', label: 'contains', values: 'one', sentence: 'contains {0}' }, { key: 'none', label: 'is empty', values: 'none', sentence: 'is empty' }],
      number: numbers, currency: numbers,
      date: [
        { key: 'on', label: 'on', values: 'one', sentence: 'is on {0}' }, { key: 'month', label: 'this month', values: 'none', sentence: 'is this month' },
        { key: 'last', label: 'last N days', values: 'days', sentence: 'is in the last {0} days' }
      ],
      choice: [{ key: 'any', label: 'is any of', values: 'list', sentence: 'is {0}' }],
      boolean: [{ key: 'yes', label: 'is yes', values: 'none', sentence: 'is yes' }]
    },
    limits: { maxColumns: 20, maxConditions: 10, maxListValues: 50, maxTextLength: 200, maxPageSize: 100 }
  };
}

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
