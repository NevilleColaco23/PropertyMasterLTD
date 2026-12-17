import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, TestRequest, provideHttpClientTesting } from '@angular/common/http/testing';
import { BehaviorSubject } from 'rxjs';
import { AuthService } from '../auth/services/auth.service';
import { environment } from '../../environments/environment';
import { AssistantChatComponent } from './assistant-chat.component';

const base = `${environment.apiUrl}/Assistant`;
const signedIn = { accessToken: 't', tokenType: 'Bearer', expiresIn: 900, username: 'u', email: 'u@x.org' };

describe('AssistantChatComponent', () => {
  let fixture: ComponentFixture<AssistantChatComponent>;
  let backend: HttpTestingController;
  let guest = false;

  const el = () => fixture.nativeElement as HTMLElement;
  const q = <T extends HTMLElement>(selector: string) => el().querySelector<T>(selector);
  const texts = (selector: string) => Array.from(el().querySelectorAll(selector)).map(n => n.textContent?.trim() ?? '');

  async function settle(): Promise<void> {
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();
  }

  /** Creates the component; the status call it makes is answered with the given status. */
  async function create(status: { available: boolean; reason?: string; remainingToday?: number | null }): Promise<void> {
    fixture = TestBed.createComponent(AssistantChatComponent);
    fixture.detectChanges();
    backend.expectOne(`${base}/status`).flush({ reason: 'ok', remainingToday: 3, ...status });
    await settle();
  }

  async function open(): Promise<void> {
    q<HTMLButtonElement>('.fab')!.click();
    await settle();
  }

  function type(text: string): HTMLTextAreaElement {
    const box = q<HTMLTextAreaElement>('textarea')!;
    box.value = text;
    box.dispatchEvent(new Event('input'));
    return box;
  }

  /** Types, lets the view update (as it does for a real user), then presses the send button. */
  async function submit(text: string): Promise<void> {
    type(text);
    await settle();
    q<HTMLButtonElement>('.send')!.click();
    fixture.detectChanges();
  }

  function press(box: HTMLTextAreaElement, shiftKey = false): KeyboardEvent {
    const event = new KeyboardEvent('keydown', { key: 'Enter', shiftKey, bubbles: true, cancelable: true });
    box.dispatchEvent(event);
    return event;
  }

  function pendingRequest(): TestRequest { return backend.expectOne(r => r.url === `${base}/pending/act1`); }

  /** Answers the chat call, then the status check that follows every message. */
  async function answer(body: object, init?: { status: number; statusText: string }, statusAfter: { available: boolean; reason: string; remainingToday: number | null } = { available: true, reason: 'ok', remainingToday: 2 }): Promise<TestRequest> {
    const req = backend.expectOne(`${base}/chat`);
    req.flush(body, init);
    backend.expectOne(`${base}/status`).flush(statusAfter);
    await settle();
    return req;
  }

  beforeEach(() => {
    guest = false;
    TestBed.configureTestingModule({
      imports: [AssistantChatComponent],
      providers: [
        provideHttpClient(), provideHttpClientTesting(),
        { provide: AuthService, useValue: { signInState: new BehaviorSubject<unknown>(signedIn).asObservable(), isGuestUser: () => guest } }
      ]
    });
    backend = TestBed.inject(HttpTestingController);
  });

  afterEach(() => backend.verify());


  describe('visibility', () => {
    it('shows no button when the API says the assistant is not available', async () => {
      await create({ available: false, reason: 'notEnabled' });
      expect(q('.fab')).toBeNull();
      expect(q('.panel')).toBeNull();
    });

    it('shows the button when it is available, and no panel yet', async () => {
      await create({ available: true });
      const fab = q<HTMLButtonElement>('.fab')!;
      expect(fab).not.toBeNull();
      expect(fab.getAttribute('aria-label')).toContain('assistant');
      expect(q('.panel')).toBeNull();
    });

    it('opens the panel with a click, moves focus to the message box, and shows the messages left', async () => {
      await create({ available: true, remainingToday: 3 });
      await open();

      expect(q('.panel')!.getAttribute('role')).toBe('dialog');
      expect(document.activeElement).toBe(q('textarea'));
      expect(q('.head-sub')!.textContent).toContain('3 messages left today');
    });

    it('says "1 message left" in the singular', async () => {
      await create({ available: true, remainingToday: 1 });
      await open();
      expect(q('.head-sub')!.textContent).toContain('1 message left today');
    });

    it('closes with Escape and puts focus back on the button', async () => {
      await create({ available: true });
      await open();

      q('.panel')!.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape', bubbles: true }));
      await settle();

      expect(q('.panel')).toBeNull();
      expect(document.activeElement).toBe(q('.fab'));
    });

    it('tells demo visitors that the messages are shared', async () => {
      guest = true;
      await create({ available: true });
      await open();
      expect(q('.head-sub')!.textContent).toContain('shared by all visitors');
    });
  });

  describe('sending', () => {
    beforeEach(async () => { await create({ available: true }); await open(); });

    it('Enter sends, shows both sides as plain text and clears the box', async () => {
      const box = type('Is room 101 free?');
      expect(press(box).defaultPrevented).toBeTrue();
      fixture.detectChanges();
      expect(q('.thinking')).not.toBeNull(); // loading indicator while waiting

      const req = await answer({ reply: 'Yes, it is.', remainingToday: 2 });

      expect(req.request.body.message).toBe('Is room 101 free?');
      expect(texts('.bubble.user').join(' ')).toContain('Is room 101 free?');
      expect(texts('.bubble.assistant').join(' ')).toContain('Yes, it is.');
      expect(q('.thinking')).toBeNull();
      expect(box.value).toBe('');
      expect(q('.head-sub')!.textContent).toContain('2 messages left today');
    });

    it('Shift+Enter makes a new line and sends nothing', () => {
      const box = type('line one');
      expect(press(box, true).defaultPrevented).toBeFalse();
      backend.expectNone(`${base}/chat`);
    });

    it('the send button is off for an empty box and sends otherwise', async () => {
      expect(q<HTMLButtonElement>('.send')!.disabled).toBeTrue();
      type('hello');
      await settle();
      expect(q<HTMLButtonElement>('.send')!.disabled).toBeFalse();

      q<HTMLButtonElement>('.send')!.click();
      await answer({ reply: 'Hi' });
      expect(texts('.bubble.assistant').join(' ')).toContain('Hi');
    });

    it('shows model text as text only, never as HTML', async () => {
      await submit('hi');
      await answer({ reply: '<img src=x onerror=alert(1)> and <b>bold</b>' });

      const bubble = el().querySelector('.bubble.assistant')!;
      expect(bubble.querySelector('img')).toBeNull();
      expect(bubble.querySelector('b')).toBeNull();
      expect(bubble.textContent).toContain('<img src=x onerror=alert(1)>');
    });

    it('shows simple lists as real list items', async () => {
      await submit('rooms?');
      await answer({ reply: 'Free rooms:\n- 101\n- 102' });

      expect(texts('.bubble.assistant li')).toEqual(['101', '102']);
    });
  });

  describe('confirmation card', () => {
    beforeEach(async () => {
      await create({ available: true });
      await open();
      await submit('Book room 101');
      await answer({ reply: 'Create a booking for Ada: room 101, 2026-12-20 to 2026-12-22.', pendingActionId: 'act1', remainingToday: 2 });
    });

    it('highlights the summary with Confirm and Cancel buttons', () => {
      const card = q('.confirm-card')!;
      expect(card.textContent).toContain('Create a booking for Ada');
      expect(card.textContent).toContain('Waiting for your confirmation');
      expect(texts('.confirm-actions button')).toEqual(['Cancel', 'check Confirm']);
    });

    it('Confirm sends the action id and the card goes away', async () => {
      Array.from(el().querySelectorAll<HTMLButtonElement>('.confirm-actions button')).find(b => b.textContent?.includes('Confirm'))!.click();
      fixture.detectChanges();

      const req = await answer({ reply: 'Done. Booking BK1 was created.' });

      expect(req.request.body.confirmActionId).toBe('act1');
      expect(q('.confirm-card')).toBeNull();
      expect(el().textContent).toContain('Done. Booking BK1 was created.');
    });

    it('Cancel discards it, shows Cancelled, and sends no chat message', async () => {
      Array.from(el().querySelectorAll<HTMLButtonElement>('.confirm-actions button')).find(b => b.textContent?.trim() === 'Cancel')!.click();

      const del = pendingRequest();
      expect(del.request.method).toBe('DELETE');
      del.flush(null, { status: 204, statusText: 'No Content' });
      await settle();

      expect(q('.confirm-card')).toBeNull();
      expect(texts('.bubble.notice').join(' ')).toContain('Cancelled.');
      backend.expectNone(`${base}/chat`);
    });
  });

  describe('errors', () => {
    beforeEach(async () => { await create({ available: true }); await open(); });

    it('403 shows the reason and hides the button and the panel', async () => {
      await submit('hi');
      await answer({ reply: 'The assistant is switched off.', reason: 'disabled' }, { status: 403, statusText: 'Forbidden' },
        { available: false, reason: 'disabled', remainingToday: null });

      expect(q('.fab')).toBeNull();
      expect(q('.panel')).toBeNull();
    });

    it('429 shows the limit message in the chat and switches the input off', async () => {
      await submit('hi');
      await answer({ reply: 'You have used all of your assistant messages for today. Please try again tomorrow.', reason: 'limitReached', remainingToday: 0 },
        { status: 429, statusText: 'Too Many Requests' }, { available: false, reason: 'limitReached', remainingToday: 0 });

      expect(q('.bubble.error')!.textContent).toContain('used all of your assistant messages for today');
      expect(q<HTMLTextAreaElement>('textarea')!.disabled).toBeTrue();
      expect(q<HTMLTextAreaElement>('textarea')!.placeholder).toContain('limit');
    });

    it('503 asks the user to try later and leaves the chat usable', async () => {
      await submit('hi');
      await answer({ reply: 'The assistant is very busy right now. Please try again in a minute.', reason: 'providerBusy' },
        { status: 503, statusText: 'Service Unavailable' });

      expect(q('.bubble.error')!.textContent).toContain('try again');
      expect(q<HTMLTextAreaElement>('textarea')!.disabled).toBeFalse();
    });
  });
});
