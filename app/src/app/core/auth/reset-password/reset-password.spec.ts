import { provideZonelessChangeDetection } from '@angular/core';
import { Location } from '@angular/common';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ActivatedRoute, convertToParamMap } from '@angular/router';

import { ResetPasswordComponent } from './reset-password';

describe('ResetPassword', () => {
  let fixture: ComponentFixture<ResetPasswordComponent>;
  let http: HttpTestingController;
  let replaceState: jasmine.Spy;

  const open = async (query: Record<string, string>) => {
    TestBed.configureTestingModule({
      imports: [ResetPasswordComponent],
      providers: [provideZonelessChangeDetection(), provideHttpClient(), provideHttpClientTesting(),
        { provide: ActivatedRoute, useValue: { snapshot: { queryParamMap: convertToParamMap(query) } } }]
    });
    replaceState = spyOn(TestBed.inject(Location), 'replaceState');
    fixture = TestBed.createComponent(ResetPasswordComponent);
    http = TestBed.inject(HttpTestingController);
    await fixture.whenStable();
  };
  const text = () => (fixture.nativeElement as HTMLElement).textContent ?? '';
  const choose = (password: string, confirm = password) => fixture.componentInstance.passwordForm.setValue({ password, confirm });

  it('sends a link to the typed address and says to check the inbox', async () => {
    await open({});
    fixture.componentInstance.emailForm.setValue({ email: 'user@example.com' });
    fixture.componentInstance.sendLink();

    const req = http.expectOne(r => r.url.endsWith('/account/ForgotPassword'));
    expect(req.request.body).toEqual({ email: 'user@example.com' });
    req.flush({ message: 'If that address has an account...' });
    await fixture.whenStable();
    expect(text()).toContain('Check your inbox');
    expect(text()).toContain('If that address has an account');
  });

  it('saves the new password with the user and token of the link', async () => {
    await open({ userId: '7', token: 'abc' });
    choose('new-passw0rd');
    fixture.componentInstance.savePassword();

    const req = http.expectOne(r => r.url.endsWith('/account/ResetPassword'));
    expect(req.request.body).toEqual({ userId: 7, token: 'abc', newPassword: 'new-passw0rd' });
    req.flush({ message: 'Your password is changed.' });
    await fixture.whenStable();
    expect(text()).toContain('Password changed');
    expect(fixture.componentInstance.passwordForm.value.password).toBe('');
  });

  it('takes the token out of the address bar, and still uses it', async () => {
    await open({ userId: '7', token: 'abc' });
    expect(replaceState).toHaveBeenCalledOnceWith('/reset-password');
    expect(fixture.componentInstance.step).toBe('choose');
  });

  it('shows why a link is refused, and offers a new one', async () => {
    await open({ userId: '7', token: 'old' });
    choose('new-passw0rd');
    fixture.componentInstance.savePassword();
    http.expectOne(r => r.url.endsWith('/account/ResetPassword'))
      .flush({ message: 'This link is not valid any more.' }, { status: 400, statusText: 'Bad Request' });
    await fixture.whenStable();
    expect(text()).toContain('This link is not valid any more.');

    fixture.componentInstance.askAgain();
    expect(fixture.componentInstance.step).toBe('ask');
    expect(fixture.componentInstance.error).toBe('');
  });

  it('does not accept a short password, one without a number, or two different ones', async () => {
    await open({ userId: '7', token: 'abc' });
    for (const [password, confirm] of [['a1', 'a1'], ['no-numbers-here', 'no-numbers-here'], ['new-passw0rd', 'other-passw0rd']]) {
      choose(password, confirm);
      expect(fixture.componentInstance.passwordForm.invalid).withContext(password).toBeTrue();
    }
    fixture.componentInstance.savePassword();
    http.expectNone(r => r.url.endsWith('/account/ResetPassword'));
  });
});
