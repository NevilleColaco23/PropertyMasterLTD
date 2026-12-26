import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, TestRequest, provideHttpClientTesting } from '@angular/common/http/testing';
import { BehaviorSubject } from 'rxjs';
import { AuthService } from '../auth/services/auth.service';
import { SKIP_GLOBAL_LOADER } from '../interceptors/loading.interceptor';
import { environment } from '../../environments/environment';
import { AssistantService, MAX_HISTORY_SENT, PanelMessage, historyToSend } from './assistant.service';

const base = `${environment.apiUrl}/Assistant`;
const GUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/;
const signedIn = { accessToken: 't', tokenType: 'Bearer', expiresIn: 900, username: 'u', email: 'u@x.org' };

describe('AssistantService', () => {
  let backend: HttpTestingController;
  let signIn: BehaviorSubject<unknown>;
  let service: AssistantService;

  function setup(startSignedIn = true): void {
    signIn = new BehaviorSubject<unknown>(startSignedIn ? signedIn : null);
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(), provideHttpClientTesting(),
        { provide: AuthService, useValue: { signInState: signIn.asObservable(), isGuestUser: () => false } }
      ]
    });
    backend = TestBed.inject(HttpTestingController);
    service = TestBed.inject(AssistantService);
  }

  function statusRequest(): TestRequest { return backend.expectOne(`${base}/status`); }
  function available(remaining: number | null = 5, reason = 'ok'): void {
    statusRequest().flush({ available: reason === 'ok', reason, remainingToday: remaining });
  }
  function chatRequest(): TestRequest { return backend.expectOne(`${base}/chat`); }
  function pendingRequest(): TestRequest { return backend.expectOne(r => r.url === `${base}/pending/act1`); }

  afterEach(() => backend.verify());

  describe('visibility from status', () => {
    it('asks the API once signed in, and shows the button only when it says available', () => {
      setup();
      const req = statusRequest();
      expect(req.request.method).toBe('GET');
      req.flush({ available: true, reason: 'ok', remainingToday: 3 });

      expect(service.available()).toBeTrue();
      expect(service.visible()).toBeTrue();
      expect(service.remainingToday()).toBe(3);
    });

    it('stays hidden when the API says not available', () => {
      setup();
      available(null, 'notEnabled');
      expect(service.visible()).toBeFalse();
    });

    it('keeps the reason for pages that say why, and knows nothing before the first answer', () => {
      setup();
      expect(service.checked()).toBeFalse();
      statusRequest().flush({ available: false, reason: 'expired', remainingToday: null, message: 'Your access has ended.' });
      expect(service.checked()).toBeTrue();
      expect(service.whyNot()).toBe('Your access has ended.');
    });

    it('stays hidden when the status call fails', () => {
      setup();
      statusRequest().flush('x', { status: 500, statusText: 'Server Error' });
      expect(service.visible()).toBeFalse();
    });

    it('does not ask before sign-in, and asks again when the user signs in', () => {
      setup(false);
      backend.expectNone(`${base}/status`);
      signIn.next(signedIn);
      available();
      expect(service.visible()).toBeTrue();
    });

    it('forgets the conversation and hides the button on sign-out', () => {
      setup();
      available();
      service.openPanel();
      service.send('hello');
      chatRequest().flush({ reply: 'Hi', remainingToday: 4 });
      available(4);
      expect(service.messages().length).toBe(2);

      signIn.next(null);

      expect(service.messages()).toEqual([]);
      expect(service.visible()).toBeFalse();
      expect(service.open()).toBeFalse();
      expect(service.pendingActionId()).toBeNull();
    });

    it('uses the silent loader for status and chat so the whole app does not freeze', () => {
      setup();
      const status = statusRequest();
      expect(status.request.context.get(SKIP_GLOBAL_LOADER)).toBeTrue();
      status.flush({ available: true, reason: 'ok', remainingToday: 5 });

      service.send('hi');
      const chat = chatRequest();
      expect(chat.request.context.get(SKIP_GLOBAL_LOADER)).toBeTrue();
      chat.flush({ reply: 'ok' });
      available();
    });
  });

  describe('sending', () => {
    beforeEach(() => { setup(); available(); });

    it('posts the message with the history, shows both sides and checks status again', () => {
      service.send('  Is room 101 free?  ');
      expect(service.sending()).toBeTrue();

      const req = chatRequest();
      expect(req.request.method).toBe('POST');
      expect(req.request.body).toEqual({ message: 'Is room 101 free?', history: [], confirmActionId: null, conversationId: jasmine.stringMatching(GUID) });
      req.flush({ reply: 'Yes, it is.', remainingToday: 2 });

      expect(service.sending()).toBeFalse();
      expect(service.messages().map(m => [m.role, m.text])).toEqual([['user', 'Is room 101 free?'], ['assistant', 'Yes, it is.']]);
      expect(service.remainingToday()).toBe(2);
      available(2); // re-checked after the message
    });

    it('sends the earlier conversation as history', () => {
      service.send('first');
      chatRequest().flush({ reply: 'one' });
      available();

      service.send('second');
      const req = chatRequest();
      expect(req.request.body.history).toEqual([{ role: 'user', content: 'first' }, { role: 'assistant', content: 'one' }]);
      req.flush({ reply: 'two' });
      available();
    });

    it('sends at most the last messages, never notices', () => {
      const long: PanelMessage[] = Array.from({ length: 30 }, (_, i) => ({ id: i, role: i % 2 ? 'assistant' : 'user', text: `m${i}` }));
      long.splice(10, 0, { id: 99, role: 'assistant', text: 'Cancelled.', notice: true });

      const sent = historyToSend(long);

      expect(sent.length).toBe(MAX_HISTORY_SENT);
      expect(sent[sent.length - 1].content).toBe('m29');
      expect(sent.some(m => m.content === 'Cancelled.')).toBeFalse();
      expect(historyToSend([{ id: 1, role: 'user', text: 'x'.repeat(5000) }])[0].content.length).toBe(2000);
    });

    it('ignores empty or over-long text and a second send while waiting', () => {
      expect(service.send('   ')).toBeFalse();
      expect(service.send('x'.repeat(1001))).toBeFalse();
      expect(service.send('hello')).toBeTrue();
      expect(service.send('again')).toBeFalse();
      chatRequest().flush({ reply: 'ok' });
      available();
      expect(service.messages().length).toBe(2);
    });
  });

  describe('confirming a change', () => {
    beforeEach(() => {
      setup(); available();
      service.send('Book room 101');
      chatRequest().flush({ reply: 'Create a booking for Ada: room 101.', pendingActionId: 'act1', remainingToday: 4 });
      available(4);
    });

    it('remembers the waiting change and the message that describes it', () => {
      expect(service.pendingActionId()).toBe('act1');
      expect(service.pendingMessageId()).toBe(service.messages()[1].id);
    });

    it('Confirm sends the action id with a plain yes', () => {
      service.confirm();

      const req = chatRequest();
      expect(req.request.body.confirmActionId).toBe('act1');
      expect(req.request.body.message).toBe('Yes, confirm.');
      expect(service.pendingActionId()).toBeNull();
      req.flush({ reply: 'Done. Booking BK1 created.', remainingToday: 3 });
      available(3);
      expect(service.messages().at(-1)?.text).toBe('Done. Booking BK1 created.');
    });

    it('every chat, confirm and cancel carries the same conversation id, a GUID made when the panel started', () => {
      service.confirm();
      const confirmReq = chatRequest();
      const id = confirmReq.request.body.conversationId;
      expect(id).toMatch(GUID);
      confirmReq.flush({ reply: 'Done.' });
      available();

      service.send('again');
      const next = chatRequest();
      expect(next.request.body.conversationId).toBe(id);
      next.flush({ reply: 'ok', pendingActionId: 'act1' });
      available();

      service.cancel();
      const del = pendingRequest();
      expect(del.request.params.get('conversationId')).toBe(id);
      del.flush(null, { status: 204, statusText: 'No Content' });
    });

    it('a different panel (or a new sign-in) gets a different conversation id', () => {
      service.confirm();
      const first = chatRequest();
      const firstId = first.request.body.conversationId;
      first.flush({ reply: 'Done.' });
      available();

      signIn.next(null);
      signIn.next(signedIn);
      available();
      service.send('hello');
      const second = chatRequest();
      expect(second.request.body.conversationId).toMatch(GUID);
      expect(second.request.body.conversationId).not.toBe(firstId);
      second.flush({ reply: 'hi' });
      available();
    });

    it('Cancel discards it on the server, says Cancelled, and sends no chat message', () => {
      service.cancel();

      const req = pendingRequest();
      expect(req.request.method).toBe('DELETE');
      req.flush(null, { status: 204, statusText: 'No Content' });

      expect(service.pendingActionId()).toBeNull();
      expect(service.messages().at(-1)).toEqual(jasmine.objectContaining({ text: 'Cancelled.', notice: true }));
      backend.expectNone(`${base}/chat`);
    });

    it('Cancel still says Cancelled when the server no longer has it (404)', () => {
      service.cancel();
      pendingRequest().flush({ reply: 'gone' }, { status: 404, statusText: 'Not Found' });
      expect(service.messages().at(-1)?.text).toBe('Cancelled.');
    });

    it('Cancel says so when the server cannot be reached', () => {
      service.cancel();
      pendingRequest().flush('x', { status: 500, statusText: 'Server Error' });
      expect(service.messages().at(-1)?.text).toContain('Could not cancel');
    });

    it('typing something else leaves the card behind (the user can also just type yes)', () => {
      service.send('yes');
      expect(service.pendingActionId()).toBeNull();
      const req = chatRequest();
      expect(req.request.body.message).toBe('yes');
      expect(req.request.body.confirmActionId).toBeNull();
      req.flush({ reply: 'Done.' });
      available();
    });
  });

  describe('errors', () => {
    beforeEach(() => { setup(); available(); });

    it('403: shows the reason, hides the button and closes the panel', () => {
      service.openPanel();
      service.send('hi');
      chatRequest().flush({ reply: 'The assistant is switched off.', reason: 'disabled' }, { status: 403, statusText: 'Forbidden' });
      available(null, 'disabled');

      expect(service.messages().at(-1)).toEqual(jasmine.objectContaining({ text: 'The assistant is switched off.', error: true }));
      expect(service.available()).toBeFalse();
      expect(service.visible()).toBeFalse();
      expect(service.open()).toBeFalse();
    });

    it('429: shows the limit message, turns the input off, and keeps the open panel on screen', () => {
      service.openPanel();
      service.send('hi');
      chatRequest().flush({ reply: 'The demo limit for today is used up.', reason: 'guestLimitReached', remainingToday: 0 },
        { status: 429, statusText: 'Too Many Requests' });
      available(0, 'guestLimitReached');

      expect(service.messages().at(-1)?.text).toBe('The demo limit for today is used up.');
      expect(service.limitReached()).toBeTrue();
      expect(service.inputDisabled()).toBeTrue();
      expect(service.remainingToday()).toBe(0);
      expect(service.visible()).toBeTrue(); // panel open: it keeps explaining
      expect(service.send('more')).toBeFalse();

      service.closePanel();
      expect(service.visible()).toBeFalse(); // closed: the button is gone like any unavailable assistant
    });

    it('429 without a body text still gets a friendly message', () => {
      service.send('hi');
      chatRequest().flush(null, { status: 429, statusText: 'Too Many Requests' });
      available(0, 'limitReached');
      expect(service.messages().at(-1)?.text).toContain('used all of your assistant messages for today');
    });

    it('503: says to try later and keeps the chat usable', () => {
      service.send('hi');
      chatRequest().flush({ reply: 'The assistant is very busy right now. Please try again in a minute.', reason: 'providerBusy' },
        { status: 503, statusText: 'Service Unavailable' });
      available();

      expect(service.messages().at(-1)).toEqual(jasmine.objectContaining({ error: true, text: jasmine.stringContaining('try again') }));
      expect(service.inputDisabled()).toBeFalse();
      expect(service.visible()).toBeTrue();
    });

    it('a network failure reads as busy or unreachable', () => {
      service.send('hi');
      chatRequest().error(new ProgressEvent('error'));
      available();
      expect(service.messages().at(-1)?.text).toContain('busy or not reachable');
    });

    it('errors are shown but never sent back as history', () => {
      service.send('hi');
      chatRequest().flush(null, { status: 503, statusText: 'Service Unavailable' });
      available();

      service.send('again');
      const req = chatRequest();
      expect(req.request.body.history).toEqual([{ role: 'user', content: 'hi' }]);
      req.flush({ reply: 'ok' });
      available();
    });
  });
});
