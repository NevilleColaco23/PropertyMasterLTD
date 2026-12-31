import { Component, ElementRef, Injector, afterNextRender, computed, inject, input, model, output, signal } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatIconModule } from '@angular/material/icon';
import { MatSelectModule } from '@angular/material/select';
import { Catalog, CatalogField, QueryGroup, QueryTotal, SortDirection } from '../query-builder.service';
import {
  ConditionChoice, GroupChoices, QueryChoices, comparisonsOf, conditionOn, findDataSet, findField, groupColumns, groupLabel, groupOn, groupsOf, hotelsNotSelected,
  startingChoices, totalKey, withComparison, withMode, withSort
} from '../query-builder.logic';

/**
 * The choices of a query: data set, conditions, columns (or groups and totals) and sort, with Run and Clear. It can be opened and closed.
 * Every field and comparison comes from the catalog; nothing here knows one by name.
 */
@Component({
  selector: 'app-query-choices',
  standalone: true,
  imports: [MatButtonModule, MatIconModule, MatSelectModule],
  templateUrl: './query-choices.component.html',
  styleUrl: './query-choices.component.css'
})
export class QueryChoicesComponent {
  private element = inject<ElementRef<HTMLElement>>(ElementRef);
  private injector = inject(Injector);

  readonly catalog = input.required<Catalog>();
  readonly choices = model.required<QueryChoices>();
  readonly open = model(true);
  readonly running = input(false);
  /** The API's message for a condition, by the condition's id. */
  readonly errors = input<Record<number, string>>({});
  /** The hotels selected in the app; empty means all of the user's hotels. */
  readonly selectedPropertyIds = input<number[]>([]);

  readonly run = output<void>();
  readonly clear = output<void>();

  readonly showColumns = signal(false);

  readonly dataSet = computed(() => findDataSet(this.catalog(), this.choices().dataSet));
  readonly filterFields = computed(() => this.dataSet()?.fields.filter(f => f.canFilter) ?? []);
  readonly sortFields = computed(() => this.dataSet()?.fields.filter(f => f.canSort) ?? []);
  /** The chosen columns in their order, then the others. */
  readonly columnList = computed(() => {
    const fields = this.dataSet()?.fields.filter(f => f.canShow !== false) ?? [];
    const chosen = this.choices().columns;
    return [...chosen.map(key => fields.find(f => f.key === key)).filter((f): f is CatalogField => !!f), ...fields.filter(f => !chosen.includes(f.key))];
  });
  readonly columnsFull = computed(() => this.choices().columns.length >= this.catalog().limits.maxColumns);
  /** The period does not take the place of another condition. */
  readonly conditionsFull = computed(() => this.choices().conditions.filter(c => c.field !== this.dataSet()?.periodField).length >= this.catalog().limits.maxConditions);
  readonly withoutConditions = computed(() => {
    const dataSet = this.dataSet();
    return dataSet?.periodField ? 'No conditions: a period of the last days is added when you run it.'
      : `No conditions: the query shows everything${dataSet?.scopeNote ? '' : ' in your selected properties'}.`;
  });
  readonly groupLabel = groupLabel;

  private change(part: Partial<QueryChoices>): void { this.choices.update(c => ({ ...c, ...part })); }

  // ---------- data set ----------

  onDataSet(key: string): void {
    const dataSet = findDataSet(this.catalog(), key);
    if (dataSet) this.choices.set(withMode(this.catalog(), startingChoices(dataSet), !!this.groups()));
  }

  // ---------- conditions ----------

  field(c: ConditionChoice): CatalogField | undefined { return findField(this.catalog(), this.choices().dataSet, c.field); }
  comparisons(c: ConditionChoice) { return comparisonsOf(this.catalog(), this.field(c)); }
  needs(c: ConditionChoice) { return this.comparisons(c).find(x => x.key === c.comparison)?.values ?? 'none'; }

  inputType(c: ConditionChoice): 'text' | 'number' | 'date' {
    const type = this.field(c)?.type;
    return this.needs(c) === 'days' || type === 'number' || type === 'currency' ? 'number' : type === 'date' || type === 'availability' ? 'date' : 'text';
  }

  valueLabel(c: ConditionChoice, index: number): string {
    if (this.needs(c) === 'days') return this.field(c)?.type === 'availability' ? 'Nights' : 'Days';
    return this.needs(c) === 'two' ? (index === 0 ? 'From' : 'To') : 'Value';
  }

  /** The hotels asked for that are not among the hotels selected in the app. */
  notSelected(c: ConditionChoice): string {
    return hotelsNotSelected(this.catalog(), this.choices().dataSet, c, this.selectedPropertyIds()).map(x => x.label).join(', ');
  }

  private replace(changed: ConditionChoice): void {
    this.change({ conditions: this.choices().conditions.map(c => c.id === changed.id ? changed : c) });
  }

  onField(c: ConditionChoice, key: string): void {
    const field = findField(this.catalog(), this.choices().dataSet, key);
    if (field) this.replace(conditionOn(this.catalog(), field, c.id));
  }

  onComparison(c: ConditionChoice, key: string): void {
    this.replace(withComparison(this.catalog(), this.choices().dataSet, c, key));
  }

  onValue(c: ConditionChoice, index: number, value: string): void {
    this.replace({ ...c, values: c.values.map((v, i) => i === index ? value : v) });
  }

  onList(c: ConditionChoice, values: string[]): void { this.replace({ ...c, values }); }

  addCondition(): void {
    const first = this.filterFields()[0];
    if (!first || this.conditionsFull()) return;
    const added = conditionOn(this.catalog(), first);
    this.change({ conditions: [...this.choices().conditions, added] });
    this.focus(`#condition-${added.id}-field`);
  }

