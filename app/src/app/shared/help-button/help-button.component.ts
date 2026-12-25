import { Component, inject, input } from '@angular/core';
import { MatDialog } from '@angular/material/dialog';
import { MatButtonModule } from '@angular/material/button';
import { MatIconModule } from '@angular/material/icon';
import { HelpGuideData, HelpGuideDialogComponent, HELP_GUIDE_DIALOG_CONFIG } from '../help-guide-dialog/help-guide-dialog.component';

/**
 * The Help button of a page header. It opens the shared help window with the page's own text:
 * <app-help-button [help]="help" />. The texts are in shared/page-help/.
 */
@Component({
  selector: 'app-help-button',
  standalone: true,
  imports: [MatButtonModule, MatIconModule],
  template: `
    <button mat-stroked-button type="button" class="help-btn" [attr.aria-label]="help().title" (click)="open()">
      <mat-icon>help_outline</mat-icon>
      Help
    </button>
  `,
  styles: [`
    :host { display: inline-flex; flex-shrink: 0; margin-left: auto; }
    button.help-btn:not(:disabled) { background-color: #ffffff; border-color: #d0d5dd; color: #344054; }
    button.help-btn:not(:disabled):hover { background-color: #f9fafb; border-color: #98a2b3; }
  `]
})
export class HelpButtonComponent {
  private dialog = inject(MatDialog);

  readonly help = input.required<HelpGuideData>();

  open(): void {
    this.dialog.open(HelpGuideDialogComponent, { ...HELP_GUIDE_DIALOG_CONFIG, data: this.help() });
  }
}
