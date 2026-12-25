import { ChangeDetectorRef, Component, inject, OnInit, OnDestroy, HostListener } from '@angular/core';
import { FormBuilder, FormGroup, Validators, ReactiveFormsModule, AbstractControl, FormControl } from '@angular/forms';
import { BookingsService, PAYMENT_STATUSES, BOOKING_SOURCES } from '../services/bookings.service';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { MatSelectModule } from '@angular/material/select';
import { MatAutocompleteModule } from '@angular/material/autocomplete';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { MatButtonModule } from '@angular/material/button';
import { MatIconModule } from '@angular/material/icon';
import { MatDatepickerModule } from '@angular/material/datepicker';
import { MatNativeDateModule } from '@angular/material/core';
import { MatCheckboxModule } from '@angular/material/checkbox';
import { CommonModule } from '@angular/common';
import { Router } from '@angular/router';
import { Subscription, from, merge } from 'rxjs';
import { concatMap, debounceTime, distinctUntilChanged, switchMap, catchError, map, tap } from 'rxjs/operators';
import { of } from 'rxjs';
import { PropertySelectionComponent } from '../../property/property-selection/property-selection.component';
import { GuestsService, GuestSummary } from '../../services/guests.service';
import { GuestMasterService } from '../../core/Settings/GuestMaster/guest-master.service';
import { RoomsService, RoomSummary } from '../../services/rooms.service';
import { NotificationService } from '../../services/notification.service';
import { bookingDraftPrefix } from '../booking-draft-key';
import { BOOKINGS_VIEW_ONLY_TEXT, BookingAccessService } from '../services/booking-access.service';
import { MatTooltipModule } from '@angular/material/tooltip';
import { MatStepperModule } from '@angular/material/stepper';
import { STEPPER_GLOBAL_OPTIONS } from '@angular/cdk/stepper';
import { BookingReceipt, downloadBookingPdf } from './booking-pdf';
import { AuthService } from '../../core/auth/services/auth.service';
import { getCurrentUserId } from '../../core/auth/current-user';
import { RoomChartComponent } from './room-chart/room-chart.component';
import { HelpButtonComponent } from '../../shared/help-button/help-button.component';
import { NEW_BOOKING_HELP } from '../../shared/page-help/bookings-help.content';

/** The booking form's steps, in order. */
const STEP_LABELS = ['Stay', 'Room', 'Guest', 'Payment', 'Documents'];

/** An unfinished booking kept in the browser, so staff can pick it up again after a crash or closing the page. */
interface BookingDraft {
  v: 1;
  savedAt: string;
  step: number;
  attempted: number[];
  form: any;
  guestLabel: string;
  selectedGuest: GuestSummary | null;
  selectedRoom: RoomSummary | null;
  ratePerNight: number | null;
  totalEdited: boolean;
  missingGuestFields: string[];
}

/** Drafts older than this are dropped instead of offered. */
const DRAFT_MAX_AGE_MS = 14 * 24 * 3600 * 1000;

export interface BookingDocument {
  file: File;
  type: string;
  /** Upload result; not set until the booking is saved. */
  status?: 'uploading' | 'saved' | 'failed';
  error?: string;
}

export const DOCUMENT_TYPES = ['Passport', 'National ID', 'Driving licence', 'Visa', 'Booking voucher', 'Payment proof', 'Other'];
// The API's limits (GuestFileRules)
const MAX_DOC_BYTES = 5 * 1024 * 1024;
const DOC_CONTENT_TYPES = ['application/pdf', 'image/jpeg', 'image/png', 'image/webp'];

export const CURRENCIES = [
  { code: 'INR', label: 'INR – Indian rupee' },
  { code: 'USD', label: 'USD – US dollar' },
  { code: 'EUR', label: 'EUR – Euro' },
  { code: 'GBP', label: 'GBP – Pound sterling' },
  { code: 'AED', label: 'AED – UAE dirham' },
  { code: 'AUD', label: 'AUD – Australian dollar' },
  { code: 'SGD', label: 'SGD – Singapore dollar' }
];

