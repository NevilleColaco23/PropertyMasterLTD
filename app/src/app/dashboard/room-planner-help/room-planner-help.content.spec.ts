import { ROOM_PLANNER_HELP, ROOM_PLANNER_HELP_SECTIONS } from './room-planner-help.content';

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

  it('is wired to the shared help window with a title and the sections', () => {
    expect(ROOM_PLANNER_HELP.title).toBe('Room Planner help');
    expect(ROOM_PLANNER_HELP.sections).toBe(ROOM_PLANNER_HELP_SECTIONS);
  });
});
