import { Component, DestroyRef, ElementRef, Injector, OnInit, afterNextRender, computed, effect, inject, linkedSignal, signal, viewChild } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { HttpErrorResponse } from '@angular/common/http';
import { Router } from '@angular/router';
import { MatButtonModule } from '@angular/material/button';
import { MatIconModule } from '@angular/material/icon';
import { MatProgressBarModule } from '@angular/material/progress-bar';
import { MatTooltipModule } from '@angular/material/tooltip';
import { Subject, catchError, map, of, switchMap } from 'rxjs';

import { AssistantService } from '../../core/assistant/assistant.service';
import { AuthService } from '../../core/auth/services/auth.service';
import { PropertySelectionComponent } from '../../property/property-selection/property-selection.component';
import { HelpButtonComponent } from '../../shared/help-button/help-button.component';
import { QUERY_BUILDER_ADMIN_HELP, QUERY_BUILDER_HELP } from '../../shared/page-help/bookings-help.content';
import { Catalog, QueryBuilderService, QueryColumn, QueryRequest, QueryResult, QueryRow, SavedQuery, SortDirection, Suggestion } from './query-builder.service';
import {
  AskProblem, QueryChoices, QueryProblem, buildRequest, countedAs, describeLimit, describeQuery, findDataSet, findField, foundRows, formatGroup, formatValue, groupsOf, hotelsNotSelected, includesCancelled,
  leaveOutCancelled, localToday, readAskProblem, readFileError, readProblem, rowsOf, sameQuery, sameShape, sortOf, splitOf, startingChoices, suggestedChoices, totalKey, withCondition, withSort
} from './query-builder.logic';
import { GroupChartComponent } from './group-chart/group-chart.component';
import { HotelRoomsService } from './looks/hotel-rooms.service';
import { PictureGrouping, PictureInput, PicturePage } from './looks/look-picture';
import { LookPickerComponent } from './looks/look-picker.component';
import { LookStageComponent, NO_NOTE, StageState } from './looks/look-stage.component';
import { Look, lookStyle, rememberLook, rememberedLook } from './looks/looks';
import { wantsNoMovement } from './looks/motion';
import { QueryChoicesComponent } from './query-choices/query-choices.component';
import { QuerySentenceComponent } from './query-sentence/query-sentence.component';
import { RefusedChoices, SavedQueriesComponent } from './saved-queries/saved-queries.component';

/** How long a question may take before the page says that it is still working on it. */
const SLOW_AFTER = 10_000;
/** The check-in in the API's catalog. */
const DAY_COLUMN = 'checkIn';

/** A query that was sent, with the choices it was made from. The sequence is for a question or a saved query, not for a change by hand. */
interface SentQuery { request: QueryRequest; choices: QueryChoices; play: 'sequence' | 'fade'; }
interface ShownQuery extends SentQuery { result: QueryResult; }

/**
 * Query Builder: the user types what they want to see, and the AI turns it into the choices (data set, conditions, columns
 * from the API's catalog) that can also be made by hand. The API runs them.
 * Sorting and paging are the API's too: they repeat the last query, with the same properties and the same local date.
 */
@Component({
  selector: 'app-query-builder',
  standalone: true,
  imports: [GroupChartComponent, HelpButtonComponent, LookPickerComponent, LookStageComponent, QueryChoicesComponent, QuerySentenceComponent, SavedQueriesComponent, MatButtonModule, MatIconModule, MatProgressBarModule, MatTooltipModule],
  templateUrl: './query-builder.component.html',
  styleUrl: './query-builder.component.css',
  providers: [HotelRoomsService],
  host: { '(window:focus)': 'readSelection()', '(window:storage)': 'readSelection()', '[class.has-look]': '!!look().colors', '[style]': 'lookColors()' }
})
export class QueryBuilderComponent implements OnInit {
  /** The data for system admins is explained only to users who have it. */
  readonly help = computed(() => this.catalog()?.dataSets.some(s => s.scopeNote)
    ? { ...QUERY_BUILDER_HELP, sections: [...QUERY_BUILDER_HELP.sections, ...QUERY_BUILDER_ADMIN_HELP] } : QUERY_BUILDER_HELP);

