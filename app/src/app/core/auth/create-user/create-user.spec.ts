import { ComponentFixture, TestBed } from '@angular/core/testing';
import { HttpResponse } from '@angular/common/http';
import { Router } from '@angular/router';
import { of } from 'rxjs';

import { CreateUserComponent as CreateUser } from './create-user';
import { AuthService } from '../services/auth.service';

describe('CreateUser', () => {
  let component: CreateUser;
  let fixture: ComponentFixture<CreateUser>;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [CreateUser]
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

  it('says that access to a recognised property is waiting for approval', () => {
    spyOn(TestBed.inject(AuthService), 'signUp').and.returnValue(of(new HttpResponse({
      body: { email: 'new@example.test', linkedProperties: ['Sea View'], unknownPropertyCodes: [] }
    })));
    spyOn(TestBed.inject(Router), 'navigateByUrl').and.resolveTo(true);
    const alertSpy = spyOn(window, 'alert');
    component.form.setValue({
      username: 'newuser', email: 'new@example.test', password: 'password1', confirmPassword: 'password1',
      phone: '+1 555 123 4567', propertyCode: 'ABC123'
    });

    component.submit();

    const message = alertSpy.calls.mostRecent().args[0] as string;
    expect(message).toContain('Sea View');
    expect(message).toContain('waiting for approval');
  });
});