/** Guest profile fields that can be missing on the guest record, with their labels. */
const GUEST_FIELDS: { key: string; label: string }[] = [
  { key: 'email', label: 'Email' },
  { key: 'phoneNumber', label: 'Phone number' },
  { key: 'nationality', label: 'Nationality' },
  { key: 'dateOfBirth', label: 'Date of birth' },
  { key: 'placeOfBirth', label: 'Place of birth' },
  { key: 'address', label: 'Home address' }
];

function dateRangeValidator(group: AbstractControl) {
  const start = group.get('checkInDate')?.value;
  const end = group.get('checkOutDate')?.value;
  if (!start || !end) return null;
  const s = new Date(start);
  const e = new Date(end);
  return e > s ? null : { dateRange: true };
}

@Component({
  selector: 'app-booking-entry',
  standalone: true,
  imports: [HelpButtonComponent, CommonModule, ReactiveFormsModule, MatFormFieldModule, MatInputModule, MatSelectModule, MatButtonModule, MatIconModule, MatDatepickerModule, MatNativeDateModule, MatCheckboxModule, MatAutocompleteModule, MatProgressSpinnerModule, MatTooltipModule, MatStepperModule, RoomChartComponent],
  providers: [{ provide: STEPPER_GLOBAL_OPTIONS, useValue: { showError: true, displayDefaultIndicatorType: false } }],
  templateUrl: './booking-entry.component.html',
  styleUrls: ['./booking-entry.component.css']
})
export class BookingEntryComponent implements OnInit, OnDestroy {
  /** The text of the Help button. */
  readonly help = NEW_BOOKING_HELP;

  private fb = inject(FormBuilder);
  /** The app runs without zone.js change detection, so fields set after an API call need markForCheck to show. */
  private cdr = inject(ChangeDetectorRef);
  bookingsService = inject(BookingsService);
  router = inject(Router);
  private guestsService = inject(GuestsService);
  private guestMaster = inject(GuestMasterService);
  private roomsService = inject(RoomsService);
  private notifications = inject(NotificationService);
  /** Guest demo account: can make bookings on the demo property, but no emails are sent and no documents are uploaded */
  readonly isGuest = inject(AuthService).isGuestUser();
  /** Without write access to bookings the page shows why instead of the form. */
  readonly canChange = inject(BookingAccessService).canChange();
  readonly viewOnlyText = BOOKINGS_VIEW_ONLY_TEXT;

  saving = false;

  // UI helpers
  selectedPropertyId: number | null = null;
  guestSearch = new FormControl('');
  guestOptions: GuestSummary[] = [];
  guestLoading = false;

  /** Active rooms of the property, shown as the room chart. */
  allRoomOptions: RoomSummary[] = [];

  private subs = new Subscription();

  bookingForm: FormGroup;

  selectedGuest: GuestSummary | null = null;
  selectedRoom: RoomSummary | null = null;

  /** Once the user types their own total, stop overwriting it with rate x nights. */
  totalEdited = false;
  ratePerNight = new FormControl<number | null>(null, [Validators.min(0)]);

  documentTypes = DOCUMENT_TYPES;
  documentType = new FormControl<string>(DOCUMENT_TYPES[0], { nonNullable: true });
  documents: BookingDocument[] = [];
  dragOver = false;

  currencies = CURRENCIES;
  /** Guest profile fields that were blank on the guest record, so the user knows they will be saved back. */
  missingGuestFields = new Set<string>();
  readonly guestFields = GUEST_FIELDS;

  paymentStatuses = PAYMENT_STATUSES;
  bookingSources = BOOKING_SOURCES;

