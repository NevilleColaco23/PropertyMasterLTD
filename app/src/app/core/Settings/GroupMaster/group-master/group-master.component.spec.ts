import { provideZonelessChangeDetection } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { GroupMasterComponent } from './group-master.component';

describe('GroupMasterComponent', () => {
  let fixture: ComponentFixture<GroupMasterComponent>;
  let http: HttpTestingController;
  const page = () => fixture.nativeElement as HTMLElement;
  const changeControls = () => page().querySelectorAll('.add-btn, .act-edit, .act-delete, mat-select[multiple]');

  beforeEach(() => {
    TestBed.configureTestingModule({
      imports: [GroupMasterComponent],
      providers: [provideZonelessChangeDetection(), provideHttpClient(), provideHttpClientTesting()]
    });
    fixture = TestBed.createComponent(GroupMasterComponent);
    http = TestBed.inject(HttpTestingController);
    fixture.detectChanges();
    http.match(r => r.url.endsWith('/groups')).forEach(r =>
      r.flush([{ id: 1, name: 'Front desk', description: '', isMember: false, members: [{ id: 2, userName: 'jane' }] }]));
  });

  const access = async (canEdit: boolean) => {
    http.expectOne(r => r.url.endsWith('/groups/access')).flush({ canView: true, canEdit });
    await fixture.whenStable();
  };

  it('shows the change buttons with write access', async () => {
    await access(true);
    expect(changeControls().length).toBe(4);
  });

  it('shows only the groups and their members without write access', async () => {
    await access(false);
    expect(changeControls().length).toBe(0);
    expect(page().querySelector('.group-table')?.textContent).toContain('Front desk');
    expect(page().querySelector('.group-table')?.textContent).toContain('1 member');
    expect(page().querySelector('.member-names')?.textContent).toContain('jane');
  });

  it('hides the change buttons when the access check fails', async () => {
    http.expectOne(r => r.url.endsWith('/groups/access')).flush({}, { status: 500, statusText: 'Error' });
    await fixture.whenStable();
    expect(changeControls().length).toBe(0);
  });
});
