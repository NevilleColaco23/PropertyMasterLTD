import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { provideHttpClient } from '@angular/common/http';
import { provideHttpClientTesting } from '@angular/common/http/testing';
import { APP_CONFIG } from '../../../../configuration/app.config.token';

import { MenuAccessMap } from './menu-access-map';

describe('MenuAccessMap', () => {
  let component: MenuAccessMap;
  let fixture: ComponentFixture<MenuAccessMap>;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [MenuAccessMap],
      providers: [
        provideRouter([]),
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: APP_CONFIG, useValue: { apiUrl: '' } }
      ]
    })
    .compileComponents();

    fixture = TestBed.createComponent(MenuAccessMap);
    component = fixture.componentInstance;
    fixture.detectChanges();
  });

  it('should create', () => {
    expect(component).toBeTruthy();
  });
});
