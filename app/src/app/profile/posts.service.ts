import { Injectable } from '@angular/core';
import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { BehaviorSubject, Observable, Subscription, catchError, filter, interval, map, of, shareReplay, startWith, switchMap, tap } from 'rxjs';
import { FeedPerson, Post, PostType, UploadedFile } from './post.model';
import { environment } from '../environments/environment';
import { silentLoadingContext } from '../core/interceptors/loading.interceptor';

export interface NewPost {
  text: string;
  postType?: PostType;
  /** Null or missing: everyone at the property. Otherwise one of the user's own groups there. */
  targetGroupId?: number | null;
  attachmentFileIds?: string[];
}

/**
 * The Team Feed of the selected property. The API scopes every call by the X-Selected-Property header
 * (added by the property-context interceptor), and only returns posts the user is allowed to see.
 */
@Injectable({
  providedIn: 'root'
})
export class PostsService {
  private apiUrl = `${environment.apiUrl}/posts`;

  private postsSubject = new BehaviorSubject<Post[]>([]);
  posts$: Observable<Post[]> = this.postsSubject.asObservable();

  private unseenCountSubject = new BehaviorSubject<number>(0);
  unseenCount$: Observable<number> = this.unseenCountSubject.asObservable();

  private unseenPostIdsSubject = new BehaviorSubject<Set<number>>(new Set<number>());
  unseenPostIds$: Observable<Set<number>> = this.unseenPostIdsSubject.asObservable();

  private seenPostIds = new Set<number>();
  private hasSeededSeenIds = false;

  private pollingSub: Subscription | null = null;
  private lastLimit: number | undefined = undefined;

  /** Attachment blob URLs by "postId/fileId", so photos are fetched once and not on every poll. */
  private fileUrls = new Map<string, { url$: Observable<string | null>; url?: string }>();

  constructor(private http: HttpClient) {
    this.refresh();
  }

  refresh(limit?: number): void {
    if (limit !== undefined) {
      this.lastLimit = limit;
    }
    if (!this.hasSelectedProperty()) return;
    this.http.get<Post[]>(this.listUrl())
      .pipe(
        catchError(() => of([] as Post[]))
      )
      .subscribe(posts => this.applyPosts(posts));
  }

  /**
   * Starts polling the feed at a fixed interval so new posts can be detected
   * even while the user is on a different tab. Safe to call multiple times;
   * only one polling subscription is kept active.
   */
  startPolling(limit?: number, intervalMs = 15000): void {
    this.lastLimit = limit;
    this.stopPolling();

    this.pollingSub = interval(intervalMs)
      .pipe(
        startWith(0),
        // The poll outlives the page: after signing out nothing is selected until the user picks a property again
        filter(() => this.hasSelectedProperty()),
        switchMap(() => this.http.get<Post[]>(this.listUrl(), { context: silentLoadingContext() }).pipe(catchError(() => of(null))))
      )
      .subscribe(posts => {
        // A failed poll (offline, a blip) keeps what is shown rather than emptying the feed
        if (posts) {
          this.applyPosts(posts);
        }
      });
  }

  stopPolling(): void {
    this.pollingSub?.unsubscribe();
    this.pollingSub = null;
  }

  /**
   * Marks all currently loaded posts as seen and resets the unseen counter/highlighting.
   * Call this when the user opens/focuses the Team Feed tab (typically after a short delay
   * so the "New" highlight is visible for a moment, similar to LinkedIn).
   */
  markAllSeen(): void {
    this.postsSubject.value.forEach(p => this.seenPostIds.add(p.id));
    this.hasSeededSeenIds = true;
    this.unseenCountSubject.next(0);
    this.unseenPostIdsSubject.next(new Set<number>());
  }

  /** The people of the selected property: who can be @mentioned and added to its groups. */
  getPeople(): Observable<FeedPerson[]> {
    if (!this.hasSelectedProperty()) return of([]);
    // An empty list keeps the feed working, but the reason is logged: otherwise @mentions just silently offer nobody
    return this.http.get<FeedPerson[]>(`${this.apiUrl}/people`).pipe(catchError(error => {
      console.warn('Team Feed: could not load the people of this property, so @mentions offer nobody.', error);
      return of([] as FeedPerson[]);
    }));
  }

  /** Uploads a photo or PDF for the post being written. Errors carry the API's message (see errorMessage). */
  uploadFile(file: File): Observable<UploadedFile> {
    const form = new FormData();
    form.append('file', file, file.name);
    return this.http.post<UploadedFile>(`${this.apiUrl}/files`, form, { context: silentLoadingContext() });
  }

