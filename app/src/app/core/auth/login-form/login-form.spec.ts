import { provideZonelessChangeDetection } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { HttpErrorResponse, provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Router } from '@angular/router';
import { Subject } from 'rxjs';

import { AuthService } from '../services/auth.service';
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

  it('shows the reason the API gives for a locked account', async () => {
    expect(await refused(403, { message: 'Locked for 5 minutes' })).toContain('Locked for 5 minutes');
  });
});
