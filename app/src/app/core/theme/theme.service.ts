import { Injectable, computed, inject, signal } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import { MatSnackBar } from '@angular/material/snack-bar';
import { EMPTY, Observable, Subject, catchError, concatMap, tap } from 'rxjs';

import { environment } from '../../environments/environment';
import { AuthService } from '../auth/services/auth.service';
import { getCurrentUserId } from '../auth/current-user';
import { silentLoadingContext } from '../interceptors/loading.interceptor';

/** 'light' is the standard look, 'glass' the transparent one. */
export type ThemeName = 'light' | 'glass';

/** The app's own pictures (styles/backgrounds), in the order the picker shows them. */
export const BACKGROUNDS = [
  { id: 'waves', name: 'Waves' },
  { id: 'beach', name: 'Beach' },
  { id: 'mountains', name: 'Mountains' },
  { id: 'city', name: 'City at night' },
  { id: 'forest', name: 'Forest' }
] as const;

/** 'photo' is the user's own photo. */
export type BackgroundName = typeof BACKGROUNDS[number]['id'] | 'photo';

export interface ThemeSettings {
  theme: ThemeName;
  /** Show the dashboard widgets as Windows-style tiles. Only used with the transparent theme. */
  dashboardTiles: boolean;
  /** The picture behind the pages of the transparent theme. */
  background: BackgroundName;
  /** The photo the user has uploaded, also while another background is on. */
  photoId: string | null;
}

const STANDARD: ThemeSettings = { theme: 'light', dashboardTiles: false, background: 'waves', photoId: null };

/**
 * The signed-in user's theme. It is saved to their account, and remembered in this browser so it shows at once on the
 * next visit. The demo guest is one shared account, so a guest's choice stays in the browser.
 *
 * The look itself is in styles/glass-theme.css, switched on <html> by the classes theme-glass and dashboard-tiles and the
 * attribute data-background. The user's own photo is private, so it is fetched signed in and shown from memory.
 */
@Injectable({ providedIn: 'root' })
export class ThemeService {
  private http = inject(HttpClient);
  private auth = inject(AuthService);
  private snackBar = inject(MatSnackBar);
  private url = `${environment.apiUrl}/theme-settings`;

  private settings = signal<ThemeSettings>(STANDARD);
  readonly theme = computed(() => this.settings().theme);
  /** The user's tick, kept while the standard theme is on. */
  readonly dashboardTiles = computed(() => this.settings().dashboardTiles);
  /** Whether the dashboard shows tiles now. */
  readonly tilesOn = computed(() => this.theme() === 'glass' && this.dashboardTiles());

  readonly background = computed(() => this.settings().background);
  readonly hasPhoto = computed(() => !!this.settings().photoId);
  /** The user's photo as a url for the page, once it is loaded. */
  readonly photoUrl = signal<string | null>(null);
  private loadedPhotoId: string | null = null;

  /** null = signed out, 0 = signed in without an account id (an external sign-in). */
  private userId: number | null = null;
  /** Bumped on every change, so an answer that was already on its way can't undo a newer choice. */
  private version = 0;
  private saves = new Subject<ThemeSettings>();

  constructor() {
    // One at a time and in order, so the last choice is the one that stays
    this.saves.pipe(concatMap(({ theme, dashboardTiles, background }) => this.http.put(this.url, { theme, dashboardTiles, background }, { context: silentLoadingContext() }).pipe(
      catchError(() => {
        this.snackBar.open('Your theme could not be saved to your account. Please try again later.', 'OK', { duration: 6000 });
        return EMPTY;
      })))).subscribe();

    // Also emits each time the session is renewed, for the same user
    this.auth.signInState.subscribe(user => this.userChanged(user ? getCurrentUserId() : null));
  }

  setTheme(theme: ThemeName): void {
    this.change({ ...this.settings(), theme });
  }

  setDashboardTiles(dashboardTiles: boolean): void {
    this.change({ ...this.settings(), dashboardTiles });
  }

  setBackground(background: BackgroundName): void {
    this.change({ ...this.settings(), background });
  }

  /** Photos are kept with the account, so not for the demo guest or a sign-in without an account id. */
  get canUsePhoto(): boolean {
    return this.hasAccount();
  }

  /** Uploads a photo in place of the one the user had, and shows it. */
  usePhoto(photo: File): Observable<unknown> {
    const body = new FormData();
    body.append('file', photo);
    const userId = this.userId;
    return this.http.post<{ photoId: string }>(`${this.url}/photo`, body, { context: silentLoadingContext() }).pipe(
      tap(({ photoId }) => {
        if (userId === this.userId) this.change({ ...this.settings(), background: 'photo', photoId });
      }));
  }

