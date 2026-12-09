import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { provideHttpClient } from '@angular/common/http';
import { provideHttpClientTesting } from '@angular/common/http/testing';
import { Observable, of, throwError } from 'rxjs';
import { APP_CONFIG } from '../../configuration/app.config.token';
import { PropertyModel, UserPropertyAccessService } from '../services/user-property-access.service';
import { PropertySelectionComponent } from './property-selection.component';

describe('PropertySelectionComponent', () => {
  let component: PropertySelectionComponent;
  let fixture: ComponentFixture<PropertySelectionComponent>;
  let response: () => Observable<PropertyModel[] | null>;

  beforeEach(async () => {
    localStorage.removeItem('selectedPropertyIds');
    response = () => of([]);
    await TestBed.configureTestingModule({
      imports: [PropertySelectionComponent],
      providers: [
        provideRouter([]),
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: APP_CONFIG, useValue: { apiUrl: '' } },
        { provide: UserPropertyAccessService, useValue: { getDropdownOptions: () => response() } }
      ]
    })
    .compileComponents();
  });

  function create(): HTMLElement {
    fixture = TestBed.createComponent(PropertySelectionComponent);
    component = fixture.componentInstance;
    fixture.detectChanges();
    return fixture.nativeElement as HTMLElement;
  }

  it('should create', () => {
    create();
    expect(component).toBeTruthy();
  });

  it('says the properties could not be loaded when the request fails, not that the user has none', () => {
    response = () => throwError(() => new Error('500'));
    const page = create();

    expect(component.loadFailed).toBeTrue();
    expect(page.textContent).toContain("Couldn't load your properties");
    expect(page.textContent).not.toContain('No Properties Assigned');
  });

  it('treats the null the error handler returns as a failed load', () => {
    response = () => of(null);
    const page = create();

    expect(component.loadFailed).toBeTrue();
    expect(page.textContent).toContain("Couldn't load your properties");
  });

  it('says no properties are assigned only when the list really is empty', () => {
    response = () => of([]);
    const page = create();

    expect(component.loadFailed).toBeFalse();
    expect(page.textContent).toContain('No Properties Assigned');
  });

  it('loads the list again from "Try again"', () => {
    response = () => throwError(() => new Error('500'));
    create();

    response = () => of([{ id: 1, name: 'The Grand Meredian' } as PropertyModel]);
    component.loadProperties();
    fixture.detectChanges();

    expect(component.loadFailed).toBeFalse();
    expect(component.toppingList.length).toBe(1);
    expect((fixture.nativeElement as HTMLElement).textContent).toContain('The Grand Meredian');
  });
});