  private service = inject(QueryBuilderService);
  private router = inject(Router);
  private destroyRef = inject(DestroyRef);
  private element = inject<ElementRef<HTMLElement>>(ElementRef);
  private injector = inject(Injector);
  readonly assistant = inject(AssistantService);

  // ---------- the page ----------
  readonly state = signal<'loading' | 'ready' | 'denied' | 'failed'>('loading');
  readonly catalog = signal<Catalog | null>(null);
  readonly choices = signal<QueryChoices | null>(null);
  readonly choicesOpen = signal(false);
  /** The choices the page starts with. */
  readonly startChoices = signal<QueryChoices | null>(null);
  /** The demo login is shared, so it cannot save anything. */
  readonly canSaveQueries = !inject(AuthService).isGuestUser();
  private readonly savedQueries = viewChild(SavedQueriesComponent);
  /** The hotels selected in the app, read again whenever the user does something here. */
  readonly propertyIds = signal<number[]>([], { equal: (a, b) => a.join() === b.join() });

  // ---------- the sentence ----------
  readonly text = signal('');
  private readonly asks = new Subject<string | null>();
  readonly asking = signal(false);
  readonly askProblem = signal('');
  /** Parts of the sentence that are not in the choices: nothing runs until the user has decided. */
  readonly notUnderstood = signal<string[]>([]);
  /** The sentence names hotels that are not selected in the app: nothing runs until the user has decided. */
  private readonly hotelsPending = signal(false);
  readonly missingHotels = computed(() => {
    const catalog = this.catalog(), choices = this.choices();
    if (!this.hotelsPending() || !catalog || !choices) return [];
    const missing = choices.conditions.flatMap(c => hotelsNotSelected(catalog, choices.dataSet, c, this.propertyIds()));
    return missing.filter((h, i) => missing.findIndex(x => x.key === h.key) === i);
  });
  readonly missingHotelNames = computed(() => this.missingHotels().map(h => h.label).join(', '));
  readonly examples = computed(() => (this.catalog()?.dataSets ?? []).flatMap(s => s.examples).slice(0, 3));
  /** There is something to describe: a sentence was understood, or the user works by hand. */
  readonly started = signal(false);

  // ---------- a saved query ----------
  /** Parts of the opened query that are not available any more: nothing runs until the user has decided. */
  readonly removed = signal<string[]>([]);

  // ---------- the query ----------
  private readonly runs = new Subject<SentQuery | null>();
  readonly pending = signal<SentQuery | null>(null);
  readonly shown = signal<ShownQuery | null>(null);
  readonly problem = signal<string>('');
  /** The API's message for a condition, by the condition's id. */
  readonly conditionErrors = signal<Record<number, string>>({});
  private readonly pageSize = signal(25);

  // ---------- the file ----------
  readonly exporting = signal(false);
  /** The last file does not have every row. */
  readonly exportNote = signal('');

  readonly pageSizes = computed(() => [25, 50, 100].filter(n => n <= (this.catalog()?.limits.maxPageSize ?? 25)));

  /**
   * The query in plain words, always made from choices and never from text of the AI. With results on screen: what they
   * show. Before that: what is being run, or what Run would do.
   */
  readonly understood = computed(() => {
    const catalog = this.catalog();
    const shown = this.shown(), sent = shown ?? this.pending();
    const choices = sent?.choices ?? (this.started() || this.choicesOpen() ? this.choices() : null);
    return catalog && choices ? describeQuery(catalog, choices, shown ? shown.result.limitedPer ?? null : undefined, sent?.request.localDate) : '';
  });

  /** The choices or the selected hotels are no longer those of the results. */
  readonly changed = computed(() => {
    const catalog = this.catalog(), choices = this.choices(), shown = this.shown();
    return !!catalog && !!choices && !!shown && !sameQuery(buildRequest(catalog, choices, this.propertyIds(), '', this.pageSize()), shown.request);
  });

  // ---------- groups and totals ----------
  /** The groups and totals of the results; null for a list. */
  readonly shownGroups = computed(() => { const shown = this.shown(); return shown ? groupsOf(shown.choices) : null; });
  /** All groups are here already, so the page turns their pages itself. */
  private readonly groupPage = signal(1);
  readonly view = signal<'table' | 'chart'>('table');

