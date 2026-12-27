import { Component, model } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatIconModule } from '@angular/material/icon';
import { MatMenuModule } from '@angular/material/menu';
import { LOOKS, Look } from './looks';

/** The "Look" menu in the page's header. */
@Component({
  selector: 'app-look-picker',
  standalone: true,
  imports: [MatButtonModule, MatIconModule, MatMenuModule],
  template: `
    <button mat-stroked-button type="button" class="look-btn" [matMenuTriggerFor]="menu" [attr.aria-label]="'Look: ' + look().name">
      <mat-icon>palette</mat-icon>
      Look
    </button>
    <mat-menu #menu="matMenu">
      @for (l of looks; track l.key) {
        <button mat-menu-item type="button" role="menuitemradio" [attr.aria-checked]="l === look()" (click)="look.set(l)">
          <mat-icon>{{ l === look() ? 'radio_button_checked' : 'radio_button_unchecked' }}</mat-icon>
          {{ l.name }}
        </button>
      }
    </mat-menu>
  `,
  styles: [`
    :host { display: inline-flex; flex-shrink: 0; }
    button.look-btn { background-color: #ffffff; border-color: #d0d5dd; color: #344054; }
    button.look-btn:hover { background-color: #f9fafb; border-color: #98a2b3; }
  `]
})
export class LookPickerComponent {
  readonly looks = LOOKS;
  readonly look = model.required<Look>();
}
