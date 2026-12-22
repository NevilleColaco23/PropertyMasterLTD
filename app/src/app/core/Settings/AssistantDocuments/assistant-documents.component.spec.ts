import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { of } from 'rxjs';
import { environment } from '../../../environments/environment';
import { UserAccountsService } from '../UserAccounts/user-accounts.service';
import { NotificationService } from '../../../services/notification.service';
import { UserPropertyAccessService } from '../../../property/services/user-property-access.service';
import { AssistantDocumentsComponent, MAX_CONTENT_CHARS, MAX_FILE_BYTES } from './assistant-documents.component';
import { AssistantDocument, AssistantDocumentsService } from './assistant-documents.service';

const base = `${environment.apiUrl}/Documents`;
const doc = (over: Partial<AssistantDocument> = {}): AssistantDocument =>
  ({ documentId: 'd1', documentKey: 'house-rules', title: 'House Rules', language: 'en', sections: 3, updatedAt: '2026-12-01T10:00:00Z', ...over });

describe('AssistantDocumentsService', () => {
  let backend: HttpTestingController;
  let service: AssistantDocumentsService;

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    backend = TestBed.inject(HttpTestingController);
    service = TestBed.inject(AssistantDocumentsService);
  });
  afterEach(() => backend.verify());

  it('lists a property\'s documents with GET Documents?propertyId=', () => {
    let got: AssistantDocument[] = [];
    service.list(7).subscribe(r => (got = r));
    const req = backend.expectOne(r => r.url === base);
    expect(req.request.method).toBe('GET');
    expect(req.request.params.get('propertyId')).toBe('7');
    req.flush([doc()]);
    expect(got.length).toBe(1);
  });

  it('imports with POST Documents/Import and the JSON body', () => {
    const body = { propertyId: 7, documentKey: 'house-rules', title: 'House Rules', language: 'en', content: '# House Rules' };
    service.import(body).subscribe();
    const req = backend.expectOne(`${base}/Import`);
    expect(req.request.method).toBe('POST');
    expect(req.request.body).toEqual(body);
    req.flush({ status: 'Imported', message: 'ok' });
  });

  it('deletes with DELETE Documents/{id}', () => {
    service.delete('a b').subscribe();
    const req = backend.expectOne(`${base}/a%20b`);
    expect(req.request.method).toBe('DELETE');
    req.flush({ message: 'ok' });
  });
});

