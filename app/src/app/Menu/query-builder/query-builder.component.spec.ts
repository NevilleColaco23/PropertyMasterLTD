import { signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, TestRequest, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import { APP_CONFIG } from '../../configuration/app.config.token';
import { of } from 'rxjs';
import { AssistantService } from '../../core/assistant/assistant.service';
import { AuthService } from '../../core/auth/services/auth.service';
import { NotificationService } from '../../services/notification.service';
import { PROPERTY_LANDING_ROUTES } from '../../property/property-landing/property-landing.routes';
import { QueryBuilderComponent } from './query-builder.component';
import { Catalog, QueryRequest, SavedQuery } from './query-builder.service';
import { QUERY_BUILDER_HELP } from '../../shared/page-help/bookings-help.content';
import { lookKey } from './looks/looks';
import { testCatalog, testCatalogForAdmins, testCatalogWithMore, testResult, testSuggestion } from './query-builder.testing';

describe('QueryBuilderComponent', () => {
  let fixture: ComponentFixture<QueryBuilderComponent>;
  let backend: HttpTestingController;
  let stored: string | null;
  /** The assistant as the app's shared service reports it. */
  let assistant: ReturnType<typeof fakeAssistant>;
  const fakeAssistant = () => ({
    available: signal(true), checked: signal(true), whyNot: signal<string | null>(null), remainingToday: signal<number | null>(5),
    refreshStatus: jasmine.createSpy('refreshStatus')
  });

  let guest = false;
  /** What the confirm dialog is answered with. */
  let confirmed = true;
  const notifications = {
    confirmUnsavedChanges: jasmine.createSpy('confirmUnsavedChanges').and.callFake(() => of(confirmed)),
    confirmDelete: jasmine.createSpy('confirmDelete').and.callFake(() => of(confirmed)), success: jasmine.createSpy('success')
  };

  const page = () => fixture.nativeElement as HTMLElement;
  const text = () => (page().textContent ?? '').replace(/\s+/g, ' ');
  const get = <T extends HTMLElement>(selector: string) => page().querySelector<T>(selector)!;
  const all = <T extends HTMLElement>(selector: string) => Array.from(page().querySelectorAll<T>(selector));
  const detect = () => fixture.detectChanges();

  beforeEach(() => {
    stored = localStorage.getItem('selectedPropertyIds');
    localStorage.setItem('selectedPropertyIds', '[5]');
    localStorage.setItem(lookKey(), 'none');   // the looks have their own specs
    assistant = fakeAssistant();
    TestBed.configureTestingModule({
      providers: [{ provide: AssistantService, useValue: assistant }, { provide: AuthService, useValue: { isGuestUser: () => guest } },
        { provide: NotificationService, useValue: notifications }, provideHttpClient(), provideHttpClientTesting(), provideRouter([]), { provide: APP_CONFIG, useValue: { apiUrl: '/api' } }]
    });
    backend = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(QueryBuilderComponent);
    detect();
  });

  afterEach(() => {
    backend.verify();
    localStorage.removeItem(lookKey());
    if (stored === null) localStorage.removeItem('selectedPropertyIds'); else localStorage.setItem('selectedPropertyIds', stored);
  });

  /** The page as it opens, with the choices closed. */
  function start(catalog: Catalog = testCatalog()): void { backend.expectOne('/api/DataQueries/catalog').flush(catalog); detect(); }
  /** The page with the choices opened by hand. */
  function open(): void { start(); click('.by-hand'); }
  const understood = () => get('.understood .sentence')?.textContent?.replace(/\s+/g, ' ').trim();
  function choose(select: HTMLSelectElement, value: string): void { select.value = value; select.dispatchEvent(new Event('change')); detect(); }
  function type(input: HTMLInputElement, value: string): void { input.value = value; input.dispatchEvent(new Event('input')); detect(); }
  function click(selector: string): void { get(selector).click(); detect(); }
  const sent = (): TestRequest => backend.expectOne('/api/DataQueries/run');
  const body = (r: TestRequest) => r.request.body as QueryRequest;
  function answer(r: TestRequest, over = {}): void { r.flush(testResult(over)); detect(); }
  function refuse(r: TestRequest, status: number, error: object): void { r.flush(error, { status, statusText: 'refused' }); detect(); }

  it('starts with the first data set and its defaults, and asks for nothing until Run', () => {
    open();
    expect(get<HTMLSelectElement>('.data-set').value).toBe('stays');
    expect(understood()).toBe('Understood as: Bookings where check-in is this month, sorted by check-in');
    expect(all('.condition').length).toBe(1);
    expect(text()).toContain('Press Run');
  });

  it('is open to the demo guest: the route has no guard', () => {
    open();
    const route = PROPERTY_LANDING_ROUTES[0].children!.find(r => r.path === 'query-builder')!;
    expect(route.loadComponent).toBeDefined();
    expect(route.canActivate).toBeUndefined();
  });

  it('says so when the user has no access, or no data sets', () => {
    refuse(backend.expectOne('/api/DataQueries/catalog'), 403, { message: 'no' });
    expect(text()).toContain('You do not have access to this page');

    fixture.componentInstance.load();
    start({ ...testCatalog(), dataSets: [] });
    expect(get('.no-data').textContent).toContain('not to any of the pages its data comes from');
    expect(get('app-query-choices')).toBeNull();
  });

  it('changing the field resets the comparison and the value', () => {
    open();
    choose(get('.field-select'), 'nights');
    choose(get('.comparison-select'), 'gt');
    type(get('.value-input'), '3');
    choose(get('.field-select'), 'room');

    expect(get<HTMLSelectElement>('.comparison-select').value).toBe('is');
    expect(get<HTMLInputElement>('.value-input').value).toBe('');
    expect(get<HTMLInputElement>('.value-input').type).toBe('text');
  });

  it('the value box follows the type and the comparison', () => {
    open();
    expect(all('.value-input').length).toBe(0);   // this month
    choose(get('.comparison-select'), 'on');
    expect(get<HTMLInputElement>('.value-input').type).toBe('date');
    choose(get('.comparison-select'), 'last');
    expect(get<HTMLInputElement>('.value-input').type).toBe('number');
    choose(get('.field-select'), 'nights');
    choose(get('.comparison-select'), 'between');
    expect(all('.value-input').length).toBe(2);
    choose(get('.field-select'), 'state');
    expect(get('mat-select')).not.toBeNull();
  });

  it('offers "all / any" from two conditions on, and every control has a label', () => {
    open();
    expect(get('.match-select')).toBeNull();
    click('.add-condition');
    expect(get('.match-select')).not.toBeNull();
    click('.columns-btn');
    for (const control of all<HTMLInputElement | HTMLSelectElement | HTMLTextAreaElement>('select, input, textarea'))
      expect(control.labels?.length).withContext(control.className).toBeGreaterThan(0);
    for (const button of all('button')) expect(button.getAttribute('aria-label') || button.textContent?.trim()).toBeTruthy();
  });

  it('Enter in a value box runs the query, with the selected properties and the local date', () => {
    open();
    choose(get('.field-select'), 'nights');
    type(get('.value-input'), '3');
    get('app-query-choices form').dispatchEvent(new Event('submit', { cancelable: true }));
    const request = body(sent());
    expect(request.conditions).toEqual([{ field: 'nights', comparison: 'eq', values: [3] }]);
    expect(request.propertyIds).toEqual([5]);
    expect(request.localDate).toMatch(/^\d{4}-\d{2}-\d{2}$/);
  });

  it('shows each amount in the currency of its row, with no extra column and no total', () => {
    open();
    click('.run-btn');
    answer(sent());
    const cells = all('tbody td').map(c => c.textContent!.trim());
    expect(cells[3]).toBe(new Intl.NumberFormat(undefined, { style: 'currency', currency: 'EUR' }).format(80.5));
    expect(cells[7]).toBe(new Intl.NumberFormat(undefined, { style: 'currency', currency: 'USD' }).format(1200));
    expect(all('thead th').length).toBe(4);
    expect(get('tfoot')).toBeNull();
    expect(get('.range').textContent).toContain('1–2 of 60');
  });

  it('a newer run cancels the older one, whose answer never shows', () => {
    open();
    click('.run-btn');
    const old = sent();
    choose(get('.field-select'), 'nights');
    type(get('.value-input'), '9');
    click('.run-btn');
    const newer = sent();

    expect(old.cancelled).toBeTrue();
    answer(newer, { rows: [{ room: 'newer' }], total: 1 });
    expect(text()).toContain('newer');
    expect(understood()).toContain('nights is 9');
  });

  it('page and sort repeat the last query: same properties, same date, without choices that were not run', () => {
    jasmine.clock().install();
    try {
      jasmine.clock().mockDate(new Date(2026, 2, 15, 23, 59));
      open();
      click('.run-btn');
      const first = sent();
      answer(first);

      jasmine.clock().mockDate(new Date(2026, 2, 16, 0, 5));
      localStorage.setItem('selectedPropertyIds', '[7]');
      choose(get('.field-select'), 'nights');
      expect(get('.changed')).not.toBeNull();

      click('[aria-label="Next page"]');
      const second = sent();
      expect(body(second)).toEqual({ ...body(first), page: 2 });
      expect(body(second).localDate).toBe('2026-03-15');
      answer(second, { page: 2 });

      choose(get('.sort-direction'), 'desc');
      const third = sent();
      expect(body(third)).toEqual({ ...body(first), sortDirection: 'desc', page: 1 });
      answer(third);
      expect(get('.changed')).not.toBeNull();
    } finally { jasmine.clock().uninstall(); }
  });

  it('sorts by a column heading through the API, but not where the API cannot', () => {
    open();
    click('.run-btn');
    answer(sent());
    expect(all('thead th').map(h => !!h.querySelector('button'))).toEqual([true, false, true, true]);
    all('thead button')[2].click();
    const request = sent();
    expect(body(request).sortField).toBe('owed');
    expect(body(request).sortDirection).toBe('desc');
    answer(request);
    expect(all('thead th')[3].getAttribute('aria-sort')).toBe('descending');
    expect(get<HTMLSelectElement>('.sort-field').value).toBe('owed');
    expect(get('.changed')).toBeNull();
  });

  it('marks the results when the choices or the selected hotels have changed', () => {
    open();
    click('.run-btn');
    answer(sent());
    expect(get('.changed')).toBeNull();
    localStorage.setItem('selectedPropertyIds', '[7]');
    window.dispatchEvent(new Event('focus'));
    detect();
    expect(get('.changed').textContent).toContain('Press Run');
  });

  it('puts the API message under the condition it names, until that condition changes', () => {
    open();
    click('.add-condition');
    click('.run-btn');
    refuse(sent(), 400, { errors: { 'conditions[2]': ['Condition 2 (Room): enter some text.'] } });

    expect(all('.condition')[0].querySelector('.row-error')).toBeNull();
    expect(all('.condition')[1].querySelector('.row-error')!.textContent).toContain('enter some text');
    expect(get('.value-input').getAttribute('aria-invalid')).toBe('true');
    type(get('.value-input'), '1');
    expect(get('.row-error')).toBeNull();
  });

  it('has a clear text for loading, no results, a timeout and too many requests', () => {
    open();
    click('.run-btn');
    expect(text()).toContain('Running the query');
    answer(sent(), { rows: [], total: 0 });
    expect(text()).toContain('No results');
    click('.run-btn');
    refuse(sent(), 400, { errors: { query: ['This query took too long. Add a condition to narrow it.'] } });
    expect(get('.problem').textContent).toContain('took too long');
    click('.run-btn');
    refuse(sent(), 429, {});
    expect(get('.problem').textContent).toContain('Too many queries');
  });

  it('hints when a picked hotel is not selected in the app', () => {
    open();
    const pick = (values: string[]) => {
      const now = fixture.componentInstance.choices()!;
      fixture.componentInstance.onChoices({ ...now, conditions: [{ id: 99, field: 'hotel', comparison: 'any', values }] });
      detect();
    };
    pick(['5']);
    expect(get('.row-hint')).toBeNull();
    pick(['5', '7']);
    expect(get('.row-hint').textContent).toContain('Alpine Lodge');
    expect(get('.row-hint').textContent).not.toContain('Sea View');
    localStorage.setItem('selectedPropertyIds', '[]');   // none selected means all of them
    pick(['7']);
    expect(get('.row-hint')).toBeNull();
  });

  it('gives no hint for a hotel that is left out ("is none of")', () => {
    open();
    const now = fixture.componentInstance.choices()!;
    fixture.componentInstance.onChoices({ ...now, conditions: [{ id: 99, field: 'hotel', comparison: 'not', values: ['7'] }] });
    detect();
    expect(all('.condition').length).toBe(1);
    expect(get('.row-hint')).toBeNull();
  });

  it('Clear cancels a run and goes back to the start', () => {
    open();
    choose(get('.data-set'), 'rooms');
    expect(understood()).toBe('Understood as: Rooms');
    click('.run-btn');
    const running = sent();
    click('.clear-btn');
    expect(running.cancelled).toBeTrue();
    expect(get<HTMLSelectElement>('.data-set').value).toBe('stays');
    expect(text()).toContain('Press Run');
  });

  it('the choices can be closed and opened, and an error in a condition opens them', () => {
    open();
    click('.run-btn');
    click('.toggle');
    expect(get('app-query-choices')).toBeNull();
    refuse(sent(), 400, { errors: { 'conditions[1]': ['Condition 1 (Check-in): wrong.'] } });
    expect(get('app-query-choices')).not.toBeNull();
    expect(get('.row-error').textContent).toContain('wrong');
  });

  it('keeps at least one column, in the chosen order', () => {
    open();
    choose(get('.data-set'), 'rooms');
    click('.columns-btn');
    const boxes = () => all<HTMLInputElement>('.picker-item input');
    expect(boxes()[0].disabled).toBeTrue();
    boxes()[1].click();
    detect();
    click('[aria-label="Move Property left"]');
    click('.run-btn');
    expect(body(sent()).columns).toEqual(['hotel', 'code']);
  });

  describe('saved queries', () => {
    const url = '/api/DataQueries/saved';
    const saved = (over: Partial<SavedQuery> = {}): SavedQuery => ({
      id: 'a1', name: 'Long stays', removed: [],
      query: { dataSet: 'stays', columns: ['room'], match: 'all', conditions: [{ field: 'nights', comparison: 'gt', values: ['3'] }], sortField: null, sortDirection: 'asc' }, ...over
    });
    const reply = (method: string, address: string, answer: object | null, status = 200) => {
      const request = backend.expectOne({ method, url: address });
      request.flush(answer, { status, statusText: 'x' });
      detect();
      return request.request.body;
    };
    const opened = () => get('app-saved-queries .opened').textContent!.replace(/\s+/g, ' ').trim();
    const disabled = (selector: string) => get<HTMLButtonElement>(selector).disabled;
    function list(...queries: SavedQuery[]): void { click('.list-btn'); reply('GET', url, queries); }
    async function shownDialog(): Promise<HTMLElement> {
      await fixture.whenStable();
      return Array.from(document.querySelectorAll<HTMLElement>('app-query-name-dialog')).at(-1)!;
    }
    /** Types a name in the dialog, which is outside the page's element, and waits until it has closed. */
    async function nameIt(name: string): Promise<string> {
      const dialog = await shownDialog();
      const input = dialog.querySelector('input')!;
      const before = input.value;
      type(input, name);
      dialog.querySelector('form')!.dispatchEvent(new Event('submit', { cancelable: true }));
      while (dialog.isConnected) await new Promise(done => setTimeout(done, 5));
      detect();
      return before;
    }

    beforeEach(() => { confirmed = true; Object.values(notifications).forEach(spy => spy.calls.reset()); });

    it('are hidden from the demo guest, who can still export', () => {
      guest = true;
      fixture = TestBed.resetTestingModule() && fixture;
      TestBed.configureTestingModule({ providers: [{ provide: AssistantService, useValue: assistant }, { provide: AuthService, useValue: { isGuestUser: () => guest } },
        provideHttpClient(), provideHttpClientTesting(), provideRouter([]), { provide: APP_CONFIG, useValue: { apiUrl: '/api' } }] });
      backend = TestBed.inject(HttpTestingController);
      fixture = TestBed.createComponent(QueryBuilderComponent);
      guest = false;
      detect();
      open();
      expect(get('app-saved-queries')).toBeNull();
      click('.run-btn');
      answer(sent());
      expect(get('.export-btn')).not.toBeNull();
    });

    it('Save asks for a name first, sends no hotels or date, and then changes the same query', async () => {
      open();
      choose(get('.comparison-select'), 'last');
      type(get('.value-input'), '7');
      click('.save-btn');
      await nameIt(' Lately ');
      const created = reply('POST', url, saved({ name: 'Lately', query: { ...saved().query!, columns: ['room', 'who', 'arrival', 'owed'], sortField: 'arrival', conditions: [{ field: 'arrival', comparison: 'last', values: ['7'] }] } }));
      expect(created).toEqual({ name: 'Lately', query: {
        dataSet: 'stays', columns: ['room', 'who', 'arrival', 'owed'], match: 'all', conditions: [{ field: 'arrival', comparison: 'last', values: [7] }], sortField: 'arrival', sortDirection: 'asc'
      } });
      expect(opened()).toBe('Saved query: Lately');
      expect(disabled('.save-btn')).toBeTrue();

      type(get('.value-input'), '8');
      expect(opened()).toBe('Saved query: Lately (changed)');
      click('.save-btn');
      const change = reply('PUT', url + '/a1', saved());
      expect(Object.keys(change)).toEqual(['query']);
      expect(change.query.conditions[0].values).toEqual([8]);
    });

    it('asks again when the name is taken, with the name still there', async () => {
      open();
      click('.save-as-btn');
      await nameIt('Long stays');
      reply('POST', url, { message: 'You already have a saved query with this name.', reason: 'nameTaken' }, 409);
      expect((await shownDialog()).textContent).toContain('already have');
      expect(await nameIt('Longer stays')).toBe('Long stays');
      reply('POST', url, saved({ name: 'Longer stays' }));
      expect(opened()).toContain('Longer stays');
    });

    it('a condition the API refuses is marked, as after Run', async () => {
      open();
      choose(get('.comparison-select'), 'on');
      click('.save-btn');
      await nameIt('x');
      reply('POST', url, { errors: { 'conditions[1]': ['Condition 1 (Check-in): enter a date.'] } }, 400);
      expect(get('.row-error').textContent).toContain('enter a date');
    });

    it('opening one fills in the choices and runs them with the hotels selected now', () => {
      start();
      list(saved());
      click('.open-btn');
      const request = sent();
      expect(body(request).conditions).toEqual([{ field: 'nights', comparison: 'gt', values: [3] }]);
      expect(body(request).propertyIds).toEqual([5]);
      answer(request);
      expect(notifications.confirmUnsavedChanges).not.toHaveBeenCalled();
      expect(opened()).toBe('Saved query: Long stays');
      expect(get('.open-btn')).toBeNull();
    });

    it('warns before opening another query over unsaved changes, and keeps them on No', () => {
      open();
      choose(get('.field-select'), 'nights');
      list(saved());
      confirmed = false;
      click('.open-btn');
      expect(notifications.confirmUnsavedChanges).toHaveBeenCalledTimes(1);
      expect(get<HTMLSelectElement>('.comparison-select').value).toBe('eq');
      backend.expectNone('/api/DataQueries/run');
      confirmed = true;
      click('.open-btn');
      sent();
      expect(get<HTMLSelectElement>('.comparison-select').value).toBe('gt');
    });

    it('says what was removed and does not run until the user decides', () => {
      start();
      list(saved({ removed: ['the column “Guest name”', 'a hotel you no longer have access to'] }));
      click('.open-btn');
      backend.expectNone('/api/DataQueries/run');
      expect(all('.removed-parts li').map(l => l.textContent)).toEqual(['the column “Guest name”', 'a hotel you no longer have access to']);
      expect(disabled('.save-btn')).toBeFalse();
      click('.show-anyway');
      sent();
      detect();
      expect(get('.removed-parts')).toBeNull();
    });

    it('one whose data is not available cannot be opened, but renamed and deleted', async () => {
      start();
      list(saved({ query: null, removed: ['Bookings'] }));
      expect(disabled('.open-btn')).toBeTrue();
      expect(get('.unavailable').textContent).toContain('no longer have access to Bookings');
      click('.rename-btn');
      expect(await nameIt('Old')).toBe('Long stays');
      expect(reply('PUT', url + '/a1', saved({ name: 'Old', query: null, removed: ['Bookings'] }))).toEqual({ name: 'Old' });
      expect(get('.open-btn').textContent).toBe('Old');
      click('.delete-btn');
      expect(notifications.confirmDelete).toHaveBeenCalledWith('Old');
      reply('DELETE', url + '/a1', null, 204);
      expect(get('.open-btn')).toBeNull();
    });

    it('a new question or Clear closes the opened query, so Save cannot replace it', () => {
      open();
      list(saved());
      click('.open-btn');
      answer(sent());
      type(get('textarea'), 'rooms');
      click('.show-btn');
      backend.expectOne('/api/DataQueries/suggest').flush(testSuggestion());
      detect();
      sent();
      expect(opened()).toBe('');

      list(saved());
      click('.open-btn');
      sent();
      detect();
      expect(opened()).toContain('Long stays');
      click('.clear-btn');
      expect(opened()).toBe('');
    });

    it('an answer that arrives after Clear does not attach the saved query to other choices', () => {
      open();
      list(saved());
      click('.open-btn');
      sent();
      type(get('.value-input'), '9');
      click('.save-btn');
      const late = backend.expectOne({ method: 'PUT', url: url + '/a1' });
      click('.clear-btn');
      late.flush(saved());
      detect();
      expect(opened()).toBe('');
    });

    it('one that was deleted elsewhere leaves the list and is not the opened one any more', () => {
      open();
      list(saved());
      click('.open-btn');
      sent();
      type(get('.value-input'), '9');
      click('.save-btn');
      reply('PUT', url + '/a1', { message: 'This saved query does not exist any more.' }, 404);
      expect(opened()).toBe('');
      expect(get('app-saved-queries .problem').textContent).toContain('does not exist any more');
      expect(get<HTMLInputElement>('.value-input').value).toBe('9');
    });
  });

  describe('export', () => {
    let link: { download: string };
    beforeEach(() => {
      link = { download: '' };
      spyOn(URL, 'createObjectURL').and.returnValue('blob:x');
      spyOn(HTMLAnchorElement.prototype, 'click').and.callFake(function (this: HTMLAnchorElement) { link = this; });
    });
    const exported = () => backend.expectOne('/api/DataQueries/export');
    const file = (text = 'x') => new Blob([text]);

    it('downloads what the results show, and says when there is more', () => {
      open();
      click('.run-btn');
      const run = sent();
      answer(run);
      click('[aria-label="Next page"]');
      answer(sent(), { page: 2 });
      click('.export-btn');
      expect(get<HTMLButtonElement>('.export-btn').disabled).toBeTrue();
      const request = exported();
      expect(request.request.body).toEqual(body(run));
      request.flush(file(), { headers: { 'X-Export-Limited': '10000' } });
      detect();
      expect(link.download).toMatch(/^stays_\d{4}-\d{2}-\d{2}\.csv$/);
      expect(get('.export-note').textContent).toContain(`only the first ${(10000).toLocaleString()} rows`);

      click('.export-btn');
      exported().flush(file());
      detect();
      expect(get('.export-note')).toBeNull();
    });

    it('is off without results, and when the choices have changed', () => {
      open();
      expect(get('.export-btn')).toBeNull();
      click('.run-btn');
      answer(sent());
      choose(get('.field-select'), 'nights');
      expect(get<HTMLButtonElement>('.export-btn').disabled).toBeTrue();
    });

    it('shows the reason of an error and saves no file', async () => {
      open();
      click('.run-btn');
      answer(sent());
      click('.export-btn');
      exported().flush(file(JSON.stringify({ errors: { query: ['This query took too long. Add a condition to narrow it.'] } })), { status: 400, statusText: 'x' });
      await new Promise(done => setTimeout(done, 20));
      detect();
      expect(get('.problem').textContent).toContain('took too long');

      click('.export-btn');
      exported().flush(file('{}'), { status: 500, statusText: 'x' });
      await new Promise(done => setTimeout(done, 20));
      detect();
      expect(get('.problem').textContent).toContain('The file could not be made');
      expect(link.download).toBe('');
      expect(get<HTMLButtonElement>('.export-btn').disabled).toBeFalse();
    });
  });

  describe('in plain English', () => {
    const asked = () => backend.expectOne('/api/DataQueries/suggest');
    const nothingRan = () => backend.expectNone('/api/DataQueries/run');
    function ask(words = 'long stays'): TestRequest {
      type(get('textarea'), words);
      click('.show-btn');
      return asked();
    }
    function suggest(r: TestRequest, ...suggestion: Parameters<typeof testSuggestion>): void { r.flush(testSuggestion(...suggestion)); detect(); }

    it('starts with the box, examples, the privacy note and the messages left; the choices are closed', () => {
      start();
      expect(get('app-query-choices')).toBeNull();
      expect(understood()).toBeUndefined();
      expect(all('.example').map(e => e.textContent)).toEqual(['Arrivals this month', 'Long stays', 'All rooms']);
      expect(text()).toContain("Your sentence is sent to the AI service. Please don't type personal details.");
      expect(text()).toContain('5 messages left today');
      expect(get<HTMLButtonElement>('.show-btn').disabled).toBeTrue();

      click('.example');   // fills the box, and costs nothing yet
      expect(get<HTMLTextAreaElement>('textarea').value).toBe('Arrivals this month');
      backend.expectNone('/api/DataQueries/suggest');
    });

    it('one press on Show asks, fills in the choices and runs them', () => {
      start();
      const question = ask('  long stays ');
      expect(question.request.body).toEqual({ text: 'long stays', localDate: jasmine.stringMatching(/^\d{4}-\d{2}-\d{2}$/) });
      expect(text()).toContain('Searching');
      expect(get<HTMLButtonElement>('.show-btn').disabled).toBeTrue();
      suggest(question);

      const request = sent();
      expect(body(request).conditions).toEqual([{ field: 'nights', comparison: 'gt', values: [3] }]);
      expect(body(request).columns).toEqual(['room', 'owed']);
      expect(body(request).propertyIds).toEqual([5]);
      answer(request);
      expect(understood()).toBe('Understood as: Bookings where nights is more than 3');
      expect(all('tbody tr').length).toBe(2);
      expect(assistant.refreshStatus).toHaveBeenCalledTimes(2);
      expect(get('app-query-choices')).toBeNull();
    });

    it('Enter asks, Shift+Enter does not', () => {
      start();
      type(get('textarea'), 'long stays');
      get('textarea').dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter', shiftKey: true }));
      backend.expectNone('/api/DataQueries/suggest');
      get('textarea').dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter' }));
      asked();
    });

    it('does not run while a part was not understood, until the user says so', () => {
      start();
      suggest(ask(), {}, ['The condition “Nights: many” could not be used.', '<b>VIP</b> is not known']);
      nothingRan();
      expect(all('.not-understood li').map(l => l.textContent)).toEqual(['The condition “Nights: many” could not be used.', '<b>VIP</b> is not known']);
      expect(understood()).toContain('nights is more than 3');

      click('.show-anyway');
      answer(sent());
      expect(get('.not-understood')).toBeNull();
    });

    it('"Change by hand" on the warning opens the choices and still runs nothing', () => {
      start();
      suggest(ask(), {}, ['something']);
      all('.not-understood button')[1].click();
      detect();
      nothingRan();
      expect(get<HTMLSelectElement>('.field-select').value).toBe('nights');
      click('.run-btn');
      sent();
      detect();
      expect(get('.not-understood')).toBeNull();
    });

    it('a hotel that is not selected is not shown as an empty result: one button selects it and runs', () => {
      start();
      suggest(ask(), { conditions: [{ field: 'hotel', comparison: 'any', values: ['5', '7'] }] }, ['something']);
      expect(get('.hotel-missing')).toBeNull();   // one decision at a time
      click('.show-anyway');
      nothingRan();
      expect(get('.hotel-missing').textContent).toContain('Alpine Lodge');
      expect(get('.hotel-missing').textContent).not.toContain('Sea View');

      click('.select-hotels');
      expect(JSON.parse(localStorage.getItem('selectedPropertyIds')!)).toEqual([5, 7]);
      expect(body(sent()).propertyIds).toEqual([5, 7]);
      detect();
      expect(get('.hotel-missing')).toBeNull();
    });

    it('a hotel that is left out does not need to be selected', () => {
      start();
      suggest(ask(), { conditions: [{ field: 'hotel', comparison: 'not', values: ['7'] }] });
      sent();
    });

    it('a late answer does not overwrite choices made by hand meanwhile', () => {
      start();
      const question = ask();
      click('.by-hand');
      expect(question.cancelled).toBeFalse();   // opening alone changes nothing
      choose(get('.field-select'), 'room');

      expect(question.cancelled).toBeTrue();
      expect(get<HTMLSelectElement>('.field-select').value).toBe('room');
      expect(text()).not.toContain('Searching');
      expect(get('.ask-problem').textContent).toContain('by hand');
    });

    it('leaving the page cancels the question', () => {
      start();
      const question = ask();
      fixture.destroy();
      expect(question.cancelled).toBeTrue();
    });

    it('a new question replaces old results at once, so the line never describes other results', () => {
      start();
      suggest(ask());
      answer(sent());
      const again = ask('other');
      expect(all('tbody tr').length).toBe(2);
      suggest(again, { dataSet: 'rooms', columns: ['code'], conditions: [] }, ['something']);
      expect(get('table')).toBeNull();
      expect(understood()).toBe('Understood as: Rooms');
    });

    it('an answer that cannot be used leaves the screen as it was, with the message', () => {
      start();
      suggest(ask());
      answer(sent());
      refuse(ask('weather'), 422, { message: 'This does not match the data you can ask for.', reason: 'unusable' });
      expect(get('.ask-problem').textContent).toContain('does not match');
      expect(understood()).toContain('nights is more than 3');
      expect(all('tbody tr').length).toBe(2);
      expect(get('textarea')).not.toBeNull();
    });

    it('only the daily limit hides the box; the limit on running does not', () => {
      start();
      suggest(ask());
      refuse(sent(), 429, { success: false, message: 'Too many requests from your network.' });
      expect(get('textarea')).not.toBeNull();
      refuse(ask('again'), 429, { success: false, message: 'Too many requests from your network.' });
      expect(get('textarea')).not.toBeNull();
      expect(get('app-query-choices')).toBeNull();

      refuse(ask('once more'), 429, { message: 'You have used all of your messages.', reason: 'limitReached', remainingToday: 0 });
      expect(get('textarea')).toBeNull();
      expect(get('.unavailable').textContent).toContain('You have used all of your messages.');
      expect(get('app-query-choices')).not.toBeNull();
    });

    it('without the assistant the page says why and opens the choices, which still work', () => {
      assistant.available.set(false);
      assistant.whyNot.set('The assistant is switched off.');
      start();
      expect(get('textarea')).toBeNull();
      expect(get('.unavailable').textContent).toContain('The assistant is switched off.');
      click('.run-btn');
      answer(sent());
      expect(all('tbody tr').length).toBe(2);
    });

    it('sorting, paging and choices by hand never ask the AI again', () => {
      start();
      suggest(ask());
      answer(sent());
      click('[aria-label="Next page"]');
      answer(sent(), { page: 2 });
      all('thead button')[0].click();
      answer(sent());
      click('.by-hand');
      choose(get('.field-select'), 'room');
      click('.run-btn');
      answer(sent());
      backend.expectNone('/api/DataQueries/suggest');
    });
  });

  // ---------- groups and totals ----------

  const groupResult = (over = {}) => ({
    columns: [{ key: 'state', label: 'Status', format: 'text' }, { key: 'money', label: 'Currency', format: 'text' }, { key: 'count', label: 'Count', format: 'number' }, { key: 'sum_owed', label: 'Sum of unpaid balance', format: 'currency' }],
    rows: [{ state: 'Booked', money: 'EUR', count: 3, sum_owed: 80.5 }, { state: null, money: 'INR', count: 1, sum_owed: 1200 }],
    total: 2, page: 1, pageSize: 1000, hasMore: false, ...over
  });

  /** Bookings by status, with count and the sum of the unpaid balance, already run. */
  function runGroups(over = {}): QueryRequest {
    open();
    click('.mode input[value=groups]');
    choose(get('.group-select'), 'state');
    click('.add-total');
    choose(all<HTMLSelectElement>('.total-kind')[1], 'sum');
    choose(get('.total-field'), 'owed');
    click('.run-btn');
    const request = sent();
    answer(request, groupResult(over));
    return body(request);
  }

  describe('only the first N', () => {
    const count = () => get('.limited-count')?.textContent?.trim();
    const notes = () => all('.group-note').map(n => n.textContent!);
    const run = () => { click('.run-btn'); return sent(); };

    it('is sent on Run, shows how many match, and clearing it shows all rows again', () => {
      open();
      type(get('.limit-input'), '2');
      const first = run();
      expect(body(first).limit).toBe(2);
      answer(first, { total: 2, matching: 57 });
      expect(understood()).toBe('Understood as: The first 2 bookings where check-in is this month, sorted by check-in');
      expect(count()).toBe('2 of 57 bookings');
      expect(get('.ask-status').textContent).toContain('2 of 57 bookings');
      expect(get('.range').textContent).toBe('1–2 of 2');
      expect(get<HTMLButtonElement>('[aria-label="Next page"]').disabled).toBeTrue();

      type(get('.limit-input'), '');
      expect(get('.changed')).withContext('waits for Run, like the conditions').not.toBeNull();
      const everything = run();
      expect('limit' in body(everything)).toBeFalse();
      answer(everything);
      expect(count()).toBeUndefined();
      expect(understood()).toBe('Understood as: Bookings where check-in is this month, sorted by check-in');
    });

    it('with fewer matches than the limit, the count is the normal one', () => {
      open();
      type(get('.limit-input'), '5');
      answer(run(), { total: 2, matching: 2 });
      expect(count()).toBeUndefined();
      expect(get('.ask-status').textContent!.trim()).toBe('2 bookings found');
      expect(text()).not.toContain('2 of 2 bookings');
    });

    it('one of many reads naturally', () => {
      open();
      type(get('.limit-input'), '1');
      answer(run(), { total: 1, matching: 57, rows: testResult().rows.slice(0, 1) });
      expect(understood()).toContain('The first booking where');
      expect(count()).toBe('1 of 57 bookings');
    });

    it('says "for each currency" only when the result has more than one', () => {
      open();
      type(get('.limit-input'), '1');
      choose(get('.sort-field'), 'owed');
      answer(run(), { total: 2, matching: 57, limitedPer: 'money' });
      expect(understood()).toContain('The first booking for each currency where');
      expect(count()).toBe('2 of 57 bookings (the first for each currency)');

      answer(run(), { total: 1, matching: 57, limitedPer: null });
      expect(understood()).toContain('The first booking where');
      expect(text()).not.toContain('for each');
    });

    it('rooms say "for each hotel" only with more than one hotel', () => {
      const columns = [{ key: 'code', label: 'Room code', format: 'text' }];
      open();
      choose(get('.data-set'), 'rooms');
      choose(get('.sort-field'), 'rate');
      type(get('.limit-input'), '3');
      answer(run(), { columns, rows: [{ code: '1' }], total: 6, matching: 20, limitedPer: 'hotel' });
      expect(count()).toBe('6 of 20 rooms (the first 3 for each hotel)');
      expect(notes().join()).toContain('Room rates have no currency.');
      answer(run(), { columns, rows: [{ code: '1' }], total: 3, matching: 20 });
      expect(count()).toBe('3 of 20 rooms');
      expect(understood()).toBe('Understood as: The first 3 rooms, sorted by nightly rate');
      expect(notes()).toEqual([]);
    });

    it('groups show their count, and the chart says it is not all of them', () => {
      open();
      click('.mode input[value="groups"]');
      type(get('.limit-input'), '2');
      const r = run();
      expect([body(r).limit, body(r).groupBy!.length]).toEqual([2, 1]);
      answer(r, {
        columns: [{ key: 'hotel', label: 'Property', format: 'text' }, { key: 'count', label: 'Count', format: 'number' }],
        rows: [{ hotel: 'Sea View', count: 3 }, { hotel: 'Alpine Lodge', count: 2 }], total: 2, matching: 6
      });
      expect(count()).toBe('2 of 6 groups');
      expect(notes()).toEqual([]);
      click('.as-chart');
      expect(get('.chart-note').textContent).toContain('first 2 groups only');
      expect(count()).toBe('2 of 6 groups');
    });

    it('a wrong number is refused by the API, with its message', () => {
      open();
      type(get('.limit-input'), '2.5');
      const r = run();
      expect(body(r).limit).toBe('2.5');
      refuse(r, 400, { errors: { limit: ['Show only the first: enter a whole number from 1 to 1000.'] } });
      expect(get('.problem').textContent).toContain('whole number from 1 to 1000');
      expect(get<HTMLInputElement>('.limit-input').value).toBe('2.5');
    });

    it('another order and another page keep it', () => {
      open();
      type(get('.limit-input'), '30');
      answer(run(), { total: 30, matching: 57 });
      click('[aria-label="Next page"]');
      let next = sent();
      expect([body(next).page, body(next).limit]).toEqual([2, 30]);
      answer(next, { total: 30, matching: 57, page: 2 });
      choose(get('.sort-field'), 'nights');
      next = sent();
      expect([body(next).sortField, body(next).limit]).toEqual(['nights', 30]);
      answer(next, { total: 30, matching: 57 });
    });

    it('a sentence fills it in', () => {
      start();
      type(get('app-query-sentence textarea, app-query-sentence input'), 'the 5 highest unpaid balances');
      fixture.componentInstance.ask();
      backend.expectOne('/api/DataQueries/suggest').flush(testSuggestion({ conditions: [], sortField: 'owed', sortDirection: 'desc', limit: 5 }));
      detect();
      const r = sent();
      expect([body(r).limit, body(r).sortField, body(r).sortDirection]).toEqual([5, 'owed', 'desc']);
      answer(r, { total: 5, matching: 57 });
      click('.by-hand');
      expect(get<HTMLInputElement>('.limit-input').value).toBe('5');
    });
  });

  it('groups and totals are chosen in place of columns, and run', () => {
    const request = runGroups();
    expect(get('.column-picker')).toBeNull();
    expect(request.groupBy).toEqual([{ field: 'state', by: null }]);
    expect(request.totals).toEqual([{ kind: 'count', field: null }, { kind: 'sum', field: 'owed' }]);
    expect(understood()).toContain('Bookings by status, with count and sum of unpaid balance, separately for each currency, where check-in is this month');
    const cells = all('.table-container tbody td').map(c => c.textContent!.trim());
    expect(cells[3]).toContain('80.50');
    expect(cells[4]).toBe('(blank)');
  });

  it('a date group has a period, and the second group cannot be the first again', () => {
    open();
    click('.mode input[value=groups]');
    choose(get('.group-select'), 'arrival');
    expect(get<HTMLSelectElement>('.period-select').value).toBe('month');
    choose(get('.period-select'), 'week');
    expect(understood()).toContain('by week of check-in, with count');
    expect(Array.from(all<HTMLSelectElement>('.group-select')[1].options).map(o => o.value)).not.toContain('arrival');
    choose(all<HTMLSelectElement>('.group-select')[1], 'state');
    expect(understood()).toContain('by week of check-in and status');
  });

  it('going back to the list has its columns again, without running anything', () => {
    runGroups();
    click('.mode input[value=list]');
    expect(get('.column-picker')).not.toBeNull();
    expect(text()).toContain('Your choices have changed');
    click('.run-btn');
    const request = sent();
    expect(body(request).groupBy).toBeUndefined();
    expect(body(request).columns).toEqual(['room', 'who', 'arrival', 'owed']);
    answer(request);
  });

  it('a heading sorts the groups in the API; an order by a total that is removed goes too', () => {
    runGroups();
    expect(all('th')[2].getAttribute('aria-sort')).toBe('descending');   // the usual order
    all<HTMLButtonElement>('.sort-btn')[3].click(); detect();
    const request = sent();
    expect([body(request).sortField, body(request).sortDirection]).toEqual(['sum_owed', 'desc']);
    answer(request, groupResult());

    all<HTMLButtonElement>('.totals .remove')[1].click(); detect();   // runs nothing: afterEach checks
    expect(get<HTMLSelectElement>('.sort-field').value).toBe('');
    expect(text()).toContain('Your choices have changed');
  });

  it('pages through the groups without asking the API again', () => {
    runGroups({ rows: Array.from({ length: 30 }, (_, i) => ({ state: `S${i}`, money: 'EUR', count: i, sum_owed: i })), total: 30 });
    expect(all('.table-container tbody tr').length).toBe(25);
    expect(get('.range').textContent).toContain('1–25 of 30');
    click('[aria-label="Next page"]');
    expect(all('.table-container tbody tr').length).toBe(5);
    choose(get('.pager select'), '50');
    expect(all('.table-container tbody tr').length).toBe(30);
  });

  it('says when there are more groups than it shows', () => {
    runGroups({ hasMore: true });
    expect(get('.group-note').textContent).toContain('Only the first 2 groups are shown');
  });

  it('offers to leave out cancelled bookings, with a condition the user can see', () => {
    runGroups();
    expect(get('.cancelled-note').textContent).toContain('Cancelled bookings are included.');
    click('.cancelled-note button');
    const request = sent();
    expect(body(request).conditions.at(-1)).toEqual({ field: 'state', comparison: 'not', values: ['c'] });
    answer(request, groupResult());
    expect(get('.cancelled-note')).toBeNull();
    expect(understood()).toContain('status is not Cancelled');
    expect(all('.condition').length).toBe(2);
  });

  it('names removed room blocks in the note, and groups that share people get theirs only with two hotels', () => {
    start(testCatalogWithMore());
    const count = { columns: [], conditions: [], totals: [{ kind: 'count', field: null }] };
    const show = (query: object, rows: object[], key: string) => {
      fixture.componentInstance.text.set('how many');
      fixture.componentInstance.ask();
      backend.expectOne('/api/DataQueries/suggest').flush(testSuggestion({ ...count, ...query }));
      answer(sent(), { columns: [{ key, label: key, format: 'text' }, { key: 'count', label: 'Count', format: 'number' }], rows, total: rows.length });
    };
    show({ dataSet: 'roomBlocks', groupBy: [{ field: 'room', by: null }] }, [{ room: '1', count: 1 }], 'room');
    expect(get('.cancelled-note').textContent).toContain('Removed room blocks are included.');
    click('.cancelled-note button');
    const request = sent();
    expect(body(request).conditions).toEqual([{ field: 'state', comparison: 'any', values: ['active'] }]);
    answer(request);
    expect(understood()).toContain('status is Active');

    show({ dataSet: 'staff', groupBy: [{ field: 'hotel', by: null }] }, [{ hotel: 'Sea View', count: 1 }], 'hotel');
    expect(get('.group-note')).toBeNull();
    show({ dataSet: 'staff', groupBy: [{ field: 'hotel', by: null }] }, [{ hotel: 'Sea View', count: 1 }, { hotel: 'Alpine Lodge', count: 1 }], 'hotel');
    expect(get('.group-note').textContent).toContain('A person of two hotels is counted in each of them.');
    expect(get('.cancelled-note')).toBeNull();
  });

  it('a list says nothing about cancelled bookings', () => {
    open(); click('.run-btn'); answer(sent());
    expect(get('.cancelled-note')).toBeNull();
    expect(get('.view-switch')).toBeNull();
  });

  it('one group field can be shown as a chart; two cannot, and neither can amounts by currency', () => {
    runGroups();
    click('.as-chart');
    expect(get('app-group-chart canvas')).not.toBeNull();
    expect(get('.table-container')).toBeNull();
    expect(get('.for-screen-readers')).not.toBeNull();
    expect(get('.export-btn')).not.toBeNull();
    click('.as-table');
    expect(get('.table-container')).not.toBeNull();

    choose(all<HTMLSelectElement>('.group-select')[1], 'nights');
    click('.run-btn'); answer(sent(), groupResult());
    expect(get('.view-switch')).toBeNull();

    choose(all<HTMLSelectElement>('.group-select')[1], '');
    choose(get('.group-select'), 'money');
    click('.run-btn'); answer(sent(), groupResult());
    expect(get('.view-switch')).toBeNull();
  });

  it('exports the groups, and a sentence can fill them in', () => {
    start();
    fixture.componentInstance.text.set('Unpaid balance per month');
    fixture.componentInstance.ask();
    backend.expectOne('/api/DataQueries/suggest').flush(testSuggestion({ columns: [], groupBy: [{ field: 'arrival', by: 'month' }], totals: [{ kind: 'sum', field: 'owed' }] }));
    detect();
    const request = sent();
    expect(body(request).groupBy).toEqual([{ field: 'arrival', by: 'month' }]);
    answer(request, groupResult());
    expect(understood()).toContain('Bookings by month of check-in, with sum of unpaid balance');

    click('.export-btn');
    const file = backend.expectOne('/api/DataQueries/export');
    expect(file.request.body.totals).toEqual([{ kind: 'sum', field: 'owed' }]);
    file.flush(new Blob(['x']), { headers: { 'X-Export-Limited': '1000' } });
    detect();
    expect(get('.export-note').textContent).toContain('groups');
  });

  // ---------- data about the whole system ----------

  const scopeNote = () => get('.scope-note')?.textContent ?? '';
  const activity = (over = {}) => ({
    columns: [{ key: 'time', label: 'Time (UTC)', format: 'datetime' }, { key: 'user', label: 'User', format: 'text' }],
    rows: [{ time: '2026-03-15 22:05', user: 'ann' }], total: 1, days: { from: '2026-03-09', to: '2026-03-15' }, ...over
  });
  function showActivity(over = {}): void {
    start(testCatalogForAdmins());
    click('.by-hand');
    choose(get('.data-set'), 'activity');
    click('.run-btn');
    answer(sent(), activity(over));
  }

  it('says that the selected hotels do not narrow the data, also when nothing was found, and never as a status', () => {
    showActivity();
    const check = () => {
      expect(scopeNote()).toContain('covers the whole system');
      expect(get('.scope-note').closest('[role="status"], [role="alert"], [aria-live]')).toBeNull();
      expect(get('.days-note').closest('[role="status"], [role="alert"], [aria-live]')).toBeNull();
    };
    check();
    click('.run-btn');
    answer(sent(), activity({ rows: [], total: 0 }));
    expect(text()).toContain('No results');
    check();

    choose(get('.data-set'), 'rooms');
    click('.run-btn');
    answer(sent());
    expect(get('.scope-note')).toBeNull();
    expect(get('.days-note')).toBeNull();
  });

  it('shows the time as it is in UTC, and the days that were used', () => {
    showActivity();
    expect(get('tbody td').textContent).toContain('22:05');
    expect(get('.days-note').textContent).toContain('(UTC)');
    expect(get('.days-note').textContent).toContain(' to ');

    click('.run-btn');
    answer(sent(), activity({ days: { from: '2026-03-15', to: '2026-03-15' } }));
    expect(get('.days-note').textContent).not.toContain(' to ');
    click('.run-btn');
    answer(sent(), activity({ rows: [], total: 0, days: { from: '2026-03-16', to: '2026-03-15' } }));
    expect(get('.days-note').textContent).toContain('No day is left in this period');
  });

  it('the period the API added becomes a condition that can be seen, changed, sorted with and exported', () => {
    start(testCatalogForAdmins());
    click('.by-hand');
    choose(get('.data-set'), 'activity');
    click('.condition .remove');
    expect(text()).toContain('a period of the last days is added');
    click('.run-btn');
    const request = sent();
    expect(body(request).conditions).toEqual([]);
    answer(request, activity({ addedCondition: { field: 'time', comparison: 'last', values: ['7'] } }));

    expect(understood()).toContain('Activity where time (UTC) is in the last 7 days');
    expect(all('.condition').length).toBe(1);
    expect(text()).not.toContain('Your choices have changed');

    click('.export-btn');
    const file = backend.expectOne('/api/DataQueries/export');
    expect(file.request.body.conditions).toEqual([{ field: 'time', comparison: 'last', values: [7] }]);
    file.flush(new Blob(['x']));
  });

  it('an added period does not overwrite choices made in the meantime', () => {
    start(testCatalogForAdmins());
    click('.by-hand');
    choose(get('.data-set'), 'activity');
    click('.condition .remove');
    click('.run-btn');
    const request = sent();
    choose(get('.data-set'), 'rooms');
    answer(request, activity({ addedCondition: { field: 'time', comparison: 'last', values: ['7'] } }));
    expect(get<HTMLSelectElement>('.data-set').value).toBe('rooms');
    expect(all('.condition').length).toBe(0);
  });

  it('the help mentions the data of system admins only to them', () => {
    start();
    expect(fixture.componentInstance.help()).toBe(QUERY_BUILDER_HELP);
    expect(JSON.stringify(QUERY_BUILDER_HELP)).not.toMatch(/system admin|whole system|counts today|sign-in|activity always/i);

    fixture.componentInstance.load();
    start(testCatalogForAdmins());
    const help = fixture.componentInstance.help();
    expect(JSON.stringify(help)).toContain('UTC');
    expect(new Set(help.sections.map(s => s.id)).size).toBe(help.sections.length);
  });

  it('no hotel is drawn with data about the whole system', () => {
    showActivity();
    expect(fixture.componentInstance.pictureInput().hotels).toEqual([]);
  });
});
