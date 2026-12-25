import { provideZonelessChangeDetection } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { MatDialog } from '@angular/material/dialog';
import { MatSnackBar } from '@angular/material/snack-bar';
import { Router } from '@angular/router';
import { of } from 'rxjs';

import { AuthService } from '../core/auth/services/auth.service';
import { TwoFactorService } from '../core/auth/services/two-factor.service';
import { UserPropertyAccessService } from '../property/services/user-property-access.service';
import { PostsService } from './posts.service';
import { ProfileComponent } from './profile.component';

describe('Profile: change password', () => {
  const open = async (user: object, guest: boolean, dialogResult?: string) => {
    const auth = jasmine.createSpyObj('AuthService', ['isGuestUser', 'endSession', 'signOut'], { signInState: of(user) });
    auth.isGuestUser.and.returnValue(guest);
    const snackBar = jasmine.createSpyObj('MatSnackBar', ['open']);
    TestBed.configureTestingModule({
      imports: [ProfileComponent],
      providers: [provideZonelessChangeDetection(),
        { provide: AuthService, useValue: auth }, { provide: Router, useValue: {} }, { provide: PostsService, useValue: { posts$: of([]) } },
        { provide: TwoFactorService, useValue: { load: () => of(null) } },
        { provide: UserPropertyAccessService, useValue: { getDropdownOptions: () => of([]) } }]
    });
    TestBed.overrideComponent(ProfileComponent, { set: { imports: [], schemas: [], template: '' } });
    TestBed.overrideProvider(MatDialog, { useValue: { open: () => ({ afterClosed: () => of(dialogResult) }) } });
    TestBed.overrideProvider(MatSnackBar, { useValue: snackBar });
    const fixture = TestBed.createComponent(ProfileComponent);
    await fixture.whenStable();
    return { component: fixture.componentInstance, auth, snackBar };
  };

  it('ends the session and opens the login page once the password is changed', async () => {
    const { component, auth, snackBar } = await open({}, false, 'Your password is changed.');
    component.changePassword();
    expect(auth.endSession).toHaveBeenCalledTimes(1);
    expect(auth.signOut).not.toHaveBeenCalled();
    expect(snackBar.open.calls.mostRecent().args[0]).toBe('Your password is changed.');
  });

  it('does nothing when the dialog is cancelled', async () => {
    const { component, auth } = await open({}, false, undefined);
    component.changePassword();
    expect(auth.endSession).not.toHaveBeenCalled();
  });
});
