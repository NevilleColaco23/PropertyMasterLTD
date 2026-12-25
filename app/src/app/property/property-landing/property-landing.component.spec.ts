import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { APP_CONFIG } from '../../configuration/app.config.token';

import { PropertyLandingComponent } from './property-landing.component';

describe('PropertyLandingComponent', () => {
  let component: PropertyLandingComponent;
  let fixture: ComponentFixture<PropertyLandingComponent>;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [PropertyLandingComponent],
      providers: [
        provideRouter([]),
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: APP_CONFIG, useValue: { apiUrl: '' } }
      ]
    })
    .compileComponents();

    fixture = TestBed.createComponent(PropertyLandingComponent);
    component = fixture.componentInstance;
    fixture.detectChanges();
  });

  describe('reminder about two-step login', () => {
    const reminder = () => (fixture.nativeElement as HTMLElement).querySelector('.two-factor-reminder');
    const answer = (isSystemAdmin: boolean, status?: object) => {
      const http = TestBed.inject(HttpTestingController);
      http.match(r => r.url.endsWith('/UserAccounts/me')).forEach(r => r.flush({ isSystemAdmin }));
      const asked = http.match(r => r.url.endsWith('/account/two-factor'));
      if (status) asked.forEach(r => r.flush(status));
      fixture.detectChanges();
      return asked.length;
    };
    afterEach(() => Object.keys(sessionStorage).filter(k => k.startsWith('two_factor_reminder')).forEach(k => sessionStorage.removeItem(k)));

    it('is shown to a system admin without it, and can be closed', () => {
      answer(true, { enabled: false, available: true, recoveryCodesLeft: 0 });
      expect(reminder()).not.toBeNull();
      component.closeTwoFactorReminder();
      fixture.detectChanges();
      expect(reminder()).toBeNull();
    });

    it('is not shown when it is on or not available', () => {
      answer(true, { enabled: true, available: true, recoveryCodesLeft: 9 });
      expect(reminder()).toBeNull();
    });

    it('is not shown when it can not be switched on', () => {
      answer(true, { enabled: false, available: false, recoveryCodesLeft: 0 });
      expect(reminder()).toBeNull();
    });

    it('is not shown to other users', () => {
      expect(answer(false)).toBe(0);
      expect(reminder()).toBeNull();
    });
  });

  it('should create', () => {
    expect(component).toBeTruthy();
  });
});
