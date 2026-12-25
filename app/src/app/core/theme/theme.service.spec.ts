import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { MatSnackBar } from '@angular/material/snack-bar';
import { BehaviorSubject } from 'rxjs';

import { AuthService } from '../auth/services/auth.service';
import { setAccessToken } from '../auth/token-store';
import { ThemePickerComponent } from '../../shared/theme-picker/theme-picker.component';
import { ThemeService } from './theme.service';

describe('ThemeService', () => {
  const signedIn = new BehaviorSubject<object | null>(null);
  let guest: boolean;
  let http: HttpTestingController;
  let theme: ThemeService;
  let snackBar: jasmine.SpyObj<MatSnackBar>;

  const signIn = (id: number) => {
    setAccessToken(`x.${btoa(JSON.stringify({ sub: String(id) }))}.x`);
    signedIn.next({});
  };
  const classes = () => ['theme-glass', 'dashboard-tiles'].filter(c => document.documentElement.classList.contains(c));
  const request = (method: string) => http.expectOne(r => r.method === method && r.url.endsWith('/theme-settings'));
  const clean = () => {
    setAccessToken(null);
    signedIn.next(null);
    Object.keys(localStorage).filter(k => k.startsWith('theme_settings_')).forEach(k => localStorage.removeItem(k));
    document.documentElement.classList.remove('theme-glass', 'dashboard-tiles');
    document.documentElement.removeAttribute('data-background');
  };

  beforeEach(() => {
    clean();
    guest = false;
    snackBar = jasmine.createSpyObj('MatSnackBar', ['open']);
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting(),
        { provide: AuthService, useValue: { signInState: signedIn, isGuestUser: () => guest } },
        { provide: MatSnackBar, useValue: snackBar }]
    });
    http = TestBed.inject(HttpTestingController);
    theme = TestBed.inject(ThemeService);
  });
  afterEach(() => { http.verify(); clean(); });

  it('shows the theme saved to the account, and the standard one again after signing out', () => {
    signIn(19);
    request('GET').flush({ theme: 'glass', dashboardTiles: true });
    expect(classes()).toEqual(['theme-glass', 'dashboard-tiles']);

    signedIn.next(null);
    expect(classes()).toEqual([]);
  });

  it('shows at once what this browser remembers for this user, and not for another one', () => {
    localStorage.setItem('theme_settings_19', JSON.stringify({ theme: 'glass', dashboardTiles: false }));
    signIn(19);
    expect(classes()).toEqual(['theme-glass']);
    request('GET').flush({ theme: null, dashboardTiles: false });   // nothing saved to the account yet
    expect(classes()).toEqual(['theme-glass']);

    signIn(20);
    expect(classes()).toEqual([]);
    request('GET').flush({ theme: null, dashboardTiles: false });
  });

  it('saves a choice, and an older answer does not undo it', () => {
    signIn(19);
    const load = request('GET');
    theme.setTheme('glass');
    load.flush({ theme: 'light', dashboardTiles: false });

    expect(classes()).toEqual(['theme-glass']);
    const save = request('PUT');
    expect(save.request.body).toEqual({ theme: 'glass', dashboardTiles: false, background: 'waves' });
    save.flush(null);
  });

  it('shows tiles only with the transparent theme, and keeps the tick', () => {
    guest = true;
    signIn(5);
    theme.setDashboardTiles(true);
    expect(classes()).toEqual([]);
    theme.setTheme('glass');
    expect(classes()).toEqual(['theme-glass', 'dashboard-tiles']);
    theme.setTheme('light');
    expect(classes()).toEqual([]);
    expect(theme.dashboardTiles()).toBeTrue();
  });

  it('keeps the choice of the demo guest in the browser only', () => {
    guest = true;
    signIn(5);
    theme.setTheme('glass');
    expect(JSON.parse(localStorage.getItem('theme_settings_5')!).theme).toBe('glass');
    // http.verify(): nothing was asked or sent
  });

  it('says so when a choice could not be saved, and still saves the next one', () => {
    signIn(19);
    request('GET').flush({ theme: null, dashboardTiles: false });
    theme.setTheme('glass');
    request('PUT').flush(null, { status: 500, statusText: 'Error' });
    expect(snackBar.open).toHaveBeenCalledTimes(1);

    theme.setTheme('light');
    request('PUT').flush(null);
  });

  it('is not asked for again when the session is renewed', () => {
    signIn(19);
    request('GET').flush({ theme: null, dashboardTiles: false });
    signIn(19);
    http.expectNone(r => r.url.endsWith('/theme-settings'));
  });

  describe('the background', () => {
    const shown = () => document.documentElement.dataset['background'];
    const picture = () => document.documentElement.style.getPropertyValue('--glass-picture');
    const png = Uint8Array.from(atob('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg=='), c => c.charCodeAt(0));
    const photoShown = async () => { for (let i = 0; i < 100 && !picture(); i++) await new Promise(r => setTimeout(r, 10)); };

    it('is saved, and only used with the transparent theme', () => {
      signIn(19);
      request('GET').flush({ theme: 'glass', dashboardTiles: false, background: 'beach', photoId: null });
      expect(shown()).toBe('beach');

      theme.setBackground('forest');
      expect(shown()).toBe('forest');
      const save = request('PUT');
      expect(save.request.body.background).toBe('forest');
      save.flush(null);

      theme.setTheme('light');
      request('PUT').flush(null);
      expect(shown()).toBeUndefined();
    });

    it('falls back to the first picture for one it does not know, or a photo that is gone', () => {
      signIn(19);
      request('GET').flush({ theme: 'glass', dashboardTiles: false, background: 'photo', photoId: null });
      expect(shown()).toBe('waves');
      signIn(20);
      request('GET').flush({ theme: 'glass', dashboardTiles: false, background: 'old-one', photoId: null });
      expect(shown()).toBe('waves');
    });

    it('can be the user\'s own photo, which is gone after signing out', async () => {
      signIn(19);
      request('GET').flush({ theme: 'glass', dashboardTiles: false, background: 'waves', photoId: null });
      theme.usePhoto(new File([png], 'a.png', { type: 'image/png' })).subscribe();
      http.expectOne(r => r.method === 'POST' && r.url.endsWith('/theme-settings/photo')).flush({ photoId: 'p1' });
      expect(shown()).toBe('photo');
      const save = request('PUT');
      expect(save.request.body.background).toBe('photo');
      save.flush(null);

      http.expectOne(r => r.url.endsWith('/theme-settings/photo/p1')).flush(new Blob([png], { type: 'image/png' }));
      await photoShown();
      expect(picture()).toContain('blob:');

      signedIn.next(null);
      expect(picture()).toBe('');
      expect(theme.photoUrl()).toBeNull();
    });

    it('goes back to the first picture when the photo is removed', () => {
      signIn(19);
      request('GET').flush({ theme: 'glass', dashboardTiles: false, background: 'photo', photoId: 'p1' });
      http.expectOne(r => r.url.endsWith('/photo/p1')).flush(null, { status: 404, statusText: 'Not Found' });
      theme.removePhoto().subscribe();
      http.expectOne(r => r.method === 'DELETE' && r.url.endsWith('/photo')).flush(null);
      expect(shown()).toBe('waves');
      expect(theme.hasPhoto()).toBeFalse();
      request('PUT').flush(null);
    });

    it('can not be a photo for the demo guest', () => {
      guest = true;
      signIn(5);
      expect(theme.canUsePhoto).toBeFalse();
    });
  });

  it('the picker offers the tiled dashboard only with the transparent theme', async () => {
    guest = true;
    signIn(5);
    const fixture = TestBed.createComponent(ThemePickerComponent);
    const el = fixture.nativeElement as HTMLElement;
    fixture.detectChanges();
    expect(el.querySelector('mat-checkbox')).toBeNull();

    el.querySelectorAll<HTMLButtonElement>('mat-button-toggle button')[1].click();
    fixture.detectChanges();
    el.querySelector<HTMLInputElement>('mat-checkbox input')!.click();
    expect(theme.tilesOn()).toBeTrue();
  });
});