  constructor() {
    this.bookingForm = this.fb.group({
      bookingId: [''],
      // propertyId will be set automatically from selected property
      propertyId: [null],
      guestId: [null, [Validators.required]],
      roomNumber: ['', [Validators.required, Validators.maxLength(10)]],
      checkInDate: [null, [Validators.required]],
      checkOutDate: [null, [Validators.required]],
      adults: [1, [Validators.required, Validators.min(1), Validators.max(20)]],
      children: [0, [Validators.required, Validators.min(0), Validators.max(20)]],
      totalPrice: [0, [Validators.required, Validators.min(0)]],
      // Tax is typed in for now; it will be calculated automatically later
      taxAmount: [0, [Validators.required, Validators.min(0)]],
      currency: [CURRENCIES[0].code, [Validators.required]],
      roomPreferences: [''],
      remarks: [''],
      // Guest profile: prefilled from the guest record, anything missing is entered here and saved back to the guest
      guest: this.fb.group({
        email: ['', [Validators.required, Validators.email]],
        phoneNumber: [''],
        nationality: [''],
        dateOfBirth: [null as Date | null],
        placeOfBirth: [''],
        address: ['']
      }),
      paymentStatusId: [this.paymentStatuses[1].id, [Validators.required]],
      bookingSourceId: [this.bookingSources[0].id, [Validators.required]],
      specialRequests: [''],
      isConfirmed: [true]
    }, { validators: dateRangeValidator });
  }

  ngOnInit(): void {
    const ids = PropertySelectionComponent.getSelectedPropertyIds();
    if (!ids || ids.length === 0) {
      console.warn('No property selected - redirecting to property selector');
      this.router.navigate(['/propertySelector']);
      return;
    }

    this.selectedPropertyId = ids[0];
    this.bookingForm.patchValue({ propertyId: this.selectedPropertyId });
    this.loadRoomsForProperty(this.selectedPropertyId);

    // Guest search: debounce 300ms, cancel in-flight requests on new input
    const guestSub = this.guestSearch.valueChanges.pipe(
      debounceTime(300),
      distinctUntilChanged(),
      switchMap((v: string | null) => {
        const term = (v || '').trim();
        if (term.length < 2) {
          this.guestOptions = [];
          this.guestLoading = false;
          return of([]);
        }
        this.guestLoading = true;
        return this.guestsService.searchGuests(term, this.selectedPropertyId!).pipe(
          catchError(err => {
            console.error('Guest search error', err);
            return of([]);
          })
        );
      })
    ).subscribe((results: GuestSummary[]) => {
      this.guestOptions = results || [];
      this.guestLoading = false;
    });

    // Keep total = rate x nights until the user overrides it
    const recalc = () => this.applySuggestedTotal(false);
    this.subs.add(this.ratePerNight.valueChanges.subscribe(recalc));
    this.subs.add(this.bookingForm.get('checkInDate')!.valueChanges.subscribe(recalc));
    this.subs.add(this.bookingForm.get('checkOutDate')!.valueChanges.subscribe(recalc));
    this.subs.add(this.bookingForm.get('totalPrice')!.valueChanges.subscribe(v => {
      if (v !== this.suggestedTotal) this.totalEdited = true;
    }));

    this.subs.add(guestSub);

    // Drafts: offer an unfinished booking, then keep saving this one as it's filled in
    this.pendingDraft = this.readDraft();
    this.subs.add(merge(this.bookingForm.valueChanges, this.ratePerNight.valueChanges)
      .pipe(debounceTime(800))
      .subscribe(() => this.saveDraft()));
  }

  ngOnDestroy(): void {
    this.saveDraft();   // leaving the page (Close, menu, back button) keeps the draft
    this.subs.unsubscribe();
  }

  // ---- Steps ----
  /** Documents, the last step, is left out for the guest demo. */
  readonly stepLabels = this.isGuest ? STEP_LABELS.filter(s => s !== 'Documents') : STEP_LABELS;
  readonly stepCount = this.stepLabels.length;
  readonly quickNights = [1, 2, 3, 7];
  stepIndex = 0;
  /** Steps the user has tried to leave or submit; only these show errors in the step header. */
  attempted = new Set<number>();

