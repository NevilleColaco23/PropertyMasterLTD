import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { catchError, map, of, switchMap } from 'rxjs';
import { UserAccountsService } from '../UserAccounts/user-accounts.service';
import { DatePipe } from '@angular/common';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatProgressBarModule } from '@angular/material/progress-bar';
import { MatSelectModule } from '@angular/material/select';
import { NotificationService } from '../../../services/notification.service';
import { PropertyModel, UserPropertyAccessService } from '../../../property/services/user-property-access.service';
import { AssistantDocument, AssistantDocumentsService } from './assistant-documents.service';
import { documentKeyFromFileName } from './document-key';
import { HelpButtonComponent } from '../../../shared/help-button/help-button.component';
import { ASSISTANT_DOCUMENTS_HELP } from '../../../shared/page-help/admin-help.content';

/** The server's limits (DocumentOptions.MaxContentChars and DocumentsController.MaxRequestBytes). The server stays the judge. */
export const MAX_CONTENT_CHARS = 100_000;
export const MAX_FILE_BYTES = 600_000;

/**
 * Assistant Documents: the hotel documents the assistant answers questions from, per property. Upload a Markdown file
 * (the same file name again replaces that document), download one or delete one. The API checks access on every call; this screen only
 * shows what the API allowed and its messages.
 */
@Component({
  selector: 'app-assistant-documents',
  standalone: true,
  imports: [HelpButtonComponent, DatePipe, ReactiveFormsModule, MatButtonModule, MatFormFieldModule, MatIconModule, MatInputModule,
    MatProgressBarModule, MatSelectModule],
  templateUrl: './assistant-documents.component.html',
  styleUrl: './assistant-documents.component.css'
})
export class AssistantDocumentsComponent implements OnInit {
  /** The text of the Help button. */
  readonly help = ASSISTANT_DOCUMENTS_HELP;

  private api = inject(AssistantDocumentsService);
  private propertiesApi = inject(UserPropertyAccessService);
  private accounts = inject(UserAccountsService);
  private notify = inject(NotificationService);
  private fb = inject(FormBuilder);

  /** Every property for a system admin, else the user's own (the API's "accessible" list). null while loading. */
  readonly properties = signal<PropertyModel[] | null>(null);
  readonly propertyId = signal<number | null>(null);
  readonly loading = signal(false);
  /** The API's message when the list could not be loaded (including a refusal). */
  readonly loadError = signal<string | null>(null);
  readonly documents = signal<AssistantDocument[]>([]);

  readonly file = signal<File | null>(null);
  readonly content = signal('');
  readonly fileError = signal<string | null>(null);
  readonly uploading = signal(false);
  readonly deletingId = signal<string | null>(null);
  readonly downloadingId = signal<string | null>(null);

  readonly form = this.fb.nonNullable.group({
    title: ['', [Validators.required, Validators.maxLength(200)]],
    language: ['en', [Validators.required]]
  });

  readonly languages = [{ code: 'en', label: 'English' }, { code: 'de', label: 'German' }];

  /** The key the file name gives; the same key replaces the stored document. */
  readonly key = computed(() => { const f = this.file(); return f ? documentKeyFromFileName(f.name) : ''; });
  /** The stored document this upload would replace. */
  readonly replaces = computed(() => this.documents().find(d => d.documentKey === this.key() && this.key() !== '') ?? null);
  readonly propertyName = computed(() => this.properties()?.find(p => p.id === this.propertyId())?.name ?? '');

  ngOnInit(): void {
    this.accounts.me().pipe(
      map(me => me.isSystemAdmin),
      // Not knowing is treated as not an admin: the user's own properties are shown
      catchError(() => of(false)),
      switchMap(admin => admin ? this.propertiesApi.getAllOptions() : this.propertiesApi.getDropdownOptions())
    ).subscribe({
      next: list => {
        this.properties.set(list ?? []);
        if (list?.length) this.selectProperty(list[0].id);
      },
      error: () => { this.properties.set([]); this.loadError.set('Your properties could not be loaded.'); }
    });
  }

  selectProperty(id: number): void {
    this.propertyId.set(id);
    this.clearFile();
    this.load();
  }

  load(): void {
    const id = this.propertyId();
    if (id === null) return;
    this.loading.set(true);
    this.loadError.set(null);
    this.api.list(id).subscribe({
      next: docs => { this.documents.set(docs ?? []); this.loading.set(false); },
      error: err => {
        this.documents.set([]);
        this.loading.set(false);
        this.loadError.set(err?.error?.message ?? 'The documents could not be loaded.');
      }
    });
  }