describe('AssistantDocumentsComponent', () => {
  let fixture: ComponentFixture<AssistantDocumentsComponent>;
  let backend: HttpTestingController;
  let notify: jasmine.SpyObj<NotificationService>;
  const el = () => fixture.nativeElement as HTMLElement;
  const text = () => el().textContent ?? '';

  async function create(properties = [{ id: 1, name: 'Seaside' }, { id: 2, name: 'Mountain' }], isSystemAdmin = false): Promise<void> {
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(), provideHttpClientTesting(),
        { provide: UserAccountsService, useValue: { me: () => of({ isSystemAdmin }) } },
        { provide: UserPropertyAccessService, useValue: { getDropdownOptions: () => of(properties), getAllOptions: () => of([...properties, { id: 3, name: 'Harbour' }]) } },
        { provide: NotificationService, useValue: notify }
      ]
    });
    backend = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(AssistantDocumentsComponent);
    fixture.detectChanges();
  }

  const listRequest = (propertyId: number) => backend.expectOne(r => r.url === base && r.params.get('propertyId') === String(propertyId));
  async function settle(): Promise<void> { fixture.detectChanges(); await fixture.whenStable(); fixture.detectChanges(); }

  /** Chooses a file through the component, as the file input would. */
  async function choose(name: string, content: string): Promise<void> {
    const input = document.createElement('input');
    input.type = 'file';
    const dt = new DataTransfer();
    dt.items.add(new File([content], name, { type: 'text/markdown' }));
    input.files = dt.files;
    await fixture.componentInstance.onFileChosen({ target: input } as unknown as Event);
    await settle();
  }

  beforeEach(() => {
    notify = jasmine.createSpyObj<NotificationService>('NotificationService', ['success', 'error', 'confirm']);
  });
  afterEach(() => backend.verify());

  it('shows a loading bar while the documents load', async () => {
    await create();
    const req = listRequest(1);
    fixture.detectChanges();
    expect(el().querySelector('.list mat-progress-bar')).not.toBeNull();
    req.flush([]);
    await settle();
    expect(el().querySelector('.list mat-progress-bar')).toBeNull();
  });

  it('shows the empty state when the property has no documents', async () => {
    await create();
    listRequest(1).flush([]);
    await settle();
    expect(text()).toContain('No documents yet');
  });

  it('lists title, language, sections and last updated', async () => {
    await create();
    listRequest(1).flush([doc(), doc({ documentId: 'd2', documentKey: 'frueh', title: 'Frühstück', language: 'de', sections: 1 })]);
    await settle();
    const rows = Array.from(el().querySelectorAll('tbody tr')).map(r => r.textContent ?? '');
    expect(rows.length).toBe(2);
    expect(rows[0]).toContain('House Rules');
    expect(rows[0]).toContain('English');
    expect(rows[0]).toContain('3');
    expect(rows[0]).toContain('Dec 1, 2026');
    expect(rows[1]).toContain('German');
  });

  it('shows the API message with a retry when the list fails, including a refusal', async () => {
    await create();
    listRequest(1).flush({ message: 'You need write access to Property Master to manage documents.' }, { status: 403, statusText: 'Forbidden' });
    await settle();
    expect(text()).toContain('You need write access to Property Master to manage documents.');
    expect(text()).toContain('Try again');
    expect(text()).not.toContain('No documents yet');

    (Array.from(el().querySelectorAll('button')).find(b => b.textContent?.includes('Try again')) as HTMLButtonElement).click();
    listRequest(1).flush([doc()]);
    await settle();
    expect(text()).toContain('House Rules');
  });

  it('offers only the properties the API returned and loads the one picked', async () => {
    await create();
    listRequest(1).flush([]);
    await settle();
    expect(fixture.componentInstance.properties()!.map(p => p.name)).toEqual(['Seaside', 'Mountain']);
    fixture.componentInstance.selectProperty(2);
    listRequest(2).flush([doc({ title: 'Mountain rules' })]);
    await settle();
    expect(text()).toContain('Mountain rules');
  });

  it('offers every property to a system admin', async () => {
    await create(undefined, true);
    listRequest(1).flush([]);
    await settle();
    expect(fixture.componentInstance.properties()!.map(p => p.name)).toEqual(['Seaside', 'Mountain', 'Harbour']);
  });

  it('says so when the user has no property', async () => {
    await create([]);
    await settle();
    expect(text()).toContain('No property');
  });

  it('uploads a .md file with the key from its file name, the title and the language', async () => {
    await create();
    listRequest(1).flush([]);
    await settle();
    await choose('Frühstück & Parken.md', '# Frühstück\n\nVon 7 bis 10 Uhr.');
    expect(el().textContent).toContain('fruehstueck-parken');
    expect(fixture.componentInstance.form.controls.title.value).toBe('Frühstück');

    fixture.componentInstance.form.controls.language.setValue('de');
    fixture.componentInstance.upload();
    const req = backend.expectOne(`${base}/Import`);
    expect(req.request.body).toEqual({
      propertyId: 1, documentKey: 'fruehstueck-parken', title: 'Frühstück', language: 'de', content: '# Frühstück\n\nVon 7 bis 10 Uhr.'
    });
    req.flush({ status: 'Imported', message: 'The document was imported.', documentId: 'x' });
    listRequest(1).flush([doc({ documentKey: 'fruehstueck-parken', title: 'Frühstück' })]);
    await settle();
    expect(notify.success).toHaveBeenCalledWith('The document was imported.');
    expect(fixture.componentInstance.file()).toBeNull();
  });

  it('says "Replace" when the file name gives the key of a stored document', async () => {
    await create();
    listRequest(1).flush([doc()]);
    await settle();
    await choose('house-rules.md', '# House Rules\n\nNew text.');
    expect(fixture.componentInstance.replaces()?.documentId).toBe('d1');
    expect(text()).toContain('This replaces the existing document');
    expect(el().querySelector<HTMLButtonElement>('form button[type=submit]')!.textContent).toContain('Replace');
  });

  it('refuses a file that is not .md, too large, too long, empty or without a usable name, without calling the API', async () => {
    await create();
    listRequest(1).flush([]);
    await settle();

    await choose('rules.txt', 'text');
    expect(fixture.componentInstance.fileError()).toContain('.md');
    await choose('###.md', 'text');
    expect(fixture.componentInstance.fileError()).toContain('file name');
    await choose('empty.md', '   ');
    expect(fixture.componentInstance.fileError()).toContain('empty');
    await choose('long.md', 'x'.repeat(MAX_CONTENT_CHARS + 1));
    expect(fixture.componentInstance.fileError()).toContain('longer than');
    expect(fixture.componentInstance.checkFile(new File(['x'], 'big.md'))).toBeNull();
    const big = new File(['x'], 'big.md');
    Object.defineProperty(big, 'size', { value: MAX_FILE_BYTES + 1 });
    expect(fixture.componentInstance.checkFile(big)).toContain('larger than');

    expect(fixture.componentInstance.file()).toBeNull();
    fixture.componentInstance.upload();
    backend.expectNone(`${base}/Import`);
  });

  it('shows the API reason when an upload is refused', async () => {
    await create();
    listRequest(1).flush([]);
    await settle();
    await choose('rules.md', '# Rules\n\nText.');
    fixture.componentInstance.upload();
    backend.expectOne(`${base}/Import`).flush({ status: 'EmbeddingsNotConfigured', message: 'Embeddings are not configured: AI:EmbeddingDeploymentName is not set.' },
      { status: 503, statusText: 'Service Unavailable' });
    await settle();
    expect(notify.error).toHaveBeenCalledWith('Embeddings are not configured: AI:EmbeddingDeploymentName is not set.');
    expect(fixture.componentInstance.uploading()).toBeFalse();
    expect(fixture.componentInstance.file()).not.toBeNull();
  });

  it('downloads a document as a file with the name the API gives', async () => {
    await create();
    listRequest(1).flush([doc()]);
    await settle();
    let saved = '';
    spyOn(HTMLAnchorElement.prototype, 'click').and.callFake(function (this: HTMLAnchorElement) { saved = this.download; });

    el().querySelector<HTMLButtonElement>('button.download')!.click();
    backend.expectOne(`${base}/d1/Download`).flush({ fileName: 'house-rules.md', content: '# House Rules', rebuilt: false });
    await settle();

    expect(saved).toBe('house-rules.md');
    expect(notify.success).not.toHaveBeenCalled();
  });

  it('shows the API reason when a download is refused', async () => {
    await create();
    listRequest(1).flush([doc()]);
    await settle();
    fixture.componentInstance.download(doc());
    backend.expectOne(`${base}/d1/Download`).flush({ message: 'You do not have access to this property.' }, { status: 403, statusText: 'Forbidden' });
    expect(notify.error).toHaveBeenCalledWith('You do not have access to this property.');
    expect(fixture.componentInstance.downloadingId()).toBeNull();
  });

  it('asks before deleting and does nothing when cancelled', async () => {
    await create();
    listRequest(1).flush([doc()]);
    await settle();
    notify.confirm.and.returnValue(of(false));
    fixture.componentInstance.remove(doc());
    expect(notify.confirm).toHaveBeenCalled();
    backend.expectNone(`${base}/d1`);
  });

  it('deletes after the confirmation and reloads the list', async () => {
    await create();
    listRequest(1).flush([doc()]);
    await settle();
    notify.confirm.and.returnValue(of(true));
    fixture.componentInstance.remove(doc());
    const del = backend.expectOne(`${base}/d1`);
    expect(del.request.method).toBe('DELETE');
    del.flush({ message: 'The document was deleted.' });
    listRequest(1).flush([]);
    await settle();
    expect(notify.success).toHaveBeenCalledWith('The document was deleted.');
    expect(text()).toContain('No documents yet');
  });

  it('shows the API reason when a delete is refused and keeps the list', async () => {
    await create();
    listRequest(1).flush([doc()]);
    await settle();
    notify.confirm.and.returnValue(of(true));
    fixture.componentInstance.remove(doc());
    backend.expectOne(`${base}/d1`).flush({ message: 'You do not have access to this property.' }, { status: 403, statusText: 'Forbidden' });
    await settle();
    expect(notify.error).toHaveBeenCalledWith('You do not have access to this property.');
    expect(text()).toContain('House Rules');
  });
});