  private stepControls(i: number): AbstractControl[] {
    const c = this.f;
    switch (i) {
      case 0: return [c['checkInDate'], c['checkOutDate'], c['adults'], c['children']];
      case 1: return [c['roomNumber']];
      case 2: return [c['guestId'], c['guest']];
      case 3: return [c['totalPrice'], c['taxAmount'], c['currency'], c['paymentStatusId'], c['bookingSourceId'], this.ratePerNight];
      default: return [];
    }
  }

  stepValid(i: number): boolean {
    if (i === 0 && this.bookingForm.errors?.['dateRange']) return false;
    return this.stepControls(i).every(c => c.valid);
  }

  stepDone(i: number): boolean { return this.attempted.has(i) && this.stepValid(i); }

  stepHasError(i: number): boolean { return this.attempted.has(i) && !this.stepValid(i); }

  goTo(i: number): void {
    this.stepIndex = Math.max(0, Math.min(this.stepCount - 1, i));
  }

  /** Next: show what's missing on this step, or move on. */
  next(i: number): void {
    this.attempted.add(i);
    this.stepControls(i).forEach(c => c.markAllAsTouched());
    if (this.stepValid(i)) this.goTo(i + 1);
  }

  onStepChange(i: number): void {
    // Leaving a step the user worked on counts as an attempt, so its header shows a tick or what's missing
    const prev = this.stepIndex;
    if (prev !== i && this.stepControls(prev).some(c => c.touched || c.dirty)) this.attempted.add(prev);
    this.stepIndex = i;
    this.saveDraft();
  }

  /** Quick length of stay: set check-out to check-in + n nights. */
  setNights(n: number): void {
    const start = this.f['checkInDate'].value;
    if (!start) return;
    const s = new Date(start);
    this.bookingForm.patchValue({ checkOutDate: new Date(s.getFullYear(), s.getMonth(), s.getDate() + n) });
    this.f['checkOutDate'].markAsTouched();
  }

  bump(name: 'adults' | 'children', delta: number): void {
    const min = name === 'adults' ? 1 : 0;
    const v = Math.max(min, Math.min(20, (Number(this.f[name].value) || 0) + delta));
    this.f[name].setValue(v);
  }

  // ---- Draft (kept in this browser until the booking is saved or discarded) ----
  pendingDraft: BookingDraft | null = null;
  draftSavedAt: Date | null = null;
  /** Set when the form is being thrown away on purpose, so leaving the page doesn't save it again. */
  private skipDraftSave = false;

  private get draftKey(): string {
    return `${bookingDraftPrefix(getCurrentUserId())}${this.selectedPropertyId}`;
  }

  /** Anything worth keeping: dates, a room or a guest. */
  get hasContent(): boolean {
    const v = this.bookingForm.getRawValue();
    return !!(v.guestId || v.roomNumber || v.checkInDate || v.checkOutDate);
  }

  private readDraft(): BookingDraft | null {
    try {
      const raw = localStorage.getItem(this.draftKey);
      if (!raw) return null;
      const d = JSON.parse(raw) as BookingDraft;
      if (d?.v !== 1 || Date.now() - new Date(d.savedAt).getTime() > DRAFT_MAX_AGE_MS) {
        localStorage.removeItem(this.draftKey);
        return null;
      }
      return d;
    } catch {
      return null;
    }
  }

