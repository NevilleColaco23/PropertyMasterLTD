import { Component, Inject } from '@angular/core';
import { CommonModule } from '@angular/common';
import { MatIconModule } from '@angular/material/icon';
import { MatButtonModule } from '@angular/material/button';
import { MAT_SNACK_BAR_DATA, MatSnackBarRef } from '@angular/material/snack-bar';

export interface SnackbarData {
  message: string;
  icon: string;
  type: 'success' | 'error' | 'warning' | 'info';
  action?: string;
  /** Auto-dismiss time in ms; drives the progress bar so it matches the real timeout. */
  duration?: number;
}

@Component({
  selector: 'app-custom-snackbar',
  standalone: true,
  imports: [CommonModule, MatIconModule, MatButtonModule],
  template: `
    <div class="custom-snackbar-container" role="status">
      <div class="snackbar-icon-wrapper">
        <mat-icon class="snackbar-icon">{{ data.icon }}</mat-icon>
      </div>
      <div class="snackbar-message">{{ data.message }}</div>
      <button *ngIf="data.action"
              mat-button
              class="snackbar-action"
              (click)="snackBarRef.dismissWithAction()">
        {{ data.action }}
      </button>
      <button mat-icon-button
              class="snackbar-close"
              aria-label="Dismiss notification"
              (click)="snackBarRef.dismiss()">
        <mat-icon>close</mat-icon>
      </button>
      <div *ngIf="data.duration" class="snackbar-progress"
           [style.animation-duration.ms]="data.duration"></div>
    </div>
  `,
  styles: [`
    /* Colours come from --accent / --accent-soft set per type in styles/notifications.css */
    .custom-snackbar-container {
      position: relative;
      display: flex;
      align-items: center;
      gap: 12px;
      padding: 12px 8px 12px 14px;
      min-height: 52px;
    }

    .snackbar-icon-wrapper {
      display: flex;
      align-items: center;
      justify-content: center;
      width: 34px;
      height: 34px;
      border-radius: 50%;
      background: var(--accent-soft);
      flex-shrink: 0;
    }

    .snackbar-icon {
      color: var(--accent);
      font-size: 20px;
      width: 20px;
      height: 20px;
      animation: iconPop 0.35s cubic-bezier(0.34, 1.56, 0.64, 1);
    }

    @keyframes iconPop {
      0% { transform: scale(0); opacity: 0; }
      100% { transform: scale(1); opacity: 1; }
    }

    .snackbar-message {
      flex: 1;
      color: #1e293b;
      font-size: 14px;
      font-weight: 500;
      line-height: 1.4;
    }

    .snackbar-action {
      color: var(--accent);
      font-weight: 600;
      text-transform: uppercase;
      font-size: 12px;
      letter-spacing: 0.5px;
    }

    .snackbar-close {
      color: #94a3b8;
      width: 32px;
      height: 32px;
      padding: 4px;
    }

    .snackbar-close mat-icon {
      font-size: 18px;
      width: 18px;
      height: 18px;
    }

    .snackbar-close:hover {
      background: #f1f5f9;
      color: #334155;
    }

    /* Time-left indicator along the bottom edge */
    .snackbar-progress {
      position: absolute;
      left: 0;
      bottom: 0;
      height: 3px;
      width: 100%;
      background: var(--accent);
      opacity: 0.35;
      transform-origin: left;
      animation: snackbarProgress linear forwards;
    }

    @keyframes snackbarProgress {
      from { transform: scaleX(1); }
      to { transform: scaleX(0); }
    }
  `]
})
export class CustomSnackbarComponent {
  constructor(
    @Inject(MAT_SNACK_BAR_DATA) public data: SnackbarData,
    public snackBarRef: MatSnackBarRef<CustomSnackbarComponent>
  ) {}
}