  /** What the chart needs. Null when there is none: two group fields, or bars that are amounts of different currencies. */
  readonly chart = computed(() => {
    const catalog = this.catalog(), shown = this.shown(), groups = this.shownGroups();
    if (!catalog || !shown || !groups || groups.by.length !== 1 || !shown.result.rows.length) return null;
    const { columns, rows } = shown.result, hasMore = shown.result.hasMore || this.limited();
    const split = splitOf(catalog, shown.request.dataSet, groups.totals);
    const group = columns.find(c => c.key === groups.by[0].field);
    if (!group || split?.key === group.key) return null;
    return {
      rows, group, totals: columns.filter(c => groups.totals.some(t => totalKey(t) === c.key)), split: columns.find(c => c.key === split?.key) ?? null,
      currencyKey: findDataSet(catalog, shown.request.dataSet)?.currencyField ?? null, period: groups.by[0].by, hasMore: !!hasMore
    };
  });
  readonly showsChart = computed(() => this.view() === 'chart' && !!this.chart());

  /** The limit left something out. */
  private readonly limited = computed(() => { const r = this.shown()?.result; return !!r && (r.matching ?? 0) > r.total; });
  /** "2 of 57 bookings", or "6 of 57 groups (the first 3 for each currency)". Empty when the limit left nothing out. */
  readonly limitedCount = computed(() => {
    const catalog = this.catalog(), shown = this.shown();
    if (!catalog || !shown || !this.limited()) return '';
    const { total, matching, limitedPer } = shown.result, per = findField(catalog, shown.request.dataSet, limitedPer ?? null);
    return `${total.toLocaleString()} of ${matching!.toLocaleString()} ${this.shownGroups() ? 'groups' : this.counted()}`
      + (per ? ` (the ${describeLimit(shown.choices.limit ?? '', '', per)})` : '');
  });

  /**
   * That the selected hotels do not narrow this data. Also there before the first result and when nothing was found.
   * Not a status: screen readers find it at the results, but do not hear it again with every question.
   */
  readonly scopeNote = computed(() => {
    const catalog = this.catalog(), choices = (this.shown() ?? this.pending())?.choices ?? (this.started() || this.choicesOpen() ? this.choices() : null);
    return (catalog && choices && findDataSet(catalog, choices.dataSet)?.scopeNote) || '';
  });
  /** The days the results are about, for data with a period: "today" there is the UTC day. */
  readonly daysNote = computed(() => {
    const days = this.shown()?.result.days;
    if (!days) return '';
    const [from, to] = [days.from, days.to].map(d => formatValue(d, 'date', null));
    return days.to < days.from ? 'No day is left in this period. Days are UTC days, so today can begin later here than on your clock.'
      : `Days shown: ${from === to ? from : `${from} to ${to}`} (UTC).`;
  });

  /** Notes above the results. */
  readonly groupNotes = computed(() => {
    const catalog = this.catalog(), shown = this.shown(), groups = this.shownGroups();
    if (!catalog || !shown || !shown.result.rows.length) return [];
    const dataSet = findDataSet(catalog, shown.request.dataSet);
    if (!groups) return dataSet?.splitNote && shown.result.limitedPer ? [dataSet.splitNote] : [];
    const notes: string[] = [];
    if (shown.result.hasMore) notes.push(`Only the first ${shown.result.rows.length.toLocaleString()} groups are shown. There are more: add conditions or make bigger groups to see them all.`);
    const split = splitOf(catalog, shown.request.dataSet, groups.totals);
    // The first ones of a single hotel are kept apart from nothing
    const apart = !shown.request.limit || new Set(shown.result.rows.map(r => split && r[split.key])).size > 1;
    if (dataSet?.splitNote && split && apart) notes.push(dataSet.splitNote);
    const overlap = this.overlap();
    if (overlap) notes.push(overlap);
    return notes;
  });
  /** The note about groups that share rows, such as staff who work in two hotels. Empty when each row is in one group. */
  private readonly overlap = computed(() => {
    const catalog = this.catalog(), shown = this.shown(), groups = this.shownGroups();
    if (!catalog || !shown || !groups) return '';
    const field = groups.by.map(g => findField(catalog, shown.request.dataSet, g.field)).find(f => f?.groupNote);
    return field && new Set(shown.result.rows.map(r => r[field.key])).size > 1 ? field.groupNote! : '';
  });
  /** What the results have although nobody asked for it: "Cancelled bookings". */
  readonly leftOutRows = computed(() => {
    const catalog = this.catalog(), shown = this.shown();
    return (catalog && shown && findDataSet(catalog, shown.request.dataSet)?.leftOutRows) || 'Cancelled bookings';
  });
  /** Cancelled rows count in these totals and nobody asked for them. */
  readonly cancelledIncluded = computed(() => {
    const catalog = this.catalog(), shown = this.shown();
    return !!catalog && !!shown && shown.result.rows.length > 0 && includesCancelled(catalog, shown.choices);
  });
  readonly canLeaveOutCancelled = computed(() => {
    const catalog = this.catalog(), choices = this.choices();
    return !!catalog && !!choices && !this.changed() && !!leaveOutCancelled(catalog, choices);
  });

