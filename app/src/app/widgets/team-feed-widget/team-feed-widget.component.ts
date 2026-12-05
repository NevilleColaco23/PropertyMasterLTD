import { ChangeDetectorRef, Component, HostListener, Input, OnDestroy, OnInit } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { MatIconModule } from '@angular/material/icon';
import { MatButtonModule } from '@angular/material/button';
import { MatMenuModule } from '@angular/material/menu';
import { MatTooltipModule } from '@angular/material/tooltip';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { MatDialog } from '@angular/material/dialog';
import { Observable, Subscription, firstValueFrom } from 'rxjs';
import { AuthService } from '../../core/auth/services/auth.service';
import { PostsService } from '../../profile/posts.service';
import { GroupsService } from '../../profile/groups.service';
import { FeedSettingsService } from '../../profile/feed-settings.service';
import { Attachment, FeedPerson, Group, Post, PostType } from '../../profile/post.model';
import { HelpGuideDialogComponent, HELP_GUIDE_DIALOG_CONFIG } from '../../shared/help-guide-dialog/help-guide-dialog.component';
import { TEAM_FEED_HELP } from './team-feed-help.content';
import { MentionSegmentsPipe } from './mention-segments.pipe';
import { shrinkImage } from './shrink-image';

interface MentionState {
  active: boolean;
  query: string;
  startIndex: number;
  suggestions: FeedPerson[];
}

/** A file picked in the composer: uploading, uploaded (has an id) or failed. */
interface PendingAttachment {
  key: number;
  fileName: string;
  isImage: boolean;
  previewUrl: string | null;
  fileId: string | null;
  error: string | null;
}

export const POST_MAX_LENGTH = 1000;
export const COMMENT_MAX_LENGTH = 500;
export const MAX_ATTACHMENTS = 4;
const ACCEPTED_TYPES = ['image/jpeg', 'image/png', 'image/webp', 'application/pdf'];

/**
 * Whether a person is offered for "@query": their username, alias or any word of their real name starts with it.
 * The mention itself is always written as @username, which is what the server resolves.
 */
export function matchesMention(person: FeedPerson, query: string): boolean {
  const q = query.toLowerCase();
  // Null-safe: one person without a username must not stop the list from opening for everyone
  return (person.userName ?? '').toLowerCase().startsWith(q)
    || (person.alias ?? '').toLowerCase().startsWith(q)
    || (person.fullName ?? '').toLowerCase().split(/\s+/).some(word => word.startsWith(q));
}

@Component({
  selector: 'app-team-feed-widget',
  standalone: true,
  imports: [
    CommonModule,
    FormsModule,
    MatIconModule,
    MatButtonModule,
    MatMenuModule,
    MatTooltipModule,
    MatFormFieldModule,
    MatInputModule,
    MatProgressSpinnerModule,
    MentionSegmentsPipe
  ],
  templateUrl: './team-feed-widget.component.html',
  styleUrls: ['./team-feed-widget.component.css']
})
export class TeamFeedWidgetComponent implements OnInit, OnDestroy {
  readonly postMaxLength = POST_MAX_LENGTH;
  readonly commentMaxLength = COMMENT_MAX_LENGTH;
  readonly maxAttachments = MAX_ATTACHMENTS;
  readonly acceptedTypes = ACCEPTED_TYPES.join(',');

  readonly postTypes = [
    { value: PostType.General, label: 'General', icon: 'chat' },
    { value: PostType.Important, label: 'Important', icon: 'priority_high' },
    { value: PostType.Announcement, label: 'Announcement', icon: 'campaign' },
    { value: PostType.Question, label: 'Question', icon: 'help' }
  ];

  posts$!: Observable<Post[]>;
  currentUsername: string | null = null;

  maxPostsToShow = 50;
  editingLimit = false;
  limitDraft = 50;

  // Composer
  composerText = '';
  composerPostType: PostType = PostType.General;
  /** Null: everyone at the property. */
  composerGroupId: number | null = null;
  pendingAttachments: PendingAttachment[] = [];
  composerError: string | null = null;
  posting = false;

  /** The groups of the selected property the user is in: the only groups they can post to. */
  myGroups: Group[] = [];
  people: FeedPerson[] = [];

