import { ComponentFixture, TestBed } from '@angular/core/testing';
import { QueryColumn, QueryRow } from '../query-builder.service';
import { GroupChartComponent } from './group-chart.component';
import { barPoints, linePoints } from './group-chart.logic';

const month: QueryColumn = { key: 'arrival', label: 'Check-in (month)', format: 'month' };
const kind: QueryColumn = { key: 'kind', label: 'Room type', format: 'text' };
const money: QueryColumn = { key: 'money', label: 'Currency', format: 'text' };
const count: QueryColumn = { key: 'count', label: 'Count', format: 'number' };
const sum: QueryColumn = { key: 'sum_owed', label: 'Sum of unpaid balance', format: 'currency' };
const average: QueryColumn = { key: 'average_owed', label: 'Average of unpaid balance', format: 'currency' };

describe('Group chart points', () => {
  const rows: QueryRow[] = [
    { arrival: '2026-02-01', count: 3, average_owed: 5 }, { arrival: '2025-11-01', count: 1, average_owed: 2 }, { arrival: null, count: 9, average_owed: 9 }
  ];
  const values = (total: QueryColumn, more = false) => linePoints(rows, rows, month, total, 'month', more).points.map(p => p.value);

  it('a line is in the order of time, with empty months as 0 for a count and as a gap for an average', () => {
    expect(linePoints(rows, rows, month, count, 'month', false).points.map(p => p.group)).toEqual(['2025-11-01', '2025-12-01', '2026-01-01', '2026-02-01']);
    expect(values(count)).toEqual([1, 0, 0, 3]);
    expect(values(average)).toEqual([2, null, null, 5]);
    expect(linePoints(rows, rows, month, count, 'month', false).withoutDate).toBeTrue();
  });

  it('does not call a month empty when the API gave only the first groups', () => expect(values(count, true)).toEqual([1, null, null, 3]));

  it('fills weeks across the year end, and gives every currency the same dates', () => {
    const eur = [{ arrival: '2025-12-22', count: 1 }], all = [...eur, { arrival: '2026-01-05', count: 2 }];
    expect(linePoints(eur, all, month, count, 'week', false).points)
      .toEqual([{ group: '2025-12-22', value: 1 }, { group: '2025-12-29', value: 0 }, { group: '2026-01-05', value: 0 }]);
  });

  it('does not fill in a thousand years because of one wrong date, and says so', () => {
    const wrong = [{ arrival: '0202-01-01', count: 1 }, { arrival: '2026-01-01', count: 2 }];
    const line = linePoints(wrong, wrong, month, count, 'day', false);
    expect(line.points.length).toBe(2);
    expect(line.gapsHidden).toBeTrue();
  });

  it('has the 20 highest bars, highest first, and none for a group without a value', () => {
    const many: QueryRow[] = Array.from({ length: 25 }, (_, i) => ({ kind: `Type ${i}`, count: i }));
    const bars = barPoints([...many, { kind: 'None', count: null }], kind, count);
    expect(bars.points.length).toBe(20);
    expect(bars.points[0]).toEqual({ group: 'Type 24', value: 24 });
    expect(bars.groups).toBe(25);
  });

  it('keeps groups that are numbers in their own order', () => {
    const nights: QueryColumn = { key: 'nights', label: 'Nights', format: 'number' };
    expect(barPoints([{ nights: 10, count: 9 }, { nights: 2, count: 1 }, { nights: 3, count: 5 }], nights, count).points.map(p => p.group)).toEqual([2, 3, 10]);
  });
});