  async onFileChosen(event: Event): Promise<void> {
    const input = event.target as HTMLInputElement;
    const chosen = input.files?.[0] ?? null;
    this.clearFile();
    if (!chosen) return;

    const problem = this.checkFile(chosen);
    if (problem) { this.fileError.set(problem); input.value = ''; return; }

    const text = await chosen.text();
    if (!text.trim()) { this.fileError.set('The file is empty.'); input.value = ''; return; }
    if (text.length > MAX_CONTENT_CHARS) {
      this.fileError.set(`The file is longer than ${MAX_CONTENT_CHARS.toLocaleString('en')} characters.`);
      input.value = '';
      return;
    }
    this.file.set(chosen);
    this.content.set(text);
    this.form.controls.title.setValue(this.titleOf(text, chosen.name));
  }

  /** Why a file cannot be used, or null. Only checks what can be known before reading it. */
  checkFile(f: File): string | null {
    if (!/\.md$/i.test(f.name)) return 'Choose a Markdown file (.md).';
    if (!documentKeyFromFileName(f.name)) return 'The file name needs letters or digits, for example house-rules.md.';
    if (f.size > MAX_FILE_BYTES) return `The file is larger than ${Math.round(MAX_FILE_BYTES / 1000)} KB.`;
    return null;
  }

  upload(): void {
    const propertyId = this.propertyId();
    if (propertyId === null || !this.file() || !this.key() || this.form.invalid || this.uploading()) return;
    this.uploading.set(true);
    const { title, language } = this.form.getRawValue();
    this.api.import({ propertyId, documentKey: this.key(), title: title.trim(), language, content: this.content() }).subscribe({
      next: res => {
        this.uploading.set(false);
        this.notify.success(res.message || 'The document was imported.');
        this.clearFile();
        this.load();
      },
      // The API's reason (no access, too long, embeddings not set up...) is shown as it came
      error: err => {
        this.uploading.set(false);
        this.notify.error(err?.error?.message ?? 'The document could not be imported.');
      }
    });
  }

  download(doc: AssistantDocument): void {
    this.downloadingId.set(doc.documentId);
    this.api.download(doc.documentId).subscribe({
      next: res => {
        this.downloadingId.set(null);
        this.saveFile(res.fileName, res.content);
        if (res.rebuilt) {
          this.notify.success('Downloaded. This document was uploaded before files were kept, so the layout may differ. Upload it again to keep the exact file.');
        }
      },
      error: err => { this.downloadingId.set(null); this.notify.error(err?.error?.message ?? 'The document could not be downloaded.'); }
    });
  }

  remove(doc: AssistantDocument): void {
    this.notify.confirm('Delete document?', `"${doc.title}" will be removed from ${this.propertyName() || 'this property'}. The assistant will no longer answer from it.`,
      'Delete', 'Cancel', 'delete', '#dc2626', 'warn').subscribe(ok => {
        if (!ok) return;
        this.deletingId.set(doc.documentId);
        this.api.delete(doc.documentId).subscribe({
          next: res => { this.deletingId.set(null); this.notify.success(res.message || 'The document was deleted.'); this.load(); },
          error: err => { this.deletingId.set(null); this.notify.error(err?.error?.message ?? 'The document could not be deleted.'); }
        });
      });
  }

  languageLabel(code: string): string {
    return this.languages.find(l => l.code === code.toLowerCase())?.label ?? code;
  }

  private saveFile(fileName: string, content: string): void {
    const url = URL.createObjectURL(new Blob([content], { type: 'text/markdown;charset=utf-8' }));
    const link = document.createElement('a');
    link.href = url;
    link.download = fileName;
    link.click();
    URL.revokeObjectURL(url);
  }

  private clearFile(): void {
    this.file.set(null);
    this.content.set('');
    this.fileError.set(null);
    this.form.reset({ title: '', language: 'en' });
  }

  /** The first "# Heading" of the file, else the file name without its extension. */
  private titleOf(text: string, fileName: string): string {
    const heading = /^\s*#\s+(.+)$/m.exec(text.replace(/^\uFEFF/, ''))?.[1]?.trim();
    return (heading || fileName.replace(/\.md$/i, '')).slice(0, 200);
  }
}