  removeCondition(c: ConditionChoice): void {
    this.change({ conditions: this.choices().conditions.filter(x => x.id !== c.id) });
    this.focus('.add-condition');
  }

  /** Keeps keyboard users where they were working when a row appears or goes away. */
  private focus(selector: string): void {
    afterNextRender(() => this.element.nativeElement.querySelector<HTMLElement>(selector)?.focus(), { injector: this.injector });
  }

  // ---------- columns and sort ----------

  isChosen(key: string): boolean { return this.choices().columns.includes(key); }

  /** At least one column stays, and no more than the API allows. */
  canToggle(key: string): boolean { return this.isChosen(key) ? this.choices().columns.length > 1 : !this.columnsFull(); }

  toggleColumn(key: string): void {
    if (!this.canToggle(key)) return;
    const columns = this.choices().columns;
    this.change({ columns: this.isChosen(key) ? columns.filter(k => k !== key) : [...columns, key] });
  }

  moveColumn(key: string, delta: -1 | 1): void {
    const columns = [...this.choices().columns];
    const i = columns.indexOf(key);
    const j = i + delta;
    if (i < 0 || j < 0 || j >= columns.length) return;
    [columns[i], columns[j]] = [columns[j], columns[i]];
    this.change({ columns });
  }

  closeColumns(event: Event): void {
    if (!this.showColumns()) return;
    event.stopPropagation();
    this.showColumns.set(false);
    this.focus('.columns-btn');
  }

  onSortField(key: string): void { this.choices.update(c => withSort(c, key || null, this.sort().sortDirection)); }
  onSortDirection(value: string): void { this.choices.update(c => withSort(c, this.sort().sortField, value as SortDirection)); }
  onLimit(value: string): void { this.change({ limit: value }); }
  onMatch(value: string): void { this.change({ match: value === 'any' ? 'any' : 'all' }); }

  // ---------- groups and totals ----------

  readonly groups = computed(() => groupsOf(this.choices()));
  /** The order of the mode on screen. */
  readonly sort = computed(() => this.groups() ?? this.choices());
  readonly groupFields = computed(() => this.dataSet()?.fields.filter(f => f.canGroup) ?? []);
  readonly totalFields = computed(() => this.dataSet()?.fields.filter(f => f.canTotal) ?? []);
  /** A data set without numbers can only be counted. */
  readonly totalKinds = computed(() => this.catalog().totals.filter(t => t.key === 'count' || this.totalFields().length > 0));
  /** What the results can be sorted by, with its label. */
  readonly sortChoices = computed(() => this.groups() ? groupColumns(this.catalog(), this.choices()) : this.sortFields());
  readonly secondGroup = computed(() => this.groups()?.by[1]?.field ?? '');
  readonly nextTotal = computed(() => {
    const totals = this.groups()?.totals ?? [];
    if (totals.length >= this.catalog().limits.maxTotals) return null;
    const all: QueryTotal[] = this.totalKinds().flatMap((k): QueryTotal[] =>
      k.key === 'count' ? [{ kind: k.key, field: null }] : this.totalFields().map(f => ({ kind: k.key, field: f.key })));
    return all.find(t => totals.every(x => totalKey(x) !== totalKey(t))) ?? null;
  });

  onMode(grouped: boolean): void { this.showColumns.set(false); this.choices.update(c => withMode(this.catalog(), c, grouped)); }

  isDate(group: QueryGroup): boolean { return findField(this.catalog(), this.choices().dataSet, group.field)?.type === 'date'; }

  /** The other group's field is not offered: the two must differ. */
  groupFieldsFor(index: number): CatalogField[] {
    const other = this.groups()?.by[1 - index]?.field;
    return this.groupFields().filter(f => f.key !== other);
  }

  onGroup(index: number, key: string): void {
    const by = [...(this.groups()?.by ?? [])];
    const field = this.groupFields().find(f => f.key === key);
    if (field) by[index] = groupOn(field); else by.splice(index, 1);
    this.changeGroups({ by });
  }

  onPeriod(index: number, by: string): void { this.changeGroups({ by: this.groups()!.by.map((g, i) => i === index ? { ...g, by } : g) }); }

  onTotalKind(index: number, kind: string): void {
    const field = kind === 'count' ? null : this.groups()!.totals[index].field ?? this.totalFields()[0]?.key ?? null;
    this.changeTotal(index, { kind, field });
  }

  onTotalField(index: number, field: string): void { this.changeTotal(index, { ...this.groups()!.totals[index], field }); }

  addTotal(): void {
    const next = this.nextTotal(), groups = this.groups();
    if (!next || !groups) return;
    this.changeGroups({ totals: [...groups.totals, next] });
    this.focus('.total:last-of-type select');
  }

  removeTotal(index: number): void {
    this.changeGroups({ totals: this.groups()!.totals.filter((_, i) => i !== index) });
    this.focus('.add-total');
  }

  private changeTotal(index: number, total: QueryTotal): void {
    this.changeGroups({ totals: this.groups()!.totals.map((t, i) => i === index ? total : t) });
  }

  /** An order by something that is gone goes too. */
  private changeGroups(part: Partial<GroupChoices>): void {
    const groups = this.groups();
    if (!groups) return;
    const next: QueryChoices = { ...this.choices(), groups: { ...groups, ...part } };
    const known = groupColumns(this.catalog(), next).some(c => c.key === groups.sortField);
    this.choices.set(known ? next : withSort(next, null, 'asc'));
  }

  // ---------- run ----------

  /** The Run button, and Enter in any text, number or date box. */
  submit(event: Event): void {
    event.preventDefault();
    this.run.emit();
  }
}
