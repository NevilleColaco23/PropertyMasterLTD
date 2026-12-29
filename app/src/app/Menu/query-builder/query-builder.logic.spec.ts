import { HttpErrorResponse, HttpHeaders } from '@angular/common/http';
import {
  ConditionChoice, GroupChoices, QueryChoices, buildRequest, countedAs, describeQuery, formatValue, groupColumns, hotelsNotSelected, includesCancelled, leaveOutCancelled, limitSplitOf, localToday, readProblem, rowsOf, sameChoices, savedChoices,
  sortOf, startingChoices, suggestedChoices, withComparison, withMode
} from './query-builder.logic';
import { testCatalog, testCatalogForAdmins, testCatalogWithMore } from './query-builder.testing';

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

  describe('groups and totals', () => {
    const grouped = (groups: Partial<GroupChoices> = {}, over: Partial<QueryChoices> = {}): QueryChoices => ({
      ...choose({ conditions: [], ...over }), grouped: true,
      groups: { by: [{ field: 'state', by: null }], totals: [{ kind: 'count', field: null }, { kind: 'sum', field: 'owed' }], sortField: null, sortDirection: 'asc', ...groups }
    });
    const say = (choices: QueryChoices) => describeQuery(catalog, choices);

    it('the sentence says the groups, the totals and what money is kept apart by', () => {
      expect(say(grouped())).toBe('Bookings by status, with count and sum of unpaid balance, separately for each currency');
      expect(say(grouped({ by: [{ field: 'arrival', by: 'month' }, { field: 'state', by: null }], totals: [{ kind: 'count', field: null }], sortField: 'count', sortDirection: 'desc' },
        { conditions: [cond('state', 'any', 'a')] }))).toBe('Bookings by month of check-in and status, with count, where status is Booked, sorted by count (descending)');
      expect(say(grouped({ by: [{ field: 'money', by: null }] }))).toBe('Bookings by currency, with count and sum of unpaid balance');
      expect(say({ ...withMode(catalog, startingChoices(catalog.dataSets[1]), true), groups: { by: [{ field: 'kind', by: null }], totals: [{ kind: 'average', field: 'rate' }], sortField: null, sortDirection: 'asc' } }))
        .toBe('Rooms by room type, with average of nightly rate, separately for each property');
    });

    it('the request has the groups and totals and no columns; a list has neither', () => {
      const request = buildRequest(catalog, grouped({ sortField: 'sum_owed', sortDirection: 'desc' }), [5], '2026-03-15', 25);
      expect(request.columns).toEqual([]);
      expect(request.groupBy).toEqual([{ field: 'state', by: null }]);
      expect(request.totals).toEqual([{ kind: 'count', field: null }, { kind: 'sum', field: 'owed' }]);
      expect([request.sortField, request.sortDirection]).toEqual(['sum_owed', 'desc']);
      expect('groupBy' in buildRequest(catalog, choose(), [5], '2026-03-15', 25)).toBeFalse();
    });

    it('the other mode is kept, but only the one on screen counts', () => {
      const list = withMode(catalog, grouped(), false);
      expect(list.columns).toEqual(['room', 'who', 'arrival', 'owed']);
      expect(savedChoices(catalog, list).groupBy).toBeUndefined();
      expect(withMode(catalog, list, true).groups).toEqual(grouped().groups);
      expect(sameChoices(catalog, list, choose({ conditions: [] }))).toBeTrue();
      expect(sameChoices(catalog, list, grouped())).toBeFalse();
    });

    it('a suggestion or saved query with groups opens as groups, and still has columns for a list', () => {
      const saved = savedChoices(catalog, grouped());
      const opened = suggestedChoices({ ...saved, conditions: [] });
      expect(sameChoices(catalog, opened, grouped())).toBeTrue();
      expect(withMode(catalog, opened, false).columns.length).toBeGreaterThan(0);
    });

    it('knows the columns, and the usual order: dates as they come, others by the first total', () => {
      expect(groupColumns(catalog, grouped()).map(c => `${c.key}: ${c.label}`)).toEqual(['state: Status', 'money: Currency', 'count: Count', 'sum_owed: Sum of unpaid balance']);
      expect(sortOf(catalog, grouped())).toEqual({ field: 'count', direction: 'desc' });
      expect(sortOf(catalog, grouped({ by: [{ field: 'arrival', by: 'week' }] }))).toEqual({ field: 'arrival', direction: 'asc' });
    });

    it('cancelled bookings are left out with a condition, but not where it would add rows', () => {
      expect(includesCancelled(catalog, grouped())).toBeTrue();
      expect(includesCancelled(catalog, choose({ conditions: [] }))).toBeFalse();   // a list
      const without = leaveOutCancelled(catalog, grouped({}, { match: 'any', conditions: [cond('nights', 'gt', '2')] }))!;
      expect(without.match).toBe('all');
      expect(without.conditions.map(c => [c.field, c.comparison, ...c.values])).toEqual([['nights', 'gt', '2'], ['state', 'not', 'c']]);
      expect(includesCancelled(catalog, without)).toBeFalse();
      expect(leaveOutCancelled(catalog, grouped({}, { match: 'any', conditions: [cond('nights', 'gt', '2'), cond('room', 'none')] }))).toBeNull();
    });
  });

  describe('only the first N', () => {
    const say = (over: Partial<QueryChoices>, per?: string | null) => describeQuery(catalog, choose(over), per);
    const booked = [cond('state', 'any', 'a')];
    const top = (over: Partial<GroupChoices> = {}, limit = '3'): QueryChoices => ({
      ...choose({ conditions: [], limit }), grouped: true,
      groups: { by: [{ field: 'state', by: null }], totals: [{ kind: 'sum', field: 'owed' }], sortField: null, sortDirection: 'asc', ...over }
    });

    it('a list says how many, and the order that decides which', () => {
      expect(say({ limit: '2', conditions: booked })).toBe('The first 2 bookings where status is Booked, sorted by check-in');
      expect(say({ limit: '10', conditions: [], sortField: null })).toBe('The first 10 bookings, newest first');
      expect(say({ limit: '1000', conditions: [] })).toContain(`The first ${(1000).toLocaleString()} bookings`);
      expect(say({ limit: ' ', conditions: booked })).toBe('Bookings where status is Booked, sorted by check-in');
      expect(say({ limit: 'x', conditions: booked })).toContain('The first … bookings where');
    });

    it('one reads naturally', () => {
      expect(say({ limit: '1', conditions: booked })).toBe('The first booking where status is Booked, sorted by check-in');
      expect(say({ limit: '1', conditions: [], sortField: 'owed', sortDirection: 'desc' })).toBe('The first booking for each currency, sorted by unpaid balance (descending)');
      expect(describeQuery(catalog, top({}, '1'), null)).toBe('The first group: bookings by status, with sum of unpaid balance, sorted by sum of unpaid balance (descending)');
    });

    it('amounts say "for each currency" or "for each hotel", unless the result has only one', () => {
      const byAmount = { limit: '5', conditions: [], sortField: 'owed', sortDirection: 'desc' as const };
      expect(say(byAmount)).toBe('The first 5 bookings for each currency, sorted by unpaid balance (descending)');
      expect(say(byAmount, 'money')).toContain('for each currency');
      expect(say(byAmount, null)).toBe('The first 5 bookings, sorted by unpaid balance (descending)');

      const rooms: QueryChoices = { ...startingChoices(catalog.dataSets[1]), limit: '3', sortField: 'rate' };
      expect(describeQuery(catalog, rooms, 'hotel')).toBe('The first 3 rooms for each hotel, sorted by nightly rate');
      expect(describeQuery(catalog, rooms, null)).toBe('The first 3 rooms, sorted by nightly rate');
    });

    it('groups say it once, with their usual order', () => {
      expect(describeQuery(catalog, top())).toBe('The first 3 groups for each currency: bookings by status, with sum of unpaid balance, sorted by sum of unpaid balance (descending)');
      expect(describeQuery(catalog, top(), null)).not.toContain('each');
      expect(describeQuery(catalog, top({ totals: [{ kind: 'count', field: null }] }))).toBe('The first 3 groups: bookings by status, with count, sorted by count (descending)');
    });

    it('knows when the API counts it for each currency', () => {
      const count = { kind: 'count', field: null }, sum = { kind: 'sum', field: 'owed' }, money = { field: 'money', by: null };
      const per = (choices: QueryChoices) => limitSplitOf(catalog, choices)?.key;
      expect(per(top())).toBe('money');
      expect(per(top({ totals: [count, sum] }))).withContext('by count, but one row for each currency').toBe('money');
      expect(per(top({ by: [money], totals: [count, sum] }))).withContext('counts can rank currencies').toBeUndefined();
      expect(per(top({ by: [money], totals: [sum] }))).toBe('money');
      expect(per(top({}, ''))).toBeUndefined();
      expect(per(choose({ limit: '2' }))).toBeUndefined();
    });

    it('is sent and saved as a number, and not at all when empty; the API gets to see what is wrong', () => {
      const limitOf = (limit?: string) => buildRequest(catalog, choose({ limit }), [5], '2026-03-15', 25).limit;
      expect([limitOf('2'), limitOf(' 30 '), limitOf('2.5'), limitOf('1e2'), limitOf('-1')]).toEqual([2, 30, '2.5', '1e2', '-1']);
      expect('limit' in buildRequest(catalog, choose({ limit: '' }), [5], '2026-03-15', 25)).toBeFalse();
      expect(savedChoices(catalog, choose({ limit: '2' })).limit).toBe(2);

      const opened = suggestedChoices({ ...savedChoices(catalog, top()), conditions: [] });
      expect(opened.limit).toBe('3');
      expect(sameChoices(catalog, opened, top())).toBeTrue();
      expect(sameChoices(catalog, opened, top({}, '4'))).toBeFalse();
      expect(sameChoices(catalog, opened, top({}, ''))).toBeFalse();
      expect(suggestedChoices({ ...savedChoices(catalog, choose()), conditions: [], limit: null }).limit).withContext('saved before there was a limit').toBeUndefined();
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

  describe('data about the whole system', () => {
    const admin = testCatalogForAdmins(), data = admin.dataSets.find(s => s.key === 'activity')!;
    const of = (over: Partial<QueryChoices> = {}): QueryChoices => ({ ...startingChoices(data), sortField: null, ...over });
    const period = cond('time', 'last', '7');

    it('the sentence says that the period applies, also with "any"', () => {
      expect(describeQuery(admin, of({ match: 'any', conditions: [cond('user', 'is', 'ann'), period, cond('done', 'yes')] })))
        .toBe('Activity where time (UTC) is in the last 7 days and any of these is true: user is “ann”; success is yes');
      expect(describeQuery(admin, of({ match: 'any', conditions: [cond('user', 'is', 'ann'), period] })))
        .toBe('Activity where user is “ann” and time (UTC) is in the last 7 days');
    });

    it('a query without a period is saved with the usual one, and is the same query', () => {
      expect(savedChoices(admin, of({ conditions: [] })).conditions).toEqual([{ field: 'time', comparison: 'last', values: [7] }]);
      expect(sameChoices(admin, of({ conditions: [] }), of({ conditions: [period] }))).toBeTrue();
      expect(sameChoices(admin, of({ conditions: [] }), of({ conditions: [cond('time', 'last', '30')] }))).toBeFalse();
      expect(savedChoices(catalog, choose({ conditions: [] })).conditions).toEqual([]);
    });

    it('a hotel that is not selected is no problem there', () => {
      expect(hotelsNotSelected(admin, 'activity', cond('hotel', 'any', '7'), [5])).toEqual([]);
      expect(hotelsNotSelected(admin, 'stays', cond('hotel', 'any', '7'), [5]).length).toBe(1);
    });

    it('counts records in words that can be counted', () => {
      expect(rowsOf(data)).toBe('activity records');
      expect(countedAs(rowsOf({ ...data, key: 'menuAccess' }), 1)).toBe('menu permission');
      expect(describeQuery(admin, of({ limit: '5', conditions: [period] }))).toContain('The first 5 activity records where');
    });

    it('shows a time without moving it to another time zone', () => {
      expect(formatValue('2026-03-15 23:59', 'datetime', null)).toBe(formatValue('2026-03-15', 'date', null) + ', 23:59');
    });
  });

  it('staff are grouped by property, not by properties', () => {
    const more = testCatalogWithMore(), staff = startingChoices(more.dataSets.find(s => s.key === 'staff')!);
    const grouped: QueryChoices = { ...staff, grouped: true, groups: { by: [{ field: 'hotel', by: null }], totals: [{ kind: 'count', field: null }], sortField: null, sortDirection: 'asc' } };
    expect(describeQuery(more, grouped)).toBe('Staff by property, with count');
    expect(groupColumns(more, grouped)[0].label).toBe('Property');
  });
});
