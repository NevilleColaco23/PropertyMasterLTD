import { Component, DestroyRef, computed, inject, input, output, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { HttpErrorResponse } from '@angular/common/http';
import { MatButtonModule } from '@angular/material/button';
import { MatDialog } from '@angular/material/dialog';
import { MatIconModule } from '@angular/material/icon';
import { Observable, of } from 'rxjs';

import { NotificationService } from '../../../services/notification.service';
import { QueryChoices, sameChoices, savedChoices, suggestedChoices } from '../query-builder.logic';
import { Catalog, QueryBuilderService, SavedQuery } from '../query-builder.service';
import { QueryNameDialogComponent, QueryNameDialogData } from './query-name-dialog.component';

/** The API did not accept the choices that were to be saved. */
export interface RefusedChoices { error: HttpErrorResponse; choices: QueryChoices; }

interface Work {
  call: Observable<SavedQuery | null>;
  done: (saved: SavedQuery | null) => void;
  /** The saved query it is about; none for a new one. */
  id?: string;
  /** The choices that are sent, for messages about them. */
  choices?: QueryChoices;
  nameTaken?: (message: string) => void;
}

/** Save, Save as, and the list of the user's saved queries. The page itself shows and runs what is opened. */
@Component({
  selector: 'app-saved-queries',
  standalone: true,
  imports: [MatButtonModule, MatIconModule],
  templateUrl: './saved-queries.component.html',
  styleUrl: './saved-queries.component.css'
})
export class SavedQueriesComponent {
  private service = inject(QueryBuilderService);
  private notifications = inject(NotificationService);
  private dialog = inject(MatDialog);
  private destroyRef = inject(DestroyRef);

  readonly catalog = input.required<Catalog>();
  readonly choices = input.required<QueryChoices>();
  /** What the page starts with: choices that are still the same are nothing to lose. */
  readonly start = input.required<QueryChoices>();
  /** The user has asked for or chosen something. */
  readonly canSave = input.required<boolean>();

  readonly openQuery = output<SavedQuery>();
  readonly refused = output<RefusedChoices>();

  /** The saved query the choices belong to. Save changes this one. */
  readonly opened = signal<SavedQuery | null>(null);
  /** The user would lose something by opening another query. */
  readonly unsaved = computed(() => {
    const query = this.opened()?.query;
    return !sameChoices(this.catalog(), this.choices(), query ? suggestedChoices(query) : this.start());
  });
  /** Saving would change the opened query, also when only a part that is not available any more would go. */
  readonly changed = computed(() => !!this.opened() && (this.unsaved() || this.opened()!.removed.length > 0));

  readonly listOpen = signal(false);
  readonly list = signal<SavedQuery[] | null>(null);
  readonly busy = signal(false);
  readonly problem = signal('');
  /** Goes up when the page moves on to another query, so a late answer does not attach itself to the wrong one. */
  private turn = 0;

  /** The choices are now something else, for example a new question: Save must not put it in place of the opened query. */
  close(): void {
    this.turn++;
    this.opened.set(null);
    this.problem.set('');
  }

  toggleList(): void {
    this.listOpen.update(open => !open);
    if (!this.listOpen()) return;
    this.problem.set('');
    this.service.saved().pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: list => this.list.set(list),
      error: () => this.problem.set('Your saved queries could not be loaded. Close the list and open it again.')
    });
  }

  // ---------- saving ----------

  save(): void {
    const opened = this.opened(), choices = this.choices();
    if (!opened) this.saveAs();
    else this.send({ call: this.service.updateSaved(opened.id, { query: savedChoices(this.catalog(), choices) }), done: this.attach(), id: opened.id, choices });
  }

  saveAs(): void {
    const choices = this.choices();
    this.withName('Save query as', '', name =>
      ({ call: this.service.createSaved({ name, query: savedChoices(this.catalog(), choices) }), done: this.attach(), choices }));
  }

  /** The saved query is now the opened one, unless the page has moved on meanwhile. */
  private attach(): Work['done'] {
    const turn = this.turn;
    return saved => {
      if (turn === this.turn) this.opened.set(saved);
      this.notifications.success('Query saved');
    };
  }

  // ---------- the list ----------

  open(query: SavedQuery): void {
    if (!query.query) return;
    (this.unsaved() ? this.notifications.confirmUnsavedChanges() : of(true)).subscribe(yes => {
      if (!yes) return;
      this.close();
      this.opened.set(query);
      this.listOpen.set(false);
      this.openQuery.emit(query);
    });
  }

  rename(query: SavedQuery): void {
    this.withName('Rename query', query.name, name => ({
      call: this.service.updateSaved(query.id, { name }), id: query.id,
      done: saved => { if (saved && this.opened()?.id === saved.id) this.opened.update(o => o && { ...o, name: saved.name }); }
    }));
  }

  remove(query: SavedQuery): void {
    this.notifications.confirmDelete(query.name).subscribe(yes => {
      if (yes) this.send({ call: this.service.deleteSaved(query.id), done: () => this.forget(query.id), id: query.id });
    });
  }

  private forget(id: string): void {
    this.list.update(list => list && list.filter(q => q.id !== id));
    if (this.opened()?.id === id) this.close();
  }

  // ---------- the API ----------

  /** Asks for a name and does the work with it. When the name is taken, it asks again with the name still there. */
  private withName(title: string, name: string, work: (name: string) => Work, problem?: string): void {
    this.dialog.open<QueryNameDialogComponent, QueryNameDialogData, string>(QueryNameDialogComponent, { width: '420px', maxWidth: '96vw', data: { title, name, problem } })
      .afterClosed().subscribe(chosen => {
        if (chosen) this.send({ ...work(chosen), nameTaken: message => this.withName(title, chosen, work, message) });
      });
  }

  private send(work: Work): void {
    if (this.busy()) return;
    this.busy.set(true);
    this.problem.set('');
    // Not cancelled when the page is left: the API has the request anyway
    work.call.subscribe({
      next: saved => {
        this.busy.set(false);
        if (saved) this.list.update(list => list && [...list.filter(q => q.id !== saved.id), saved].sort((a, b) => a.name.localeCompare(b.name)));
        work.done(saved);
      },
      error: (error: HttpErrorResponse) => {
        this.busy.set(false);
        const said = typeof error.error?.message === 'string' ? error.error.message : '';
        if (error.status === 409 && error.error?.reason === 'nameTaken' && work.nameTaken) return work.nameTaken(said);
        if (error.status === 400 && work.choices && !error.error?.errors?.name) return this.refused.emit({ error, choices: work.choices });
        if (error.status === 404 && work.id) this.forget(work.id);   // deleted in another tab
        this.problem.set(said || error.error?.errors?.name?.[0] || 'This did not work. Please try again.');
      }
    });
  }
}
