import { provideZonelessChangeDetection } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { MatDialogRef } from '@angular/material/dialog';

import { ChangePasswordDialogComponent } from './change-password-dialog.component';

describe('ChangePasswordDialog', () => {
  let fixture: ComponentFixture<ChangePasswordDialogComponent>;
  let http: HttpTestingController;
  const dialogRef = { close: jasmine.createSpy('close') };

  beforeEach(async () => {
    dialogRef.close.calls.reset();
    TestBed.configureTestingModule({
      imports: [ChangePasswordDialogComponent],
      providers: [provideZonelessChangeDetection(), provideHttpClient(), provideHttpClientTesting(),
        { provide: MatDialogRef, useValue: dialogRef }]
    });
    fixture = TestBed.createComponent(ChangePasswordDialogComponent);
    http = TestBed.inject(HttpTestingController);
    await fixture.whenStable();
  });

  const text = () => (fixture.nativeElement as HTMLElement).textContent ?? '';
  const fill = (current: string, password: string, confirm = password) => fixture.componentInstance.form.setValue({ current, password, confirm });

  it('says before saving that every session and API token ends', () => {
    expect(text()).toContain('signed out here and on all your devices');
    expect(text()).toContain('API tokens stop working');
  });

  it('sends both passwords and closes with the answer', () => {
    fill('old-passw0rd', 'new-passw0rd');
    fixture.componentInstance.save();

    const req = http.expectOne(r => r.url.endsWith('/account/ChangePassword'));
    expect(req.request.body).toEqual({ currentPassword: 'old-passw0rd', newPassword: 'new-passw0rd' });
    expect(req.request.withCredentials).toBeTrue();
    req.flush({ message: 'Your password is changed.' });
    expect(dialogRef.close).toHaveBeenCalledOnceWith('Your password is changed.');
  });

  it('stays open and says why when the API refuses', async () => {
    fill('wrong', 'new-passw0rd');
    fixture.componentInstance.save();
    http.expectOne(r => r.url.endsWith('/account/ChangePassword'))
      .flush({ message: 'Your current password is not correct.' }, { status: 400, statusText: 'Bad Request' });
    await fixture.whenStable();

    expect(text()).toContain('Your current password is not correct.');
    expect(fixture.componentInstance.busy).toBeFalse();
    expect(dialogRef.close).not.toHaveBeenCalled();
  });

  it('sends nothing while the new password is not usable', () => {
    for (const [current, password, confirm] of [['', 'new-passw0rd', 'new-passw0rd'], ['old', 'sh0rt', 'sh0rt'],
      ['old', 'no-numbers', 'no-numbers'], ['old', 'new-passw0rd', 'other-passw0rd']]) {
      fill(current, password, confirm);
      fixture.componentInstance.save();
    }
    http.expectNone(r => r.url.endsWith('/account/ChangePassword'));
  });
});
