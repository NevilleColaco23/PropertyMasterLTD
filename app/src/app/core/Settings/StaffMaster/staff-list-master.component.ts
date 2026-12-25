import { Component, DestroyRef, OnInit, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { NgTemplateOutlet } from '@angular/common';
import { Observable } from 'rxjs';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatIconModule } from '@angular/material/icon';
import { MatProgressBarModule } from '@angular/material/progress-bar';
import { MatTooltipModule } from '@angular/material/tooltip';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { MatSlideToggleModule } from '@angular/material/slide-toggle';

import { NotificationService } from '../../../services/notification.service';
import { StaffListEntry, StaffListKind, StaffMasterService, apiErrorMessage } from './staff-master.service';
import { HelpButtonComponent } from '../../../shared/help-button/help-button.component';
import { DEPARTMENTS_HELP, POSITIONS_HELP } from '../../../shared/page-help/master-help.content';

/**
 * The Departments or the Positions list (route data "kind"). Both are shared by all properties. An entry still used by
 * staff can't be deleted; untick Active to stop offering it in the staff form.
 */
@Component({
  selector: 'app-staff-list-master',
  standalone: true,
  imports: [HelpButtonComponent, NgTemplateOutlet, RouterLink, ReactiveFormsModule, MatButtonModule, MatIconModule, MatProgressBarModule, MatTooltipModule,
    MatFormFieldModule, MatInputModule, MatSlideToggleModule],
  templateUrl: './staff-list-master.component.html',
  styleUrl: './staff-list-master.component.css'
})
export class StaffListMasterComponent implements OnInit {
  /** The text of the Help button. */
  get help() { return this.kind === 'departments' ? DEPARTMENTS_HELP : POSITIONS_HELP; }

  private service = inject(StaffMasterService);
  private notify = inject(NotificationService);
  private destroyRef = inject(DestroyRef);

  readonly kind: StaffListKind = inject(ActivatedRoute).snapshot.data['kind'] === 'positions' ? 'positions' : 'departments';
  readonly title = this.kind === 'departments' ? 'Departments' : 'Positions';
  readonly singular = this.kind === 'departments' ? 'department' : 'position';
  readonly icon = this.kind === 'departments' ? 'account_tree' : 'work_outline';

  readonly entries = signal<StaffListEntry[]>([]);
  readonly canEdit = signal(false);
  readonly loading = signal(true);
  readonly loadError = signal('');
  readonly filter = signal('');
  /** The entry being edited: an id, 'new', or null when the form is closed. */
  readonly editing = signal<number | 'new' | null>(null);
  readonly busy = signal(false);
  readonly formError = signal('');

  readonly shown = computed(() => {
    const term = this.filter().trim().toLowerCase();
    return term ? this.entries().filter(e => e.name.toLowerCase().includes(term) || e.description.toLowerCase().includes(term)) : this.entries();
  });

  readonly form = inject(FormBuilder).nonNullable.group({
    name: ['', [Validators.required, Validators.pattern(/\S/), Validators.maxLength(100)]],
    description: ['', Validators.maxLength(250)],
    isActive: [true],
  });

  ngOnInit(): void { this.load(); }

  load(): void {
    this.loading.set(true);
    this.service.options().pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: options => {
        this.loading.set(false);
        this.loadError.set('');
        this.entries.set(this.kind === 'departments' ? options.departments : options.positions);
        this.canEdit.set(options.canEditLists);
      },
      error: err => {
        this.loading.set(false);
        this.loadError.set(err?.status === 403 ? `You do not have access to ${this.title}.` : `Could not load the ${this.title.toLowerCase()}.`);
      }
    });
  }

  onFilter(event: Event): void { this.filter.set((event.target as HTMLInputElement).value); }

  add(): void {
    this.form.reset({ name: '', description: '', isActive: true });
    this.formError.set('');
    this.editing.set('new');
  }

  edit(entry: StaffListEntry): void {
    this.form.reset({ name: entry.name, description: entry.description, isActive: entry.isActive });
    this.formError.set('');
    this.editing.set(entry.id);
  }

  cancel(): void {
    this.editing.set(null);
    this.formError.set('');
  }

  save(): void {
    if (this.form.invalid) { this.form.markAllAsTouched(); return; }
    const target = this.editing();
    if (target === null) return;
    const fields = this.form.getRawValue();

    this.busy.set(true);
    this.formError.set('');
    const request: Observable<unknown> = target === 'new' ? this.service.addEntry(this.kind, fields) : this.service.updateEntry(this.kind, target, fields);
    request.pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: () => {
        this.busy.set(false);
        this.editing.set(null);
        this.notify.success(target === 'new' ? `${this.capital} added` : `${this.capital} saved`);
        this.load();
      },
      error: err => {
        this.busy.set(false);
        this.formError.set(apiErrorMessage(err, `The ${this.singular} could not be saved.`));
      }
    });
  }

  remove(entry: StaffListEntry): void {
    this.notify.confirmDelete(entry.name).subscribe(ok => {
      if (!ok) return;
      this.busy.set(true);
      this.service.deleteEntry(this.kind, entry.id).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
        next: () => {
          this.busy.set(false);
          if (this.editing() === entry.id) this.editing.set(null);
          this.notify.success(`${this.capital} deleted`);
          this.load();
        },
        error: err => {
          this.busy.set(false);
          this.notify.error(apiErrorMessage(err, `The ${this.singular} could not be deleted.`));
        }
      });
    });
  }

  private get capital(): string { return this.singular[0].toUpperCase() + this.singular.slice(1); }
}
