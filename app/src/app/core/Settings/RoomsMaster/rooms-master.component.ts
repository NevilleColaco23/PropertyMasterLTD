import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { DecimalPipe } from '@angular/common';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatIconModule } from '@angular/material/icon';
import { MatProgressBarModule } from '@angular/material/progress-bar';
import { MatSlideToggleModule } from '@angular/material/slide-toggle';
import { MatSelectModule } from '@angular/material/select';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { MatAutocompleteModule } from '@angular/material/autocomplete';
import { MatTooltipModule } from '@angular/material/tooltip';
import { forkJoin } from 'rxjs';
import { NotificationService } from '../../../services/notification.service';
import { PropertySelectionComponent } from '../../../property/property-selection/property-selection.component';
import { PropertyModel, UserPropertyAccessService } from '../../../property/services/user-property-access.service';
import { RoomFields, RoomMaster, RoomsMasterService } from './rooms-master.service';
import { HelpButtonComponent } from '../../../shared/help-button/help-button.component';
import { ROOMS_MASTER_HELP } from '../../../shared/page-help/master-help.content';

type StatusFilter = 'all' | 'active' | 'inactive';

/**
 * Rooms Master: the rooms of a property, with the details the booking screen and room chart use (type, sleeps,
 * nightly rate). Works on the property selected in the app; with several selected, a picker chooses which.
 */
@Component({
  selector: 'app-rooms-master',
  standalone: true,
  imports: [HelpButtonComponent, DecimalPipe, ReactiveFormsModule, MatButtonModule, MatIconModule, MatProgressBarModule, MatSlideToggleModule,
    MatSelectModule, MatFormFieldModule, MatInputModule, MatAutocompleteModule, MatTooltipModule],
  templateUrl: './rooms-master.component.html',
  styleUrl: './rooms-master.component.css'
})
export class RoomsMasterComponent implements OnInit {
  /** The text of the Help button. */
  readonly help = ROOMS_MASTER_HELP;

  private api = inject(RoomsMasterService);
  private propertiesApi = inject(UserPropertyAccessService);
  private notify = inject(NotificationService);
  private fb = inject(FormBuilder);

  /** null while checking. */
  readonly canView = signal<boolean | null>(null);
  readonly canEdit = signal(false);
  readonly properties = signal<PropertyModel[]>([]);
  readonly propertyId = signal<number | null>(null);

  readonly loading = signal(false);
  readonly saving = signal(false);
  readonly rooms = signal<RoomMaster[]>([]);
  readonly roomTypes = signal<string[]>([]);
  readonly search = signal('');
  readonly status = signal<StatusFilter>('all');

  /** The room in the form: a room id, 'new', or null for no form. */
  readonly editing = signal<number | 'new' | null>(null);

  readonly form = this.fb.nonNullable.group({
    roomCode: ['', [Validators.required, Validators.maxLength(10)]],
    roomName: ['', [Validators.required, Validators.maxLength(100)]],
    roomType: ['', [Validators.maxLength(50)]],
    capacity: [null as number | null, [Validators.min(1), Validators.max(50)]],
    pricePerNight: [null as number | null, [Validators.min(0)]],
    active: [true]
  });

  readonly chips: { id: StatusFilter; label: string }[] = [
    { id: 'all', label: 'All' },
    { id: 'active', label: 'Active' },
    { id: 'inactive', label: 'Inactive' }
  ];

  readonly counts = computed(() => {
    const list = this.rooms();
    return { all: list.length, active: list.filter(r => r.active).length, inactive: list.filter(r => !r.active).length } as Record<StatusFilter, number>;
  });

  readonly filtered = computed(() => {
    const q = this.search().trim().toLowerCase();
    const status = this.status();
    return this.rooms().filter(r => {
      if (status === 'active' && !r.active) return false;
      if (status === 'inactive' && r.active) return false;
      return !q || [r.roomCode, r.roomName, r.roomType].some(v => (v ?? '').toLowerCase().includes(q));
    });
  });

  readonly current = computed(() => {
    const id = this.editing();
    return typeof id === 'number' ? this.rooms().find(r => r.id === id) ?? null : null;
  });

  readonly propertyName = computed(() => this.properties().find(p => p.id === this.propertyId())?.name ?? '');

  /** Type suggestions matching what is typed. */
  typeSuggestions(): string[] {
    const typed = (this.form.controls.roomType.value ?? '').toLowerCase();
    return this.roomTypes().filter(t => t.toLowerCase().includes(typed) && t.toLowerCase() !== typed);
  }

  ngOnInit(): void {
    forkJoin({ access: this.api.access(), properties: this.propertiesApi.getDropdownOptions() }).subscribe({
      next: ({ access, properties }) => {
        this.canView.set(access.canView);
        this.canEdit.set(access.canEdit);
        if (!access.canView) return;

        // The properties selected in the app that this screen may show; the first one to start with
        const selected = PropertySelectionComponent.getSelectedPropertyIds();
        const allowed = (properties ?? []).filter(p => access.propertyIds.includes(p.id));
        const inSelection = allowed.filter(p => selected.includes(p.id));
        const list = inSelection.length ? inSelection : allowed;
        this.properties.set(list);
        if (list.length) this.selectProperty(list[0].id);
      },
      error: () => this.canView.set(false)
    });
  }

