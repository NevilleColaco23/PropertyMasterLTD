import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, TestRequest, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import { APP_CONFIG } from '../../configuration/app.config.token';
import { PROPERTY_LANDING_ROUTES } from '../../property/property-landing/property-landing.routes';
import { QueryBuilderComponent } from './query-builder.component';
import { Catalog, QueryRequest } from './query-builder.service';
import { testCatalog, testResult } from './query-builder.testing';

describe('QueryBuilderComponent', () => {
  let fixture: ComponentFixture<QueryBuilderComponent>;
  let backend: HttpTestingController;
  let stored: string | null;

  const page = () => fixture.nativeElement as HTMLElement;
  const text = () => (page().textContent ?? '').replace(/\s+/g, ' ');
  const get = <T extends HTMLElement>(selector: string) => page().querySelector<T>(selector)!;
  const all = <T extends HTMLElement>(selector: string) => Array.from(page().querySelectorAll<T>(selector));
  const detect = () => fixture.detectChanges();

  beforeEach(() => {
    stored = localStorage.getItem('selectedPropertyIds');
    localStorage.setItem('selectedPropertyIds', '[5]');
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([]), { provide: APP_CONFIG, useValue: { apiUrl: '/api' } }]
    });
    backend = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(QueryBuilderComponent);
    detect();
  });

  afterEach(() => {
    backend.verify();
    if (stored === null) localStorage.removeItem('selectedPropertyIds'); else localStorage.setItem('selectedPropertyIds', stored);
  });

  function open(catalog: Catalog = testCatalog()): void { backend.expectOne('/api/DataQueries/catalog').flush(catalog); detect(); }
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
    expect(get('.sentence').textContent).toBe('Bookings where check-in is this month, sorted by check-in');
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
    open({ ...testCatalog(), dataSets: [] });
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
    for (const control of all<HTMLInputElement | HTMLSelectElement>('select, input'))
      expect(control.labels?.length).withContext(control.className).toBeGreaterThan(0);
    for (const button of all('button')) expect(button.getAttribute('aria-label') || button.textContent?.trim()).toBeTruthy();
  });

  it('Enter in a value box runs the query, with the selected properties and the local date', () => {
    open();
    choose(get('.field-select'), 'nights');
    type(get('.value-input'), '3');
    get('form').dispatchEvent(new Event('submit', { cancelable: true }));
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
    expect(get('.sentence').textContent).toContain('nights is 9');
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

  it('Clear cancels a run and goes back to the start', () => {
    open();
    choose(get('.data-set'), 'rooms');
    expect(get('.sentence').textContent).toBe('Rooms');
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
    expect(get('form')).toBeNull();
    refuse(sent(), 400, { errors: { 'conditions[1]': ['Condition 1 (Check-in): wrong.'] } });
    expect(get('form')).not.toBeNull();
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
});