  /** The page of the table on screen. A list has one page of rows here, groups have all of them. */
  readonly table = computed(() => {
    const result = this.shown()?.result;
    if (!result || !this.shownGroups()) return result ?? null;
    const pageSize = this.pageSize(), page = this.groupPage();
    return { ...result, page, pageSize, rows: result.rows.slice((page - 1) * pageSize, page * pageSize) };
  });

  readonly pageCount = computed(() => {
    const table = this.table();
    return table ? Math.max(1, Math.ceil(table.total / table.pageSize)) : 1;
  });

  readonly range = computed(() => {
    const r = this.table();
    if (!r) return '';
    if (!r.rows.length) return `0 of ${r.total.toLocaleString()}`;
    const first = (r.page - 1) * r.pageSize + 1;
    return `${first.toLocaleString()}–${(first + r.rows.length - 1).toLocaleString()} of ${r.total.toLocaleString()}`;
  });

  // ---------- the look ----------
  readonly look = signal<Look>(rememberedLook());
  readonly lookColors = computed(() => lookStyle(this.look()));
  /** The picture that is there now, or why there is none. */
  readonly stage = signal<StageState>(NO_NOTE);
  /** From a question or a saved query until its results, an error or the daily limit. */
  readonly searching = computed(() => this.asking() || this.pending()?.play === 'sequence');
  readonly slow = signal(false);
  /** The selected rows of the table on screen. Other rows start without any. */
  readonly selected = linkedSignal<PicturePage | null, number[]>({ source: this.table, computation: () => [] });
  /** Rows belong to parts of the picture only when it is on screen; groups only in some pictures. */
  readonly canPick = computed(() => !!this.look().picture && this.stage().visible && (!this.shownGroups() || this.stage().picksGroups));

  /** What the rows of the data are: "bookings". */
  private readonly counted = computed(() => {
    const catalog = this.catalog(), shown = this.shown();
    return (catalog && shown && foundRows(catalog, shown.choices)) || rowsOf(catalog && shown ? findDataSet(catalog, shown.request.dataSet) : undefined);
  });
  /** Why the results are empty. The hotel can have rooms, only none that is free. */
  readonly nothingFound = computed(() => {
    const catalog = this.catalog(), shown = this.shown(), rows = catalog && shown ? foundRows(catalog, shown.choices) : '';
    return rows ? `No ${countedAs(rows, 1)} was found for these nights. Try other nights, or fewer conditions.` : 'No results. Try fewer or wider conditions.';
  });
  private readonly noun = computed(() => {
    const catalog = this.catalog(), shown = this.shown();
    if (!catalog || !shown) return '';
    return countedAs(this.shownGroups() ? 'groups' : this.counted(), shown.result.total);
  });
  /** "9 bookings found", for screen readers. */
  readonly found = computed(() => {
    const shown = this.shown();
    if (!shown || this.pending()) return '';
    return this.limitedCount() || `${shown.result.hasMore ? 'More than ' : ''}${shown.result.total.toLocaleString()} ${this.noun()} found`;
  });

