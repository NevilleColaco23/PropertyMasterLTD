/** A piece of an assistant reply, ready to show with plain text bindings (never as HTML). */
export interface TextBlock {
  type: 'p' | 'ul' | 'ol';
  /** For "p": one entry (its lines joined with line breaks). For lists: one entry per item. */
  items: string[];
}

const BULLET = /^\s*(?:[-*\u2022])\s+(.*)$/;
const NUMBERED = /^\s*\d{1,3}[.)]\s+(.*)$/;

/**
 * Splits model text into paragraphs and simple lists. The text itself is never interpreted as HTML: the template shows
 * every piece with interpolation, which escapes it, so a reply containing "<script>" is shown as those characters.
 */
export function toBlocks(text: string): TextBlock[] {
  const blocks: TextBlock[] = [];
  let paragraph: string[] = [];

  const endParagraph = () => {
    if (paragraph.length) blocks.push({ type: 'p', items: [paragraph.join('\n')] });
    paragraph = [];
  };

  for (const line of (text ?? '').replace(/\r\n?/g, '\n').split('\n')) {
    const bullet = BULLET.exec(line);
    const numbered = bullet ? null : NUMBERED.exec(line);
    const item = bullet?.[1] ?? numbered?.[1];

    if (item !== undefined) {
      endParagraph();
      const type = bullet ? 'ul' : 'ol';
      const last = blocks[blocks.length - 1];
      if (last && last.type === type) last.items.push(item);
      else blocks.push({ type, items: [item] });
    } else if (line.trim() === '') {
      endParagraph();
    } else {
      paragraph.push(line);
    }
  }
  endParagraph();
  return blocks;
}
