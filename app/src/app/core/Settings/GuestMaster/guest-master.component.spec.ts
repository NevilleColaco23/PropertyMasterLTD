import { provideZonelessChangeDetection } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import { AuthService } from '../../auth/services/auth.service';
import { GuestMasterComponent } from './guest-master.component';

describe('GuestMasterComponent photo and documents', () => {
  let fixture: ComponentFixture<GuestMasterComponent>;

  const open = async (demoGuest: boolean) => {
    TestBed.configureTestingModule({
      imports: [GuestMasterComponent],
      providers: [provideZonelessChangeDetection(), provideRouter([]), provideHttpClient(), provideHttpClientTesting()]
    });
    spyOn(TestBed.inject(AuthService), 'isGuestUser').and.returnValue(demoGuest);
    fixture = TestBed.createComponent(GuestMasterComponent);
    fixture.componentInstance.open(5);
    fixture.componentInstance.tab.set(1);   // Documents
    await fixture.whenStable();
    TestBed.inject(HttpTestingController).expectOne(r => r.url.endsWith('/GuestMaster/5')).flush({
      guestId: 5, firstName: 'Asha', lastName: 'Rao', photoId: 'p1', canEdit: true, stays: [],
      documents: [{ id: 'd1', type: 'Passport', fileName: 'a.pdf', contentType: 'application/pdf', size: 1, uploadedAt: '2026-01-01' }]
    });
    await fixture.whenStable();
    return fixture.nativeElement as HTMLElement;
  };

  it('shows the upload and delete buttons to staff who can edit', async () => {
    const page = await open(false);
    expect(page.querySelectorAll('input[type=file]').length).toBe(2);
    expect(page.querySelectorAll('[aria-label="Remove photo"], .doc-delete').length).toBe(2);
    expect(page.querySelector('.dropzone')).not.toBeNull();
  });

  it('hides them for the demo guest, who can still edit the profile', async () => {
    const page = await open(true);
    expect(page.querySelectorAll('input[type=file]').length).toBe(0);
    expect(page.querySelectorAll('[aria-label="Remove photo"], .doc-delete').length).toBe(0);
    expect(page.querySelector('.doc-name')?.textContent).toContain('a.pdf');
    expect(page.querySelector('.dropzone')).toBeNull();
    expect(page.querySelector('.profile')?.textContent).toContain('Edit');
  });
});