  private readonly grouping = computed((): PictureGrouping | null => {
    const catalog = this.catalog(), shown = this.shown(), groups = this.shownGroups();
    if (!catalog || !shown || !groups) return null;
    const { columns, rows, hasMore } = shown.result, column = (key: string | undefined) => columns.find(c => c.key === key);
    return {
      rows, by: groups.by.flatMap(g => column(g.field) ?? []), totals: groups.totals.flatMap(t => { const c = column(totalKey(t)); return c ? [{ column: c, kind: t.kind }] : []; }),
      noShares: this.limited() || !!this.overlap(),
      split: column(splitOf(catalog, shown.request.dataSet, groups.totals)?.key) ?? null, hasMore: !!hasMore
    };
  });

  /** Everything the picture of the look gets. */
  readonly pictureInput = computed((): PictureInput => {
    const catalog = this.catalog(), shown = this.shown();
    const state = this.searching() ? 'thinking' : this.notUnderstood().length ? 'notUnderstood' : shown ? 'result' : 'idle';
    const names = catalog?.dataSets.flatMap(s => s.fields).find(f => f.isProperty)?.choices ?? [];
    // Data about the whole system belongs to no hotel, so no hotel is drawn with it
    const wholeSystem = !!catalog && !!shown && !!findDataSet(catalog, shown.request.dataSet)?.scopeNote;
    const hotels = state !== 'result' ? this.propertyIds() : wholeSystem ? [] : shown!.request.propertyIds;
    return {
      state, play: shown?.play ?? 'fade', page: this.table(), total: shown?.result.total ?? 0, noun: this.noun(), counted: this.counted(),
      grouped: !!this.shownGroups(), groups: this.chart(), grouping: this.grouping(),
      hotels: hotels.map(id => ({ id, name: names.find(n => n.key === String(id))?.label ?? '' })),
      canSeeRooms: !!catalog?.dataSets.some(s => s.key === 'rooms'),
      roomColumn: shown?.request.dataSet === 'rooms' ? 'code' : 'room',
      currencyKey: catalog && shown ? findDataSet(catalog, shown.request.dataSet)?.currencyField ?? null : null,
      dayColumn: DAY_COLUMN,
      selected: this.selected(), rowAt: this.rowAt
    };
  });
  private readonly rowAt = (index: number) => this.element.nativeElement.querySelectorAll<HTMLElement>('.results tbody tr')[index] ?? null;

  constructor() {
    effect(onCleanup => {
      this.slow.set(false);
      if (!this.searching() && !this.pending()) return;
      const timer = setTimeout(() => this.slow.set(true), SLOW_AFTER);
      onCleanup(() => clearTimeout(timer));
    });

    // Without the assistant the page still works by hand
    effect(() => { if (this.assistant.checked() && !this.assistant.available()) this.choicesOpen.set(true); });
  }

  ngOnInit(): void {
    // Leaving the page, Clear and a change by hand cancel the call, so a late answer cannot overwrite anything
    this.asks.pipe(
      switchMap(text => text === null ? of(null) : this.service.suggest(text, localToday()).pipe(
        map(suggestion => ({ suggestion, problem: null as AskProblem | null })),
        catchError((error: unknown) => of({ suggestion: null as Suggestion | null, problem: readAskProblem(error) as AskProblem | null }))
      )),
      takeUntilDestroyed(this.destroyRef)
    ).subscribe(answer => {
      this.asking.set(false);
      if (!answer) return;
      if (answer.suggestion) this.use(answer.suggestion);
      else if (answer.problem) {
        this.askProblem.set(answer.problem.message);
        if (answer.problem.limitReached) {
          this.assistant.available.set(false);
          this.assistant.whyNot.set(answer.problem.message);
        }
      }
      this.assistant.refreshStatus();   // the messages left today, here and in the chat panel
    });
    this.assistant.refreshStatus();

    // switchMap: a newer run cancels the one before it, so an old answer can never replace a newer one
    this.runs.pipe(
      switchMap(query => query === null ? of(null) : this.service.run(query.request).pipe(
        map(result => ({ query, result, problem: null as QueryProblem | null })),
        catchError((error: unknown) => of({ query, result: null, problem: readProblem(error) as QueryProblem | null }))
      )),
      takeUntilDestroyed(this.destroyRef)
    ).subscribe(answer => {
      this.pending.set(null);
      this.groupPage.set(1);
      if (answer?.result) this.shown.set({ ...this.withAdded(answer.query, answer.result), result: answer.result });
      else if (answer?.problem) this.showProblem(answer.problem, answer.query.choices);
    });

    this.load();
  }

