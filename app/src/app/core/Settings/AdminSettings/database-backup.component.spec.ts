import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideZonelessChangeDetection } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { NotificationService } from '../../../services/notification.service';
import { DatabaseBackupComponent } from './database-backup.component';
import { GoogleDriveService } from './google-drive.service';

describe('DatabaseBackupComponent', () => {
  let fixture: ComponentFixture<DatabaseBackupComponent>;
  let http: HttpTestingController;
  let drive: jasmine.SpyObj<GoogleDriveService>;
  let clicked: string[];

  const page = () => fixture.nativeElement as HTMLElement;
  const isBackup = (r: { url: string }) => r.url.endsWith('/AdminSettings/Backup');
  const password = () => page().querySelector<HTMLInputElement>('input[type=password]')!;
  /** Lets promises run (reading a Blob takes a moment) and the page update. */
  const settle = async () => { await new Promise(r => setTimeout(r, 50)); await fixture.whenStable(); };

  const open = async (configured: boolean, googleClientId: string) => {
    fixture = TestBed.createComponent(DatabaseBackupComponent);
    fixture.detectChanges();
    http.expectOne(isBackup).flush({ configured, googleClientId });
    await settle();
  };
  const submit = async (value = 'secret') => {
    password().value = value;
    page().querySelector<HTMLButtonElement>('button[type=submit]')!.click();
    await settle();
  };

  beforeEach(() => {
    drive = jasmine.createSpyObj('GoogleDriveService', ['load', 'requestAccess', 'upload']);
    drive.load.and.resolveTo();
    drive.requestAccess.and.resolveTo('google-token');
    TestBed.configureTestingModule({
      imports: [DatabaseBackupComponent],
      providers: [
        provideZonelessChangeDetection(), provideHttpClient(), provideHttpClientTesting(),
        { provide: GoogleDriveService, useValue: drive },
        { provide: NotificationService, useValue: jasmine.createSpyObj('NotificationService', ['success', 'error']) }
      ]
    });
    http = TestBed.inject(HttpTestingController);
    clicked = [];
    spyOn(HTMLAnchorElement.prototype, 'click').and.callFake(function (this: HTMLAnchorElement) { clicked.push(this.download); });
  });

  afterEach(() => http.verify());

  it('offers no button until the backup key is set up', async () => {
    await open(false, '');
    expect(page().querySelector('form')).toBeNull();
    expect(page().textContent).toContain('not set up yet');
    // Help explains the setup, so it is there before the setup is done
    expect(page().querySelector('app-help-button button')).not.toBeNull();
  });

  it('downloads the encrypted file and clears the password', async () => {
    await open(true, '');
    await submit();
    const request = http.expectOne(isBackup);
    expect(request.request.body).toEqual({ password: 'secret' });
    request.flush(new Blob(['encrypted']));
    await settle();

    expect(clicked.length).toBe(1);
    expect(clicked[0]).toMatch(/^PropertyMaster-\d{8}-\d{6}\.pmbackup$/);
    expect(password().value).toBe('');
    expect(drive.requestAccess).not.toHaveBeenCalled();
  });

  it('shows the reason when the API refuses the password', async () => {
    await open(true, '');
    await submit('wrong');
    http.expectOne(isBackup).flush(new Blob([JSON.stringify({ message: 'The password was not accepted.' })]), { status: 403, statusText: 'Forbidden' });
    await settle();
    expect(page().querySelector('[role=alert]')?.textContent).toContain('The password was not accepted.');
    expect(clicked).toEqual([]);
  });

  it('keeps Google Drive off while it has no client id', async () => {
    await open(true, '');
    expect(page().querySelectorAll<HTMLInputElement>('input[type=radio]')[1].disabled).toBeTrue();
  });

  it('uploads to Google Drive, and makes no backup when access is refused', async () => {
    await open(true, 'client-id');
    fixture.componentInstance.choose('drive');
    drive.requestAccess.and.rejectWith(new Error('Google Drive access was not allowed.'));
    await submit();
    http.expectNone(isBackup);
    expect(page().textContent).toContain('Google Drive access was not allowed.');

    drive.requestAccess.and.resolveTo('google-token');
    drive.upload.and.resolveTo({ link: 'https://drive.google.com/x', account: 'admin@example.test' });
    await submit();
    http.expectOne(isBackup).flush(new Blob(['encrypted']));
    await settle();
    expect(drive.upload.calls.mostRecent().args[0]).toBe('google-token');
    expect(page().textContent).toContain('admin@example.test');
    expect(clicked).toEqual([]);
  });

  it('offers the finished backup as a download when the upload fails', async () => {
    await open(true, 'client-id');
    fixture.componentInstance.choose('drive');
    drive.upload.and.rejectWith(new Error('Google Drive could not be reached.'));
    await submit();
    http.expectOne(isBackup).flush(new Blob(['encrypted']));
    await settle();
    Array.from(page().querySelectorAll('button')).find(b => b.textContent?.includes('Download the backup instead'))!.click();
    expect(clicked.length).toBe(1);
  });
});

describe('GoogleDriveService', () => {
  const json = (body: unknown, headers = {}) => new Response(JSON.stringify(body), { status: 200, headers });

  it('makes the folder once, uploads into it and checks the size', async () => {
    const file = new Blob(['encrypted']);
    const calls = spyOn(window, 'fetch').and.returnValues(
      Promise.resolve(json({ files: [] })),
      Promise.resolve(json({ id: 'folder' })),
      Promise.resolve(json({}, { Location: 'https://www.googleapis.com/session' })),
      Promise.resolve(json({ id: 'file', size: String(file.size), webViewLink: 'https://drive.google.com/x' })),
      Promise.resolve(json({ user: { emailAddress: 'admin@example.test' } })));

    const result = await new GoogleDriveService().upload('token', file, 'a.pmbackup');

    expect(result).toEqual({ link: 'https://drive.google.com/x', account: 'admin@example.test' });
    expect(JSON.parse(calls.calls.argsFor(2)[1]!.body as string)).toEqual({ name: 'a.pmbackup', parents: ['folder'] });
    expect(calls.calls.argsFor(3)[0]).toBe('https://www.googleapis.com/session');
  });

  it('fails when Google stored only part of the file', async () => {
    spyOn(window, 'fetch').and.returnValues(
      Promise.resolve(json({ files: [{ id: 'folder' }] })),
      Promise.resolve(json({}, { Location: 'https://www.googleapis.com/session' })),
      Promise.resolve(json({ id: 'file', size: '1' })));
    await expectAsync(new GoogleDriveService().upload('token', new Blob(['encrypted']), 'a')).toBeRejectedWithError(/whole file/);
  });
});
