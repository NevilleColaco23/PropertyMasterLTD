import { Injectable } from '@angular/core';

/** The part of Google Identity Services used here (https://accounts.google.com/gsi/client). */
interface TokenResponse { access_token?: string; error?: string; scope?: string; }
interface GoogleOAuth2 {
  initTokenClient(config: {
    client_id: string; scope: string; prompt?: string;
    callback: (response: TokenResponse) => void;
    error_callback?: (error: { type?: string }) => void;
  }): { requestAccessToken(): void };
}

export interface DriveUpload { link: string | null; account: string | null; }

const SCRIPT = 'https://accounts.google.com/gsi/client';
/** Only files this app made itself; it can't see anything else in the Drive. */
const SCOPE = 'https://www.googleapis.com/auth/drive.file';
const API = 'https://www.googleapis.com';
const FOLDER = 'PropertyMaster Backups';
const FOLDER_TYPE = 'application/vnd.google-apps.folder';

/**
 * Uploads a file to the user's Google Drive straight from the browser. The access lasts about an hour, stays in this
 * page and never reaches our API. Uses fetch, not HttpClient, whose interceptors would send our own sign-in to Google.
 */
@Injectable({ providedIn: 'root' })
export class GoogleDriveService {
  private script?: Promise<void>;

  /** Loads Google's script. Do this before the click that asks for access, or the browser may block the popup. */
  load(): Promise<void> {
    this.script ??= new Promise<void>((resolve, reject) => {
      const tag = document.createElement('script');
      tag.src = SCRIPT;
      tag.async = true;
      tag.onload = () => resolve();
      tag.onerror = () => {
        tag.remove();
        this.script = undefined;
        reject(new Error('Google could not be reached. Check your connection or ad blocker.'));
      };
      document.head.appendChild(tag);
    });
    return this.script;
  }

  /** Opens Google's popup, where the user picks the account and allows access. */
  async requestAccess(clientId: string): Promise<string> {
    await this.load();
    const oauth2 = (window as unknown as { google: { accounts: { oauth2: GoogleOAuth2 } } }).google.accounts.oauth2;
    return new Promise<string>((resolve, reject) => {
      oauth2.initTokenClient({
        client_id: clientId,
        scope: SCOPE,
        prompt: 'select_account',
        callback: r => r.access_token && r.scope?.split(' ').includes(SCOPE)
          ? resolve(r.access_token)
          : reject(new Error('Google Drive access was not allowed.')),
        error_callback: e => reject(new Error(e?.type === 'popup_failed_to_open'
          ? 'The browser blocked the Google window. Allow popups for this site and try again.'
          : 'The Google window was closed before access was allowed.'))
      }).requestAccessToken();
    });
  }

  async upload(token: string, file: Blob, name: string): Promise<DriveUpload> {
    const folder = await this.folder(token);
    const start = await this.call(token, `${API}/upload/drive/v3/files?uploadType=resumable&fields=id,size,webViewLink`, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json', 'X-Upload-Content-Type': 'application/octet-stream' },
      body: JSON.stringify({ name, parents: [folder] })
    });
    const session = start.headers.get('Location');
    if (!session) throw new Error('Google Drive did not accept the upload.');

    const saved = await (await this.call(token, session, { method: 'PUT', body: file })).json();
    if (Number(saved.size) !== file.size) throw new Error('Google Drive did not store the whole file.');
    return { link: saved.webViewLink ?? null, account: await this.account(token) };
  }

  /** The backup folder; made the first time. */
  private async folder(token: string): Promise<string> {
    const q = encodeURIComponent(`name = '${FOLDER}' and mimeType = '${FOLDER_TYPE}' and trashed = false`);
    const found = await (await this.call(token, `${API}/drive/v3/files?q=${q}&fields=files(id)`)).json();
    if (found.files?.length) return found.files[0].id;
    const made = await (await this.call(token, `${API}/drive/v3/files?fields=id`, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ name: FOLDER, mimeType: FOLDER_TYPE })
    })).json();
    return made.id;
  }

  /** Which account it went to. Only shown to the user, so a failure here doesn't matter. */
  private async account(token: string): Promise<string | null> {
    try {
      const about = await (await this.call(token, `${API}/drive/v3/about?fields=user(emailAddress)`)).json();
      return about.user?.emailAddress ?? null;
    } catch {
      return null;
    }
  }

  private async call(token: string, url: string, init: RequestInit = {}): Promise<Response> {
    let response: Response;
    try {
      response = await fetch(url, { ...init, headers: { ...init.headers, Authorization: `Bearer ${token}` } });
    } catch {
      throw new Error('Google Drive could not be reached.');
    }
    if (!response.ok) {
      const reason = await response.json().then(b => b?.error?.message as string | undefined, () => undefined);
      throw new Error(`Google Drive refused the upload${reason ? `: ${reason}` : ` (${response.status}).`}`);
    }
    return response;
  }
}
