import { TestBed, fakeAsync, tick } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { environment } from '../environments/environment';
import { PostsService } from './posts.service';

describe('PostsService without a selected property', () => {
  const url = `${environment.apiUrl}/posts`;
  let stored: string | null;

  beforeEach(() => {
    stored = localStorage.getItem('selectedPropertyIds');
    localStorage.removeItem('selectedPropertyIds');
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
  });
  afterEach(() => {
    if (stored === null) localStorage.removeItem('selectedPropertyIds');
    else localStorage.setItem('selectedPropertyIds', stored);
  });

  it('asks for nothing, and polls again once a property is picked', fakeAsync(() => {
    const service = TestBed.inject(PostsService);
    const backend = TestBed.inject(HttpTestingController);
    service.startPolling(undefined, 1000);
    service.getPeople().subscribe();
    tick(2000);
    backend.expectNone(() => true);

    localStorage.setItem('selectedPropertyIds', '[1]');
    tick(1000);
    backend.expectOne(url).flush([]);

    localStorage.removeItem('selectedPropertyIds'); // signed out
    tick(2000);
    backend.expectNone(() => true);
    service.stopPolling();
  }));
});
