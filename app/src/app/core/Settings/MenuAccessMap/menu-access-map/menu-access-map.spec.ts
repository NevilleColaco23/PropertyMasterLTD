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

  it('lists every permission with a status that follows its dates', () => {
    const day = (n: number) => new Date(Date.now() + n * 86400000);
    const status = (from?: Date, to?: Date, isActive = true) =>
      component.getStatusText({ id: 1, label: 'Bookings', permissionId: 5, isActive, from, to } as any);

    expect(status(day(-1), day(1))).toBe('Active');
    expect(status(day(-9), day(-1))).toBe('Expired');
    expect(status(day(1), day(9))).toBe('Not started yet');
    expect(status()).toBe('Active');
    expect(status(new Date('0001-01-01T00:00:00Z'), new Date('0001-01-01T00:00:00Z'))).toBe('Active');
    expect(status(day(-1), day(1), false)).toBe('Inactive');
  });

  it('keeps expired permissions in the list, so they can be extended', () => {
    component.allMenus = [{ id: 10, label: 'Bookings' } as any];
    component.userPermissions = [{ id: 5, userId: 1, menuId: 10, accessLevel: 'read', isActive: true, from: new Date(2020, 0, 1), to: new Date(2021, 0, 1) }];
    component.mergeMenusWithPermissions();

    expect(component.dataSource.data.length).toBe(1);
    expect(component.getStatusText(component.dataSource.data[0])).toBe('Expired');
  });
});