  removePhoto(): Observable<unknown> {
    const userId = this.userId;
    return this.http.delete(`${this.url}/photo`, { context: silentLoadingContext() }).pipe(
      tap(() => {
        if (userId !== this.userId) return;
        const settings = this.settings();
        this.change({ ...settings, photoId: null, background: settings.background === 'photo' ? 'waves' : settings.background });
      }));
  }

  /** Loads the user's photo if they have one. Called when it is shown: as the background, or in the picker. */
  loadPhoto(): void {
    const id = this.settings().photoId;
    if (id === this.loadedPhotoId) return;
    this.forgetPhoto();
    if (!id) return;

    this.loadedPhotoId = id;
    this.http.get(`${this.url}/photo/${id}`, { responseType: 'blob', context: silentLoadingContext() }).subscribe({
      next: blob => {
        if (id !== this.loadedPhotoId) return;
        const url = URL.createObjectURL(blob);
        const image = new Image();
        image.onload = () => {
          if (id !== this.loadedPhotoId) { URL.revokeObjectURL(url); return; }
          document.documentElement.style.setProperty('--photo-ratio', String(image.naturalWidth / image.naturalHeight));
          this.photoUrl.set(url);
          this.showPhoto();
        };
        image.onerror = () => URL.revokeObjectURL(url);
        image.src = url;
      },
      error: () => { if (id === this.loadedPhotoId) this.loadedPhotoId = null; }   // tried again the next time it is needed
    });
  }

  private forgetPhoto(): void {
    const url = this.photoUrl();
    this.loadedPhotoId = null;
    this.photoUrl.set(null);
    this.showPhoto();
    if (url) URL.revokeObjectURL(url);
  }

  private showPhoto(): void {
    const url = this.theme() === 'glass' && this.background() === 'photo' ? this.photoUrl() : null;
    const style = document.documentElement.style;
    if (url) style.setProperty('--glass-picture', `url("${url}")`);
    else style.removeProperty('--glass-picture');
  }

  private change(settings: ThemeSettings): void {
    this.show(settings);
    this.remember(settings);
    if (this.hasAccount()) this.saves.next(settings);
  }

  private userChanged(userId: number | null): void {
    if (userId === this.userId) return;
    this.userId = userId;
    this.show(this.remembered());
    if (!this.hasAccount()) return;

    const version = this.version;
    this.http.get<SavedTheme>(this.url, { context: silentLoadingContext() }).subscribe({
      next: saved => {
        if (version !== this.version || !saved?.theme) return;
        const settings = valid(saved);
        this.show(settings);
        this.remember(settings);
      },
      error: () => {}   // the look this browser remembers stays
    });
  }

  private hasAccount(): boolean {
    return !!this.userId && !this.auth.isGuestUser();
  }

  private show(settings: ThemeSettings): void {
    this.version++;
    this.settings.set(settings);
    const root = document.documentElement.classList;
    root.toggle('theme-glass', settings.theme === 'glass');
    root.toggle('dashboard-tiles', this.tilesOn());

    if (settings.theme === 'glass') document.documentElement.dataset['background'] = settings.background;
    else delete document.documentElement.dataset['background'];
    if (settings.photoId !== this.loadedPhotoId) this.forgetPhoto();
    if (settings.theme === 'glass' && settings.background === 'photo') this.loadPhoto();
    this.showPhoto();
  }

  private get storageKey(): string {
    return `theme_settings_${this.userId}`;
  }

  private remembered(): ThemeSettings {
    if (this.userId === null) return STANDARD;
    try {
      return valid(JSON.parse(localStorage.getItem(this.storageKey) ?? '{}'));
    } catch {
      return STANDARD;
    }
  }

  private remember(settings: ThemeSettings): void {
    if (this.userId === null) return;
    try {
      localStorage.setItem(this.storageKey, JSON.stringify(settings));
    } catch { /* storage is full or blocked: the theme still works for this visit */ }
  }
}

/** What the API or this browser has saved: not trusted to be complete or known. */
interface SavedTheme {
  theme?: string | null;
  dashboardTiles?: boolean;
  background?: string;
  photoId?: string | null;
}

function valid(saved: SavedTheme | null): ThemeSettings {
  const photoId = saved?.photoId || null;
  return {
    theme: saved?.theme === 'glass' ? 'glass' : 'light',
    dashboardTiles: saved?.dashboardTiles === true,
    background: saved?.background === 'photo' && photoId ? 'photo' : BACKGROUNDS.find(b => b.id === saved?.background)?.id ?? 'waves',
    photoId
  };
}
