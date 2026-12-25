import { provideZonelessChangeDetection } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { of } from 'rxjs';

import { NotificationService } from '../../../services/notification.service';
import { UserAccountsComponent } from './user-accounts.component';
import { UserAccount } from './user-accounts.service';

describe('UserAccountsComponent unlock', () => {
  let fixture: ComponentFixture<UserAccountsComponent>;
  let http: HttpTestingController;

  const user = (isLockedOut: boolean, isActive = true) => ({
    id: 7, userName: 'owner', email: 'owner@example.test', emailConfirmed: true, isActive, isLockedOut,
    lockedUntil: isLockedOut ? '2030-01-01T10:00:00Z' : null, properties: []
  } as unknown as UserAccount);

  const open = async (u: UserAccount) => {
    fixture.detectChanges();
    http.expectOne(r => r.url.endsWith('/UserAccounts/me')).flush({ isSystemAdmin: true });
    http.expectOne(r => r.url.endsWith('/UserAccounts')).flush({ users: [u], properties: [] });
    fixture.componentInstance.select(u);
    await fixture.whenStable();
  };
  const unlockButton = () => Array.from((fixture.nativeElement as HTMLElement).querySelectorAll('button'))
    .find(b => b.textContent?.includes('Unlock login'));

  beforeEach(() => {
    TestBed.configureTestingModule({
      imports: [UserAccountsComponent],
      providers: [provideZonelessChangeDetection(), provideHttpClient(), provideHttpClientTesting()]
    });
    fixture = TestBed.createComponent(UserAccountsComponent);
    http = TestBed.inject(HttpTestingController);
  });

  it('unlocks a locked user after asking, and reloads the list', async () => {
    spyOn(TestBed.inject(NotificationService), 'confirm').and.returnValue(of(true));
    await open(user(true));

    unlockButton()!.click();
    const req = http.expectOne(r => r.url.endsWith('/UserAccounts/7/activate'));
    expect(req.request.method).toBe('POST');
    req.flush({ message: 'owner can sign in again.' });

    http.expectOne(r => r.url.endsWith('/UserAccounts')).flush({ users: [user(false)], properties: [] });
    await fixture.whenStable();
    expect(unlockButton()).toBeUndefined();
  });

  it('does nothing when the question is cancelled', async () => {
    spyOn(TestBed.inject(NotificationService), 'confirm').and.returnValue(of(false));
    await open(user(true));

    unlockButton()!.click();
    http.expectNone(r => r.url.endsWith('/activate'));
  });

  it('switches off two-step login for someone else after asking, and only when it is on', async () => {
    spyOn(TestBed.inject(NotificationService), 'confirm').and.returnValue(of(true));
    const button = () => Array.from((fixture.nativeElement as HTMLElement).querySelectorAll('button'))
      .find(b => b.textContent?.includes('Switch off two-step login'));
    await open({ ...user(false), twoFactorEnabled: true });

    button()!.click();
    const req = http.expectOne(r => r.url.endsWith('/UserAccounts/7/two-factor'));
    expect(req.request.method).toBe('DELETE');
    req.flush({ message: 'off' });
    http.expectOne(r => r.url.endsWith('/UserAccounts')).flush({ users: [user(false)], properties: [] });
    await fixture.whenStable();
    expect(button()).toBeUndefined();
  });

  it('is not offered for a deactivated user', async () => {
    await open(user(false, false));
    expect(unlockButton()).toBeUndefined();
  });
});
