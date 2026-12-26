import { HttpErrorResponse, HttpHeaders } from '@angular/common/http';
import { ConditionChoice, QueryChoices, buildRequest, describeQuery, localToday, readProblem, startingChoices, withComparison } from './query-builder.logic';
import { testCatalog } from './query-builder.testing';

describe('Query Builder logic', () => {
  const catalog = testCatalog();
  const cond = (field: string, comparison: string, ...values: string[]): ConditionChoice => ({ id: 1, field, comparison, values });
  const choose = (over: Partial<QueryChoices> = {}): QueryChoices => ({ ...startingChoices(catalog.dataSets[0]), ...over });

  it('starts with what the API says', () => {
    const start = startingChoices(catalog.dataSets[0]);
    expect(start.columns).toEqual(['room', 'who', 'arrival', 'owed']);
    expect(start.conditions.map(c => [c.field, c.comparison])).toEqual([['arrival', 'month']]);
    expect(start.sortField).toBe('arrival');
  });

  it('the request holds exactly the choices, with numbers as numbers and text as text', () => {
    const request = buildRequest(catalog, choose({
      match: 'any', sortField: 'nights', sortDirection: 'desc',
      conditions: [cond('room', 'is', '101'), cond('nights', 'between', '2', '5'), cond('arrival', 'last', '7'), cond('state', 'any', 'a', 'b')]
    }), [5, 7], '2026-03-15', 50);

    expect(request).toEqual({
      dataSet: 'stays', columns: ['room', 'who', 'arrival', 'owed'], match: 'any',
      conditions: [
        { field: 'room', comparison: 'is', values: ['101'] }, { field: 'nights', comparison: 'between', values: [2, 5] },
        { field: 'arrival', comparison: 'last', values: [7] }, { field: 'state', comparison: 'any', values: ['a', 'b'] }
      ],
      sortField: 'nights', sortDirection: 'desc', page: 1, pageSize: 50, propertyIds: [5, 7], localDate: '2026-03-15'
    });
  });

  it('"any" is only sent when there is something to choose between, and an empty number is not sent as 0', () => {
    const request = buildRequest(catalog, choose({ match: 'any', conditions: [cond('nights', 'eq', '')] }), [], '2026-03-15', 25);
    expect(request.match).toBe('all');
    expect(request.conditions[0].values).toEqual(['']);
  });

  it('another comparison keeps the value only when it needs the same kind', () => {
    expect(withComparison(catalog, 'stays', cond('nights', 'eq', '3'), 'gt').values).toEqual(['3']);
    expect(withComparison(catalog, 'stays', cond('nights', 'eq', '3'), 'between').values).toEqual(['', '']);
    expect(withComparison(catalog, 'stays', cond('arrival', 'on', '2026-01-01'), 'last').values).toEqual(['']);
    expect(withComparison(catalog, 'stays', cond('room', 'is', 'x'), 'none').values).toEqual([]);
  });

  describe('sentence', () => {
    const say = (over: Partial<QueryChoices>) => describeQuery(catalog, choose(over));

    it('reads as one plain sentence', () => {
      expect(say({ conditions: [cond('state', 'any', 'a'), cond('owed', 'gt', '100')] }))
        .toBe('Bookings where status is Booked and unpaid balance is more than 100, sorted by check-in');
    });

    it('describes the start, several choices, match any, a descending sort and no conditions', () => {
      expect(describeQuery(catalog, choose())).toBe('Bookings where check-in is this month, sorted by check-in');
      expect(say({ conditions: [cond('state', 'any', 'a', 'b')], sortField: null })).toBe('Bookings where status is Booked or Checked in');
      expect(say({ match: 'any', conditions: [cond('nights', 'between', '2', '5'), cond('room', 'none')], sortDirection: 'desc' }))
        .toBe('Bookings where any of these is true: nights is between 2 and 5; room is empty, sorted by check-in (descending)');
      expect(say({ conditions: [], sortField: null })).toBe('Bookings');
      expect(say({ conditions: [cond('arrival', 'last', '1')], sortField: null })).toBe('Bookings where check-in is in the last 1 day');
    });

    it('shows a gap for a value that is still missing, and typed text as it is', () => {
      expect(say({ conditions: [cond('room', 'is', '')], sortField: null })).toBe('Bookings where room is …');
      expect(say({ conditions: [cond('state', 'any')], sortField: null })).toBe('Bookings where status is …');
      expect(say({ conditions: [cond('room', 'is', '$& {1}')], sortField: null })).toBe('Bookings where room is “$& {1}”');
    });
  });

  it('uses the local day, not the UTC day', () => {
    expect(localToday(new Date(2026, 2, 5, 0, 5))).toBe('2026-03-05');
    expect(localToday(new Date(2026, 2, 5, 23, 55))).toBe('2026-03-05');
  });

  it('reads the API answers: a condition, a timeout, too many requests, no access and anything else', () => {
    const failed = (status: number, error: unknown = null, headers = {}) => readProblem(new HttpErrorResponse({ status, error, headers: new HttpHeaders(headers) }));
    expect(failed(400, { errors: { 'conditions[2]': ['Condition 2 (Nights): enter a number.'] } }).conditions).toEqual({ 2: 'Condition 2 (Nights): enter a number.' });
    expect(failed(400, { errors: { query: ['This query took too long.'] } }).message).toBe('This query took too long.');
    expect(failed(429, null, { 'Retry-After': '20' }).message).toContain('20 seconds');
    expect(failed(429).message).toContain('a minute');
    expect(failed(403, { message: 'You do not have access to Guests.' }).message).toBe('You do not have access to Guests.');
    expect(failed(500).message).toContain('try again');
  });
});
