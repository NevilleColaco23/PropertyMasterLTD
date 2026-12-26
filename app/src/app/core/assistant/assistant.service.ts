import { Injectable, computed, inject, signal } from '@angular/core';
import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { Observable, catchError, map, of, throwError } from 'rxjs';
import { environment } from '../../environments/environment';
import { AuthService } from '../auth/services/auth.service';
import { silentLoadingContext } from '../interceptors/loading.interceptor';

/** What GET Assistant/status returns. */
export interface AssistantStatus {
  available: boolean;
  /** ok, disabled, guestDisabled, notEnabled, expired, limitReached or guestLimitReached */
  reason: string;
  remainingToday: number | null;
  /** Why it is not available, ready to show. */
  message?: string | null;
}

/** A message as the API expects it in the history. */
export interface ApiMessage { role: 'user' | 'assistant'; content: string; }

/** The body of POST Assistant/chat on success, and of the 403 / 429 / 503 / 400 answers. */
export interface ChatReply {
  reply: string;
  reason?: string | null;
  remainingToday?: number | null;
  /** Set when the assistant has prepared a change and is waiting for the user to confirm it. */
  pendingActionId?: string | null;
}

export type ChatFailure = 'forbidden' | 'limit' | 'unavailable' | 'invalid' | 'other';

/** A failed chat call, already sorted into the cases the panel has a message for. */
export class AssistantChatError extends Error {
  constructor(readonly failure: ChatFailure, message: string, readonly remainingToday: number | null = null) {
    super(message);
  }
}

/** A line in the panel. "notice" lines (errors, "Cancelled") are shown but never sent to the model. */
export interface PanelMessage {
  id: number;
  role: 'user' | 'assistant';
  text: string;
  notice?: boolean;
  /** Assistant lines only: an error, shown in a different colour. */
  error?: boolean;
}

/** A random id for a new conversation (a GUID; the API rejects anything else). */
export function newConversationId(): string {
  return crypto.randomUUID();
}

/** The most past messages sent with a request, to keep requests small. */
export const MAX_HISTORY_SENT = 12;
/** The same limits as the API (AssistantHistory). */
export const MAX_MESSAGE_LENGTH = 1000;
const MAX_HISTORY_CONTENT = 2000;

const BUSY_TEXT = 'The assistant is busy or not reachable right now. Please try again in a minute. That message was not counted.';
const LIMIT_TEXT = 'You have used all of your assistant messages for today. Please try again tomorrow.';
const FORBIDDEN_TEXT = 'The assistant is not available for you right now.';

/** The last messages to send: real conversation only (no notices), at most MAX_HISTORY_SENT, each cut to the API's length. */
export function historyToSend(messages: readonly PanelMessage[]): ApiMessage[] {
  return messages
    .filter(m => !m.notice && m.text.trim())
    .slice(-MAX_HISTORY_SENT)
    .map(m => ({ role: m.role, content: m.text.slice(0, MAX_HISTORY_CONTENT) }));
}

/**
 * The AI booking assistant, for the floating chat panel. The server decides who may use it and how much (the UI only
 * reflects that): the panel shows while status says available, and every answer is handled here.
 *
 * The conversation is kept here in memory only, so it survives page navigation but not a reload, and it is cleared when
 * the user signs out.
 */
@Injectable({ providedIn: 'root' })
export class AssistantService {
  private readonly http = inject(HttpClient);
  private readonly auth = inject(AuthService);
  private readonly url = `${environment.apiUrl}/Assistant`;
  private nextId = 1;
  /** Names this conversation to the API (waiting actions are kept per conversation, so the shared demo account's visitors stay apart). In memory only: a new one after a reload or sign-out. */
  private conversationId = newConversationId();

  readonly available = signal(false);
  readonly remainingToday = signal<number | null>(null);
  /** Today's messages are used up (the panel stays open to say so, with the input off). */
  readonly limitReached = signal(false);
  /** Whether the API has answered yet (before that, "not available" only means "not known"). */
  readonly checked = signal(false);
  /** Why the assistant is not available, for pages that say so. Null while it is. */
  readonly whyNot = signal<string | null>(null);
  readonly open = signal(false);
  readonly sending = signal(false);
  readonly messages = signal<PanelMessage[]>([]);
  /** The change the assistant is waiting for the user to confirm: its id, and the chat message that describes it (shown as the card). */
  readonly pendingActionId = signal<string | null>(null);
  readonly pendingMessageId = signal<number | null>(null);

  /** The chat button shows when the assistant is available, and the panel stays while it explains a used-up limit. */
  readonly visible = computed(() => this.available() || (this.open() && this.limitReached()));
  readonly inputDisabled = computed(() => this.sending() || this.limitReached());

  constructor() {
    // Sign in (or a refreshed token): ask again. Sign out: forget everything.
    this.auth.signInState.subscribe(user => (user ? this.refreshStatus() : this.reset()));
  }

  // ----- Calls -----

  status(): Observable<AssistantStatus> {
    return this.http.get<AssistantStatus>(`${this.url}/status`, { context: silentLoadingContext() });
  }

  chat(message: string, history: ApiMessage[], confirmActionId?: string | null): Observable<ChatReply> {
    return this.http.post<ChatReply>(`${this.url}/chat`,
      { message, history, confirmActionId: confirmActionId ?? null, conversationId: this.conversationId }, { context: silentLoadingContext() })
      .pipe(catchError(err => throwError(() => this.toChatError(err))));
  }

