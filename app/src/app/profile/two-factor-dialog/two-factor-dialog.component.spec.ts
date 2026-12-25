import { provideZonelessChangeDetection } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { MAT_DIALOG_DATA, MatDialogRef } from '@angular/material/dialog';

import { TwoFactorService } from '../../core/auth/services/two-factor.service';
import { qrPicture } from './qr-picture';
import { TwoFactorAction, TwoFactorDialogComponent } from './two-factor-dialog.component';

describe('TwoFactorDialog', () => {
  let fixture: ComponentFixture<TwoFactorDialogComponent>;
  let http: HttpTestingController;
  let dialogRef: { close: jasmine.Spy; disableClose: boolean };
  const codes = ['AAAAA-BBBBB', 'CCCCC-DDDDD'];

  const open = async (action: TwoFactorAction) => {
    dialogRef = { close: jasmine.createSpy('close'), disableClose: false };
    TestBed.configureTestingModule({
      imports: [TwoFactorDialogComponent],
      providers: [provideZonelessChangeDetection(), provideHttpClient(), provideHttpClientTesting(),
        { provide: MatDialogRef, useValue: dialogRef }, { provide: MAT_DIALOG_DATA, useValue: action }]
    });
    fixture = TestBed.createComponent(TwoFactorDialogComponent);
    http = TestBed.inject(HttpTestingController);
    await fixture.whenStable();
  };
  const page = () => fixture.nativeElement as HTMLElement;
  const send = (password: string, code: string) => {
    fixture.componentInstance.form.setValue({ password, code });
    fixture.componentInstance.next();
  };
  const request = (path: string) => http.expectOne(r => r.url.endsWith('/account/two-factor/' + path));

  it('switches it on: password, QR code, first code, then the recovery codes', async () => {
    await open('enable');
    send('secret', '');
    const setup = request('setup');
    expect(setup.request.body).toEqual({ password: 'secret' });
    setup.flush({ key: 'ABCDEFGH', uri: 'otpauth://totp/PropertyMaster:owner?secret=ABCDEFGH' });
    await fixture.whenStable();
    expect(page().querySelector('svg.qr path')?.getAttribute('d')).toContain('M4 4h1v1h-1z');
    expect(page().textContent).toContain('ABCD EFGH');
    expect(fixture.componentInstance.form.getRawValue().password).toBe('');

    send('', '123456');
    const enable = request('enable');
    expect(enable.request.body).toEqual({ code: '123456' });
    enable.flush({ recoveryCodes: codes });
    await fixture.whenStable();
    expect(page().textContent).toContain('AAAAA-BBBBB');
    expect(page().querySelector('svg.qr')).toBeNull();
    expect(fixture.componentInstance.setup).toBeNull();
    expect(dialogRef.disableClose).toBeTrue();
    expect(TestBed.inject(TwoFactorService).status()).toEqual({ enabled: true, available: true, recoveryCodesLeft: 2 });

    fixture.componentInstance.finish();
    expect(dialogRef.close).toHaveBeenCalledOnceWith('Two-step login is on.');
  });

  it('makes new recovery codes with the password and a code', async () => {
    await open('codes');
    send('secret', '123456');
    const req = request('recovery-codes');
    expect(req.request.body).toEqual({ password: 'secret', code: '123456' });
    req.flush({ recoveryCodes: codes });
    await fixture.whenStable();
    expect(page().textContent).toContain('CCCCC-DDDDD');
  });

  it('switches it off with the password and a code', async () => {
    await open('disable');
    send('secret', '123456');
    request('disable').flush({ message: 'Two-step login is off.' });
    expect(dialogRef.close).toHaveBeenCalledOnceWith('Two-step login is off.');
    expect(TestBed.inject(TwoFactorService).status()?.enabled).toBeFalse();
  });

  it('stays open and says why when the API refuses', async () => {
    await open('disable');
    send('secret', '000000');
    request('disable').flush({ message: 'That code is not right.' }, { status: 400, statusText: 'Bad Request' });
    await fixture.whenStable();
    expect(page().querySelector('[role=alert]')?.textContent).toContain('That code is not right.');
    expect(dialogRef.close).not.toHaveBeenCalled();
  });

  it('sends nothing without a password or a code', async () => {
    await open('disable');
    send('secret', '');
    send('', '123456');
    http.expectNone(() => true);
  });

  it('draws the QR code with an empty edge', () => {
    const qr = qrPicture('otpauth://totp/x?secret=ABC');
    expect((qr.size - 8 - 17) % 4).toBe(0);
    expect(qr.path).not.toMatch(/M[0-3] /);
  });
});