  composerMention: MentionState = { active: false, query: '', startIndex: -1, suggestions: [] };
  commentMention: MentionState = { active: false, query: '', startIndex: -1, suggestions: [] };

  expandedComments: { [postId: number]: boolean } = {};
  commentDrafts: { [postId: number]: string } = {};
  commentErrors: { [postId: number]: string } = {};
  activeCommentPostId: number | null = null;

  /** The photo shown full size, if any. */
  viewer: { url: string; fileName: string } | null = null;

  unseenPostIds = new Set<number>();

  /**
   * A post (and comment) to bring into view, e.g. from a notification. It is shown once the post has loaded: its
   * comments are opened when a comment is meant, and it is highlighted for a few seconds. A new key shows it again.
   */
  @Input() set focus(value: { postId: number; commentId: number | null; key: number } | null) {
    this.pendingFocus = value;
    this.tryFocus();
  }
  focusedPostId: number | null = null;
  focusedCommentId: number | null = null;
  private pendingFocus: { postId: number; commentId: number | null; key: number } | null = null;
  private handledFocusKey: number | null = null;
  private latestPosts: Post[] = [];
  private focusTimeout: ReturnType<typeof setTimeout> | null = null;
  private markSeenTimeout: ReturnType<typeof setTimeout> | null = null;
  private nextAttachmentKey = 1;
  private subscriptions = new Subscription();

  constructor(
    private authService: AuthService,
    private postsService: PostsService,
    private groupsService: GroupsService,
    private feedSettingsService: FeedSettingsService,
    private dialog: MatDialog,
    // The app is zoneless: state set in HTTP, timer or upload callbacks must mark the view for check to be shown
    private cdr: ChangeDetectorRef
  ) {
    this.subscriptions.add(this.authService.signInState.subscribe(userData => {
      this.currentUsername = userData?.username || null;
      this.cdr.markForCheck();
    }));
  }

  ngOnInit(): void {
    this.posts$ = this.postsService.posts$;

    // Kept to find the post a notification points at, once it has loaded
    this.subscriptions.add(this.postsService.posts$.subscribe(posts => {
      this.latestPosts = posts;
      this.tryFocus();
    }));

    this.feedSettingsService.get().subscribe(settings => {
      this.maxPostsToShow = settings.maxPostsToShow;
      this.limitDraft = settings.maxPostsToShow;
      // Poll continuously so new posts are detected even while the user is on another dashboard tab.
      this.postsService.startPolling(this.maxPostsToShow);
      this.cdr.markForCheck();
    });

    this.postsService.getPeople().subscribe(people => {
      this.people = people;
      this.cdr.markForCheck();
    });

    this.subscriptions.add(this.groupsService.groups$.subscribe(groups => {
      this.myGroups = groups.filter(g => g.isMember);
      if (this.composerGroupId !== null && !this.myGroups.some(g => g.id === this.composerGroupId)) {
        this.composerGroupId = null;
      }
      this.cdr.markForCheck();
    }));
    this.groupsService.refresh();

    this.subscriptions.add(this.postsService.unseenPostIds$.subscribe(ids => {
      this.unseenPostIds = ids;
      this.cdr.markForCheck();
    }));

    // Let the "New" highlight be visible briefly (like LinkedIn) before marking posts as seen.
    if (this.markSeenTimeout) {
      clearTimeout(this.markSeenTimeout);
    }
    this.markSeenTimeout = setTimeout(() => this.postsService.markAllSeen(), 4000);
  }

  ngOnDestroy(): void {
    // Keep polling running in the background so the tab badge stays accurate while the user is elsewhere;
    // polling is stopped centrally by the dashboard/service lifecycle, not on widget destroy.
    if (this.markSeenTimeout) {
      clearTimeout(this.markSeenTimeout);
    }
    if (this.focusTimeout) {
      clearTimeout(this.focusTimeout);
    }
    this.subscriptions.unsubscribe();
    this.pendingAttachments.forEach(a => a.previewUrl && URL.revokeObjectURL(a.previewUrl));
  }

