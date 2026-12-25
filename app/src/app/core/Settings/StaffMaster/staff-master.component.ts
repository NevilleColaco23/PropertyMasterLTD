import { Component, DestroyRef, OnInit, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { DatePipe } from '@angular/common';
import { RouterLink } from '@angular/router';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatIconModule } from '@angular/material/icon';
import { MatProgressBarModule } from '@angular/material/progress-bar';
import { MatTooltipModule } from '@angular/material/tooltip';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { MatSelectModule } from '@angular/material/select';
import { MatAutocompleteModule } from '@angular/material/autocomplete';
import { MatCheckboxModule } from '@angular/material/checkbox';
import { MatSlideToggleModule } from '@angular/material/slide-toggle';
import { Observable, Subject, catchError, debounceTime, distinctUntilChanged, of } from 'rxjs';

import { NotificationService } from '../../../services/notification.service';
import { PropertySelectionComponent } from '../../../property/property-selection/property-selection.component';
import { PropertyModel, UserPropertyAccessService } from '../../../property/services/user-property-access.service';
import { LinkableLogin, StaffCounts, StaffFields, StaffListEntry, StaffMasterService, StaffMember, StaffOptions, StaffStatus, apiErrorMessage } from './staff-master.service';
import { HelpButtonComponent } from '../../../shared/help-button/help-button.component';
import { STAFF_MASTER_HELP } from '../../../shared/page-help/master-help.content';

/**
 * Staff Master: the staff of the selected property, with their department, position, shift and the properties they
 * work at (a person can work at several). Departments and positions are picked from their own lists (Departments and
 * Positions pages). The app is zoneless, so all view state is in signals.
 */
@Component({
  selector: 'app-staff-master',
  standalone: true,
  imports: [HelpButtonComponent, DatePipe, RouterLink, ReactiveFormsModule, MatButtonModule, MatIconModule, MatProgressBarModule, MatTooltipModule,
    MatFormFieldModule, MatInputModule, MatSelectModule, MatAutocompleteModule, MatCheckboxModule, MatSlideToggleModule],
  templateUrl: './staff-master.component.html',
  styleUrl: './staff-master.component.css'
})
export class StaffMasterComponent implements OnInit {
  /** The text of the Help button. */
  readonly help = STAFF_MASTER_HELP;

  private service = inject(StaffMasterService);
  private propertyAccess = inject(UserPropertyAccessService);
  private notify = inject(NotificationService);
  private destroyRef = inject(DestroyRef);

  readonly chips: { id: StaffStatus; label: string; countKey: keyof StaffCounts }[] = [
    { id: 'all', label: 'All', countKey: 'all' },
    { id: 'active', label: 'Active', countKey: 'active' },
    { id: 'inactive', label: 'Inactive', countKey: 'inactive' },
  ];
  readonly skeletonRows = [1, 2, 3, 4, 5, 6];
  readonly pageSize = 25;

  readonly staff = signal<StaffMember[]>([]);
  readonly total = signal(0);
  readonly counts = signal<StaffCounts | null>(null);
  readonly status = signal<StaffStatus>('active');
  readonly departmentFilter = signal<number | null>(null);
  readonly positionFilter = signal<number | null>(null);
  readonly page = signal(0);
  readonly canEdit = signal(false);
  readonly loading = signal(false);
  readonly loadError = signal('');
  readonly options = signal<StaffOptions>({ departments: [], positions: [], shifts: [], canEditLists: false });
  /** The user's properties, to tick in the form and to name in the details. */
  readonly properties = signal<PropertyModel[]>([]);

  readonly selected = signal<StaffMember | null>(null);
  readonly mode = signal<'view' | 'edit' | 'new'>('view');
  readonly busy = signal(false);
  readonly formError = signal('');
  /** App logins that can be linked to the person in the form (loaded when the form opens: editors only). */
  readonly logins = signal<LinkableLogin[]>([]);
  readonly loginsError = signal('');

  readonly pageCount = computed(() => Math.max(1, Math.ceil(this.total() / this.pageSize)));
  readonly panelOpen = computed(() => this.selected() !== null || this.mode() === 'new');

  private search = '';
  private readonly search$ = new Subject<string>();
  private listRequest = 0;

