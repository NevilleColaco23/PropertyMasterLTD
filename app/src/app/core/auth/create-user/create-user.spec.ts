import { provideZonelessChangeDetection } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { HttpErrorResponse, HttpResponse } from '@angular/common/http';
import { Observable, of, throwError } from 'rxjs';

import { CreateUserComponent as CreateUser } from './create-user';
import { AuthService, SignUpResponse } from '../services/auth.service';

describe('CreateUser', () => {
  let component: CreateUser;
  let fixture: ComponentFixture<CreateUser>;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [CreateUser],
      providers: [provideZonelessChangeDetection()]
    })
    .compileComponents();

    fixture = TestBed.createComponent(CreateUser);
    component = fixture.componentInstance;
    fixture.detectChanges();
  });

  it('should create', () => {
    expect(component).toBeTruthy();
  });

  it('marks the second password box when the passwords differ', () => {
    component.form.patchValue({ password: 'password1', confirmPassword: 'password2' });
    component.form.markAllAsTouched();

    expect(component.confirmMatcher.isErrorState(component.f.confirmPassword, null)).toBeTrue();
    component.form.patchValue({ confirmPassword: 'password1' });
    expect(component.confirmMatcher.isErrorState(component.f.confirmPassword, null)).toBeFalse();
  });

  /** Fills in the form, signs up with the given API answer and returns the element the page then shows. */
  const signUp = async (answer: Observable<HttpResponse<SignUpResponse>>, selector: string) => {
    spyOn(TestBed.inject(AuthService), 'signUp').and.returnValue(answer);
    component.form.setValue({
      username: 'newuser', email: 'new@example.test', password: 'password1', confirmPassword: 'password1',
      phone: '+1 555 123 4567', propertyCode: 'ABC123'
    });
    component.submit();
    await fixture.whenStable();
    return (fixture.nativeElement as HTMLElement).querySelector(selector)?.textContent ?? '';
  };
  const accepted = (linkedProperties: string[], unknownPropertyCodes: string[]) =>
    of(new HttpResponse({ body: { email: 'new@example.test', linkedProperties, unknownPropertyCodes } }));

  it('shows what happens next, with the recognised and unknown property codes', async () => {
    const page = await signUp(accepted(['Sea View'], ['XYZ']), '.state');

    expect(page).toContain('new@example.test');
    expect(page).toContain('Waiting for approval: Sea View');
    expect(page).toContain('not found: XYZ');
    expect(page).not.toContain('No property code');
    expect(component.form.value.password).toBeNull();
  });

  it('says so when no property code was entered', async () => {
    expect(await signUp(accepted([], []), '.state')).toContain('No property code entered');
  });

  it('shows why the API refused, and keeps what was typed', async () => {
    const refused = throwError(() => new HttpErrorResponse({ status: 403, error: 'New sign-ups are switched off right now.' }));

    expect(await signUp(refused, '[role=alert]')).toContain('switched off');
    expect(component.done).toBeNull();
    expect(component.form.value.username).toBe('newuser');
  });
});
