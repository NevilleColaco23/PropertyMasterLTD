import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { provideHttpClient } from '@angular/common/http';
import { provideHttpClientTesting } from '@angular/common/http/testing';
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

  it('should create', () => {
    expect(component).toBeTruthy();
  });
});
