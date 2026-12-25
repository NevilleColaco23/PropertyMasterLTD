import { DatePipe } from '@angular/common';
import { HttpErrorResponse } from '@angular/common/http';
import { Component, OnInit, inject, signal } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatIconModule } from '@angular/material/icon';
import { MatProgressBarModule } from '@angular/material/progress-bar';
import { firstValueFrom } from 'rxjs';
import { NotificationService } from '../../../services/notification.service';
import { HelpButtonComponent } from '../../../shared/help-button/help-button.component';
import { DATABASE_BACKUP_HELP } from '../../../shared/page-help/admin-help.content';
import { AdminSettingsService, BackupStatus } from './admin-settings.service';
import { DriveUpload, GoogleDriveService } from './google-drive.service';

type Target = 'download' | 'drive';
interface BackupFile { blob: Blob; name: string; }

/** The "Database backup" card of Admin Settings: makes an encrypted backup, then downloads it or uploads it to Google Drive. */
@Component({
  selector: 'app-database-backup',
  standalone: true,
  imports: [HelpButtonComponent, DatePipe, MatButtonModule, MatIconModule, MatProgressBarModule],
  templateUrl: './database-backup.component.html',
  styleUrl: './database-backup.component.css'
})
export class DatabaseBackupComponent implements OnInit {
  /** The text of the Help button. */
  readonly help = DATABASE_BACKUP_HELP;

  private api = inject(AdminSettingsService);
  private drive = inject(GoogleDriveService);
  private notify = inject(NotificationService);

  readonly status = signal<BackupStatus | null>(null);
  readonly target = signal<Target>('download');
  /** What is happening right now; empty when nothing is. */
  readonly step = signal('');
  readonly error = signal('');
  readonly done = signal<{ name: string; size: number; at: Date; drive: DriveUpload | null } | null>(null);
  /** A finished backup that did not reach Google Drive, so it can still be downloaded. */
  readonly unsaved = signal<BackupFile | null>(null);

  ngOnInit(): void {
    this.api.backupStatus().subscribe({
      next: s => this.status.set(s),
      error: () => this.error.set('Could not check whether backups are set up. Refresh the page to try again.')
    });
  }

  choose(target: Target): void {
    this.target.set(target);
    // Load Google's script now, so its window opens straight from the click on the button
    if (target === 'drive') this.drive.load().catch((e: Error) => this.error.set(e.message));
  }

  async backUp(password: HTMLInputElement): Promise<void> {
    if (this.step()) return;
    if (!password.value) {
      this.error.set('Enter your password to make a backup.');
      password.focus();
      return;
    }
    this.error.set('');
    this.done.set(null);
    this.unsaved.set(null);
    let file: BackupFile | null = null;
    try {
      let token: string | null = null;
      if (this.target() === 'drive') {
        this.step.set('Waiting for Google…');
        token = await this.drive.requestAccess(this.status()!.googleClientId);
      }

      this.step.set('Making the encrypted backup…');
      const blob = await firstValueFrom(this.api.createBackup(password.value));
      password.value = '';
      file = { blob, name: this.fileName() };

      let uploaded: DriveUpload | null = null;
      if (token) {
        this.step.set('Uploading to Google Drive…');
        uploaded = await this.drive.upload(token, blob, file.name);
      } else {
        this.save(file);
      }
      this.done.set({ name: file.name, size: blob.size, at: new Date(), drive: uploaded });
      this.notify.success(uploaded ? 'Backup saved to Google Drive.' : 'Backup downloaded.');
    } catch (e) {
      this.error.set(await this.message(e));
      this.unsaved.set(file);
    } finally {
      this.step.set('');
    }
  }

  downloadUnsaved(): void {
    const file = this.unsaved();
    if (!file) return;
    this.save(file);
    this.unsaved.set(null);
    this.error.set('');
    this.done.set({ name: file.name, size: file.blob.size, at: new Date(), drive: null });
  }

  size(bytes: number): string {
    return bytes < 1024 * 1024 ? `${Math.max(1, Math.round(bytes / 1024))} KB` : `${(bytes / 1024 / 1024).toFixed(1)} MB`;
  }

  private save(file: BackupFile): void {
    const link = document.createElement('a');
    link.href = URL.createObjectURL(file.blob);
    link.download = file.name;
    link.click();
    setTimeout(() => URL.revokeObjectURL(link.href), 60_000);
  }

  private fileName(): string {
    const stamp = new Date().toISOString().slice(0, 19).replace(/[-:]/g, '').replace('T', '-');
    return `PropertyMaster-${stamp}.pmbackup`;
  }

  /** The API's own message. The request asks for a file, so an error answer arrives as a Blob too. */
  private async message(e: unknown): Promise<string> {
    if (!(e instanceof HttpErrorResponse)) return e instanceof Error ? e.message : 'The backup did not work. Please try again.';
    if (e.status === 429) return 'Too many tries. Wait a few minutes and try again.';
    try {
      const body = JSON.parse(e.error instanceof Blob ? await e.error.text() : '');
      if (typeof body.message === 'string') return body.message;
    } catch { /* not our JSON */ }
    return 'The backup did not work. Please try again.';
  }
}
