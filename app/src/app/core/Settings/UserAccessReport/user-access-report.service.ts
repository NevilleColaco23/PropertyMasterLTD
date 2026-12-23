import { Injectable, inject } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import { Observable } from 'rxjs';
import { environment } from '../../../environments/environment';

/** write: view and change · read: view only · hidden: deliberately hidden · none: no access. */
export type AccessLevel = 'write' | 'read' | 'hidden' | 'none';

export interface UserAccessUser {
  id: number;
  userName: string;
  /** Staff name, when the login belongs to a staff member. */
  displayName: string | null;
  email: string | null;
  isActive: boolean;
  isSystemAdmin: boolean;
  writeCount: number;
  readCount: number;
}

/** One menu. Permissions are given per menu; a dropdown menu opens several screens (subScreens), which follow it. */
export interface UserAccessScreen {
  menuId: number;
  label: string;
  path: string | null;
  /** The menu it is shown under, e.g. "Admin Reports"; null for a top-level menu. */
  section: string | null;
  /** Only system admins can open it, whatever their permission says. */
  adminOnly: boolean;
  /** False when the menu is switched off for everyone. */
  isVisible: boolean;
  subScreens: string[];
}

/** A user's access to a menu they have a permission for. No cell means no access. */
export interface UserAccessCell {
  userId: number;
  menuId: number;
  /** What the user can actually do, after every rule. */
  level: AccessLevel;
  /** What the permission itself says. */
  granted: AccessLevel;
  /** Why level differs from granted, e.g. "Permission is switched off". */
  note: string | null;
}

export interface UserAccessReport {
  users: UserAccessUser[];
  screens: UserAccessScreen[];
  access: UserAccessCell[];
}

/** User Access Report (system admins only; the API refuses everyone else). */
@Injectable({ providedIn: 'root' })
export class UserAccessReportService {
  private http = inject(HttpClient);
  private url = `${environment.apiUrl}/UserAccessReport`;

  get(): Observable<UserAccessReport> { return this.http.get<UserAccessReport>(this.url); }
}
