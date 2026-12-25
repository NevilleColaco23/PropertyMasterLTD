import { provideZonelessChangeDetection } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { HttpErrorResponse, provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Router } from '@angular/router';
import { Subject } from 'rxjs';

import { AuthService } from '../services/auth.service';
import { setAccessToken } from '../token-store';
import { LoginFormComponent as LoginForm } from './login-form';

describe('LoginForm', () => {
  let component: LoginForm;
  let fixture: ComponentFixture<LoginForm>;
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      imports: [LoginForm],
      providers: [provideZonelessChangeDetection(), provideHttpClient(), provideHttpClientTesting()]
    });
    fixture = TestBed.createComponent(LoginForm);
    component = fixture.componentInstance;
    http = TestBed.inject(HttpTestingController);
    fixture.detectChanges();
    http.expectOne(r => r.url.endsWith('/version')).flush({ version: '1' });
  });

  /** Tries to log in, lets the API refuse it, and returns the message on the page. */
  const refused = async (status: number, body: object) => {
    component.loginForm.setValue({ email: 'user@example.com', password: 'wrong' });
    const answer = new Subject<never>();
    spyOn(TestBed.inject(AuthService), 'authenticate').and.returnValue(answer);
    component.onSubmit();
    await fixture.whenStable();
    answer.error(new HttpErrorResponse({ status, error: body }));
    await fixture.whenStable();
    return (fixture.nativeElement as HTMLElement).querySelector('[role=alert]')?.textContent ?? '';
  };

  it('should create', () => {
    expect(component).toBeTruthy();
  });

  it('says when the email or password is wrong', async () => {
    expect(await refused(401, {})).toContain('Wrong email or password');
  });

  it('opens the forgot password page with the typed address', () => {
    const navigate = spyOn(TestBed.inject(Router), 'navigate');
    component.loginForm.setValue({ email: 'user@example.com', password: '' });
    const button = Array.from((fixture.nativeElement as HTMLElement).querySelectorAll('button'))
      .find(b => b.textContent?.includes('Forgot password?'));
    button!.click();
    expect(navigate).toHaveBeenCalledOnceWith(['/forgot-password'], { state: { email: 'user@example.com' } });
  });

  describe('with two-step login on', () => {
    const element = () => fixture.nativeElement as HTMLElement;
    const codeRequest = () => http.expectOne(r => r.url.endsWith('/account/login/two-factor'));
    let navigate: jasmine.Spy;

    // The token is shared by all specs
    afterEach(() => setAccessToken(null));

    beforeEach(async () => {
      setAccessToken(null);
      navigate = spyOn(TestBed.inject(Router), 'navigate').and.resolveTo(true);
      component.loginForm.setValue({ email: 'user@example.com', password: 'right' });
      component.onSubmit();
      let login = http.match(r => r.url.endsWith('/account/login'));
      for (let i = 0; i < 100 && !login.length; i++) {
        await new Promise(r => setTimeout(r, 5));
        login = http.match(r => r.url.endsWith('/account/login'));
      }
      login[0].flush({ twoFactorRequired: true, ticket: 'the-ticket' });
      await new Promise(r => setTimeout(r, 20));
      await fixture.whenStable();
    });

    const sendCode = async (code: string) => {
      component.codeForm.setValue({ code });
      component.submitCode();
      await new Promise(r => setTimeout(r, 30));
      return codeRequest();
    };
    const settle = async () => {
      await new Promise(r => setTimeout(r, 20));
      await fixture.whenStable();
    };

    it('asks for the code, and nobody is signed in yet', () => {
      expect(element().textContent).toContain('6-digit code');
      expect(element().querySelector('input[type=password]')).toBeNull();
      expect(TestBed.inject(AuthService).isSignedIn()).toBeFalse();
      expect(navigate).not.toHaveBeenCalled();
    });

    it('signs in with the ticket and the code', async () => {
      const req = await sendCode(' 123456 ');
      expect(req.request.body).toEqual({ ticket: 'the-ticket', code: '123456' });
      req.flush({ accessToken: 'a.b.c', tokenType: 'Bearer', expiresIn: 900, username: 'user', email: 'user@example.com' });
      await settle();
      expect(TestBed.inject(AuthService).isSignedIn()).toBeTrue();
      expect(navigate).toHaveBeenCalledWith(['/propertySelector'], { queryParams: { auto: 1 } });
    });

    it('stays on the code step after a wrong code', async () => {
      (await sendCode('000000')).flush({ message: 'That code is not right.' }, { status: 400, statusText: 'Bad Request' });
      await settle();
      expect(element().querySelector('[role=alert]')?.textContent).toContain('That code is not right.');
      expect(component.ticket).toBe('the-ticket');
    });

    it('goes back to the password when it took too long or the account is locked', async () => {
      (await sendCode('123456')).flush({ message: 'Please log in again.', startAgain: true }, { status: 400, statusText: 'Bad Request' });
      await settle();
      expect(component.ticket).toBeNull();
      expect(element().querySelector('[role=alert]')?.textContent).toContain('Please log in again.');
      expect(element().querySelector('input[type=password]')).not.toBeNull();
    });

    it('offers a recovery code', async () => {
      component.switchCodeKind();
      fixture.componentRef.changeDetectorRef.markForCheck();
      await fixture.whenStable();
      expect(element().textContent).toContain('recovery codes you saved');
    });
  });

  it('shows the reason the API gives for a locked account', async () => {
    expect(await refused(403, { message: 'Locked for 5 minutes' })).toContain('Locked for 5 minutes');
  });
});
