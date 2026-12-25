import { Component, DestroyRef, OnDestroy, OnInit, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { ActivatedRoute } from '@angular/router';
import { DatePipe } from '@angular/common';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { DomSanitizer, SafeResourceUrl } from '@angular/platform-browser';
import { MatButtonModule } from '@angular/material/button';
import { MatIconModule } from '@angular/material/icon';
import { MatProgressBarModule } from '@angular/material/progress-bar';
import { MatTooltipModule } from '@angular/material/tooltip';
import { MatTabsModule } from '@angular/material/tabs';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { MatSelectModule } from '@angular/material/select';
import { Observable, Subject, catchError, concatMap, debounceTime, distinctUntilChanged, finalize, from, map, of, toArray } from 'rxjs';

import { AuthService } from '../../auth/services/auth.service';
import { NotificationService } from '../../../services/notification.service';
import { PropertySelectionComponent } from '../../../property/property-selection/property-selection.component';
import { GuestCounts, GuestDetails, GuestDocument, GuestFields, GuestFilter, GuestListItem, GuestMasterService } from './guest-master.service';
import { HelpButtonComponent } from '../../../shared/help-button/help-button.component';
import { GUEST_MASTER_HELP } from '../../../shared/page-help/master-help.content';

const MAX_FILE_BYTES = 5 * 1024 * 1024;
const PHOTO_SIZE = 512;
const TABS = ['overview', 'documents', 'stays'] as const;

/** The guest fields worth chasing when they are blank, with their labels. */
const KEY_FIELDS: { key: keyof GuestFields; label: string }[] = [
  { key: 'email', label: 'email' }, { key: 'phoneNumber', label: 'phone' }, { key: 'nationality', label: 'nationality' },
  { key: 'dateOfBirth', label: 'date of birth' }, { key: 'idNumber', label: 'ID number' }, { key: 'address', label: 'address' },
];

@Component({
  selector: 'app-guest-master',
  standalone: true,
  imports: [HelpButtonComponent, DatePipe, ReactiveFormsModule, MatButtonModule, MatIconModule, MatProgressBarModule, MatTooltipModule,
    MatTabsModule, MatFormFieldModule, MatInputModule, MatSelectModule],
  templateUrl: './guest-master.component.html',
  styleUrl: './guest-master.component.css'
})
export class GuestMasterComponent implements OnInit, OnDestroy {
  /** The text of the Help button. */
  readonly help = GUEST_MASTER_HELP;

  private service = inject(GuestMasterService);
  private notify = inject(NotificationService);
  private sanitizer = inject(DomSanitizer);
  private destroyRef = inject(DestroyRef);
  private route = inject(ActivatedRoute);

  /** The guest demo can't upload or delete photos or documents (the API refuses it too). */
  readonly canChangeFiles = !inject(AuthService).isGuestUser();

  readonly documentTypes = ['Passport', 'National ID', 'Driving licence', 'Visa', 'Booking voucher', 'Payment proof', 'Other'];
  readonly idTypes = ['Passport', 'National ID', 'Driving licence', 'Voter ID', 'Other'];
  readonly chips: { id: GuestFilter; label: string; countKey: keyof GuestCounts }[] = [
    { id: 'all', label: 'All guests', countKey: 'all' },
    { id: 'needsDetails', label: 'Needs details', countKey: 'needsDetails' },
    { id: 'noIdDocument', label: 'No ID document', countKey: 'noIdDocument' },
  ];
  readonly skeletonRows = [1, 2, 3, 4, 5, 6];
  readonly pageSize = 25;

  readonly guests = signal<GuestListItem[]>([]);
  readonly total = signal(0);
  readonly counts = signal<GuestCounts | null>(null);
  readonly filter = signal<GuestFilter>('all');
  readonly page = signal(0);
  readonly canEdit = signal(false);
  readonly loading = signal(false);
  readonly loadError = signal('');
  readonly selected = signal<GuestDetails | null>(null);
  readonly selectedId = signal<number | null>(null);
  readonly mode = signal<'view' | 'edit' | 'new'>('view');
  readonly tab = signal(0);
  readonly busy = signal(false);
  readonly dragging = signal(false);
  readonly uploadType = signal('Passport');
  readonly photos = signal<Record<string, string>>({});
  readonly thumbs = signal<Record<string, string>>({});
  readonly preview = signal<{ doc: GuestDocument; url: string; pdf: SafeResourceUrl | null } | null>(null);
  readonly pageCount = computed(() => Math.max(1, Math.ceil(this.total() / this.pageSize)));
  readonly missing = computed(() => {
    const g = this.selected();
    return g ? KEY_FIELDS.filter(f => !(g[f.key] ?? '').toString().trim()).map(f => f.label) : [];
  });

  private search = '';
  private readonly search$ = new Subject<string>();
  private listRequest = 0;
  private detailsRequest = 0;
  private previewRequest = 0;
  private destroyed = false;
  private readonly photosAsked = new Set<string>();

  readonly form = inject(FormBuilder).nonNullable.group({
    firstName: ['', [Validators.required, Validators.pattern(/\S/), Validators.maxLength(100)]],
    lastName: ['', Validators.maxLength(100)],
    email: ['', [Validators.email, Validators.maxLength(200)]],
    phoneNumber: ['', Validators.maxLength(40)],
    nationality: ['', Validators.maxLength(80)],
    dateOfBirth: [''],
    placeOfBirth: ['', Validators.maxLength(100)],
    idType: ['', Validators.maxLength(40)],
    idNumber: ['', Validators.maxLength(60)],
    address: ['', Validators.maxLength(500)],
  });

  ngOnInit(): void {
    this.search$.pipe(debounceTime(350), distinctUntilChanged(), takeUntilDestroyed(this.destroyRef)).subscribe(term => {
      this.search = term;
      this.goTo(0);
    });
    this.loadList();
    // ?guestId=123 (e.g. from the room planner's booking popup) opens that guest; also when Guest Master is already open
    this.route.queryParamMap.pipe(takeUntilDestroyed(this.destroyRef)).subscribe(params => {
      const guestId = Number(params.get('guestId'));
      if (Number.isInteger(guestId) && guestId > 0 && guestId !== this.selectedId()) this.open(guestId);
    });
  }

  ngOnDestroy(): void {
    this.destroyed = true;
    Object.values(this.photos()).forEach(url => URL.revokeObjectURL(url));
    this.clearThumbs();
    this.closePreview();
  }

  // ---------- list ----------

  onSearch(event: Event): void { this.search$.next((event.target as HTMLInputElement).value.trim()); }

  setFilter(filter: GuestFilter): void {
    if (filter === this.filter()) return;
    this.filter.set(filter);
    this.goTo(0);
  }

  goTo(page: number): void {
    this.page.set(page);
    this.loadList();
  }

  loadList(): void {
    const request = ++this.listRequest;
    this.loading.set(true);
    this.loadError.set('');
    this.service.list(this.search, this.filter(), this.page(), this.pageSize, PropertySelectionComponent.getSelectedPropertyIds()).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: res => {
        if (request !== this.listRequest) return; // a newer search has been sent
        this.loading.set(false);
        this.guests.set(res.items);
        this.total.set(res.total);
        this.counts.set(res.counts);
        this.canEdit.set(res.canEdit);
        res.items.forEach(g => this.loadPhoto(g.guestId, g.photoId));
      },
      error: err => {
        if (request !== this.listRequest) return;
        this.loading.set(false);
        this.guests.set([]);
        this.total.set(0);
        this.loadError.set(err?.status === 403 ? 'You do not have access to Guest Master.' : 'Could not load the guests.');
      }
    });
  }

  private loadPhoto(guestId: number, photoId: string | null): void {
    if (!photoId || this.photosAsked.has(photoId)) return;
    this.photosAsked.add(photoId);
    this.service.photo(guestId, photoId).subscribe({
      next: blob => {
        if (this.destroyed) return;
        const url = URL.createObjectURL(blob);
        this.photos.update(p => ({ ...p, [photoId]: url }));
      },
      error: () => this.photosAsked.delete(photoId) // initials are shown instead; a reload can try again
    });
  }

  name(g: { firstName: string; lastName: string }): string { return `${g.firstName} ${g.lastName}`.trim() || 'Unnamed guest'; }

  initials(g: { firstName: string; lastName: string }): string {
    return ((g.firstName[0] ?? '') + (g.lastName[0] ?? '')).toUpperCase() || '?';
  }

  // ---------- details ----------

  open(guestId: number): void { this.leaveForm(() => this.loadDetails(guestId, true)); }

  private loadDetails(guestId: number, fresh = false): void {
    const request = ++this.detailsRequest;
    this.closePreview();
    this.mode.set('view');
    this.selectedId.set(guestId);
    if (this.selected()?.guestId !== guestId) {
      this.selected.set(null);
      this.clearThumbs();
    }
    if (fresh) this.tab.set(0);
    this.service.details(guestId).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: g => {
        if (request !== this.detailsRequest) return;
        this.selected.set(g);
        this.loadPhoto(g.guestId, g.photoId);
        if (TABS[this.tab()] === 'documents') this.loadThumbs();
      },
      error: () => {
        if (request !== this.detailsRequest) return;
        this.selectedId.set(null);
        this.selected.set(null);
        this.notify.error('Could not load the guest');
      }
    });
  }

  onTab(index: number): void {
    this.tab.set(index);
    if (TABS[index] === 'documents') this.loadThumbs();
  }

  close(): void {
    this.leaveForm(() => {
      this.detailsRequest++;
      this.closePreview();
      this.clearThumbs();
      this.mode.set('view');
      this.selectedId.set(null);
      this.selected.set(null);
    });
  }

  newGuest(): void {
    this.leaveForm(() => {
      this.detailsRequest++;
      this.closePreview();
      this.clearThumbs();
      this.form.reset();
      this.selected.set(null);
      this.selectedId.set(null);
      this.mode.set('new');
    });
  }

  edit(): void {
    const g = this.selected();
    if (!g) return;
    const { firstName, lastName, email, phoneNumber, nationality, address, placeOfBirth, idType, idNumber } = g;
    this.form.reset({ firstName, lastName, email, phoneNumber, nationality, address, placeOfBirth, idType, idNumber, dateOfBirth: g.dateOfBirth ?? '' });
    this.mode.set('edit');
  }

  cancelForm(): void {
    this.leaveForm(() => {
      if (this.mode() === 'new') this.selectedId.set(null);
      this.mode.set('view');
    });
  }

  /** Runs the action, first asking about unsaved changes if the form is open and edited. */
  private leaveForm(action: () => void): void {
    if (this.mode() === 'view' || !this.form.dirty) { action(); return; }
    this.notify.confirmDiscard().subscribe(ok => { if (ok) { this.form.markAsPristine(); action(); } });
  }

  save(): void {
    if (this.form.invalid) { this.form.markAllAsTouched(); return; }
    const value = this.form.getRawValue();
    const guest: GuestFields = { ...value, dateOfBirth: value.dateOfBirth || null };
    const current = this.selected();

    let request: Observable<number>;
    if (this.mode() === 'new') {
      const propertyId = PropertySelectionComponent.getSelectedPropertyIds()[0];
      if (propertyId === undefined) { this.notify.error('Select a property first'); return; }
      request = this.service.create(guest, propertyId).pipe(map(r => r.guestId));
    } else if (current) {
      request = this.service.update(current.guestId, guest).pipe(map(() => current.guestId));
    } else return;

    this.run(request, id => {
      this.form.markAsPristine();
      this.notify.success('Guest saved');
      this.loadList();
      this.loadDetails(id, true);
    }, 'Could not save the guest');
  }

  // ---------- photo ----------

  async onPhotoPicked(event: Event): Promise<void> {
    const file = this.takeFiles(event)[0];
    const guest = this.selected();
    if (!file || !guest) return;
    let photo: Blob;
    try {
      photo = await this.shrink(file);
    } catch {
      this.notify.error('That file could not be read as an image');
      return;
    }
    this.run(this.service.setPhoto(guest.guestId, photo), () => this.refresh(guest.guestId, 'Photo saved'), 'Could not save the photo');
  }

  removePhoto(): void {
    const g = this.selected();
    if (!g?.photoId) return;
    const photoId = g.photoId;
    this.notify.confirmDelete('this photo').subscribe(ok => {
      if (ok) this.run(this.service.deleteFile(g.guestId, photoId), () => this.refresh(g.guestId, 'Photo removed'), 'Could not remove the photo');
    });
  }

  /** A square JPEG of at most 512 px: enough for an ID-style photo, and it drops camera data such as location. */
  private async shrink(file: File): Promise<Blob> {
    const image = await createImageBitmap(file);
    const side = Math.min(image.width, image.height);
    const size = Math.min(side, PHOTO_SIZE);
    const canvas = document.createElement('canvas');
    canvas.width = canvas.height = size;
    const ctx = canvas.getContext('2d')!;
    ctx.fillStyle = '#fff'; // JPEG has no transparency
    ctx.fillRect(0, 0, size, size);
    ctx.drawImage(image, (image.width - side) / 2, (image.height - side) / 2, side, side, 0, 0, size, size);
    image.close();
    return new Promise((resolve, reject) => canvas.toBlob(b => b ? resolve(b) : reject(), 'image/jpeg', 0.85));
  }

  // ---------- documents ----------

  onDocumentsPicked(event: Event): void { this.upload(this.takeFiles(event)); }

  onDrop(event: DragEvent): void {
    event.preventDefault();
    this.dragging.set(false);
    if (!this.busy()) this.upload(Array.from(event.dataTransfer?.files ?? []));
  }

  onDragOver(event: DragEvent): void {
    event.preventDefault();
    this.dragging.set(true);
  }

  private upload(picked: File[]): void {
    const guest = this.selected();
    const type = this.uploadType();
    const files = picked.filter(f => {
      if (f.size <= MAX_FILE_BYTES) return true;
      this.notify.error(`${f.name} is larger than 5 MB`);
      return false;
    });
    if (!guest || !files.length) return;

    // One at a time; a refused file doesn't stop the others
    const uploads = from(files).pipe(
      concatMap(f => this.service.addDocument(guest.guestId, f, type).pipe(
        map(() => ''), catchError(err => of(`${f.name}: ${this.message(err, 'could not be uploaded')}`)))),
      toArray());
    this.run(uploads, results => {
      const errors = results.filter(Boolean);
      const saved = results.length - errors.length;
      this.refresh(guest.guestId, saved ? `${saved} ${saved === 1 ? 'document' : 'documents'} uploaded` : '');
      if (errors.length) this.notify.error(errors.join('. '));
    }, 'Could not upload the documents');
  }

  removeDocument(doc: GuestDocument, event?: Event): void {
    event?.stopPropagation();
    const g = this.selected();
    if (!g) return;
    this.notify.confirmDelete(doc.fileName).subscribe(ok => {
      if (ok) this.run(this.service.deleteFile(g.guestId, doc.id), () => this.refresh(g.guestId, 'Document deleted'), 'Could not delete the document');
    });
  }

  /** Small previews of the image documents, fetched when the Documents tab is opened. */
  private loadThumbs(): void {
    const g = this.selected();
    if (!g) return;
    for (const d of g.documents) {
      if (!d.contentType.startsWith('image/') || this.thumbs()[d.id]) continue;
      this.thumbs.update(t => ({ ...t, [d.id]: '' })); // asked; stops a second request
      this.service.document(g.guestId, d.id).subscribe({
        next: blob => {
          if (this.destroyed || this.selected()?.guestId !== g.guestId) return;
          const url = URL.createObjectURL(new Blob([blob], { type: d.contentType }));
          this.thumbs.update(t => ({ ...t, [d.id]: url }));
        },
        error: () => this.thumbs.update(t => { const { [d.id]: _, ...rest } = t; return rest; })
      });
    }
  }

  private clearThumbs(): void {
    Object.values(this.thumbs()).forEach(url => url && URL.revokeObjectURL(url));
    this.thumbs.set({});
  }

  view(doc: GuestDocument): void {
    const g = this.selected();
    if (!g) return;
    this.closePreview();
    const request = this.previewRequest;
    this.run(this.service.document(g.guestId, doc.id), blob => {
      if (this.destroyed || request !== this.previewRequest) return;
      const isPdf = doc.contentType === 'application/pdf';
      // The type is the one the server worked out from the file's bytes, so the browser can't be handed a web page
      const url = URL.createObjectURL(new Blob([blob], { type: isPdf ? 'application/pdf' : doc.contentType }));
      this.preview.set({ doc, url, pdf: isPdf ? this.sanitizer.bypassSecurityTrustResourceUrl(url) : null });
    }, 'Could not open the document');
  }

  closePreview(): void {
    this.previewRequest++;
    const p = this.preview();
    if (p) URL.revokeObjectURL(p.url);
    this.preview.set(null);
  }

  size(bytes: number): string {
    return bytes < 1024 * 1024 ? `${Math.max(1, Math.round(bytes / 1024))} KB` : `${(bytes / 1024 / 1024).toFixed(1)} MB`;
  }

  statusLabel(status: string): string {
    return ({ checkedin: 'Checked in', checkedout: 'Checked out', cancelled: 'Cancelled' } as Record<string, string>)[status] ?? 'Confirmed';
  }

  // ---------- helpers ----------

  private takeFiles(event: Event): File[] {
    const input = event.target as HTMLInputElement;
    const files = Array.from(input.files ?? []);
    input.value = ''; // so the same file can be picked again
    return files;
  }

  private refresh(guestId: number, message: string): void {
    if (message) this.notify.success(message);
    this.loadList();
    if (this.selectedId() === guestId && this.mode() === 'view') this.loadDetails(guestId);
  }

  private run<T>(request: Observable<T>, done: (value: T) => void, failure: string): void {
    this.busy.set(true);
    request.pipe(finalize(() => this.busy.set(false)))
      .subscribe({ next: done, error: err => this.notify.error(this.message(err, failure)) });
  }

  /** The API's validation message when there is one. */
  private message(err: any, fallback: string): string {
    const errors = err?.error?.errors;
    const first = errors ? (Object.values(errors)[0] as string[])?.[0] : null;
    return first || err?.error?.message || fallback;
  }
}
