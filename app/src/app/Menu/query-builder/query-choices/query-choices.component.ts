import { Component, ElementRef, Injector, afterNextRender, computed, inject, input, model, output, signal } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatIconModule } from '@angular/material/icon';
import { MatSelectModule } from '@angular/material/select';
import { Catalog, CatalogField, SortDirection } from '../query-builder.service';
import {
  ConditionChoice, QueryChoices, comparisonsOf, conditionOn, findDataSet, findField, startingChoices, withComparison
} from '../query-builder.logic';

/**
 * The choices of a query: data set, conditions, columns and sort, with Run and Clear. It can be opened and closed.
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
    const fields = this.dataSet()?.fields ?? [];
    const chosen = this.choices().columns;
    return [...chosen.map(key => fields.find(f => f.key === key)).filter((f): f is CatalogField => !!f), ...fields.filter(f => !chosen.includes(f.key))];
  });
  readonly columnsFull = computed(() => this.choices().columns.length >= this.catalog().limits.maxColumns);
  readonly conditionsFull = computed(() => this.choices().conditions.length >= this.catalog().limits.maxConditions);

  private change(part: Partial<QueryChoices>): void { this.choices.update(c => ({ ...c, ...part })); }

  // ---------- data set ----------

  onDataSet(key: string): void {
    const dataSet = findDataSet(this.catalog(), key);
    if (dataSet) this.choices.set(startingChoices(dataSet));
  }

  // ---------- conditions ----------

  field(c: ConditionChoice): CatalogField | undefined { return findField(this.catalog(), this.choices().dataSet, c.field); }
  comparisons(c: ConditionChoice) { return comparisonsOf(this.catalog(), this.field(c)); }
  needs(c: ConditionChoice) { return this.comparisons(c).find(x => x.key === c.comparison)?.values ?? 'none'; }

  inputType(c: ConditionChoice): 'text' | 'number' | 'date' {
    const type = this.field(c)?.type;
    return this.needs(c) === 'days' || type === 'number' || type === 'currency' ? 'number' : type === 'date' ? 'date' : 'text';
  }

  valueLabel(c: ConditionChoice, index: number): string {
    if (this.needs(c) === 'days') return 'Days';
    return this.needs(c) === 'two' ? (index === 0 ? 'From' : 'To') : 'Value';
  }

  /** The picked hotels that are not among the hotels selected in the app. */
  notSelected(c: ConditionChoice): string {
    const field = this.field(c);
    const selected = this.selectedPropertyIds();
    if (!field?.isProperty || selected.length === 0) return '';
    return field.choices.filter(x => c.values.includes(x.key) && !selected.includes(Number(x.key))).map(x => x.label).join(', ');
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

  onSortField(key: string): void { this.change({ sortField: key || null }); }
  onSortDirection(value: string): void { this.change({ sortDirection: value as SortDirection }); }
  onMatch(value: string): void { this.change({ match: value === 'any' ? 'any' : 'all' }); }

  // ---------- run ----------

  /** The Run button, and Enter in any text, number or date box. */
  submit(event: Event): void {
    event.preventDefault();
    this.run.emit();
  }
}