  readonly form = inject(FormBuilder).nonNullable.group({
    firstName: ['', [Validators.required, Validators.pattern(/\S/), Validators.maxLength(100)]],
    lastName: ['', Validators.maxLength(100)],
    email: ['', [Validators.email, Validators.maxLength(200)]],
    phoneNumber: ['', Validators.maxLength(40)],
    hireDate: [''],
    departmentId: [null as number | null],
    positionId: [null as number | null],
    shift: ['', Validators.maxLength(40)],
    isActive: [true],
    propertyIds: [[] as number[]],
    userId: [null as number | null],
  });

  ngOnInit(): void {
    this.search$.pipe(debounceTime(350), distinctUntilChanged(), takeUntilDestroyed(this.destroyRef)).subscribe(term => {
      this.search = term;
      this.goTo(0);
    });
    this.loadOptions();
    this.propertyAccess.getDropdownOptions().pipe(catchError(() => of([] as PropertyModel[])), takeUntilDestroyed(this.destroyRef))
      .subscribe(list => this.properties.set(list));
    this.loadList();
  }

  // ---------- list ----------

  onSearch(event: Event): void { this.search$.next((event.target as HTMLInputElement).value.trim()); }

  setStatus(status: StaffStatus): void {
    if (status === this.status()) return;
    this.status.set(status);
    this.goTo(0);
  }

  setDepartmentFilter(id: number | null): void { this.departmentFilter.set(id); this.goTo(0); }

  setPositionFilter(id: number | null): void { this.positionFilter.set(id); this.goTo(0); }

  goTo(page: number): void {
    this.page.set(page);
    this.loadList();
  }

