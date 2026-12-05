import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { provideHttpClient } from '@angular/common/http';
import { provideHttpClientTesting } from '@angular/common/http/testing';
import { APP_CONFIG } from '../../configuration/app.config.token';
import { PropertySelectionComponent } from './property-selection.component';

describe('PropertySelectionComponent', () => {
  let component: PropertySelectionComponent;
  let fixture: ComponentFixture<PropertySelectionComponent>;
  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [PropertySelectionComponent],
      providers: [
        provideRouter([]),
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: APP_CONFIG, useValue: { apiUrl: '' } }
      ]
    })
    .compileComponents();

    fixture = TestBed.createComponent(PropertySelectionComponent);
    component = fixture.componentInstance;
    fixture.detectChanges();
  });

  it('should create', () => {
    expect(component).toBeTruthy();
  });
});
