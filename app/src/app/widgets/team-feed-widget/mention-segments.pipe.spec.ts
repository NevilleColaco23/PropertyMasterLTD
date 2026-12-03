import { MentionSegmentsPipe } from './mention-segments.pipe';

describe('MentionSegmentsPipe', () => {
  const pipe = new MentionSegmentsPipe();

  it('highlights only recorded mentions, ignoring case', () => {
    expect(pipe.transform('Hi @Bob and @dave', ['bob'])).toEqual([
      { text: 'Hi ', mention: false },
      { text: '@Bob', mention: true },
      { text: ' and @dave', mention: false }
    ]);
  });

  it('handles names with spaces and does not match inside emails or longer names', () => {
    const segments = pipe.transform('@Carol Smith, mail bob@x.com or @bobby', ['Carol Smith', 'bob']);
    expect(segments.filter(s => s.mention).map(s => s.text)).toEqual(['@Carol Smith']);
  });

  it('returns the text as one plain part when there are no mentions', () => {
    expect(pipe.transform('plain', [])).toEqual([{ text: 'plain', mention: false }]);
  });
});
