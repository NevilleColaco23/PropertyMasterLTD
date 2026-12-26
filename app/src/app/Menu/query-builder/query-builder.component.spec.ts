import { signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, TestRequest, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import { APP_CONFIG } from '../../configuration/app.config.token';
import { AssistantService } from '../../core/assistant/assistant.service';
import { PROPERTY_LANDING_ROUTES } from '../../property/property-landing/property-landing.routes';
import { QueryBuilderComponent } from './query-builder.component';
import { Catalog, QueryRequest } from './query-builder.service';
import { testCatalog, testResult, testSuggestion } from './query-builder.testing';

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

  const page = () => fixture.nativeElement as HTMLElement;
  const text = () => (page().textContent ?? '').replace(/\s+/g, ' ');
  const get = <T extends HTMLElement>(selector: string) => page().querySelector<T>(selector)!;
  const all = <T extends HTMLElement>(selector: string) => Array.from(page().querySelectorAll<T>(selector));
  const detect = () => fixture.detectChanges();

  beforeEach(() => {
    stored = localStorage.getItem('selectedPropertyIds');
    localStorage.setItem('selectedPropertyIds', '[5]');
    assistant = fakeAssistant();
    TestBed.configureTestingModule({
      providers: [{ provide: AssistantService, useValue: assistant }, provideHttpClient(), provideHttpClientTesting(), provideRouter([]), { provide: APP_CONFIG, useValue: { apiUrl: '/api' } }]
    });
    backend = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(QueryBuilderComponent);
    detect();
  });

  afterEach(() => {
    backend.verify();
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
      expect(text()).toContain('Reading your question...');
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
      expect(text()).not.toContain('Reading your question...');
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
});