  /** "5 min ago", "3 days ago", "Aug 11" - the full date stays available as a tooltip. */
  timeAgo(value: string | Date): string {
    const d = new Date(value);
    const sec = Math.floor((Date.now() - d.getTime()) / 1000);
    if (isNaN(sec)) return '';
    if (sec < 60) return 'Just now';
    const min = Math.floor(sec / 60);
    if (min < 60) return `${min} min ago`;
    const hr = Math.floor(min / 60);
    if (hr < 24) return `${hr} hr ago`;
    const days = Math.floor(hr / 24);
    if (days < 7) return `${days} day${days === 1 ? '' : 's'} ago`;
    const sameYear = d.getFullYear() === new Date().getFullYear();
    return d.toLocaleDateString('en-US', sameYear ? { month: 'short', day: 'numeric' } : { month: 'short', day: 'numeric', year: 'numeric' });
  }

  /** Stable per-person avatar colours (same name = same colour everywhere). */
  avatarColors(name: string | null | undefined): { background: string; color: string } {
    const text = name || '?';
    let hash = 0;
    for (let i = 0; i < text.length; i++) {
      hash = (hash * 31 + text.charCodeAt(i)) % 360;
    }
    return { background: `hsl(${hash} 80% 93%)`, color: `hsl(${hash} 60% 32%)` };
  }

  /** The real name from the person's staff record when they are linked to one, otherwise their username. */
  displayName(fullName: string | null | undefined, userName: string | null | undefined): string {
    return fullName?.trim() || userName || '?';
  }

  /** The signed-in user's name as others see it in the feed. */
  get currentDisplayName(): string {
    const me = this.people.find(p => p.userName === this.currentUsername);
    return this.displayName(me?.fullName, this.currentUsername);
  }

  isNewPost(postId: number): boolean {
    return this.unseenPostIds.has(postId);
  }

  /** Shows the requested post once it is in the loaded feed (it stays pending until then). */
  private tryFocus(): void {
    const focus = this.pendingFocus;
    if (!focus || focus.key === this.handledFocusKey) return;
    const post = this.latestPosts.find(p => p.id === focus.postId);
    if (!post) return;

    this.handledFocusKey = focus.key;
    const commentId = focus.commentId != null && post.comments.some(c => c.id === focus.commentId) ? focus.commentId : null;
    if (commentId != null) {
      this.expandedComments[post.id] = true;
    }
    this.focusedPostId = post.id;
    this.focusedCommentId = commentId;
    this.cdr.markForCheck();

    // After the view has rendered the post (and its comments)
    setTimeout(() => {
      const id = commentId != null ? `feed-comment-${post.id}-${commentId}` : `feed-post-${post.id}`;
      document.getElementById(id)?.scrollIntoView({ behavior: 'smooth', block: 'center' });
    }, 80);

    if (this.focusTimeout) clearTimeout(this.focusTimeout);
    this.focusTimeout = setTimeout(() => {
      this.focusedPostId = null;
      this.focusedCommentId = null;
      this.cdr.markForCheck();
    }, 4000);
  }

  /** Opens the Team Feed help: posting, audience, attachments, comments, acknowledging, mentions and the posts-shown setting. */
  openHelp(): void {
    this.dialog.open(HelpGuideDialogComponent, { ...HELP_GUIDE_DIALOG_CONFIG, data: TEAM_FEED_HELP });
  }

  // ===== Composer =====

  get composerGroupName(): string | null {
    return this.myGroups.find(g => g.id === this.composerGroupId)?.name ?? null;
  }

  get composerPostTypeOption() {
    return this.postTypes.find(t => t.value === this.composerPostType) ?? this.postTypes[0];
  }

  get isUploading(): boolean {
    return this.pendingAttachments.some(a => !a.fileId && !a.error);
  }

  get canPost(): boolean {
    const hasFiles = this.pendingAttachments.some(a => a.fileId);
    return !this.posting && !this.isUploading && !this.pendingAttachments.some(a => a.error)
      && (!!this.composerText.trim() || hasFiles) && this.composerText.length <= POST_MAX_LENGTH;
  }

  setAudience(groupId: number | null): void {
    this.composerGroupId = groupId;
    this.composerMention.active = false;
  }