describe('GroupChartComponent', () => {
  let fixture: ComponentFixture<GroupChartComponent>;
  const page = () => fixture.nativeElement as HTMLElement;
  const text = () => page().textContent!.replace(/\s+/g, ' ');
  const choose = (selector: string, value: string) => {
    const select = page().querySelector<HTMLSelectElement>(selector)!;
    select.value = value;
    select.dispatchEvent(new Event('change'));
    fixture.detectChanges();
  };

  function show(inputs: Record<string, unknown>): GroupChartComponent {
    fixture = TestBed.createComponent(GroupChartComponent);
    for (const [name, value] of Object.entries(inputs)) fixture.componentRef.setInput(name, value);
    fixture.detectChanges();
    return fixture.componentInstance;
  }

  const rows: QueryRow[] = [
    { kind: 'Suite', money: 'EUR', count: 2, sum_owed: 500 }, { kind: 'Double', money: 'EUR', count: 5, sum_owed: 700.5 }, { kind: 'Double', money: 'INR', count: 1, sum_owed: 10000 }
  ];

  it('shows one total of one currency at a time', () => {
    const chart = show({ rows, group: kind, totals: [sum, count], split: money, currencyKey: 'money' });
    expect(chart.config().type).toBe('bar');
    expect(chart.config().data.datasets.length).toBe(1);
    expect(chart.config().data.datasets[0].data).toEqual([700.5, 500]);
    expect(chart.title()).toBe('Sum of unpaid balance (EUR)');

    choose('.chart-split', 'INR');
    expect(chart.config().data.datasets[0].data).toEqual([10000]);
    choose('.chart-total', 'count');
    expect(chart.title()).toBe('Count (INR)');
    expect(chart.config().data.datasets[0].data).toEqual([1]);
  });

  it('opens with a blank currency in the results, starting with the first real one', () => {
    const chart = show({ rows: [{ kind: 'Suite', money: null, count: 1, sum_owed: 7 }, ...rows], group: kind, totals: [sum], split: money, currencyKey: 'money' });
    expect(page().querySelector('canvas')).not.toBeNull();
    expect(chart.title()).toBe('Sum of unpaid balance (EUR)');
    expect(chart.config().data.datasets[0].data).toEqual([700.5, 500]);
    expect(Array.from(page().querySelectorAll('.chart-split option')).map(o => o.textContent)).toEqual(['EUR', 'INR', '(blank)']);

    choose('.chart-split', '');
    expect(chart.title()).toBe('Sum of unpaid balance (blank)');
    expect(chart.config().data.datasets[0].data).toEqual([7]);
  });

  it('opens when the only currency is blank', () => {
    const chart = show({ rows: [{ kind: 'Suite', money: null, count: 1, sum_owed: 7 }], group: kind, totals: [sum], split: money, currencyKey: 'money' });
    expect(chart.title()).toBe('Sum of unpaid balance (blank)');
    expect(page().querySelector('canvas')).not.toBeNull();
  });

  it('the hidden table is inside the hiding div and takes no room on the page', () => {
    const many = Array.from({ length: 200 }, (_, i) => ({ arrival: new Date(Date.UTC(2026, 0, 1 + i)).toISOString().slice(0, 10), count: i }));
    show({ rows: many, group: { ...month, format: 'date' }, totals: [count], period: 'day' });
    const hidden = page().querySelector<HTMLElement>('.for-screen-readers')!;
    expect(hidden.tagName).toBe('DIV');
    expect(hidden.querySelectorAll('table tbody tr').length).toBe(200);
    expect(getComputedStyle(hidden).position).toBe('absolute');
    expect(hidden.offsetHeight).toBe(1);
  });

  it('has no currency picker for one currency, and none without money', () => {
    show({ rows: rows.slice(0, 2), group: kind, totals: [sum], split: money, currencyKey: 'money' });
    expect(page().querySelector('.chart-split')).toBeNull();
    show({ rows, group: kind, totals: [count] });
    expect(page().querySelector('select')).toBeNull();
  });

  it('is a line for dates', () => {
    const chart = show({ rows: [{ arrival: '2025-12-01', count: 1 }, { arrival: '2026-01-01', count: 2 }], group: month, totals: [count], period: 'month' });
    expect(chart.config().type).toBe('line');
    expect(chart.config().data.datasets[0].data).toEqual([1, 2]);
  });

  it('says that only the 20 highest are drawn, and that the API gave only the first groups', () => {
    show({ rows: Array.from({ length: 30 }, (_, i) => ({ kind: `Type ${i}`, count: i })), group: kind, totals: [count], hasMore: true });
    expect(text()).toContain('Only the 20 highest of 30 are in the chart');
    expect(text()).toContain('first 30 groups only');
  });

  it('has the same values in a table for screen readers, and a description of the chart', () => {
    show({ rows: [...rows, { kind: null, money: 'EUR', count: 1, sum_owed: 1 }], group: kind, totals: [sum], split: money, currencyKey: 'money' });
    const lines = Array.from(page().querySelectorAll('.for-screen-readers tbody tr')).map(r => r.textContent!.trim());
    expect(lines.length).toBe(3);
    expect(lines[0]).toContain('Double');
    expect(lines[0]).toContain('700.50');
    expect(lines[2]).toContain('(blank)');
    expect(page().querySelector('canvas')!.getAttribute('aria-label')).toContain('Bar chart: Sum of unpaid balance (EUR) by Room type');
  });
});
