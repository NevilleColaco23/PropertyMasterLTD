import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { provideHttpClient } from '@angular/common/http';
import { provideHttpClientTesting } from '@angular/common/http/testing';
import { APP_CONFIG } from '../../../configuration/app.config.token';

import { SystemMessagesSnackbarComponent } from './system-messages-snackbar.component';

describe('SystemMessagesSnackbarComponent', () => {
  let component: SystemMessagesSnackbarComponent;
  let fixture: ComponentFixture<SystemMessagesSnackbarComponent>;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [SystemMessagesSnackbarComponent],
      providers: [
        provideRouter([]),
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: APP_CONFIG, useValue: { apiUrl: '' } }
      ]
    })
    .compileComponents();

    fixture = TestBed.createComponent(SystemMessagesSnackbarComponent);
    component = fixture.componentInstance;
    fixture.detectChanges();
  });

  it('should create', () => {
    expect(component).toBeTruthy();
  });
});