  /** Cancel: the server discards the waiting change (no message is used). A 404 means it was already gone, which is fine. */
  discard(actionId: string): Observable<void> {
    return this.http.delete<void>(`${this.url}/pending/${encodeURIComponent(actionId)}`,
      { params: { conversationId: this.conversationId }, context: silentLoadingContext() })
      .pipe(catchError(err => (err instanceof HttpErrorResponse && err.status === 404 ? of(undefined) : throwError(() => err))),
        map(() => undefined));
  }

  // ----- Panel state -----

  refreshStatus(): void {
    this.status().subscribe({
      next: s => this.applyStatus(s),
      // A failed check must not leave a chat button that cannot work
      error: () => {
        this.available.set(false);
        this.whyNot.set('The assistant is not reachable right now.');
        this.checked.set(true);
      }
    });
  }

  private applyStatus(s: AssistantStatus): void {
    this.available.set(!!s.available);
    this.whyNot.set(s.available ? null : s.message || FORBIDDEN_TEXT);
    this.checked.set(true);
    this.remainingToday.set(s.remainingToday ?? null);
    this.limitReached.set(s.reason === 'limitReached' || s.reason === 'guestLimitReached');
    if (!this.visible()) this.open.set(false);
  }

  openPanel(): void { this.open.set(true); }

  closePanel(): void { this.open.set(false); }

  /** Sends what the user typed. Returns false when nothing was sent (empty, too long, or already waiting). */
  send(text: string): boolean {
    const message = text.trim();
    if (!message || message.length > MAX_MESSAGE_LENGTH || this.inputDisabled()) return false;
    // Typing something else leaves the old change unconfirmed; the server replaces it if a new one is prepared
    this.pendingActionId.set(null);
    return this.submit(message, message, null);
  }

  /** Confirm: sends the confirmation the API expects (the action id, with a plain "yes"). */
  confirm(): void {
    const id = this.pendingActionId();
    if (!id || this.sending()) return;
    this.pendingActionId.set(null);
    this.submit('Yes, confirm.', 'Confirm', id);
  }

  /** Cancel: discards the change on the server and says so in the chat. It costs no message and the model is not told. */
  cancel(): void {
    const id = this.pendingActionId();
    if (!id) return;
    this.pendingActionId.set(null);
    this.discard(id).subscribe({
      next: () => this.addNotice('Cancelled.'),
      error: () => this.addNotice('Could not cancel that. It will expire by itself in a few minutes.', true)
    });
  }

  private submit(message: string, shown: string, confirmActionId: string | null): boolean {
    const history = historyToSend(this.messages());
    this.add({ role: 'user', text: shown });
    this.sending.set(true);

    this.chat(message, history, confirmActionId).subscribe({
      next: reply => {
        this.sending.set(false);
        const messageId = this.add({ role: 'assistant', text: reply.reply });
        if (reply.remainingToday != null) this.remainingToday.set(reply.remainingToday);
        if (reply.pendingActionId) {
          this.pendingActionId.set(reply.pendingActionId);
          this.pendingMessageId.set(messageId);
        }
        this.refreshStatus();
      },
      error: (err: AssistantChatError) => {
        this.sending.set(false);
        this.addNotice(err.message, true);
        if (err.failure === 'forbidden') {
          this.available.set(false);
          this.open.set(false);
        }
        if (err.failure === 'limit') {
          this.limitReached.set(true);
          this.remainingToday.set(0);
        }
        this.refreshStatus();
      }
    });
    return true;
  }

  /** Back to a clean slate (signing out). */
  reset(): void {
    this.conversationId = newConversationId();
    this.available.set(false);
    this.checked.set(false);
    this.whyNot.set(null);
    this.remainingToday.set(null);
    this.limitReached.set(false);
    this.open.set(false);
    this.sending.set(false);
    this.messages.set([]);
    this.pendingActionId.set(null);
    this.pendingMessageId.set(null);
  }

  private add(m: Omit<PanelMessage, 'id'>): number {
    const id = this.nextId++;
    this.messages.update(list => [...list, { ...m, id }]);
    return id;
  }

  private addNotice(text: string, error = false): void {
    this.add({ role: 'assistant', text, notice: true, error });
  }

  private toChatError(err: unknown): AssistantChatError {
    if (!(err instanceof HttpErrorResponse)) return new AssistantChatError('other', BUSY_TEXT);
    const body = err.error as Partial<ChatReply> | null;
    // The API's own wording, when it sent some, is already friendly (and says "demo limit" for the demo)
    const said = typeof body?.reply === 'string' && body.reply ? body.reply : null;
    switch (err.status) {
      case 403: return new AssistantChatError('forbidden', said ?? FORBIDDEN_TEXT);
      case 429: return new AssistantChatError('limit', said ?? LIMIT_TEXT, 0);
      case 400: return new AssistantChatError('invalid', said ?? 'Please type a message (up to 1000 characters).');
      case 503:
      case 0: return new AssistantChatError('unavailable', said ?? BUSY_TEXT);
      default: return new AssistantChatError('other', BUSY_TEXT);
    }
  }
}