  /** Publishes a post and reloads the feed. Errors are passed on so the composer can keep the text and say why. */
  addPost(post: NewPost): Observable<number> {
    return this.http.post<number>(this.apiUrl, {
      text: post.text.trim(),
      postType: post.postType ?? PostType.General,
      targetGroupId: post.targetGroupId ?? null,
      attachmentFileIds: post.attachmentFileIds ?? []
    }).pipe(
      tap(newId => {
        if (typeof newId === 'number') {
          this.seenPostIds.add(newId);
        }
        this.refresh();
      })
    );
  }

  addComment(postId: number, text: string): Observable<number> {
    return this.http.post<number>(`${this.apiUrl}/${postId}/comments`, { postId, text: text.trim() })
      .pipe(tap(() => this.refresh()));
  }

  acknowledgePost(postId: number): void {
    this.http.post<void>(`${this.apiUrl}/${postId}/acknowledge`, { postId })
      .pipe(
        tap(() => this.refresh()),
        catchError(() => of(null))
      )
      .subscribe();
  }

  acknowledgeComment(postId: number, commentId: number): void {
    this.http.post<void>(`${this.apiUrl}/${postId}/comments/${commentId}/acknowledge`, { postId, commentId })
      .pipe(
        tap(() => this.refresh()),
        catchError(() => of(null))
      )
      .subscribe();
  }

  deletePost(id: number): void {
    const previous = this.postsSubject.value;

    // Optimistically remove the post from the UI while the request is in flight.
    this.postsSubject.next(previous.filter(p => p.id !== id));

    this.http.delete<void>(`${this.apiUrl}/${id}`)
      .pipe(
        catchError(() => {
          // Restore state if the delete failed server-side.
          this.postsSubject.next(previous);
          return of(null);
        })
      )
      .subscribe();
  }

  /**
   * A blob URL for a post's attachment (an <img> can't send the sign-in token, so the file is fetched with it).
   * The same observable is returned for the same file, so it is safe to use with the async pipe; null if it can't be loaded.
   */
  fileUrl(postId: number, fileId: string): Observable<string | null> {
    const key = `${postId}/${fileId}`;
    let entry = this.fileUrls.get(key);
    if (!entry) {
      const created: { url$: Observable<string | null>; url?: string } = { url$: of(null) };
      created.url$ = this.http.get(`${this.apiUrl}/${postId}/files/${fileId}`, { responseType: 'blob', context: silentLoadingContext() })
        .pipe(
          map(blob => (created.url = URL.createObjectURL(blob))),
          catchError(() => of(null)),
          shareReplay(1)
        );
      entry = created;
      this.fileUrls.set(key, entry);
    }
    return entry.url$;
  }

  /** The API's message for a failed request (validation text when there is one). */
  static errorMessage(error: unknown, fallback: string): string {
    if (error instanceof HttpErrorResponse) {
      const errors = error.error?.errors;
      if (errors && typeof errors === 'object') {
        const first = Object.values(errors as Record<string, string[] | string>).flat()[0];
        if (first) {
          return String(first);
        }
      }
      if (typeof error.error?.message === 'string') {
        return error.error.message;
      }
      if (error.status === 413) {
        return 'The file is too large.';
      }
    }
    return fallback;
  }

  /** The API refuses a feed request without a property (the interceptor takes it from this same entry). */
  private hasSelectedProperty(): boolean {
    const stored = localStorage.getItem('selectedPropertyIds');
    return !!stored && stored !== '[]' && stored !== 'null';
  }

  private listUrl(): string {
    return this.lastLimit ? `${this.apiUrl}?limit=${this.lastLimit}` : this.apiUrl;
  }

  private applyPosts(posts: Post[]): void {
    if (!this.hasSeededSeenIds) {
      // First load: treat everything already present as seen so we only count genuinely new arrivals.
      posts.forEach(p => this.seenPostIds.add(p.id));
      this.hasSeededSeenIds = true;
    } else {
      const unseenIds = new Set<number>(posts.filter(p => !this.seenPostIds.has(p.id)).map(p => p.id));
      this.unseenCountSubject.next(unseenIds.size);
      this.unseenPostIdsSubject.next(unseenIds);
    }

    this.releaseFilesNotIn(posts);
    this.postsSubject.next(posts);
  }

  /** Frees the photos of posts that are no longer shown (deleted, scrolled past the limit, another property). */
  private releaseFilesNotIn(posts: Post[]): void {
    const shown = new Set(posts.flatMap(p => p.attachments.map(a => `${p.id}/${a.fileId}`)));
    for (const [key, entry] of this.fileUrls) {
      if (!shown.has(key)) {
        if (entry.url) {
          URL.revokeObjectURL(entry.url);
        }
        this.fileUrls.delete(key);
      }
    }
  }
}
