import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MAT_DIALOG_DATA, MatDialogRef } from '@angular/material/dialog';
import { HelpGuideDialogComponent, HelpGuideData } from './help-guide-dialog.component';

const DATA: HelpGuideData = {
  title: 'Sample help',
  subtitle: 'A guide used in the test.',
  searchExample: 'move booking',
  sections: [
    { id: 'one', title: 'Moving things', icon: 'swap_horiz', summary: 'Drag the bar to another row.', steps: ['Press', 'Drag'] },
    { id: 'two', title: 'Blocking a room', icon: 'build', bullets: ['Choose dates'], note: 'Only for maintenance.' },
    { id: 'three', title: 'Problems', icon: 'help_outline', table: { headers: ['Seen', 'Do'], rows: [['Nothing', 'Refresh']] } }
  ]
};

describe('HelpGuideDialogComponent', () => {
  let fixture: ComponentFixture<HelpGuideDialogComponent>;
  let closed: number;

  beforeEach(() => {
    closed = 0;
    TestBed.configureTestingModule({
      imports: [HelpGuideDialogComponent],
      providers: [
        { provide: MatDialogRef, useValue: { close: () => { closed++; } } },
        { provide: MAT_DIALOG_DATA, useValue: DATA }
      ]
    });
    fixture = TestBed.createComponent(HelpGuideDialogComponent);
    fixture.detectChanges();
  });

  const el = () => fixture.nativeElement as HTMLElement;
  const type = (q: string) => { fixture.componentInstance.query = q; fixture.detectChanges(); };
  const sectionIds = () => Array.from(el().querySelectorAll('.help-section')).map(s => s.id);

  it('shows the title and subtitle it was given', () => {
    expect(el().querySelector('h2')?.textContent).toContain('Sample help');
    expect(el().textContent).toContain('A guide used in the test.');
  });

  it('shows every section with a contents link for each, including steps, bullets, notes and tables', () => {
    expect(sectionIds()).toEqual(['help-one', 'help-two', 'help-three']);
    expect(el().querySelectorAll('.toc-link').length).toBe(3);
    expect(el().querySelectorAll('ol.steps li').length).toBe(2);
    expect(el().querySelector('.note')?.textContent).toContain('Only for maintenance.');
    expect(el().querySelector('.help-table')?.textContent).toContain('Refresh');
  });

  it('narrows the sections as you search, and says so when nothing matches', () => {
    type('maintenance');
    expect(sectionIds()).toEqual(['help-two']);

    type('zzzz nothing like this');
    expect(sectionIds()).toEqual([]);
    expect(el().textContent).toContain('Nothing in the help matches');
  });

  it('closes from the Close button', () => {
    (el().querySelector('mat-dialog-actions button') as HTMLButtonElement).click();
    expect(closed).toBe(1);
  });
});