  @HostListener('window:pagehide')
  saveDraft(): void {
    // Wait while an older draft is on offer, so typing doesn't overwrite it before staff choose
    if (this.saved || this.pendingDraft || this.skipDraftSave || !this.selectedPropertyId) return;
    try {
      if (!this.hasContent) {
        localStorage.removeItem(this.draftKey);
        this.draftSavedAt = null;
        return;
      }
      const draft: BookingDraft = {
        v: 1,
        savedAt: new Date().toISOString(),
        step: this.stepIndex,
        attempted: [...this.attempted],
        form: this.bookingForm.getRawValue(),
        guestLabel: this.guestSearch.value || '',
        selectedGuest: this.selectedGuest,
        selectedRoom: this.selectedRoom,
        ratePerNight: this.ratePerNight.value,
        totalEdited: this.totalEdited,
        missingGuestFields: [...this.missingGuestFields]
      };
      localStorage.setItem(this.draftKey, JSON.stringify(draft));
      this.draftSavedAt = new Date(draft.savedAt);
    } catch (err) {
      console.warn('Could not save the booking draft', err);
    }
  }

  /** One line describing a draft: dates, room and guest. */
  draftSummary(d: BookingDraft): string {
    const fmt = (x: any) => x ? new Date(x).toLocaleDateString(undefined, { day: 'numeric', month: 'short' }) : null;
    const parts: string[] = [];
    const ci = fmt(d.form?.checkInDate), co = fmt(d.form?.checkOutDate);
    if (ci) parts.push(co ? `${ci} → ${co}` : `from ${ci}`);
    if (d.form?.roomNumber) parts.push(`Room ${d.form.roomNumber}`);
    if (d.form?.guestId && d.guestLabel) parts.push(d.guestLabel);
    return parts.join(' · ');
  }

  resumeDraft(): void {
    const d = this.pendingDraft;
    if (!d) return;
    const toDate = (x: any) => x ? new Date(x) : null;
    const form = {
      ...d.form,
      propertyId: this.selectedPropertyId,
      checkInDate: toDate(d.form.checkInDate),
      checkOutDate: toDate(d.form.checkOutDate),
      guest: { ...d.form.guest, dateOfBirth: toDate(d.form.guest?.dateOfBirth) }
    };

    this.selectedGuest = d.selectedGuest;
    this.selectedRoom = d.selectedRoom;
    this.guestSearch.setValue(d.guestLabel, { emitEvent: false });
    this.ratePerNight.setValue(d.ratePerNight, { emitEvent: false });
    this.missingGuestFields = new Set(d.missingGuestFields || []);
    this.bookingForm.patchValue(form);
    // The date and price listeners above recalculated the total while patching: put back what was saved
    this.f['totalPrice'].setValue(d.form.totalPrice, { emitEvent: false });
    this.totalEdited = d.totalEdited;

    this.attempted = new Set(d.attempted || []);
    this.attempted.forEach(i => this.stepControls(i).forEach(c => c.markAllAsTouched()));
    this.pendingDraft = null;
    this.goTo(d.step || 0);
    this.saveDraft();
  }

  discardDraft(): void {
    localStorage.removeItem(this.draftKey);
    this.pendingDraft = null;
    this.saveDraft();   // keeps whatever was already typed into the new booking
  }

  /** Clear the form and delete its draft. */
  startOver(): void {
    if (!confirm('Clear this booking and delete its draft?')) return;
    localStorage.removeItem(this.draftKey);
    this.skipDraftSave = true;
    this.newBooking();
  }

  private loadRoomsForProperty(propertyId: number) {
    this.roomsService.getRoomsByProperty(propertyId).subscribe(list => {
      this.allRoomOptions = (list || []).filter(r => r.active !== false);
    });
  }

  onGuestSelected(guest: GuestSummary) {
    if (!guest) return;
    this.selectedGuest = guest;
    this.bookingForm.patchValue({ guestId: guest.guestId });
    this.fillGuestDetails(guest);
    // Use emitEvent: false so valueChanges doesn't fire another search
    this.guestSearch.setValue(`${guest.firstName} ${guest.lastName}`, { emitEvent: false });
    this.guestOptions = [];
  }

