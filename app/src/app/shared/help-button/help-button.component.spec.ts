import { TestBed } from '@angular/core/testing';
import { MatDialog } from '@angular/material/dialog';
import { HelpButtonComponent } from './help-button.component';
import { HelpGuideDialogComponent } from '../help-guide-dialog/help-guide-dialog.component';
import { ROOMS_MASTER_HELP } from '../page-help/master-help.content';

describe('HelpButtonComponent', () => {
  it('opens the help window with the text of the page', () => {
    const dialog = jasmine.createSpyObj('MatDialog', ['open']);
    TestBed.configureTestingModule({ imports: [HelpButtonComponent], providers: [{ provide: MatDialog, useValue: dialog }] });
    const fixture = TestBed.createComponent(HelpButtonComponent);
    fixture.componentRef.setInput('help', ROOMS_MASTER_HELP);
    fixture.detectChanges();

    const button = fixture.nativeElement.querySelector('button') as HTMLButtonElement;
    expect(button.textContent).toContain('Help');
    button.click();

    expect(dialog.open).toHaveBeenCalledOnceWith(HelpGuideDialogComponent, jasmine.objectContaining({ data: ROOMS_MASTER_HELP }));
  });
});
