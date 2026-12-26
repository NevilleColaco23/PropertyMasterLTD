import { Component, inject, signal } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MAT_DIALOG_DATA, MatDialogModule, MatDialogRef } from '@angular/material/dialog';

export interface QueryNameDialogData {
  title: string;
  name: string;
  /** Why the name before was refused. */
  problem?: string;
}

/** Asks for the name of a saved query. Closes with the name, or with nothing when cancelled. */
@Component({
  selector: 'app-query-name-dialog',
  standalone: true,
  imports: [MatDialogModule, MatButtonModule],
  template: `
    <h2 mat-dialog-title>{{ data.title }}</h2>
    <form (submit)="$event.preventDefault(); done()">
      <mat-dialog-content>
        <label class="name-label" for="saved-query-name">Name</label>
        <input id="saved-query-name" class="name-input" type="text" maxlength="80" autocomplete="off" cdkFocusInitial [value]="name()"
               (input)="name.set($any($event.target).value)" [attr.aria-invalid]="!!data.problem" [attr.aria-describedby]="data.problem ? 'saved-query-problem' : null" />
        @if (data.problem) { <p id="saved-query-problem" class="name-problem" role="alert">{{ data.problem }}</p> }
      </mat-dialog-content>
      <mat-dialog-actions align="end">
        <button type="button" mat-button mat-dialog-close>Cancel</button>
        <button type="submit" mat-flat-button class="name-ok" [disabled]="!name().trim()">Save</button>
      </mat-dialog-actions>
    </form>
  `,
  styles: [`
    .name-label { display: block; margin-bottom: 6px; font-size: 13px; font-weight: 500; }
    .name-input { width: 100%; height: 40px; padding: 0 12px; border: 1px solid #98a2b3; border-radius: 8px; margin-bottom: 4px; box-sizing: border-box; font: inherit; }
    .name-input:focus-visible { outline: 2px solid #1d4ed8; outline-offset: 1px; }
    .name-problem { margin: 8px 0 0; font-size: 13px; color: #b42318; }
  `]
})
export class QueryNameDialogComponent {
  readonly data = inject<QueryNameDialogData>(MAT_DIALOG_DATA);
  private dialog = inject<MatDialogRef<QueryNameDialogComponent, string>>(MatDialogRef);
  readonly name = signal(this.data.name);

  done(): void {
    const name = this.name().trim();
    if (name) this.dialog.close(name);
  }
}