  onRoomSelected(room: RoomSummary) {
    if (!room) return;
    this.selectedRoom = room;
    this.bookingForm.patchValue({ roomNumber: room.roomCode });
    if (room.pricePerNight != null && room.pricePerNight > 0) {
      this.totalEdited = false;
      this.ratePerNight.setValue(room.pricePerNight);
    }
  }

  /** The room chart reloaded for new dates: drop the picked room if it's no longer free. */
  onUnavailableRooms(codes: Set<string>) {
    const code = this.f['roomNumber'].value;
    if (!code || !codes.has(code)) return;
    this.selectedRoom = null;
    this.bookingForm.patchValue({ roomNumber: '' });
    this.f['roomNumber'].markAsTouched();
    this.notifications.error(`Room ${code} isn't free for these dates. Pick another room.`);
  }

  get f() { return this.bookingForm.controls; }

  get gf() { return (this.bookingForm.get('guest') as FormGroup).controls; }

  /** Adults + children, which is what the API stores as the number of guests. */
  get totalGuests(): number {
    return (Number(this.f['adults'].value) || 0) + (Number(this.f['children'].value) || 0);
  }

  /** Copy the guest's stored details into the form and remember which ones were blank. */
  private fillGuestDetails(g: GuestSummary): void {
    const dob = g.dateOfBirth ? new Date(g.dateOfBirth + 'T00:00:00') : null;
    const values: Record<string, any> = {
      email: g.email || '',
      phoneNumber: g.phoneNumber || '',
      nationality: g.nationality || '',
      dateOfBirth: dob && !isNaN(dob.getTime()) ? dob : null,
      placeOfBirth: g.placeOfBirth || '',
      address: g.address || ''
    };
    (this.bookingForm.get('guest') as FormGroup).reset(values);
    this.missingGuestFields = new Set(GUEST_FIELDS.filter(x => !values[x.key]).map(x => x.key));
  }

  /** rate x nights, or null until both are known. */
  get suggestedTotal(): number | null {
    const rate = this.ratePerNight.value;
    if (!rate || rate <= 0 || this.nights <= 0) return null;
    return Math.round(rate * this.nights * 100) / 100;
  }

  /** Fill the total from the suggestion. force=true also overrides a manual edit. */
  applySuggestedTotal(force = true): void {
    const s = this.suggestedTotal;
    if (s == null || (!force && this.totalEdited)) return;
    this.totalEdited = false;
    this.bookingForm.patchValue({ totalPrice: s });
  }

  get overCapacity(): boolean {
    const cap = this.selectedRoom?.capacity;
    return !!cap && this.totalGuests > cap;
  }

  // ---- Documents (tab 2) ----
  onFilesPicked(event: Event): void {
    const input = event.target as HTMLInputElement;
    this.addFiles(input.files);
    input.value = '';
  }

  onDrop(event: DragEvent): void {
    event.preventDefault();
    this.dragOver = false;
    this.addFiles(event.dataTransfer?.files ?? null);
  }

  private addFiles(files: FileList | null): void {
    if (!files) return;
    for (const file of Array.from(files)) {
      if (!DOC_CONTENT_TYPES.includes(file.type)) {
        this.notifications.error(`${file.name}: only PDF, JPEG, PNG or WebP files can be added`);
        continue;
      }
      if (file.size > MAX_DOC_BYTES) {
        this.notifications.error(`${file.name} is larger than 5 MB`);
        continue;
      }
      this.documents.push({ file, type: this.documentType.value });
    }
  }

  removeDocument(i: number): void {
    this.documents.splice(i, 1);
  }

  /** The guest the booking was saved for; their documents go to the same place as Guest Master's. */
  private savedGuestId: number | null = null;

  get documentsUploading(): boolean { return this.documents.some(d => d.status === 'uploading'); }

  get failedDocuments(): number { return this.documents.filter(d => d.status === 'failed').length; }

