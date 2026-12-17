import { toBlocks } from './assistant-text';

describe('toBlocks (assistant text as safe blocks)', () => {
  it('keeps line breaks inside a paragraph and splits paragraphs on blank lines', () => {
    expect(toBlocks('Line one\nLine two\n\nSecond paragraph')).toEqual([
      { type: 'p', items: ['Line one\nLine two'] },
      { type: 'p', items: ['Second paragraph'] }
    ]);
  });

  it('turns dash, star and bullet lines into one bulleted list', () => {
    expect(toBlocks('Rooms:\n- 101\n* 102\n\u2022 103')).toEqual([
      { type: 'p', items: ['Rooms:'] },
      { type: 'ul', items: ['101', '102', '103'] }
    ]);
  });

  it('turns numbered lines into an ordered list', () => {
    expect(toBlocks('1. first\n2) second')).toEqual([{ type: 'ol', items: ['first', 'second'] }]);
  });

  it('does not treat dashes or numbers in the middle of a sentence as lists', () => {
    expect(toBlocks('Price 80 - 100 per night in room 2.')).toEqual([{ type: 'p', items: ['Price 80 - 100 per night in room 2.'] }]);
  });

  it('never interprets HTML: markup stays as text for the template to escape', () => {
    const blocks = toBlocks('<img src=x onerror=alert(1)>\n- <script>alert(2)</script>');
    expect(blocks).toEqual([
      { type: 'p', items: ['<img src=x onerror=alert(1)>'] },
      { type: 'ul', items: ['<script>alert(2)</script>'] }
    ]);
  });

  it('handles Windows line endings and empty text', () => {
    expect(toBlocks('a\r\nb')).toEqual([{ type: 'p', items: ['a\nb'] }]);
    expect(toBlocks('')).toEqual([]);
  });
});
