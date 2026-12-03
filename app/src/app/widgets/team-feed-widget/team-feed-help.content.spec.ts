import { TEAM_FEED_HELP, TEAM_FEED_HELP_SECTIONS } from './team-feed-help.content';

describe('Team Feed help content', () => {
  it('covers the feed: overview, audience, controls, posting, media, comments, mentions, new posts, settings and problems', () => {
    const ids = TEAM_FEED_HELP_SECTIONS.map(s => s.id);
    for (const id of ['overview', 'audience', 'controls', 'post', 'media', 'comment', 'mentions', 'new', 'settings', 'tips']) {
      expect(ids).toContain(id);
    }
  });

  it('has unique section ids, each with a title and an icon', () => {
    const ids = TEAM_FEED_HELP_SECTIONS.map(s => s.id);
    expect(new Set(ids).size).toBe(ids.length);
    for (const s of TEAM_FEED_HELP_SECTIONS) {
      expect(s.title.length).toBeGreaterThan(0);
      expect(s.icon.length).toBeGreaterThan(0);
    }
  });

  it('explains every control on the feed', () => {
    const text = JSON.stringify(TEAM_FEED_HELP_SECTIONS);
    for (const word of ['Post', 'Everyone at this property', 'Photo', 'Acknowledge', 'Comment', 'Delete', 'Posts shown', 'Help', '@']) {
      expect(text).toContain(word);
    }
  });

  it('is wired to the shared help window with a title and the sections', () => {
    expect(TEAM_FEED_HELP.title).toBe('Team Feed help');
    expect(TEAM_FEED_HELP.sections).toBe(TEAM_FEED_HELP_SECTIONS);
  });
});