  /**
   * Saves the attached files to the guest, one at a time; a refused file doesn't stop the others. Also used to try
   * the failed ones again. Not cancelled when the page closes, so leaving early doesn't lose files.
   */
  uploadDocuments(): void {
    const guestId = this.savedGuestId;
    const pending = this.documents.filter(d => d.status !== 'saved');
    if (guestId == null || !pending.length || this.documentsUploading) return;

    pending.forEach(d => { d.status = 'uploading'; d.error = undefined; });
    from(pending).pipe(
      concatMap(d => this.guestMaster.addDocument(guestId, d.file, d.type).pipe(
        map(() => ''),
        catchError(err => of(this.uploadError(err))),
        tap(error => { d.status = error ? 'failed' : 'saved'; d.error = error; this.cdr.markForCheck(); })))
    ).subscribe({
      complete: () => {
        const n = this.failedDocuments;
        if (n) this.notifications.error(`The booking is saved, but ${n} ${n === 1 ? 'document was' : 'documents were'} not`, 'Close');
      }
    });
  }

  private uploadError(err: any): string {
    if (err?.status === 403) return 'You need edit access to Guest Master to save guest documents';
    const errors = err?.error?.errors;
    const first = errors ? (Object.values(errors)[0] as string[])?.[0] : null;
    return first || err?.error?.message || 'Could not be uploaded';
  }

  formatSize(bytes: number): string {
    return bytes >= 1048576 ? (bytes / 1048576).toFixed(1) + ' MB' : Math.max(1, Math.round(bytes / 1024)) + ' KB';
  }

  /** Earliest selectable check-in (today, local). */
  readonly today = new Date(new Date().setHours(0, 0, 0, 0));

  /** Check-out must be after check-in: earliest selectable is the day after. */
  get minCheckOut(): Date {
    const start = this.f['checkInDate'].value;
    const base = start ? new Date(start) : this.today;
    return new Date(base.getFullYear(), base.getMonth(), base.getDate() + 1);
  }

  /** Whole nights between check-in and check-out (0 until both are valid). */
  get nights(): number {
    const start = this.f['checkInDate'].value;
    const end = this.f['checkOutDate'].value;
    if (!start || !end) return 0;
    const s = new Date(start); const e = new Date(end);
    const days = Math.round((Date.UTC(e.getFullYear(), e.getMonth(), e.getDate())
      - Date.UTC(s.getFullYear(), s.getMonth(), s.getDate())) / 86400000);
    return days > 0 ? days : 0;
  }

  // ---- After saving: download / email the booking ----
  /** Set once the booking is saved; the page then shows the confirmation instead of the form. */
  saved: BookingReceipt | null = null;
  emailTo = new FormControl('', [Validators.required, Validators.email]);
  emailSending = false;
  emailSentTo: string | null = null;
  pdfBusy = false;

  private showSaved(bookingId: string, raw: any): void {
    const g = raw.guest;
    this.saved = {
      bookingId,
      guestName: this.guestSearch.value || '',
      email: g.email, phone: g.phoneNumber, nationality: g.nationality,
      dateOfBirth: g.dateOfBirth, placeOfBirth: g.placeOfBirth, address: g.address,
      room: raw.roomNumber,
      checkIn: new Date(raw.checkInDate), checkOut: new Date(raw.checkOutDate),
      nights: this.nights,
      adults: Number(raw.adults) || 0, children: Number(raw.children) || 0,
      currency: raw.currency,
      price: Number(raw.totalPrice) || 0, tax: Number(raw.taxAmount) || 0,
      paymentStatus: this.paymentStatuses.find(p => String(p.id) === String(raw.paymentStatusId))?.label ?? '',
      source: this.bookingSources.find(s => String(s.id) === String(raw.bookingSourceId))?.label ?? '',
      confirmed: !!raw.isConfirmed,
      specialRequests: raw.specialRequests || '',
      roomPreferences: raw.roomPreferences || '',
      remarks: raw.remarks || ''
    };
    this.emailTo.setValue(g.email || '');
  }