  loadList(): void {
    const request = ++this.listRequest;
    this.loading.set(true);
    this.loadError.set('');
    this.service.list(this.search, this.status(), this.departmentFilter(), this.positionFilter(), this.page(), this.pageSize,
      PropertySelectionComponent.getSelectedPropertyIds()).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: res => {
        if (request !== this.listRequest) return; // a newer search has been sent
        this.loading.set(false);
        this.staff.set(res.items);
        this.total.set(res.total);
        this.counts.set(res.counts);
        this.canEdit.set(res.canEdit);
      },
      error: err => {
        if (request !== this.listRequest) return;
        this.loading.set(false);
        this.staff.set([]);
        this.total.set(0);
        this.loadError.set(err?.status === 403 ? 'You do not have access to Staff Master.' : 'Could not load the staff.');
      }
    });
  }

  private loadOptions(): void {
    this.service.options().pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: options => this.options.set(options),
      error: () => { /* the list shows the access error */ }
    });
  }

  name(s: { firstName: string; lastName: string }): string { return `${s.firstName} ${s.lastName}`.trim() || 'Unnamed'; }

  initials(s: { firstName: string; lastName: string }): string {
    return ((s.firstName[0] ?? '') + (s.lastName[0] ?? '')).toUpperCase() || '?';
  }

  role(s: StaffMember): string {
    return [s.positionName, s.departmentName].filter(Boolean).join(' · ') || 'No position or department';
  }

  propertyName(id: number): string {
    return this.properties().find(p => p.id === id)?.name ?? `Property ${id}`;
  }

  /** Entries offered in the form: active ones, plus the one the person already has even if it is no longer active. */
  choices(list: StaffListEntry[], currentId: number | null | undefined): StaffListEntry[] {
    return list.filter(e => e.isActive || e.id === currentId);
  }

  // ---------- details and form ----------

  open(member: StaffMember): void {
    this.leaveForm(() => {
      this.mode.set('view');
      this.selected.set(member);
      // Fresh copy, in case someone else changed it
      this.service.details(member.staffId).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
        next: fresh => { if (this.selected()?.staffId === fresh.staffId) this.selected.set(fresh); },
        error: () => { /* the list copy is shown */ }
      });
    });
  }

  close(): void {
    this.leaveForm(() => {
      this.mode.set('view');
      this.selected.set(null);
    });
  }

  newStaff(): void {
    this.leaveForm(() => {
      const current = PropertySelectionComponent.getSelectedPropertyIds()?.[0];
      this.form.reset({
        firstName: '', lastName: '', email: '', phoneNumber: '', hireDate: '', departmentId: null, positionId: null,
        shift: '', isActive: true, propertyIds: current != null && this.properties().some(p => p.id === current) ? [current] : [],
        userId: null
      });
      this.formError.set('');
      this.selected.set(null);
      this.mode.set('new');
      this.loadLogins();
    });
  }

  edit(): void {
    const s = this.selected();
    if (!s) return;
    this.form.reset({
      firstName: s.firstName, lastName: s.lastName, email: s.email, phoneNumber: s.phoneNumber,
      hireDate: s.hireDate ? s.hireDate.substring(0, 10) : '', departmentId: s.departmentId, positionId: s.positionId,
      shift: s.shift, isActive: s.isActive, propertyIds: [...s.propertyIds], userId: s.userId ?? null
    });
    this.formError.set('');
    this.mode.set('edit');
    this.loadLogins();
  }

  // ---------- login link ----------

  /** Reloaded each time the form opens, so "already linked to" is current. */
  private loadLogins(): void {
    this.loginsError.set('');
    this.service.logins().pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: list => this.logins.set(list),
      error: err => this.loginsError.set(apiErrorMessage(err, 'Could not load the logins.'))
    });
  }

  /**
   * Logins offered in the form. The one this person already has is kept even if it is no longer in the list (for example
   * it lost access to your properties): the API keeps an unchanged link.
   */
  loginChoices(): LinkableLogin[] {
    const list = this.logins();
    const current = this.mode() === 'edit' ? this.selected() : null;
    if (current?.userId != null && !list.some(l => l.id === current.userId)) {
      return [{ id: current.userId, userName: current.userName || `User ${current.userId}`, email: '', propertyIds: [],
        linkedStaffId: current.staffId, linkedStaffName: this.name(current) }, ...list];
    }
    return list;
  }

  /** Linked to a different staff member: a login can belong to one person only. */
  linkedElsewhere(login: LinkableLogin): boolean {
    const editingId = this.mode() === 'edit' ? this.selected()?.staffId : null;
    return login.linkedStaffId != null && login.linkedStaffId !== editingId;
  }

  /** The chosen login has no access to any property ticked under "Works at" (the API refuses that). */
  get loginWithoutAccess(): boolean {
    const id = this.form.controls.userId.value;
    if (id == null) return false;
    if (this.mode() === 'edit' && id === this.selected()?.userId) return false; // unchanged links are kept as they are
    const login = this.logins().find(l => l.id === id);
    const ticked = this.form.controls.propertyIds.value;
    return !!login && !login.propertyIds.some(p => ticked.includes(p));
  }

  cancelForm(): void {
    this.leaveForm(() => this.mode.set('view'));
  }

  toggleProperty(id: number, checked: boolean): void {
    const ids = this.form.controls.propertyIds.value;
    this.form.controls.propertyIds.setValue(checked ? [...ids, id] : ids.filter(x => x !== id));
    this.form.controls.propertyIds.markAsDirty();
  }

  /** Needs at least one property, unless the person also works at properties the user can't see. */
  get propertiesMissing(): boolean {
    const others = this.mode() === 'edit' ? this.selected()?.otherPropertyCount ?? 0 : 0;
    return this.form.controls.propertyIds.value.length === 0 && others === 0;
  }

  shiftSuggestions(): string[] {
    const typed = this.form.controls.shift.value.trim().toLowerCase();
    return this.options().shifts.filter(s => s.toLowerCase().includes(typed));
  }

  /** Runs the action, first asking about unsaved changes if the form is open and edited. */
  private leaveForm(action: () => void): void {
    if (this.mode() === 'view' || !this.form.dirty) { action(); return; }
    this.notify.confirmDiscard().subscribe(ok => { if (ok) { this.form.markAsPristine(); action(); } });
  }

  save(): void {
    if (this.form.invalid || this.propertiesMissing) { this.form.markAllAsTouched(); return; }
    const v = this.form.getRawValue();
    const fields: StaffFields = { ...v, hireDate: v.hireDate || null };
    const editing = this.mode() === 'edit' ? this.selected() : null;

    this.busy.set(true);
    this.formError.set('');
    const request: Observable<unknown> = editing ? this.service.update(editing.staffId, fields) : this.service.create(fields);
    request.pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (res: any) => {
        const staffId = editing?.staffId ?? res?.staffId;
        this.busy.set(false);
        this.form.markAsPristine();
        this.notify.success(editing ? 'Staff member saved' : 'Staff member added');
        this.mode.set('view');
        this.loadList();
        this.loadOptions(); // staff counts per department/position changed
        this.service.details(staffId).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
          next: fresh => this.selected.set(fresh),
          // Saved for properties outside the current selection: it is no longer in this list
          error: () => this.selected.set(null)
        });
      },
      error: err => {
        this.busy.set(false);
        this.formError.set(apiErrorMessage(err, 'The staff member could not be saved.'));
      }
    });
  }
}
