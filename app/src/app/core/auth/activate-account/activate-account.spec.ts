import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { provideHttpClient } from '@angular/common/http';
import { provideHttpClientTesting } from '@angular/common/http/testing';
import { APP_CONFIG } from '../../../configuration/app.config.token';

import { ActivateAccountComponent as ActivateAccount } from './activate-account.component';

describe('ActivateAccount', () => {
  let component: ActivateAccount;
  let fixture: ComponentFixture<ActivateAccount>;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [ActivateAccount],
      providers: [
        provideRouter([]),
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: APP_CONFIG, useValue: { apiUrl: '' } }
      ]
    })
    .compileComponents();

    fixture = TestBed.createComponent(ActivateAccount);
    component = fixture.componentInstance;
    fixture.detectChanges();
  });

  it('should create', () => {
    expect(component).toBeTruthy();
  });
});