  async onFilesPicked(event: Event): Promise<void> {
    const input = event.target as HTMLInputElement;
    const files = Array.from(input.files ?? []);
    input.value = ''; // so the same file can be picked again after removing it
    this.composerError = null;

    const room = MAX_ATTACHMENTS - this.pendingAttachments.length;
    if (files.length > room) {
      this.composerError = `A post can have up to ${MAX_ATTACHMENTS} photos or files.`;
    }

    for (const original of files.slice(0, Math.max(0, room))) {
      const isImage = original.type.startsWith('image/');
      const pending: PendingAttachment = {
        key: this.nextAttachmentKey++,
        fileName: original.name,
        isImage,
        previewUrl: isImage ? URL.createObjectURL(original) : null,
        fileId: null,
        error: ACCEPTED_TYPES.includes(original.type) ? null : 'Only photos (JPEG, PNG, WebP) and PDFs'
      };
      this.pendingAttachments.push(pending);
      if (!pending.error) {
        void this.upload(pending, original);
      }
    }
  }

  private async upload(pending: PendingAttachment, original: File): Promise<void> {
    try {
      const file = pending.isImage ? await shrinkImage(original) : original;
      const uploaded = await firstValueFrom(this.postsService.uploadFile(file));
      pending.fileId = uploaded.id;
    } catch (error) {
      pending.error = PostsService.errorMessage(error, 'Upload failed');
    } finally {
      this.cdr.markForCheck();
    }
  }

  removeAttachment(pending: PendingAttachment): void {
    if (pending.previewUrl) {
      URL.revokeObjectURL(pending.previewUrl);
    }
    this.pendingAttachments = this.pendingAttachments.filter(a => a !== pending);
  }

  submitPost(): void {
    if (!this.canPost) {
      return;
    }

    this.posting = true;
    this.composerError = null;
    this.postsService.addPost({
      text: this.composerText,
      postType: this.composerPostType,
      targetGroupId: this.composerGroupId,
      attachmentFileIds: this.pendingAttachments.map(a => a.fileId!).filter(Boolean)
    }).subscribe({
      next: () => {
        this.posting = false;
        this.composerText = '';
        this.composerPostType = PostType.General;
        this.composerMention.active = false;
        this.pendingAttachments.forEach(a => a.previewUrl && URL.revokeObjectURL(a.previewUrl));
        this.pendingAttachments = [];
        // The audience is kept: someone posting to their group usually posts there again
        this.cdr.markForCheck();
      },
      error: error => {
        this.posting = false;
        this.composerError = PostsService.errorMessage(error, 'The post could not be shared. Please try again.');
        this.cdr.markForCheck();
      }
    });
  }

  // ===== Posts =====

  postTypeOption(type: PostType) {
    return this.postTypes.find(t => t.value === type);
  }

  fileUrl(post: Post, attachment: Attachment): Observable<string | null> {
    return this.postsService.fileUrl(post.id, attachment.fileId);
  }

  images(post: Post): Attachment[] {
    return post.attachments.filter(a => a.contentType.startsWith('image/'));
  }

  documents(post: Post): Attachment[] {
    return post.attachments.filter(a => !a.contentType.startsWith('image/'));
  }

  openImage(url: string | null, attachment: Attachment): void {
    if (url) {
      this.viewer = { url, fileName: attachment.fileName };
    }
  }

  @HostListener('document:keydown.escape')
  closeImage(): void {
    this.viewer = null;
  }

  openDocument(post: Post, attachment: Attachment): void {
    // Opened in a new tab from the browser's own copy (the file needs the sign-in token, so a plain link won't do)
    const tab = window.open('', '_blank');
    firstValueFrom(this.fileUrl(post, attachment)).then(url => {
      if (url && tab) {
        tab.location.href = url;
      } else {
        tab?.close();
      }
    });
  }

  fileSize(bytes: number): string {
    if (!bytes) return '';
    return bytes < 1024 * 1024 ? `${Math.max(1, Math.round(bytes / 1024))} KB` : `${(bytes / 1024 / 1024).toFixed(1)} MB`;
  }

  deletePost(post: Post): void {
    if (confirm('Delete this post? Its comments, photos and files are deleted too.')) {
      this.postsService.deletePost(post.id);
    }
  }

