import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable, catchError, map, of, shareReplay } from 'rxjs';
import { APP_CONFIG, AppConfig } from '../../../configuration/app.config.token';
import { silentLoadingContext } from '../../../core/interceptors/loading.interceptor';

/** The room codes of a hotel, for the pictures. The page provides it, so another look does not load them again. */
@Injectable()
export class HotelRoomsService {
  private http = inject(HttpClient);
  private url = `${inject<AppConfig>(APP_CONFIG).apiUrl}/RoomsMaster`;
  private loaded = new Map<number, Observable<string[] | null>>();

  /** Loaded once for each hotel. Null when they could not be loaded. */
  codes(propertyId: number): Observable<string[] | null> {
    let codes = this.loaded.get(propertyId);
    if (!codes) {
      codes = this.http.get<{ rooms: { roomCode: string }[] }>(this.url, { params: new HttpParams().set('propertyId', propertyId), context: silentLoadingContext() })
        .pipe(map(answer => answer.rooms.map(r => r.roomCode)), catchError(() => of(null)), shareReplay(1));
      this.loaded.set(propertyId, codes);
    }
    return codes;
  }
}