  selectProperty(id: number): void {
    const go = () => {
      this.propertyId.set(id);
      this.editing.set(null);
      this.load();
    };
    if (this.form.dirty && this.editing() !== null) this.notify.confirmDiscard().subscribe(ok => { if (ok) go(); });
    else go();
  }

  load(): void {
    const id = this.propertyId();
    if (id === null) return;
    this.loading.set(true);
    this.api.list(id).subscribe({
      next: res => {
        this.rooms.set(res.rooms ?? []);
        this.roomTypes.set(res.roomTypes ?? []);
        this.loading.set(false);
      },
      error: err => {
        this.loading.set(false);
        this.notify.error(err?.error?.message ?? 'Could not load the rooms.');
      }
    });
  }

  onSearch(event: Event): void { this.search.set((event.target as HTMLInputElement).value); }

  // ----- Form -----

  private guard(action: () => void): void {
    if (this.form.dirty && this.editing() !== null) this.notify.confirmDiscard().subscribe(ok => { if (ok) action(); });
    else action();
  }

  newRoom(): void {
    this.guard(() => {
      this.form.reset({ roomCode: '', roomName: '', roomType: '', capacity: null, pricePerNight: null, active: true });
      this.form.enable({ emitEvent: false });
      this.editing.set('new');
    });
  }

  edit(room: RoomMaster): void {
    if (this.editing() === room.id) return;
    this.guard(() => {
      this.form.reset({
        roomCode: room.roomCode, roomName: room.roomName, roomType: room.roomType ?? '',
        capacity: room.capacity, pricePerNight: room.pricePerNight, active: room.active
      });
      if (this.canEdit()) this.form.enable({ emitEvent: false }); else this.form.disable({ emitEvent: false });
      // Bookings point at a room by its code, so it is fixed once the room has bookings
      if (room.bookingCount > 0) this.form.controls.roomCode.disable({ emitEvent: false });
      this.editing.set(room.id);
    });
  }

  cancel(): void { this.guard(() => { this.form.markAsPristine(); this.editing.set(null); }); }

  save(): void {
    const propertyId = this.propertyId();
    const editing = this.editing();
    if (propertyId === null || editing === null) return;
    if (this.form.invalid) { this.form.markAllAsTouched(); return; }

    const v = this.form.getRawValue();
    const fields: RoomFields = {
      roomCode: v.roomCode.trim(),
      roomName: v.roomName.trim(),
      roomType: v.roomType?.trim() || null,
      capacity: v.capacity === null || (v.capacity as unknown) === '' ? null : Number(v.capacity),
      pricePerNight: v.pricePerNight === null || (v.pricePerNight as unknown) === '' ? null : Number(v.pricePerNight),
      active: v.active
    };

    this.saving.set(true);
    const request = editing === 'new' ? this.api.create(propertyId, fields) : this.api.update(propertyId, editing, fields);
    request.subscribe({
      next: res => {
        this.saving.set(false);
        this.notify.success(res.message);
        this.form.markAsPristine();
        this.editing.set(res.room?.id ?? null);
        this.load();
      },
      error: err => {
        this.saving.set(false);
        this.notify.error(err?.error?.message ?? 'The room could not be saved.');
      }
    });
  }

  remove(room: RoomMaster): void {
    const propertyId = this.propertyId();
    if (propertyId === null) return;
    this.notify.confirm('Delete room?', `Room ${room.roomCode} (${room.roomName}) will be removed from ${this.propertyName()}.`,
      'Delete', 'Cancel', 'delete', '#dc2626', 'warn').subscribe(ok => {
        if (!ok) return;
        this.saving.set(true);
        this.api.delete(propertyId, room.id).subscribe({
          next: res => {
            this.saving.set(false);
            this.notify.success(res.message);
            this.form.markAsPristine();
            this.editing.set(null);
            this.load();
          },
          error: err => {
            this.saving.set(false);
            this.notify.error(err?.error?.message ?? 'The room could not be deleted.');
          }
        });
      });
  }

  error(control: 'roomCode' | 'roomName' | 'roomType' | 'capacity' | 'pricePerNight'): string {
    const c = this.form.controls[control];
    if (!c.touched || !c.errors) return '';
    if (c.errors['required']) return control === 'roomCode' ? 'Enter the room number, e.g. 101' : 'Enter a name';
    if (c.errors['maxlength']) return `At most ${c.errors['maxlength'].requiredLength} characters`;
    if (c.errors['min']) return control === 'capacity' ? 'At least 1' : '0 or more';
    if (c.errors['max']) return 'At most 50';
    return '';
  }
}