  acknowledgePost(postId: number): void {
    this.postsService.acknowledgePost(postId);
  }

  acknowledgeComment(postId: number, commentId: number): void {
    this.postsService.acknowledgeComment(postId, commentId);
  }

  hasAcknowledged(acknowledgements: { userName: string }[]): boolean {
    return acknowledgements?.some(a => a.userName === this.currentUsername) ?? false;
  }

  acknowledgedBy(acknowledgements: { userName: string }[]): string {
    return acknowledgements.map(a => a.userName).join(', ');
  }

  toggleComments(postId: number): void {
    this.expandedComments[postId] = !this.expandedComments[postId];
  }

  submitComment(post: Post): void {
    const text = this.commentDrafts[post.id];
    if (!text || !text.trim()) {
      return;
    }

    delete this.commentErrors[post.id];
    this.postsService.addComment(post.id, text).subscribe({
      next: () => {
        this.commentDrafts[post.id] = '';
        this.commentMention.active = false;
        this.cdr.markForCheck();
      },
      error: error => {
        this.commentErrors[post.id] = PostsService.errorMessage(error, 'The comment could not be added.');
        this.cdr.markForCheck();
      }
    });
  }

  startEditLimit(): void {
    this.limitDraft = this.maxPostsToShow;
    this.editingLimit = true;
  }

  cancelEditLimit(): void {
    this.editingLimit = false;
  }

  saveLimit(): void {
    const value = Math.max(1, Math.min(500, Math.floor(this.limitDraft) || 50));

    this.feedSettingsService.save(value).subscribe(() => {
      this.maxPostsToShow = value;
      this.editingLimit = false;
      this.postsService.refresh(this.maxPostsToShow);
      this.cdr.markForCheck();
    });
  }

  // ===== @mention handling =====
  // Only people who will see the post are offered: everyone at the property, or the group's members for a group post.

  private audienceFor(groupId: number | null | undefined): FeedPerson[] {
    if (groupId == null) {
      return this.people;
    }
    const memberIds = new Set(this.myGroups.find(g => g.id === groupId)?.members.map(m => m.id) ?? []);
    return this.people.filter(p => memberIds.has(p.id));
  }

  onComposerInput(event: Event): void {
    // The box's own value: it is always what was just typed, whatever order the input listeners run in
    const target = event.target as HTMLTextAreaElement;
    this.updateMentionState(target.value, target.selectionStart ?? target.value.length, this.composerMention, this.audienceFor(this.composerGroupId));
  }

  onCommentInput(event: Event, post: Post): void {
    const target = event.target as HTMLInputElement;
    this.activeCommentPostId = post.id;
    this.updateMentionState(target.value, target.selectionStart ?? target.value.length, this.commentMention, this.audienceFor(post.targetGroupId));
  }

  selectComposerMention(user: FeedPerson): void {
    this.composerText = this.applyMention(this.composerText, this.composerMention, user);
    this.composerMention.active = false;
  }

  selectCommentMention(user: FeedPerson, postId: number): void {
    this.commentDrafts[postId] = this.applyMention(this.commentDrafts[postId] || '', this.commentMention, user);
    this.commentMention.active = false;
  }

  private updateMentionState(text: string, cursorIndex: number, state: MentionState, audience: FeedPerson[]): void {
    const upToCursor = text.slice(0, cursorIndex);
    const match = /(?:^|[^\w.@])@([\w.\-]*)$/.exec(upToCursor);

    if (!match) {
      state.active = false;
      return;
    }

    const query = match[1].toLowerCase();
    state.query = query;
    state.startIndex = upToCursor.length - query.length - 1;
    state.suggestions = audience
      .filter(u => !!u.userName && u.userName !== this.currentUsername)
      .filter(u => matchesMention(u, query))
      .slice(0, 6);
    state.active = state.suggestions.length > 0;
  }

  private applyMention(text: string, state: MentionState, user: FeedPerson): string {
    if (state.startIndex < 0) {
      return text;
    }

    const before = text.slice(0, state.startIndex);
    const after = text.slice(state.startIndex + 1 + state.query.length);

    return `${before}@${user.userName} ${after}`;
  }
}
