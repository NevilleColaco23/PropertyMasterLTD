import { Component, input, model, output } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';

/** The box for a question in the user's own words. It only collects the text; the page asks the API. */
@Component({
  selector: 'app-query-sentence',
  standalone: true,
  imports: [MatButtonModule],
  templateUrl: './query-sentence.component.html',
  styleUrl: './query-sentence.component.css'
})
export class QuerySentenceComponent {
  readonly text = model.required<string>();
  readonly examples = input<string[]>([]);
  readonly waiting = input(false);
  /** Assistant messages left today; null when not known. */
  readonly remaining = input<number | null>(null);
  readonly ask = output<void>();

  /** The API's limit (SuggestDataQueryRequest.MaxTextLength). */
  readonly maxLength = 500;

  /** Enter asks; Shift+Enter makes a new line. Enter that only confirms a character being composed does neither. */
  onEnter(event: Event): void {
    const key = event as KeyboardEvent;
    if (key.shiftKey || key.isComposing) return;
    event.preventDefault();
    this.submit();
  }

  submit(): void {
    if (!this.waiting() && this.text().trim()) this.ask.emit();
  }
}