  async downloadPdf(): Promise<void> {
    if (!this.saved || this.pdfBusy) return;
    this.pdfBusy = true;
    try {
      await downloadBookingPdf(this.saved);
    } catch (err) {
      console.error('PDF generation failed', err);
      this.notifications.error('Could not create the PDF. Please try again.');
    } finally {
      this.pdfBusy = false;
      this.cdr.markForCheck();
    }
  }

  sendEmail(): void {
    if (!this.saved || this.emailSending) return;
    if (this.emailTo.invalid) { this.emailTo.markAsTouched(); return; }
    this.emailSending = true;
    const to = (this.emailTo.value || '').trim();
    this.bookingsService.emailBooking(this.saved.bookingId, to).subscribe({
      next: () => {
        this.emailSending = false;
        this.emailSentTo = to;
        this.cdr.markForCheck();
        this.notifications.success(`Booking details emailed to ${to}`);
      },
      error: (err: any) => {
        console.error('Failed to email booking', err);
        this.emailSending = false;
        this.cdr.markForCheck();
        this.notifications.error(this.refusal(err) ?? 'Could not send the email. Please try again.');
      }
    });
  }

  /** Why the API did not allow it (no access to change bookings, or to this property). */
  private refusal(err: any): string | undefined {
    return err?.status === 403 ? err.error?.message || BOOKINGS_VIEW_ONLY_TEXT : undefined;
  }

  newBooking(): void {
    // Re-enter the route so the component (and its form) starts fresh
    const url = this.router.url;
    this.router.navigateByUrl('/propertySelector', { skipLocationChange: true })
      .then(() => this.router.navigateByUrl(url));
  }

  /** yyyy-MM-dd in local time, so a picked date is not shifted by the timezone. */
  private toDateOnly(d: Date | null): string | null {
    if (!d) return null;
    const m = String(d.getMonth() + 1).padStart(2, '0');
    const day = String(d.getDate()).padStart(2, '0');
    return `${d.getFullYear()}-${m}-${day}`;
  }

  cancel(): void {
    this.router.navigate(['/propertyLanding/bookingsReport']);
  }

  submit(): void {
    if (this.saving) return;
    if (this.bookingForm.invalid || this.ratePerNight.invalid) {
      this.bookingForm.markAllAsTouched();
      // Flag every step and open the first one that still needs something
      for (let i = 0; i < this.stepCount; i++) this.attempted.add(i);
      const firstBad = [0, 1, 2, 3].find(i => !this.stepValid(i));
      if (firstBad !== undefined) this.goTo(firstBad);
      this.notifications.error(`Some details are missing on the ${STEP_LABELS[firstBad ?? 0]} step.`);
      return;
    }

    this.saving = true;
    const raw = this.bookingForm.getRawValue();
    const payload = {
      ...raw,
      numberOfGuests: this.totalGuests,
      guest: { ...raw.guest, dateOfBirth: this.toDateOnly(raw.guest.dateOfBirth) }
    };
    this.bookingsService.createBooking(payload).subscribe({
      next: (res: any) => {
        this.saving = false;
        this.notifications.success('Booking created');
        // This booking's draft is done with (an older one still on offer is kept)
        if (!this.pendingDraft) localStorage.removeItem(this.draftKey);
        this.draftSavedAt = null;
        this.showSaved(res?.data?.bookingId ?? res?.data?.BookingId ?? '', raw);
        this.savedGuestId = raw.guestId;
        if (!this.isGuest) this.uploadDocuments();
        this.cdr.markForCheck();
      },
      error: (err: any) => {
        console.error('Failed to create booking', err);
        this.saving = false;
        this.cdr.markForCheck();
        // keep the form so the user can correct it
        this.notifications.error(this.refusal(err) ?? 'Could not save the booking. Please check the details and try again.');
      }
    });
  }
}
