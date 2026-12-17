import { Component, ElementRef, Injector, afterNextRender, effect, inject, signal, viewChild } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatIconModule } from '@angular/material/icon';
import { MatProgressBarModule } from '@angular/material/progress-bar';
import { MatTooltipModule } from '@angular/material/tooltip';
import { AuthService } from '../auth/services/auth.service';
import { toBlocks } from './assistant-text';
import { AssistantService, MAX_MESSAGE_LENGTH } from './assistant.service';

/**
 * The floating AI assistant: a button at the bottom right that opens a chat panel. It shows only while the API says the
 * assistant is available to this user (the API makes every real decision; this is only how it looks). Replies are shown
 * as plain text: line breaks and simple lists, never as HTML.
 */
@Component({
  selector: 'app-assistant-chat',
  standalone: true,
  imports: [MatButtonModule, MatIconModule, MatProgressBarModule, MatTooltipModule],
  templateUrl: './assistant-chat.component.html',
  styleUrl: './assistant-chat.component.css'
})
export class AssistantChatComponent {
  readonly assistant = inject(AssistantService);
  private readonly auth = inject(AuthService);
  private readonly injector = inject(Injector);

  readonly maxLength = MAX_MESSAGE_LENGTH;
  readonly draft = signal('');
  readonly blocksOf = toBlocks;

  private readonly input = viewChild<ElementRef<HTMLTextAreaElement>>('messageInput');
  private readonly fab = viewChild<ElementRef<HTMLButtonElement>>('fab');
  private readonly list = viewChild<ElementRef<HTMLElement>>('messageList');

  /** The demo guest is one shared account: its messages are counted for all visitors together. */
  get isGuest(): boolean { return this.auth.isGuestUser(); }

  constructor() {
    // Keep the newest message in view
    effect(() => {
      this.assistant.messages();
      this.assistant.sending();
      afterNextRender(() => {
        const el = this.list()?.nativeElement;
        if (el) el.scrollTop = el.scrollHeight;
      }, { injector: this.injector });
    });
  }

  open(): void {
    this.assistant.openPanel();
    // Focus goes into the panel once it is on screen
    afterNextRender(() => this.input()?.nativeElement.focus(), { injector: this.injector });
  }

  close(): void {
    this.assistant.closePanel();
    afterNextRender(() => this.fab()?.nativeElement.focus(), { injector: this.injector });
  }

  onInput(event: Event): void { this.draft.set((event.target as HTMLTextAreaElement).value); }

  /** Enter sends; Shift+Enter makes a new line. */
  onEnter(event: Event): void {
    const key = event as KeyboardEvent;
    if (key.shiftKey || key.isComposing) return;
    key.preventDefault();
    this.send();
  }

  send(): void {
    if (this.assistant.send(this.draft())) {
      this.draft.set('');
      const el = this.input()?.nativeElement;
      if (el) el.value = '';
    }
  }

  get remainingText(): string {
    const n = this.assistant.remainingToday();
    return n == null ? '' : n === 1 ? '1 message left today' : `${n} messages left today`;
  }
}
