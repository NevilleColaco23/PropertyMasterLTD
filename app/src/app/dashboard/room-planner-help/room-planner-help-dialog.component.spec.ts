import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MatDialogRef } from '@angular/material/dialog';
import { RoomPlannerHelpDialogComponent } from './room-planner-help-dialog.component';
import { ROOM_PLANNER_HELP_SECTIONS } from './room-planner-help.content';

describe('RoomPlannerHelpDialogComponent', () => {
  let fixture: ComponentFixture<RoomPlannerHelpDialogComponent>;
  let closed: number;

  beforeEach(() => {
    closed = 0;
    TestBed.configureTestingModule({
      imports: [RoomPlannerHelpDialogComponent],
      providers: [{ provide: MatDialogRef, useValue: { close: () => { closed++; } } }]
    });
    fixture = TestBed.createComponent(RoomPlannerHelpDialogComponent);
    fixture.detectChanges();
  });

  const el = () => fixture.nativeElement as HTMLElement;
  const type = (q: string) => { fixture.componentInstance.query = q; fixture.detectChanges(); };
  const sectionIds = () => Array.from(el().querySelectorAll('.help-section')).map(s => s.id);

  it('shows every section and a contents link for each', () => {
    expect(sectionIds().length).toBe(ROOM_PLANNER_HELP_SECTIONS.length);
    expect(el().querySelectorAll('.toc-link').length).toBe(ROOM_PLANNER_HELP_SECTIONS.length);
  });

  it('narrows the sections as you search, and says so when nothing matches', () => {
    type('maintenance');
    expect(sectionIds()).toContain('help-maintenance');
    expect(sectionIds()).not.toContain('help-overview');

    type('zzzz nothing like this');
    expect(sectionIds()).toEqual([]);
    expect(el().textContent).toContain('Nothing in the help matches');
  });

  it('closes from the Close button', () => {
    (el().querySelector('mat-dialog-actions button') as HTMLButtonElement).click();
    expect(closed).toBe(1);
  });
});

describe('Room Planner help content', () => {
  it('covers the planner: reading it, creating, opening, right-click, moving, resizing and blocking a room', () => {
    const ids = ROOM_PLANNER_HELP_SECTIONS.map(s => s.id);
    for (const id of ['overview', 'controls', 'colours', 'new-booking', 'open-booking', 'right-click', 'move', 'resize', 'maintenance', 'tips']) {
      expect(ids).toContain(id);
    }
  });

  it('has unique section ids, each with a title and an icon', () => {
    const ids = ROOM_PLANNER_HELP_SECTIONS.map(s => s.id);
    expect(new Set(ids).size).toBe(ids.length);
    for (const s of ROOM_PLANNER_HELP_SECTIONS) {
      expect(s.title.length).toBeGreaterThan(0);
      expect(s.icon.length).toBeGreaterThan(0);
    }
  });

  it('explains every colour in the legend and every planner control', () => {
    const text = JSON.stringify(ROOM_PLANNER_HELP_SECTIONS);
    for (const word of ['Occupied', 'Check-in', 'Check-out', 'Unconfirmed', 'Maintenance', 'Refresh', 'Today', 'Property', 'Help']) {
      expect(text).toContain(word);
    }
  });
});