  load(): void {
    this.state.set('loading');
    this.readSelection();
    this.service.catalog().pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: catalog => {
        this.catalog.set(catalog);
        this.startChoices.set(catalog.dataSets.length ? startingChoices(catalog.dataSets[0]) : null);
        this.choices.set(this.startChoices());
        this.state.set('ready');
      },
      error: (error: unknown) => this.state.set(error instanceof HttpErrorResponse && error.status === 403 ? 'denied' : 'failed')
    });
  }

  readSelection(): void { this.propertyIds.set(PropertySelectionComponent.getSelectedPropertyIds()); }

  // ---------- the sentence ----------

  ask(): void {
    const text = this.text().trim();
    if (!text || this.asking()) return;
    this.askProblem.set('');
    this.asking.set(true);
    this.asks.next(text);
  }

  /** Fills in the choices, and runs them only when nothing is left to decide. */
  private use(suggestion: Suggestion): void {
    this.savedQueries()?.close();   // another question, not a change of the opened query
    this.forgetResults();
    this.readSelection();
    this.choices.set(suggestedChoices(suggestion.query));
    this.started.set(true);
    this.notUnderstood.set(suggestion.notUnderstood);
    if (!suggestion.notUnderstood.length) this.runUnlessHotelsMissing();
    else if (this.look().picture && !wantsNoMovement())
      this.element.nativeElement.querySelector('app-query-sentence')?.animate(
        [{ transform: 'none' }, { transform: 'translateX(-7px)' }, { transform: 'translateX(7px)' }, { transform: 'none' }], { duration: 260 });
  }

  showAnyway(): void {
    this.notUnderstood.set([]);
    this.removed.set([]);
    this.runUnlessHotelsMissing();
  }

  private runUnlessHotelsMissing(): void {
    this.readSelection();
    this.hotelsPending.set(true);
    if (!this.missingHotels().length) this.run('sequence');
  }

  /** Adds the hotels to the selection of the whole app, as Change Properties does, and runs. */
  selectHotelsAndRun(): void {
    this.readSelection();
    const ids = [...this.propertyIds(), ...this.missingHotels().map(h => Number(h.key))];
    localStorage.setItem('selectedPropertyIds', JSON.stringify(ids));
    this.run('sequence');
  }

  /** The user takes over: an answer that is still on its way must not overwrite their choices. */
  private stopAsking(): void {
    if (!this.asking()) return;
    this.asks.next(null);
    this.askProblem.set('Your question was set aside because you made a choice by hand. Press Show to ask it again.');
    this.assistant.refreshStatus();
  }

  private forgetResults(): void {
    this.runs.next(null);   // cancels a run that is still going
    this.shown.set(null);
    this.exportNote.set('');
    this.problem.set('');
    this.conditionErrors.set({});
    this.notUnderstood.set([]);
    this.removed.set([]);
    this.hotelsPending.set(false);
  }

  // ---------- saved queries ----------

  /** Fills in the choices of a saved query and runs them, unless there is something to decide first. */
  openSaved(saved: SavedQuery): void {
    if (!saved.query) return;
    if (this.asking()) this.assistant.refreshStatus();   // the question may have been counted already
    this.asks.next(null);
    this.forgetResults();
    this.text.set('');
    this.askProblem.set('');
    this.choices.set(suggestedChoices(saved.query));
    this.started.set(true);
    this.removed.set(saved.removed);
    if (!saved.removed.length) this.runUnlessHotelsMissing();
  }

  onRefused(refused: RefusedChoices): void { this.showProblem(readProblem(refused.error, 'The query could not be saved. Please try again.'), refused.choices); }

  // ---------- choices ----------

  onOpen(open: boolean): void {
    this.choicesOpen.set(open);
    // The button that closed them is gone
    if (!open) afterNextRender(() => this.element.nativeElement.querySelector<HTMLElement>('.by-hand')?.focus(), { injector: this.injector });
  }

  onChoices(next: QueryChoices): void {
    this.stopAsking();
    this.started.set(true);
    const before = this.choices();
    this.readSelection();
    this.choices.set(next);

    // A message goes away once its condition is changed
    const same = new Set(next.conditions.filter(c => before?.conditions.includes(c)).map(c => c.id));
    this.conditionErrors.update(errors => Object.fromEntries(Object.entries(errors).filter(([id]) => same.has(Number(id)))));

    const catalog = this.catalog()!;
    if (before && sameShape(before, next) && JSON.stringify(sortOf(catalog, before)) !== JSON.stringify(sortOf(catalog, next))) this.repeatSorted();
  }

  clear(): void {
    const catalog = this.catalog();
    if (!catalog?.dataSets.length) return;
    this.savedQueries()?.close();
    this.asks.next(null);
    this.forgetResults();
    this.readSelection();
    this.choices.set(this.startChoices());
    this.started.set(false);
    this.text.set('');
    this.askProblem.set('');
  }

  // ---------- running ----------

  runByHand(): void {
    this.stopAsking();
    this.run();
  }

  /** Runs the choices as they are now. */
  private run(play: SentQuery['play'] = 'fade'): void {
    const catalog = this.catalog(), choices = this.choices();
    if (!catalog || !choices) return;
    this.started.set(true);
    this.notUnderstood.set([]);
    this.removed.set([]);
    this.hotelsPending.set(false);
    this.readSelection();
    this.send({ request: buildRequest(catalog, choices, this.propertyIds(), localToday(), this.pageSize()), choices, play });
  }

  /** Adds the condition that leaves out cancelled rows, where the user can see and remove it, and runs again. */
  leaveOutCancelled(): void {
    const catalog = this.catalog(), choices = this.choices();
    const without = catalog && choices && leaveOutCancelled(catalog, choices);
    if (!without) return;
    this.stopAsking();
    this.choices.set(without);
    this.run();
  }

  private send(query: SentQuery): void {
    this.problem.set('');
    this.exportNote.set('');
    this.conditionErrors.set({});
    this.pending.set(query);
    this.runs.next(query);
  }

  /** Repeats the last query in the chosen order. Other choices that were not run yet stay out of it. */
  private repeatSorted(): void {
    const last = this.pending() ?? this.shown();
    const choices = this.choices();
    if (!last || !choices || last.request.dataSet !== choices.dataSet) return;
    const groups = groupsOf(choices);
    // Other groups or totals were not run yet, and their order means nothing for these
    if (!!groups !== !!groupsOf(last.choices) || (groups && !sameShape(choices, last.choices))) return;
    const { sortField, sortDirection } = groups ?? choices;
    this.send({ request: { ...last.request, sortField, sortDirection, page: 1 }, choices: withSort(last.choices, sortField, sortDirection), play: 'fade' });
  }

  /** The query with the condition the API added, which is then one of the choices on screen too, to see and to change. */
  private withAdded(query: SentQuery, result: QueryResult): SentQuery {
    const added = result.addedCondition;
    if (!added) return query;
    const choices = withCondition(query.choices, added);
    if (this.choices() === query.choices) this.choices.set(choices);
    const { page, pageSize, propertyIds, localDate } = query.request;
    return { ...query, choices, request: { ...buildRequest(this.catalog()!, choices, propertyIds, localDate, pageSize), page } };
  }

  goToPage(page: number): void {
    const shown = this.shown();
    if (!shown || this.pending() || page < 1 || page > this.pageCount()) return;
    if (this.shownGroups()) return this.groupPage.set(page);
    this.send({ request: { ...shown.request, page }, choices: shown.choices, play: 'fade' });
  }

  setPageSize(value: string): void {
    this.pageSize.set(Number(value));
    this.groupPage.set(1);
    const last = this.pending() ?? this.shown();
    if (last && !groupsOf(last.choices)) this.send({ request: { ...last.request, page: 1, pageSize: this.pageSize() }, choices: last.choices, play: 'fade' });
  }

  /** Downloads every row of what the results show, not only this page. */
  exportCsv(): void {
    const shown = this.shown();
    if (!shown || this.exporting()) return;
    this.exporting.set(true);
    this.exportNote.set('');
    this.problem.set('');
    this.service.export({ ...shown.request, page: 1 }).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: ({ file, limit }) => {
        this.exporting.set(false);
        const url = URL.createObjectURL(file);
        const link = document.createElement('a');
        link.href = url;
        link.download = `${shown.request.dataSet}_${localToday()}.csv`;   // never the name of a saved query: it can hold a guest's name
        link.click();
        URL.revokeObjectURL(url);
        if (limit) this.exportNote.set(`The file has only the first ${limit.toLocaleString()} ${groupsOf(shown.choices) ? 'groups' : 'rows'}. There are more: add conditions to get them in smaller files.`);
      },
      error: async (error: unknown) => {
        const reason = await readFileError(error);
        this.exporting.set(false);
        // Not next to the results of another query
        if (this.shown()?.request === shown.request) this.showProblem(readProblem(reason, 'The file could not be made. Please try again.'), shown.choices);
      }
    });
  }

  private showProblem(problem: QueryProblem, choices: QueryChoices): void {
    this.problem.set(problem.message);
    // The API counts the conditions of the request; the rows may have changed since
    const now = this.choices()?.conditions ?? [];
    const errors: Record<number, string> = {};
    for (const [number, message] of Object.entries(problem.conditions)) {
      const sent = choices.conditions[Number(number) - 1];
      if (sent && now.includes(sent)) errors[sent.id] = message;
    }
    this.conditionErrors.set(errors);
    if (Object.keys(errors).length) this.choicesOpen.set(true);
    else if (Object.keys(problem.conditions).length) this.problem.set(Object.values(problem.conditions).join(' '));
  }

  // ---------- the look ----------

  /** Other colours and another picture. The question and the result stay, and nothing is asked again. */
  onLook(look: Look): void {
    this.stage.set(NO_NOTE);
    this.look.set(look);
    rememberLook(look);
  }

  /** Shows which window belongs to a row; the same row again takes that away. Marking text to copy it is not a click. */
  onRow(index: number): void {
    if (!this.canPick() || window.getSelection()?.toString()) return;
    this.selected.update(rows => rows.length === 1 && rows[0] === index ? [] : [index]);
  }

  // ---------- table ----------

  canSort(column: QueryColumn): boolean {
    const shown = this.shown(), catalog = this.catalog(), choices = this.choices();
    if (this.shownGroups()) return !!choices && sameShape(shown!.choices, choices);
    return !!shown && !!catalog && !!choices && !groupsOf(choices) && shown.request.dataSet === this.choices()?.dataSet
      && !!findField(catalog, shown.request.dataSet, column.key)?.canSort;
  }

  sortBy(column: QueryColumn): void {
    const choices = this.choices(), shown = this.shown();
    if (!choices || !shown || !this.canSort(column)) return;
    this.stopAsking();
    const { field: sortField, direction: sortDirection } = sortOf(this.catalog()!, shown.choices);
    // As in the reports: numbers and dates start with the biggest or latest, text with A
    const direction: SortDirection = sortField === column.key ? (sortDirection === 'asc' ? 'desc' : 'asc') : column.format === 'text' ? 'asc' : 'desc';
    this.choices.set(withSort(choices, column.key, direction));
    this.repeatSorted();
  }

  sortedBy(column: QueryColumn): SortDirection | null {
    const shown = this.shown();
    const sort = shown ? sortOf(this.catalog()!, shown.choices) : null;
    return sort?.field === column.key ? sort.direction : null;
  }

  ariaSort(column: QueryColumn): 'ascending' | 'descending' | 'none' {
    const direction = this.sortedBy(column);
    return direction ? (direction === 'asc' ? 'ascending' : 'descending') : 'none';
  }

  isNumeric(column: QueryColumn): boolean { return column.format === 'number' || column.format === 'currency'; }

  /** Money shows the currency of its own row. */
  formatCell(row: QueryRow, column: QueryColumn): string {
    const catalog = this.catalog(), shown = this.shown(), groups = this.shownGroups();
    if (groups && !groups.totals.some(t => totalKey(t) === column.key)) return formatGroup(row[column.key], column.format);
    const key = catalog && shown ? findDataSet(catalog, shown.request.dataSet)?.currencyField : null;
    return formatValue(row[column.key], column.format, key ? String(row[key] ?? '') || null : null);
  }

  goBackToDashboard(): void { this.router.navigate(['/propertyLanding/dashboard1']); }
}
